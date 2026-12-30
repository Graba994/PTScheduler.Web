using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PTScheduler.Portal.Data;
using PTScheduler.Portal.Entities;
using PTScheduler.Portal.Services.Marketing;
using K = PTScheduler.Portal.Services.SiteSettingsService.Keys;

namespace PTScheduler.Portal.Services.Social;

/// <summary>
/// Promowanie postów w Meta Ads z panelu. Zasady bezpieczeństwa pieniędzy:
/// promocja powstaje WSTRZYMANA, uruchamia ją człowiek po potwierdzeniu pełnej kwoty; budżet ma twarde limity;
/// przed uruchomieniem sprawdzamy stan konta reklamowego. Tryb „ruch na stronę” idzie przez link śledzący,
/// więc rejestracje z reklamy liczą się w „Linki i wyniki”.
/// </summary>
public class AdsService(
    IDbContextFactory<PortalDbContext> dbFactory,
    AdsClient client,
    SocialService social,
    InstagramService ig,
    LinkService links,
    SiteSettingsService settings,
    LeadService leads,
    IConfiguration config,
    ILogger<AdsService> logger)
{
    public const decimal MinDaily = 5m, MaxDaily = 500m, MaxTotal = 5000m;
    public const int MaxDays = 30;

    public sealed record Form(int PostId, string Mode, decimal DailyBudget, int Days, int AgeMin, int AgeMax,
        List<(string Id, string Name)> Interests, bool OnInstagram, bool OnFacebook, DateTime? StartUtc = null,
        string Target = "/register", string? LinkLabel = null, string? VideoUrl = null, string? AudienceId = null,
        List<string>? Cities = null, List<SetPlan>? Sets = null, bool LeadForm = false)
    {
        /// <summary>Link do demo dostaje przycisk „Dowiedz się więcej”, reszta — „Zarejestruj się”.</summary>
        public bool SignUpButton => !Target.Contains("/demo", StringComparison.Ordinal);
    }

    /// <summary>Plan zestawu reklam: klucz, nazwa po ludzku, zainteresowania i własne grupy odbiorców (ciepli, podobni).</summary>
    public sealed record SetPlan(string Key, string Label, List<(string Id, string Name)> Interests, List<string> Audiences);

    /// <summary>
    /// Zestaw reklam w Meta z wynikami (zapisany w <see cref="AdPromotion.SetsJson"/>). <paramref name="LinkId"/> — własny link śledzący
    /// zestawu testowego: po nim liczymy, z której grupy odbiorców przyszły zapisy (bez piksela).
    /// </summary>
    public sealed record SetRow(string Key, string Label, string? AdSetId, string? AdId, decimal Spend = 0, int Impressions = 0, int Clicks = 0,
        int Leads = 0, bool Paused = false, int? LinkId = null);

    /// <summary>Wszystkie linki śledzące promocji: główny i osobne linki zestawów testowych.</summary>
    public static List<int> LinksOf(AdPromotion p) =>
        [.. new[] { p.LinkId }.Concat(SetsOf(p).Select(s => s.LinkId)).OfType<int>().Distinct()];

    /// <summary>Zestawy promocji — starsze promocje (sprzed zestawów) mają jeden, z pól AdSetId/AdId.</summary>
    public static List<SetRow> SetsOf(AdPromotion p)
    {
        try
        {
            if (JsonSerializer.Deserialize<List<SetRow>>(string.IsNullOrWhiteSpace(p.SetsJson) ? "[]" : p.SetsJson) is { Count: > 0 } list) return list;
        }
        catch (JsonException) { }
        return p.AdSetId is null ? [] : [new SetRow("glowny", "Główny", p.AdSetId, p.AdId, p.Spend, p.Impressions, p.Clicks, p.Leads)];
    }

    /// <summary>Budżet dzienny po równo na zestawy (w dół do grosza — suma nigdy nie przekroczy budżetu kampanii).</summary>
    public static decimal SplitBudget(decimal daily, int sets) => sets <= 1 ? daily : Math.Floor(daily * 100m / sets) / 100m;

    /// <summary>Okno „ciepłych odbiorców”: zaangażowanie i obejrzenia z ostatnich 180 dni.</summary>
    public const int WarmDays = 180;
    public sealed record Warm(string Id, string Signature);

    /// <summary>Ile czekamy, aż Meta przetworzy film reklamy (pobranie z naszego adresu i kodowanie).</summary>
    public static TimeSpan VideoWait = TimeSpan.FromMinutes(3);
    public static TimeSpan VideoPoll = TimeSpan.FromSeconds(10);

    public sealed record Row(AdPromotion Promotion, string? LinkCode, int Signups, int Paid);

    /// <summary>Wydatki Meta w bieżącym miesiącu (z ostatnich wyników promocji, które działały w tym miesiącu).</summary>
    public async Task<decimal> SpentThisMonthAsync()
    {
        var start = new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.AdPromotions.Where(p => p.ActivatedAt != null && p.EndAt >= start).SumAsync(p => (decimal?)p.Spend) ?? 0m;
    }

    /// <summary>Walidacja budżetu i terminu (bez wywołań API).</summary>
    public static string? Validate(Form f)
    {
        if (f.Mode is not ("traffic" or "boost")) return "Wybierz rodzaj promocji.";
        if (f.DailyBudget < MinDaily || f.DailyBudget > MaxDaily) return $"Budżet dzienny: od {MinDaily:0} do {MaxDaily:0} zł.";
        if (f.Days is < 1 or > MaxDays) return $"Czas trwania: od 1 do {MaxDays} dni.";
        if (f.DailyBudget * f.Days > MaxTotal) return $"Łączny budżet najwyżej {MaxTotal:0} zł — skróć promocję albo zmniejsz budżet dzienny.";
        if (f.AgeMin < 18 || f.AgeMax > 65 || f.AgeMin >= f.AgeMax) return "Wiek odbiorców: od 18 do 65 lat (od < do).";
        if (!f.OnInstagram && !f.OnFacebook) return "Wybierz, gdzie wyświetlać reklamę (Instagram, Facebook).";
        if (f.Interests.Count > 10) return "Najwyżej 10 zainteresowań.";
        if (f.Sets is { Count: > 1 } sets && SplitBudget(f.DailyBudget, sets.Count) < MinDaily)
            return $"Grupy odbiorców: co najmniej {MinDaily:0} zł dziennie na grupę — razem {MinDaily * sets.Count:0} zł dziennie.";
        if (f.LeadForm && f.Mode != "traffic") return "Formularz kontaktowy działa tylko w reklamie z grafiką albo filmem.";
        if ((f.Cities?.Count ?? 0) > 20) return "Najwyżej 20 miast.";
        return null;
    }

    public async Task<string> AccountIdAsync() => AdsClient.ActId(await settings.GetAsync(K.MetaAdAccount));

    public async Task SaveAccountAsync(string raw) => await settings.SetAsync(K.MetaAdAccount, AdsClient.ActId(raw));

    // ── Informacja o reklamodawcy (UE) ───────────────────────────────

    /// <summary>Czysta nazwa: jedna linia, bez zbędnych spacji, najwyżej <see cref="AdsClient.Disclosure.MaxLength"/> znaków.</summary>
    public static string CleanName(string? s)
    {
        var one = string.Join(' ', (s ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return one.Length <= AdsClient.Disclosure.MaxLength ? one : one[..AdsClient.Disclosure.MaxLength].TrimEnd();
    }

    /// <summary>
    /// Kogo promuje reklama i kto za nią płaci: wpisane w panelu → domyślne z konta reklamowego Meta → firma z dokumentów prawnych.
    /// Panel pokazuje te same wartości przed utworzeniem kampanii, więc nic nie idzie do Meta bez wiedzy właściciela.
    /// </summary>
    public async Task<AdsClient.Disclosure> DisclosureAsync(CancellationToken ct = default)
    {
        var s = await settings.GetAllAsync(K.MetaAdBeneficiary, K.MetaAdPayor, K.LegalCompany);
        var saved = new AdsClient.Disclosure(CleanName(s[K.MetaAdBeneficiary]), CleanName(s[K.MetaAdPayor]));
        if (saved.Complete) return saved;
        var company = CleanName(s[K.LegalCompany]);
        var meta = new AdsClient.Disclosure("", "");
        var act = await AccountIdAsync();
        var (token, _) = await social.MetaUserTokenAsync();
        if (act.Length > 0 && token is not null)
            try { meta = await client.DefaultDisclosureAsync(act, token, ct); }
            catch (InstagramApiException ex) { logger.LogInformation("Meta: konto nie podaje domyślnego beneficjenta: {Message}", ex.Message); }
        string First(params string[] names) => names.FirstOrDefault(n => n.Length > 0) ?? "";
        var beneficiary = First(saved.Beneficiary, CleanName(meta.Beneficiary), company);
        return new(beneficiary, First(saved.Payor, CleanName(meta.Payor), company, beneficiary));
    }

    public Task SaveDisclosureAsync(string beneficiary, string payor) => settings.SetManyAsync(new Dictionary<string, string>
    {
        [K.MetaAdBeneficiary] = CleanName(beneficiary), [K.MetaAdPayor] = CleanName(payor),
    });

    public const string DisclosureMissing =
        "Wpisz, kogo promuje reklama i kto za nią płaci (imię i nazwisko albo firma). W Unii Europejskiej Meta bez tego nie przyjmie reklamy. Nic nie zostało utworzone.";

    /// <summary>Stan: token, konto i jego status (do karty w panelu).</summary>
    public async Task<(AdsClient.Account? Account, string? Error)> CheckAsync(CancellationToken ct = default)
    {
        var (token, exp) = await social.MetaUserTokenAsync();
        if (token is null)
            return (null, exp is null
                ? "Połącz Facebooka w zakładce Kanały (token z uprawnieniami ads_management i ads_read)."
                : "Token Meta wygasł — wygeneruj nowy w zakładce Kanały (z App ID i App secret wytrzyma ok. 60 dni).");
        var act = await AccountIdAsync();
        if (act.Length == 0) return (null, "Wybierz konto reklamowe.");
        try { return (await client.AccountAsync(act, token, ct), null); }
        catch (InstagramApiException ex) { return (null, ex.Message); }
    }

    public async Task<(List<(string Id, string Name, string Currency)> Accounts, string? Error)> AccountsAsync()
    {
        var (token, _) = await social.MetaUserTokenAsync();
        if (token is null) return ([], "Brak ważnego tokenu Meta — połącz Facebooka w zakładce Kanały.");
        try { return (await client.AccountsAsync(token), null); }
        catch (InstagramApiException ex) { return ([], ex.Message); }
    }

    public async Task<(List<AdsClient.Interest> Items, string? Error)> InterestsAsync(string query)
    {
        if (string.IsNullOrWhiteSpace(query) || query.Trim().Length < 2) return ([], null);
        var (token, _) = await social.MetaUserTokenAsync();
        if (token is null) return ([], "Brak ważnego tokenu Meta.");
        try { return ([.. await JobTitlesAsync(query, token), .. await client.InterestsAsync(query.Trim(), token)], null); }
        catch (InstagramApiException ex) { return ([], ex.Message); }
    }

    /// <summary>Stanowiska — dodatek: konto bez tej opcji (albo jeszcze niewybrane) po prostu nic tu nie znajdzie.</summary>
    private async Task<List<AdsClient.Interest>> JobTitlesAsync(string query, string token)
    {
        if (await AccountIdAsync() is not { Length: > 0 } act) return [];
        try { return await client.JobTitlesAsync(act, query.Trim(), token); }
        catch (InstagramApiException ex)
        {
            logger.LogInformation("Meta: wyszukiwanie stanowisk niedostępne: {Message}", ex.Message);
            return [];
        }
    }

    /// <summary>Gotowy dobór odbiorców dla grupy trenerów (zainteresowania zawodowe i stanowiska, które Meta ma teraz w ofercie).</summary>
    public async Task<(List<(string Id, string Name)> Items, string? Error)> TrainerAudienceAsync(string? group)
    {
        var (token, _) = await social.MetaUserTokenAsync();
        if (token is null) return ([], "Brak ważnego tokenu Meta.");
        var g = TrainerAudience.Find(group);
        try
        {
            var interests = await Task.WhenAll(g.Interests.Select(q => client.InterestsAsync(q, token)));
            var jobs = new List<AdsClient.Interest>();
            foreach (var q in g.Jobs) jobs.AddRange(await JobTitlesAsync(q, token));
            var picked = TrainerAudience.Pick(g, jobs.Concat(interests.SelectMany(x => x)));
            return (picked, picked.Count == 0 ? "Meta nie ma teraz pasujących zainteresowań ani stanowisk — zostaw pole puste (szeroko) albo wyszukaj ręcznie." : null);
        }
        catch (InstagramApiException ex) { return ([], ex.Message); }
    }

    public async Task<List<Row>> ListAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var list = await db.AdPromotions.AsNoTracking().OrderByDescending(p => p.Id).Take(100).ToListAsync();
        var linkIds = list.SelectMany(LinksOf).Distinct().ToList();
        var codes = await db.TrackedLinks.AsNoTracking().Where(l => linkIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, l => l.Code);
        var codeList = codes.Values.ToList();
        var tenants = await db.Tenants.AsNoTracking().Where(t => t.SignupSource != null && codeList.Contains(t.SignupSource))
            .Select(t => new { t.SignupSource, Paid = t.FirstPaidAt != null }).ToListAsync();
        return list.Select(p =>
        {
            var code = p.LinkId is int lid ? codes.GetValueOrDefault(lid) : null;
            var all = LinksOf(p).Select(id => codes.GetValueOrDefault(id)).OfType<string>().ToHashSet();
            var mine = tenants.Where(t => all.Contains(t.SignupSource!)).ToList();
            return new Row(p, code, mine.Count, mine.Count(t => t.Paid));
        }).ToList();
    }

    /// <summary>Tworzy kampanię, zestaw, kreację i reklamę — wszystko WSTRZYMANE.</summary>
    public async Task<(bool Ok, string Message, int? Id)> CreateAsync(Form f, CancellationToken ct = default)
    {
        if (Validate(f) is { } invalid) return (false, invalid, null);
        var (account, accountError) = await CheckAsync(ct);
        if (account is null) return (false, accountError ?? "Brak konta reklamowego.", null);
        var (token, _) = await social.MetaUserTokenAsync();
        var disclosure = await DisclosureAsync(ct);
        if (!disclosure.Complete) return (false, DisclosureMissing, null);
        var post = await ig.PostAsync(f.PostId);
        if (post is null) return (false, "Nie ma takiego posta.", null);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var page = await db.SocialChannels.AsNoTracking().FirstOrDefaultAsync(c => c.Platform == SocialPlatform.Facebook && c.Enabled && c.ExternalId != null, ct);
        if (page is null) return (false, "Reklamy Meta potrzebują strony na Facebooku — połącz ją w zakładce Kanały.", null);
        var igAccount = await db.InstagramAccounts.AsNoTracking().FirstOrDefaultAsync(ct);
        var igUserId = f.OnInstagram ? igAccount?.IgUserId : null;
        if (f.OnInstagram && igUserId is null) return (false, "Do reklam na Instagramie połącz Instagram (najlepiej przez stronę na Facebooku).", null);

        string? fbPostId = null, igMediaId = null;
        if (f.Mode == "boost")
        {
            var fbTarget = await db.SocialPostTargets.AsNoTracking()
                .FirstOrDefaultAsync(t => t.PostId == post.Id && t.ChannelId == page.Id && t.Status == SocialTargetStatus.Published, ct);
            if (fbTarget?.ExternalId is { } ext) fbPostId = ext.Contains('_') ? ext : $"{page.ExternalId}_{ext}";
            igMediaId = post.ToInstagram && post.Status == InstagramPostStatus.Published ? post.IgMediaId : null;
            if (fbPostId is null && igMediaId is null) return (false, "Podbić można tylko post opublikowany na Facebooku albo Instagramie.", null);
        }
        else if (f.VideoUrl is null && post.Assets.FirstOrDefault(a => a.Kind == "image") is null)
            return (false, "Reklama „ruch na stronę” potrzebuje grafiki albo filmu — dodaj grafikę do posta (albo wybierz film w kampanii).", null);

        // Film: najpierw do Meta i czekamy na przetworzenie — zanim powstanie kampania, żeby przy błędzie nie zostawiać pustych kampanii.
        string? videoId = null, videoPicture = null;
        if (f.Mode == "traffic" && f.VideoUrl is { } videoUrl)
        {
            try
            {
                videoId = await client.VideoAsync(account.Id, token!, videoUrl, post.Title, ct);
                var until = DateTime.UtcNow + VideoWait;
                while (true)
                {
                    var (status, picture) = await client.VideoStatusAsync(videoId, token!, ct);
                    if (status == "error") return (false, "Meta nie przetworzyła filmu (sprawdź, czy film otwiera się w Studiu). Nic nie zostało utworzone.", null);
                    if (status == "ready" && picture is { Length: > 0 }) { videoPicture = picture; break; }
                    if (DateTime.UtcNow >= until) return (false, "Meta wciąż przetwarza film — spróbuj utworzyć kampanię za kilka minut. Nic nie zostało utworzone.", null);
                    await Task.Delay(VideoPoll, ct);
                }
            }
            catch (InstagramApiException ex)
            {
                return (false, $"Meta nie przyjęła filmu: {ex.Message} (nic nie zostało utworzone).", null);
            }
        }

        // Miasta: klucze Meta przed czymkolwiek innym — nieznane miasto zatrzymuje kampanię, zanim cokolwiek powstanie.
        var cityKeys = new List<string>();
        foreach (var city in (f.Cities ?? []).Select(c => c.Trim()).Where(c => c.Length > 0).Distinct())
        {
            string? key;
            try { key = await client.CityKeyAsync(city, token!, ct); }
            catch (InstagramApiException ex) { return (false, $"Meta nie odpowiedziała przy szukaniu miasta „{city}”: {ex.Message}", null); }
            if (key is null) return (false, $"Meta nie zna miasta „{city}” — usuń je z kampanii (nic nie zostało utworzone).", null);
            cityKeys.Add(key);
        }

        string? pageToken = null;
        if (f.LeadForm)
        {
            (_, pageToken) = await social.FacebookPageTokenAsync();
            if (pageToken is null)
                return (false, "Formularz kontaktowy potrzebuje strony na Facebooku połączonej przez API (zakładka Kanały, uprawnienia leads_retrieval i pages_manage_ads).", null);
            if (await FormProblemAsync(page.ExternalId!, pageToken, token!, ct) is { } problem) return (false, problem, null);
        }

        var title = string.IsNullOrWhiteSpace(post.Title) ? $"Post #{post.Id}" : post.Title;
        var start = f.StartUtc is { } s && s > DateTime.UtcNow ? s : DateTime.UtcNow.AddMinutes(15);
        var plans = f.Sets is { Count: > 0 } given ? given
            : [new SetPlan("glowny", "Główny", f.AudienceId is null ? f.Interests : [], f.AudienceId is null ? [] : [f.AudienceId])];
        var promo = new AdPromotion
        {
            PostId = post.Id, Title = title.Length > 200 ? title[..200] : title, Mode = f.Mode, Account = account.Id, Currency = account.Currency,
            DailyBudget = f.DailyBudget, Days = f.Days, StartAt = start, EndAt = start.AddDays(f.Days), AgeMin = f.AgeMin, AgeMax = f.AgeMax,
            InterestsJson = JsonSerializer.Serialize(f.Interests.Select(i => new { id = i.Id, name = i.Name })), OnInstagram = f.OnInstagram, OnFacebook = f.OnFacebook,
            VideoId = videoId,
            Status = AdPromotionStatus.Paused
        };
        db.AdPromotions.Add(promo);
        await db.SaveChangesAsync(ct);

        var name = $"Hantly · {title} · {DateTime.UtcNow:yyyy-MM-dd}";
        var traffic = f.Mode == "traffic";
        try
        {
            var label = f.LinkLabel ?? $"Reklama: {title}";
            async Task<(int? Id, string Url)> TrackAsync(string text)
            {
                var (tracked, _) = await links.CreateAsync(text, "reklama", f.Target);
                return tracked is null ? (null, PortalUrls.Public(config).TrimEnd('/') + f.Target) : (tracked.Id, links.Url(tracked.Code));
            }

            // Zestawy testowe prowadzące na stronę: każdy ma własny link (i kreację z nim) — inaczej nie wiadomo, z której grupy są zapisy.
            // Formularz kontaktowy liczy Meta osobno dla każdego zestawu, więc wystarcza mu jeden link do demo.
            var splitLinks = traffic && !f.LeadForm && plans.Count > 1;
            string? link = null;
            if (traffic && !splitLinks) (promo.LinkId, link) = await TrackAsync(label);
            if (f.LeadForm)
            {
                promo.LeadFormId = await client.LeadFormAsync(page.ExternalId!, pageToken!, name,
                    PortalUrls.Public(config).TrimEnd('/') + "/polityka-prywatnosci", link!, ct);
                promo.LeadStateJson = new MetaLeadImport.State { AsksRole = true }.ToJson();
            }

            promo.CampaignId = await client.CampaignAsync(account.Id, token!, name,
                f.LeadForm ? "OUTCOME_LEADS" : traffic ? "OUTCOME_TRAFFIC" : "OUTCOME_ENGAGEMENT", ct);

            Func<string, string, Task<string>>? creative = null; // (nazwa, link) → id kreacji
            if (traffic)
            {
                var message = LinkService.ForInstagram(post.Caption).Replace(LinkService.InstagramText, f.LeadForm ? "formularz poniżej" : "link poniżej");
                message = message.Length > 1500 ? message[..1500] : message;
                var headline = title.Length > 40 ? title[..40] : title;
                if (videoId is not null)
                    creative = (n, url) => client.VideoCreativeAsync(account.Id, token!, n, page.ExternalId!, igUserId, message, headline,
                        url, videoId, videoPicture!, ct, promo.LeadFormId, f.SignUpButton);
                else
                {
                    var image = await ig.AssetBytesAsync(post.Assets.First(a => a.Kind == "image").Token)
                                ?? throw new InstagramApiException("Nie znaleziono grafiki posta.");
                    var hash = await client.ImageHashAsync(account.Id, token!, image, ct);
                    creative = (n, url) => client.LinkCreativeAsync(account.Id, token!, n, page.ExternalId!, igUserId, message, headline,
                        url, hash, ct, promo.LeadFormId, f.SignUpButton);
                }
                if (!splitLinks) promo.CreativeId = await creative(name, link!);
            }
            else promo.CreativeId = await client.PostCreativeAsync(account.Id, token!, name, f.OnFacebook ? fbPostId : null, igMediaId, igUserId, ct);

            // Jeden zestaw — albo kilka testowych z tą samą treścią reklamy i równym podziałem budżetu.
            var daily = SplitBudget(f.DailyBudget, plans.Count);
            var rows = new List<SetRow>();
            foreach (var plan in plans)
            {
                var setName = plans.Count > 1 ? $"{name} · {plan.Label}" : name;
                var setId = await client.AdSetAsync(account.Id, token!, promo.CampaignId, setName, traffic, daily, promo.StartAt, promo.EndAt,
                    // Własne grupy (ciepli, podobni): bez zainteresowań — zawężanie tylko zmniejsza grupę.
                    AdsClient.Targeting(f.AgeMin, f.AgeMax, plan.Audiences.Count > 0 ? [] : plan.Interests, f.OnInstagram, f.OnFacebook,
                        null, cityKeys, plan.Audiences), ct, f.LeadForm ? page.ExternalId : null, disclosure);
                int? setLink = null;
                var creativeId = promo.CreativeId;
                if (splitLinks)
                {
                    (setLink, var url) = await TrackAsync($"{(label.Length > 85 ? label[..85] : label)} · {plan.Label}");
                    creativeId = await creative!(setName, url);
                    promo.LinkId ??= setLink;
                    promo.CreativeId ??= creativeId;
                }
                var adId = await client.AdAsync(account.Id, token!, setId, creativeId!, setName, ct);
                rows.Add(new SetRow(plan.Key, plan.Label, setId, adId, LinkId: setLink));
            }
            promo.AdSetId = rows[0].AdSetId;
            promo.AdId = rows[0].AdId;
            promo.SetsJson = JsonSerializer.Serialize(rows);
            await db.SaveChangesAsync(ct);
            var total = f.DailyBudget * f.Days;
            var setsNote = plans.Count > 1 ? $" {plans.Count} grupy odbiorców po {daily:0.##} {account.Currency} dziennie." : "";
            return (true, $"Promocja gotowa i WSTRZYMANA — sprawdź i kliknij „Uruchom” (najwyżej {total:0.##} {account.Currency}).{setsNote}", promo.Id);
        }
        catch (InstagramApiException ex)
        {
            promo.Status = AdPromotionStatus.Failed;
            promo.Error = ex.Message.Length > 1000 ? ex.Message[..1000] : ex.Message;
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Meta Ads: nie udało się utworzyć promocji: {Message}", ex.Message);
            return (false, $"Meta odrzuciła promocję: {ex.Message} (nic nie zostało uruchomione).", promo.Id);
        }
    }

    /// <summary>Zgody potrzebne, żeby formularz powstał i żeby pobrać z niego adresy.</summary>
    public static readonly string[] FormPermissions = ["leads_retrieval", "pages_manage_ads"];
    /// <summary>Tu właściciel strony akceptuje warunki formularzy.</summary>
    public const string LeadTermsUrl = "https://www.facebook.com/ads/leadgen/tos";
    public const string LeadTermsMissing = "Strona na Facebooku nie ma jeszcze zaakceptowanych warunków formularzy. Otwórz facebook.com/ads/leadgen/tos, wybierz stronę i zaakceptuj warunki, a potem utwórz kampanię ponownie.";

    /// <summary>
    /// Czego brakuje do formularza — sprawdzone, zanim cokolwiek powstanie. Gdy samo sprawdzenie się nie uda, nie blokujemy:
    /// Meta i tak odmówi z własnym powodem.
    /// </summary>
    private async Task<string?> FormProblemAsync(string pageId, string pageToken, string token, CancellationToken ct)
    {
        try
        {
            var granted = await client.PermissionsAsync(token, ct);
            var missing = granted.Count == 0 ? [] : FormPermissions.Where(p => !granted.Contains(p)).ToList();
            if (missing.Count > 0)
                return $"Połączenie z Facebookiem nie ma zgody na formularze ({string.Join(", ", missing)}). Połącz Facebooka jeszcze raz w Marketing → Ustawienia → Kanały i zaznacz wszystkie zgody.";
            if (await client.LeadTermsAsync(pageId, pageToken, ct) == false) return LeadTermsMissing;
        }
        catch (InstagramApiException ex) { logger.LogInformation("Meta: nie sprawdzono zgód na formularz: {Message}", ex.Message); }
        return null;
    }

    /// <summary>Podpis źródeł grupy (Instagram, strona, filmy) — gdy się zmieni (nowy film reklamowy), tworzymy nową grupę.</summary>
    public static string WarmSignature(string? ig, string? page, IEnumerable<string> videos) =>
        $"{ig}|{page}|{string.Join(',', videos.Order())}";

    /// <summary>
    /// „Ciepli odbiorcy” Meta: osoby zaangażowane w profil na Instagramie i stronę na Facebooku oraz widzowie połowy naszych filmów
    /// reklamowych (180 dni). Bez piksela, bez list klientów. Jedna grupa na dany zestaw źródeł — nowy film reklamowy = nowa grupa.
    /// Gdy Meta nie przyjmie reguły z filmami, tworzymy grupę z samego zaangażowania.
    /// </summary>
    public async Task<(string? Id, string? Error)> WarmAudienceAsync(CancellationToken ct = default)
    {
        var (account, accountError) = await CheckAsync(ct);
        if (account is null) return (null, accountError ?? "Brak konta reklamowego.");
        var (token, _) = await social.MetaUserTokenAsync();
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var page = await db.SocialChannels.AsNoTracking().FirstOrDefaultAsync(c => c.Platform == SocialPlatform.Facebook && c.Enabled && c.ExternalId != null, ct);
        var ig = (await db.InstagramAccounts.AsNoTracking().FirstOrDefaultAsync(ct))?.IgUserId;
        if (page?.ExternalId is null && ig is null) return (null, "Ciepli odbiorcy potrzebują połączonego Instagrama albo strony na Facebooku.");
        var videos = await db.AdPromotions.AsNoTracking().Where(p => p.VideoId != null).OrderByDescending(p => p.Id).Select(p => p.VideoId!).Take(20).ToListAsync(ct);
        videos = [.. videos.Distinct()];
        var sig = WarmSignature(ig, page?.ExternalId, videos);
        try
        {
            if (JsonSerializer.Deserialize<Warm>(await settings.GetAsync(K.MetaWarmAudience) is { Length: > 0 } raw ? raw : "null") is { } saved && saved.Signature == sig)
                return (saved.Id, null);
        }
        catch (JsonException) { }

        var name = $"Hantly · ciepli odbiorcy · {DateTime.UtcNow:yyyy-MM-dd}";
        string id;
        try { id = await client.CustomAudienceAsync(account.Id, token!, name, AdsClient.EngagementRule(ig, page?.ExternalId, videos, WarmDays), ct); }
        catch (InstagramApiException ex) when (videos.Count > 0)
        {
            logger.LogInformation("Meta: grupa z filmami odrzucona ({Message}) — tworzę z samego zaangażowania.", ex.Message);
            try { id = await client.CustomAudienceAsync(account.Id, token!, name, AdsClient.EngagementRule(ig, page?.ExternalId, [], WarmDays), ct); }
            catch (InstagramApiException ex2) { return (null, $"Meta nie utworzyła grupy odbiorców: {ex2.Message}"); }
        }
        catch (InstagramApiException ex) { return (null, $"Meta nie utworzyła grupy odbiorców: {ex.Message}"); }
        await settings.SetAsync(K.MetaWarmAudience, JsonSerializer.Serialize(new Warm(id, sig)));
        return (id, null);
    }

    /// <summary>Uruchomienie (po potwierdzeniu w panelu): reklama, zestaw i kampania → ACTIVE. Najpierw sprawdzamy konto.</summary>
    public async Task<(bool Ok, string Message)> ActivateAsync(int id, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var p = await db.AdPromotions.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p is null) return (false, "Nie ma takiej promocji.");
        if (p.Status is AdPromotionStatus.Active) return (true, "Promocja już działa.");
        if (p.CampaignId is null || p.AdSetId is null || p.AdId is null) return (false, "Promocja nie została utworzona w całości — utwórz ją od nowa.");
        if (p.EndAt <= DateTime.UtcNow) return (false, "Termin promocji minął — utwórz nową.");
        var (account, error) = await CheckAsync(ct);
        if (account is null) return (false, error ?? "Brak konta reklamowego.");
        if (account.Status != 1) return (false, $"Konto reklamowe: {AdsClient.StatusText(account.Status)}. Popraw to w Menedżerze reklam Meta.");
        var (token, _) = await social.MetaUserTokenAsync();
        try
        {
            foreach (var set in SetsOf(p).Where(x => !x.Paused && x.AdSetId is not null && x.AdId is not null))
            {
                await client.SetStatusAsync(set.AdId!, token!, true, ct);
                await client.SetStatusAsync(set.AdSetId!, token!, true, ct);
            }
            await client.SetStatusAsync(p.CampaignId, token!, true, ct);
            p.Status = AdPromotionStatus.Active;
            p.ActivatedAt ??= DateTime.UtcNow;
            p.Error = null;
            await db.SaveChangesAsync(ct);
            return (true, "Promocja uruchomiona. Meta sprawdza reklamę (zwykle do 24 h), potem zacznie się wyświetlać.");
        }
        catch (InstagramApiException ex) { return (false, ex.Message); }
    }

    public async Task<(bool Ok, string Message)> PauseAsync(int id, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var p = await db.AdPromotions.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p?.CampaignId is null) return (false, "Nie ma takiej promocji.");
        var (token, _) = await social.MetaUserTokenAsync();
        if (token is null) return (false, "Brak ważnego tokenu Meta — wstrzymaj kampanię w Menedżerze reklam albo połącz Facebooka ponownie.");
        try
        {
            await client.SetStatusAsync(p.CampaignId, token, false, ct);
            p.Status = AdPromotionStatus.Paused;
            await db.SaveChangesAsync(ct);
            return (true, "Promocja wstrzymana.");
        }
        catch (InstagramApiException ex) { return (false, ex.Message); }
    }

    /// <summary>
    /// Wstrzymanie jednego zestawu (np. przegranego w teście) — oszczędza budżet, nic nie uruchamia.
    /// Wznowienie (<paramref name="paused"/> = false) tylko dla zestawu w działającej kampanii, w ramach już potwierdzonej kwoty.
    /// </summary>
    public async Task<(bool Ok, string Message)> SetPausedAsync(int promotionId, string key, bool paused, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var p = await db.AdPromotions.FirstOrDefaultAsync(x => x.Id == promotionId, ct);
        if (p is null) return (false, "Nie ma takiej promocji.");
        var sets = SetsOf(p);
        var set = sets.FirstOrDefault(x => x.Key == key);
        if (set?.AdSetId is null) return (false, "Nie ma takiej grupy.");
        if (!paused && p.Status != AdPromotionStatus.Active) return (false, "Wznowić grupę można tylko w działającej kampanii.");
        if (paused && sets.Count(x => !x.Paused) <= 1 && !set.Paused) return (false, "To ostatnia działająca grupa — wstrzymaj całą kampanię.");
        var (token, _) = await social.MetaUserTokenAsync();
        if (token is null) return (false, "Brak ważnego tokenu Meta — zmień grupę w Menedżerze reklam albo połącz Facebooka ponownie.");
        try
        {
            await client.SetStatusAsync(set.AdSetId, token, !paused, ct);
            if (!paused && set.AdId is not null) await client.SetStatusAsync(set.AdId, token, true, ct);
        }
        catch (InstagramApiException ex) { return (false, ex.Message); }
        p.SetsJson = JsonSerializer.Serialize(sets.Select(x => x.Key == key ? x with { Paused = paused } : x));
        await db.SaveChangesAsync(ct);
        return (true, paused ? $"Zestaw „{set.Label}” wstrzymany — reszta działa dalej." : $"Zestaw „{set.Label}” znów działa.");
    }

    /// <summary>Wyniki z Meta (wydatki, zasięg, kliknięcia) — dla aktywnych i niedawno zakończonych; koniec terminu → „zakończona”.</summary>
    public async Task<int> RefreshAsync(int? onlyId = null, CancellationToken ct = default)
    {
        var (token, _) = await social.MetaUserTokenAsync();
        if (token is null) return 0;
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var cutoff = DateTime.UtcNow.AddDays(-3);
        var q = db.AdPromotions.Where(p => p.CampaignId != null && p.Status != AdPromotionStatus.Failed);
        q = onlyId is int id ? q.Where(p => p.Id == id) : q.Where(p => p.Status == AdPromotionStatus.Active || p.EndAt > cutoff);
        var list = await q.ToListAsync(ct);
        foreach (var p in list)
        {
            try
            {
                var i = await client.InsightsAsync(p.CampaignId!, token, ct);
                (p.Spend, p.Impressions, p.Reach, p.Clicks, p.Engagements) = (i.Spend, i.Impressions, i.Reach, p.Mode == "traffic" ? i.LinkClicks : i.Clicks, i.Engagements);
                var sets = SetsOf(p);
                if (sets.Count > 1)
                {
                    var updated = new List<SetRow>();
                    foreach (var set in sets)
                    {
                        if (set.AdSetId is null) { updated.Add(set); continue; }
                        var si = await client.InsightsAsync(set.AdSetId, token, ct);
                        updated.Add(set with { Spend = si.Spend, Impressions = si.Impressions, Clicks = p.Mode == "traffic" ? si.LinkClicks : si.Clicks, Leads = si.Leads });
                    }
                    p.SetsJson = JsonSerializer.Serialize(updated);
                }
                p.InsightsAt = DateTime.UtcNow;
                if (p.Status == AdPromotionStatus.Active && p.EndAt <= DateTime.UtcNow) p.Status = AdPromotionStatus.Ended;
            }
            catch (InstagramApiException ex) { logger.LogInformation("Meta Ads: wyniki promocji {Id}: {Message}", p.Id, ex.Message); }
        }
        await db.SaveChangesAsync(ct);
        return list.Count;
    }

    // ── Zestawy testowe: podobni i domyślne zainteresowania ─────────

    public sealed record Lookalike(string Id, string Origin);

    /// <summary>„Podobni” do ciepłych odbiorców (2% Polski) — jedna grupa na grupę źródłową. Null, gdy Meta nie zgodzi się (za mało osób w źródle).</summary>
    public async Task<string?> LookalikeAsync(string warmId, CancellationToken ct = default)
    {
        try
        {
            if (JsonSerializer.Deserialize<Lookalike>(await settings.GetAsync(K.MetaLookalike) is { Length: > 0 } raw ? raw : "null") is { } saved && saved.Origin == warmId)
                return saved.Id;
        }
        catch (JsonException) { }
        var (token, _) = await social.MetaUserTokenAsync();
        var act = await AccountIdAsync();
        if (token is null || act.Length == 0) return null;
        try
        {
            var id = await client.LookalikeAsync(act, token, $"Hantly · podobni do ciepłych · {DateTime.UtcNow:yyyy-MM-dd}", warmId, ct);
            await settings.SetAsync(K.MetaLookalike, JsonSerializer.Serialize(new Lookalike(id, warmId)));
            return id;
        }
        catch (InstagramApiException ex)
        {
            logger.LogInformation("Meta: grupa podobnych nie powstała ({Message}) — zestaw użyje samych ciepłych odbiorców.", ex.Message);
            return null;
        }
    }

    /// <summary>Odbiorcy zestawu „Zainteresowania”, gdy kampania nie ma własnych: trenerzy personalni.</summary>
    public async Task<List<(string Id, string Name)>> DefaultInterestsAsync() => (await TrainerAudienceAsync(null)).Items;

    // ── Formularz kontaktowy → seria maili ──────────────────────────

    /// <summary>
    /// Pobiera nowe adresy z formularzy kontaktowych (działające kampanie i do 7 dni po końcu) i przekazuje je do serii maili:
    /// każdy dostaje link do demo, a do serii trafia tylko z zaznaczoną zgodą. Kolejka i ponowienia: <see cref="MetaLeadImport"/>.
    /// </summary>
    public async Task<int> ImportLeadsAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var cutoff = DateTime.UtcNow.AddDays(-7);
        var promos = await db.AdPromotions.Where(p => p.LeadFormId != null && p.Status != AdPromotionStatus.Failed
            && (p.Status == AdPromotionStatus.Active || p.EndAt > cutoff)).ToListAsync(ct);
        if (promos.Count == 0) return 0;
        var (_, pageToken) = await social.FacebookPageTokenAsync();
        if (pageToken is null) return 0;
        // Bez skonfigurowanej poczty nie zużywamy prób — adresy poczekają w Meta.
        if (string.IsNullOrWhiteSpace(await settings.GetAsync(K.SmtpHost))) return 0;
        var imported = 0;
        foreach (var p in promos)
        {
            var code = p.LinkId is int lid ? (await db.TrackedLinks.AsNoTracking().FirstOrDefaultAsync(l => l.Id == lid, ct))?.Code : null;
            var state = MetaLeadImport.State.Parse(p.LeadStateJson);
            try
            {
                var r = await MetaLeadImport.RunAsync(state, p.LeadsAt ?? p.CreatedAt, DateTime.UtcNow,
                    since => client.LeadsAsync(p.LeadFormId!, pageToken, since, ct),
                    async id =>
                    {
                        try { return await client.LeadAsync(id, pageToken, ct); }
                        catch (InstagramApiException ex)
                        {
                            logger.LogInformation("Meta: zgłoszenie {Lead} do ponowienia: {Message}", id, ex.Message);
                            return null;
                        }
                    },
                    async lead =>
                    {
                        // Link do demo dostaje każdy, ale porady dla trenera — tylko trener.
                        try { return await leads.CaptureAsync(lead.Email, LeadService.MetaForm, lead.Consent && LeadRole.IsTrainer(lead.Role), null, code); }
                        catch (Exception ex) when (ex is not OperationCanceledException)
                        {
                            logger.LogWarning(ex, "Meta: zgłoszenie {Lead} — błąd zapisu, ponowimy.", lead.Id);
                            return LeadService.CaptureResult.Failed;
                        }
                    },
                    async (watermark, delivered) =>
                    {
                        // Zapis po każdym zgłoszeniu: restart w trakcie nie wyśle drugi raz tego samego maila.
                        if (watermark is { } at) p.LeadsAt = at;
                        if (delivered) p.Leads++;
                        p.LeadStateJson = state.ToJson();
                        await db.SaveChangesAsync(CancellationToken.None);
                    });
                imported += r.Delivered;
                if (r.Outage)
                {
                    logger.LogWarning("Meta: poczta nie wysyła — pobieranie adresów przerwane do następnego przebiegu.");
                    break;
                }
            }
            catch (InstagramApiException ex) { logger.LogInformation("Meta: adresy z formularza {Id}: {Message}", p.Id, ex.Message); }
        }
        return imported;
    }
}
