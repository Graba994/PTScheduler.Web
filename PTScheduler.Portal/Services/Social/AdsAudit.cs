using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PTScheduler.Portal.Data;
using PTScheduler.Portal.Entities;
using K = PTScheduler.Portal.Services.SiteSettingsService.Keys;

namespace PTScheduler.Portal.Services.Social;

/// <summary>
/// Kontrola konta reklamowego: porównuje to, co ustawiono w Portalu, z tym, co naprawdę dzieje się w Mecie (zgody, płatność, odrzucone reklamy,
/// budżety, daty, odbiorcy). Tylko czyta. Jedyne, co umie zmienić — i to po kliknięciu — to WSTRZYMAĆ reklamę; nigdy nie uruchamia i nie podnosi budżetu.
/// Reguły są w <see cref="Judge"/> (bez sieci i bazy), a zebranie danych w <see cref="RunAsync"/>.
/// </summary>
public class AdsAudit(
    IDbContextFactory<PortalDbContext> dbFactory,
    AdsClient client,
    AdsService ads,
    CampaignService campaigns,
    SocialService social,
    SiteSettingsService settings,
    EmailService email,
    IConfiguration config,
    ILogger<AdsAudit> logger)
{
    /// <summary>Co ile sprawdzamy sami.</summary>
    public static readonly TimeSpan Every = TimeSpan.FromHours(3);

    public const string Danger = "danger", Warn = "warn", Info = "info";
    /// <summary>Obszary kontroli — każdy dostaje jeden znaczek w panelu.</summary>
    public const string Access = "zgody", Money = "konto", Forms = "formularze", Live = "kampanie";
    public static readonly (string Key, string Label)[] Areas =
        [(Access, "Połączenie i zgody"), (Money, "Konto i płatność"), (Forms, "Formularze"), (Live, "Kampanie zgodne z planem")];

    public const string ChannelsLink = "/panel/marketing?t=polaczenie";
    public const string BillingLink = "https://business.facebook.com/billing_hub/payment_settings";
    public const string ManagerLink = "https://adsmanager.facebook.com/";

    /// <param name="Key">Stały klucz sprawy — po nim poznajemy, że to wciąż ta sama (nie wysyłamy o niej drugiego maila).</param>
    /// <param name="CampaignId">Kampania w Portalu, której to dotyczy; null — całe konto.</param>
    /// <param name="Fix">Co można zrobić od ręki: „pause:{id promocji}”, „pause-set:{id promocji}:{klucz}” albo „mark:{id promocji}” (sam zapis w Portalu, że kampania stoi). Zawsze tylko wstrzymanie.</param>
    public sealed record Finding(string Key, string Area, string Tone, string Title, string Text, int? CampaignId = null, string? Link = null, string? LinkLabel = null, string? Fix = null, string? FixLabel = null);

    /// <param name="Campaigns">Ile kampanii z Portalu sprawdzono.</param>
    /// <param name="Mailed">Sprawy, o których właściciel dostał już e-mail.</param>
    /// <param name="Problem">Kontrola się nie udała (np. Meta nie odpowiada) — wtedy uwagi są z poprzedniego razu.</param>
    public sealed record Report(DateTime At, List<Finding> Findings, int Campaigns, List<string> Mailed, string? Problem = null)
    {
        public string? ToneOf(string area) => Findings.Where(f => f.Area == area).Select(f => f.Tone).OrderBy(Rank).FirstOrDefault();
        public List<Finding> For(int campaignId) => [.. Findings.Where(f => f.CampaignId == campaignId)];
    }

    public static int Rank(string tone) => tone switch { Danger => 0, Warn => 1, _ => 2 };

    // ── Dane do oceny ────────────────────────────────────────────────

    /// <summary>Jedna promocja z Portalu i jej odbicie w Mecie. <paramref name="Meta"/> null — w Mecie już jej nie ma.</summary>
    public sealed record Ours(AdPromotion Promotion, AdCampaign? Campaign, AdsClient.MetaCampaign? Meta, List<AdsClient.MetaSet> Sets, List<AdsClient.MetaAd> Ads)
    {
        public string Name => Campaign?.Name is { Length: > 0 } n ? n : Promotion.Title;
    }

    /// <param name="Granted">Zgody połączenia; null — Meta ich nie podała.</param>
    /// <param name="LeadTerms">Warunki formularzy strony; null — nie wiadomo albo nie ma strony.</param>
    /// <param name="Foreign">Działające kampanie spoza Portalu.</param>
    public sealed record Snapshot(HashSet<string>? Granted, DateTime? TokenExpires, AdsClient.Account? Account, bool HasPage, bool? LeadTerms, List<Ours> Mine, List<AdsClient.MetaCampaign> Foreign);

    private static readonly System.Globalization.CultureInfo Pl = new("pl-PL");
    private static string Zl(decimal v) => v.ToString(v % 1 == 0 ? "N0" : "N2", Pl) + "\u00a0zł";

    // ── Reguły ───────────────────────────────────────────────────────

    public static List<Finding> Judge(Snapshot s, DateTime now)
    {
        var f = new List<Finding>();
        var forms = s.Mine.Any(m => m.Promotion.LeadFormId is not null);

        if (s.Granted is { } granted)
        {
            string Missing(params string[] keys) => string.Join(", ", keys.Where(k => !granted.Contains(k)));
            if (Missing("ads_management", "ads_read") is { Length: > 0 } run)
                f.Add(new("zgoda-reklamy", Access, Danger, "Brakuje zgody na prowadzenie reklam",
                    $"Portal nie może sprawdzać ani wstrzymywać reklam ({run}). Połącz Facebooka jeszcze raz i zaznacz wszystkie zgody.", Link: ChannelsLink, LinkLabel: "Połącz Facebooka"));
            if (Missing(AdsService.FormPermissions) is { Length: > 0 } form)
                f.Add(new("zgoda-formularze", Forms, forms ? Danger : Warn, "Brakuje zgody na formularze",
                    $"{(forms ? "Adresy z formularza nie dotrą do Portalu, więc nikt nie dostanie linku do demo" : "Kampania z formularzem nie powstanie")} ({form}). Połącz Facebooka jeszcze raz i zaznacz wszystkie zgody.", Link: ChannelsLink, LinkLabel: "Połącz Facebooka"));
        }
        if (s.TokenExpires is { } exp && exp - now < TimeSpan.FromDays(7))
            f.Add(exp - now < TimeSpan.FromHours(3)
                ? new("polaczenie-krotkie", Access, forms ? Danger : Warn, $"Połączenie z Facebookiem działa tylko do {InstagramRules.ToWarsaw(exp):HH:mm}",
                    "Meta dała krótki dostęp, na godzinę. Wpisz w Kanałach identyfikator i klucz aplikacji Meta, a potem połącz Facebooka jeszcze raz: wtedy dostęp trwa 59 dni.", Link: ChannelsLink, LinkLabel: "Otwórz Kanały")
                : new("polaczenie-wygasa", Access, Warn, $"Połączenie z Facebookiem wygasa {InstagramRules.ToWarsaw(exp).ToString("d MMMM", Pl)}",
                "Po tym dniu Portal nie wstrzyma reklamy ani nie pobierze adresów. Połącz Facebooka ponownie, zajmie to minutę.", Link: ChannelsLink, LinkLabel: "Odnów połączenie"));

        if (s.HasPage && s.LeadTerms == false)
            f.Add(new("warunki-formularzy", Forms, forms ? Danger : Warn, "Strona nie ma zaakceptowanych warunków formularzy",
                "Bez tego Meta nie pozwala tworzyć formularzy kontaktowych. Otwórz warunki, wybierz swoją stronę i zaakceptuj je.", Link: AdsService.LeadTermsUrl, LinkLabel: "Otwórz warunki w Mecie"));

        if (s.Account is { } a)
        {
            if (a.Status != 1)
                f.Add(new("konto-stan", Money, Danger, $"Konto reklamowe: {AdsClient.StatusText(a.Status).Split(" — ")[0]}",
                    "Dopóki Meta nie odblokuje konta, żadna reklama się nie wyświetli. Powód zobaczysz w Mecie.", Link: BillingLink, LinkLabel: "Otwórz rozliczenia"));
            if (!a.HasFunding)
                f.Add(new("konto-platnosc", Money, Warn, "Meta nie pokazuje metody płatności",
                    "Jeśli karta nie jest podpięta, reklama się nie wyświetli. Sprawdź to w rozliczeniach.", Link: BillingLink, LinkLabel: "Otwórz rozliczenia"));
            if (a.Currency.Length > 0 && a.Currency != "PLN")
                f.Add(new("konto-waluta", Money, Danger, $"Konto rozlicza się w {a.Currency}, a nie w złotych",
                    $"Kwota „30 zł” z Portalu oznacza w Mecie 30 {a.Currency}. Podaj konto reklamowe prowadzone w złotych.", Link: "/panel/marketing?t=promocje", LinkLabel: "Zmień konto"));
            if (a.SpendCap > 0)
            {
                var left = Math.Max(0, a.SpendCap - a.Spent);
                var daily = s.Mine.Where(m => m.Promotion.Status == AdPromotionStatus.Active).Sum(m => m.Promotion.DailyBudget);
                if (left == 0)
                    f.Add(new("konto-limit", Money, Danger, "Limit wydatków konta w Mecie jest wyczerpany",
                        $"Konto wydało całe {Zl(a.SpendCap)} ustawione w Mecie, więc reklamy stoją.", Link: BillingLink, LinkLabel: "Otwórz rozliczenia"));
                else if (daily > 0 && left < daily * 3)
                    f.Add(new("konto-limit", Money, Warn, $"Do limitu wydatków w Mecie zostało {Zl(left)}",
                        "Przy obecnych budżetach reklamy staną w ciągu trzech dni. To limit ustawiony na koncie w Mecie, a nie w Portalu.", Link: BillingLink, LinkLabel: "Otwórz rozliczenia"));
            }
        }

        foreach (var m in s.Mine) Compare(m, now, f);

        foreach (var c in s.Foreign.Take(5))
            f.Add(new($"obca:{c.Id}", Live, Info, $"Na koncie działa kampania spoza Portalu: „{CampaignService.Clip(c.Name, 60)}”",
                $"Wydaje pieniądze z tej samej karty{(c.Daily > 0 ? $" (budżet {Zl(c.Daily)} dziennie)" : "")}, ale nie wlicza się do limitu w Portalu. Jeśli to nie Twoja kampania, wstrzymaj ją w Mecie.", Link: ManagerLink, LinkLabel: "Otwórz Menedżera reklam"));

        return [.. f.OrderBy(x => Rank(x.Tone))];
    }

    private static void Compare(Ours m, DateTime now, List<Finding> f)
    {
        var p = m.Promotion;
        var id = m.Campaign?.Id;
        var link = id is int cid ? $"/panel/marketing/kampania/{cid}" : "/panel/marketing?t=promocje";
        var running = p.Status == AdPromotionStatus.Active;
        void Add(string key, string tone, string title, string text, string? fix = null, string? fixLabel = null, string? url = null, string? urlLabel = null) =>
            f.Add(new($"{key}:{p.Id}", Live, tone, $"„{CampaignService.Clip(m.Name, 60)}”: {title}", text, id, url ?? link, urlLabel ?? "Zobacz kampanię", fix, fixLabel));

        if (m.Meta is not { } meta)
        {
            if (running) Add("brak", Warn, "nie ma jej już w Mecie", "Kampania została tam usunięta albo zarchiwizowana, więc się nie wyświetla. Utwórz nową, jeśli ma działać dalej.", $"mark:{p.Id}", "Oznacz jako wstrzymaną");
            return;
        }

        if (!running)
        {
            if (meta.Status == "ACTIVE")
                Add("dziala-mimo", Danger, "w Portalu wstrzymana, a w Mecie włączona", "Ktoś włączył ją w Menedżerze reklam. Może wydawać pieniądze, a Portal nie liczy jej do limitu.", $"pause:{p.Id}", "Wstrzymaj w Mecie");
            return;
        }

        if (meta.Status == "PAUSED")
        {
            Add("stoi-mimo", Warn, "w Portalu działa, a w Mecie jest wstrzymana", "Reklama się nie wyświetla i nic nie wydaje. Ktoś wstrzymał ją w Menedżerze reklam.", $"mark:{p.Id}", "Oznacz jako wstrzymaną");
            return;
        }

        var sets = AdsService.SetsOf(p);
        // Grupa wstrzymana w Portalu, a włączona w Mecie — i odwrotnie.
        foreach (var row in sets)
        {
            if (m.Sets.FirstOrDefault(x => x.Id == row.AdSetId) is not { } live) continue;
            if (row.Paused && live.Status == "ACTIVE" && sets.Count > 1)
                Add($"grupa-dziala:{row.Key}", Danger, $"grupa „{row.Label}” miała stać, a działa", "W Portalu jest wstrzymana, ale w Mecie włączona i wydaje pieniądze.", $"pause-set:{p.Id}:{row.Key}", "Wstrzymaj grupę");
            else if (!row.Paused && live.Status == "PAUSED")
                Add($"grupa-stoi:{row.Key}", Warn, $"grupa „{row.Label}” jest wstrzymana w Mecie", "Portal liczy ją jako działającą, ale ta grupa nikomu się nie wyświetla.", url: ManagerLink, urlLabel: "Otwórz Menedżera reklam");
        }

        // Odrzucone i zablokowane reklamy.
        var bad = m.Ads.Where(a => a.Effective is "DISAPPROVED" or "WITH_ISSUES").ToList();
        var billing = m.Ads.Any(a => a.Effective == "PENDING_BILLING_INFO");
        var reasons = bad.SelectMany(a => a.Reasons).Concat(meta.Issues).Concat(m.Sets.SelectMany(x => x.Issues)).Select(r => CampaignService.Clip(r, 220)).Distinct().Take(3).ToList();
        var why = reasons.Count > 0 ? $" Powód według Mety: {string.Join("; ", reasons.Select(r => r.TrimEnd('.')))}." : "";
        if (bad.Any(a => a.Effective == "DISAPPROVED"))
            Add("odrzucona", Danger, bad.Count == m.Ads.Count ? "Meta odrzuciła reklamę" : "Meta odrzuciła część reklam",
                $"Odrzucona reklama się nie wyświetla.{why} Popraw tekst albo film w nowej kampanii lub poproś w Mecie o ponowne sprawdzenie.", url: ManagerLink, urlLabel: "Otwórz Menedżera reklam");
        else if (bad.Count > 0 || meta.Effective == "WITH_ISSUES" || m.Sets.Any(x => x.Effective == "WITH_ISSUES"))
            Add("problem", Danger, "Meta zgłasza problem", $"Reklama może się nie wyświetlać.{why}", url: ManagerLink, urlLabel: "Otwórz Menedżera reklam");
        if (billing) Add("platnosc", Danger, "Meta czeka na metodę płatności", "Reklama ruszy dopiero, gdy podepniesz kartę do konta reklamowego.", url: BillingLink, urlLabel: "Otwórz rozliczenia");

        // Pieniądze i terminy: ma być dokładnie to, co potwierdzono w Portalu.
        var budget = Math.Max(meta.Daily, m.Sets.Where(x => x.Status == "ACTIVE").Sum(x => x.Daily));
        if (budget > p.DailyBudget + 0.05m)
            Add("budzet", Danger, $"budżet w Mecie to {Zl(budget)} dziennie zamiast {Zl(p.DailyBudget)}", "Ktoś podniósł go w Menedżerze reklam. Portal pilnuje tylko kwoty, która została w nim potwierdzona.", $"pause:{p.Id}", "Wstrzymaj kampanię", ManagerLink, "Otwórz Menedżera reklam");
        var on = m.Sets.Where(x => x.Status == "ACTIVE").ToList();
        if (on.Any(x => x.EndUtc is null))
            Add("koniec", Danger, "w Mecie nie ma daty końca", $"Miała się skończyć {Day(p.EndAt)}. Bez daty będzie wydawać pieniądze, aż ktoś ją wstrzyma.", $"pause:{p.Id}", "Wstrzymaj kampanię", ManagerLink, "Otwórz Menedżera reklam");
        else if (on.Any(x => x.EndUtc > p.EndAt.AddHours(2)))
            Add("koniec", Warn, $"w Mecie kończy się {Day(on.Max(x => x.EndUtc)!.Value)}, a nie {Day(p.EndAt)}", "Ktoś przedłużył ją w Menedżerze reklam, więc może wydać więcej, niż potwierdzono w Portalu.", $"pause:{p.Id}", "Wstrzymaj kampanię", ManagerLink, "Otwórz Menedżera reklam");

        // Odbiorcy.
        if (on.SelectMany(x => x.Countries).Any(c => c.Length > 0 && c != "PL"))
            Add("kraj", Warn, "wyświetla się też poza Polską", "Portal ustawia tylko Polskę. Ktoś dodał inny kraj w Menedżerze reklam.", url: ManagerLink, urlLabel: "Otwórz Menedżera reklam");
        if (on.Any(x => x.Widened))
            Add("odbiorcy", Warn, "Meta sama poszerza odbiorców", "Włączono odbiorców Advantage+, więc reklama trafia też do osób spoza wybranej grupy trenerów. Portal tworzy kampanie bez tej opcji.", url: ManagerLink, urlLabel: "Otwórz Menedżera reklam");

        // Czy naprawdę coś robi.
        var since = p.ActivatedAt is { } at ? now - at : TimeSpan.Zero;
        var review = m.Ads.Any(a => a.Effective is "PENDING_REVIEW" or "IN_PROCESS");
        if (review && since > TimeSpan.FromHours(48))
            Add("sprawdzanie", Warn, "Meta sprawdza ją już ponad dwa dni", "Zwykle trwa to do 24 godzin. W Menedżerze reklam możesz poprosić o przyspieszenie.", url: ManagerLink, urlLabel: "Otwórz Menedżera reklam");
        else if (review) Add("sprawdzanie", Info, "czeka na sprawdzenie przez Metę", "To normalne, zwykle trwa do 24 godzin. Potem reklama zacznie się wyświetlać sama.");
        else if (since > TimeSpan.FromHours(24) && p.Impressions == 0 && bad.Count == 0 && !billing && p.InsightsAt is not null)
            Add("cisza", Warn, "działa od doby, a nikt jej nie zobaczył", "Najczęściej powodem jest za mała grupa odbiorców albo problem z płatnością.", url: ManagerLink, urlLabel: "Otwórz Menedżera reklam");

        // Celność.
        var groups = on.Count;
        var fits = CampaignService.SetCount(p.DailyBudget);
        if (groups > fits)
            Add("grupy", Info, $"{Zl(p.DailyBudget)} dziennie dzieli się na {groups} grupy", $"Przy takim budżecie wystarczy {fits}. Gdy pieniędzy jest mało na każdą grupę, Meta wolno się uczy. Nowe kampanie Portal sam robi z mniejszą liczbą grup.");
        if (p.Mode == "traffic" && p.LeadFormId is null && m.Campaign is { Goal: "demo" or "strona", Warm: false })
            Add("cel", Info, "zbiera kliknięcia, a nie trenerów", "Meta szuka tu osób, które klikają, także przypadkiem. Następną kampanię zrób z celem „Kontakty do trenerów”, wtedy Meta uczy się na zgłoszeniach.");
        var form = MetaLeadImport.State.Parse(p.LeadStateJson);
        if (p.LeadFormId is not null && form.AsksRole && form.Answers() >= 10 && form.Trainers() * 2 < form.Answers())
            Add("nie-trenerzy", Warn, $"{form.Answers() - form.Trainers()} z {form.Answers()} zgłoszeń to nie trenerzy", "Reklama trafia głównie do osób, które tylko ćwiczą. Zmień pierwsze zdanie i obraz tak, żeby od razu było widać, że to narzędzie do pracy trenera.");
        else if (m.Sets.Any(x => x.Learning == "FAIL"))
            Add("nauka", Info, "za mało wyników, żeby Meta się nauczyła", "Reklama działa, ale jest droższa, niż mogłaby być. Pomaga jedna grupa odbiorców zamiast kilku i dłuższy czas bez zmian.");
    }

    private static string Day(DateTime utc) => InstagramRules.ToWarsaw(utc).ToString("d MMMM", Pl);

    // ── Zebranie danych ──────────────────────────────────────────────

    public static async Task<Report?> ReadAsync(SiteSettingsService settings)
    {
        try { return await settings.GetAsync(K.MetaAudit) is { Length: > 0 } raw ? JsonSerializer.Deserialize<Report>(raw) : null; }
        catch (JsonException) { return null; }
    }

    public Task<Report?> LastAsync() => ReadAsync(settings);

    /// <summary>Przebieg w tle: tylko gdy minął czas i konto reklamowe jest podane.</summary>
    public async Task RunIfDueAsync(CancellationToken ct = default)
    {
        if ((await ads.AccountIdAsync()).Length == 0) return;
        if (await LastAsync() is { } last && DateTime.UtcNow - last.At < Every) return;
        await RunAsync(mail: true, ct);
    }

    /// <summary>Kontrola teraz. Zwraca raport; gdy Meta nie odpowiada — poprzedni, z informacją dlaczego.</summary>
    /// <param name="mail">Wyślij właścicielowi e-mail o nowych poważnych sprawach (przebieg w tle; przy kliknięciu widać je od razu).</param>
    public async Task<Report> RunAsync(bool mail = false, CancellationToken ct = default)
    {
        var before = await LastAsync();
        Report report;
        try
        {
            var (findings, count) = await CheckAsync(ct);
            report = new(DateTime.UtcNow, findings, count, before?.Mailed ?? []);
        }
        catch (InstagramApiException ex)
        {
            logger.LogInformation("Kontrola konta Meta: {Message}", ex.Message);
            report = new(DateTime.UtcNow, before?.Findings ?? [], before?.Campaigns ?? 0, before?.Mailed ?? [], ex.Message);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            logger.LogInformation(ex, "Kontrola konta Meta: brak odpowiedzi.");
            report = new(DateTime.UtcNow, before?.Findings ?? [], before?.Campaigns ?? 0, before?.Mailed ?? [], "Meta nie odpowiada.");
        }
        if (report.Problem is null) report = report with { Mailed = await MailAsync(report, mail, ct) };
        await settings.SetAsync(K.MetaAudit, JsonSerializer.Serialize(report));
        return report;
    }

    private async Task<(List<Finding> Findings, int Campaigns)> CheckAsync(CancellationToken ct)
    {
        static Finding Broken(string text) => new("polaczenie", Access, Danger, "Portal nie ma połączenia z Metą", text, Link: ChannelsLink, LinkLabel: "Połącz Facebooka");
        var act = await ads.AccountIdAsync();
        if (act.Length == 0) return ([new("konto-brak", Money, Warn, "Nie podano konta reklamowego", "Bez niego kampanie nie powstaną. Wybierz konto w zakładce Promocje.", Link: "/panel/marketing?t=promocje", LinkLabel: "Wybierz konto")], 0);
        var (token, expires) = await social.MetaUserTokenAsync();
        if (token is null) return ([Broken("Reklam nie da się teraz sprawdzić ani wstrzymać z Portalu, a adresy z formularzy nie przychodzą. Działające reklamy dalej wydają pieniądze. Połącz Facebooka ponownie.")], 0);

        AdsClient.Account account;
        try { account = await client.AccountAsync(act, token, ct); }
        catch (InstagramApiException ex) when (ex.TokenInvalid) { return ([Broken("Meta cofnęła dostęp (zwykle po zmianie hasła). Połącz Facebooka ponownie.")], 0); }

        // Zgody i warunki formularzy: gdy Meta ich nie poda, po prostu o nich nie piszemy.
        async Task<T?> TryAsync<T>(Func<Task<T>> call)
        {
            try { return await call(); }
            catch (InstagramApiException ex) { logger.LogInformation("Kontrola konta Meta, pominięte: {Message}", ex.Message); return default; }
        }
        var granted = await TryAsync(() => client.PermissionsAsync(token, ct));
        var (pageId, pageToken) = await social.FacebookPageTokenAsync();
        var terms = pageId is not null && pageToken is not null ? await TryAsync(() => client.LeadTermsAsync(pageId, pageToken, ct)) : null;

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var all = await client.CampaignsAsync(act, token, ct);
        var now = DateTime.UtcNow;
        var promos = await db.AdPromotions.AsNoTracking()
            .Where(p => p.CampaignId != null && p.EndAt > now && (p.Status == AdPromotionStatus.Active || p.Status == AdPromotionStatus.Paused)).OrderByDescending(p => p.Id).Take(30).ToListAsync(ct);
        var ids = promos.Select(p => p.Id).ToList();
        var byPromo = (await db.AdCampaigns.AsNoTracking().Where(c => c.PromotionId != null && ids.Contains(c.PromotionId.Value)).ToListAsync(ct))
            .GroupBy(c => c.PromotionId!.Value).ToDictionary(g => g.Key, g => g.First());
        var mine = new List<Ours>();
        foreach (var p in promos)
        {
            var meta = all.FirstOrDefault(c => c.Id == p.CampaignId);
            // Listę Meta oddaje bez usuniętych; kampanię z innego konta albo spoza pierwszej strony sprawdzamy po id.
            if (meta is null && await TryAsync(() => client.CampaignOfAsync(p.CampaignId!, token, ct)) is { } one && one.Status is "ACTIVE" or "PAUSED") meta = one;
            var look = meta is not null && p.Status == AdPromotionStatus.Active;
            mine.Add(new(p, byPromo.GetValueOrDefault(p.Id), meta,
                look ? await client.SetsAsync(p.CampaignId!, token, ct) : [], look ? await client.AdsOfAsync(p.CampaignId!, token, ct) : []));
        }
        var known = (await db.AdPromotions.AsNoTracking().Where(p => p.CampaignId != null).Select(p => p.CampaignId!).ToListAsync(ct)).ToHashSet();
        var foreign = all.Where(c => c.Effective == "ACTIVE" && !known.Contains(c.Id)).ToList();
        return (Judge(new(granted, expires, account, pageId is not null, terms, mine, foreign), now), mine.Count);
    }

    // ── Naprawa i powiadomienie ──────────────────────────────────────

    /// <summary>Wykonuje „Fix” z uwagi. Zna tylko wstrzymanie kampanii albo grupy — nic innego nie da się stąd zrobić.</summary>
    public async Task<(bool Ok, string Message)> FixAsync(string fix, CancellationToken ct = default)
    {
        var parts = fix.Split(':');
        if (parts.Length < 2 || !int.TryParse(parts[1], out var promotionId)) return (false, "Nieznane działanie.");
        (bool Ok, string Message) result;
        if (parts[0] == "pause-set" && parts.Length == 3) result = await ads.SetPausedAsync(promotionId, parts[2], true, ct);
        else if (parts[0] == "pause")
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var campaign = await db.AdCampaigns.AsNoTracking().Where(c => c.PromotionId == promotionId).Select(c => (int?)c.Id).FirstOrDefaultAsync(ct);
            result = campaign is int id ? await campaigns.PauseAsync(id, ct) : await ads.PauseAsync(promotionId, ct);
        }
        else if (parts[0] == "mark")
        {
            // W Mecie już stoi albo jej nie ma — poprawiamy tylko stan w Portalu.
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            if (await db.AdPromotions.FirstOrDefaultAsync(p => p.Id == promotionId, ct) is not { } promo) return (false, "Nie ma takiej promocji.");
            promo.Status = AdPromotionStatus.Paused;
            foreach (var c in await db.AdCampaigns.Where(c => c.PromotionId == promotionId && c.Status == AdCampaignStatus.Active).ToListAsync(ct))
                (c.Status, c.UpdatedAt) = (AdCampaignStatus.Paused, DateTime.UtcNow);
            await db.SaveChangesAsync(ct);
            result = (true, "Kampania jest teraz oznaczona jako wstrzymana.");
        }
        else return (false, "Nieznane działanie.");
        if (result.Ok) await RunAsync(ct: ct);
        return result;
    }

    /// <summary>E-mail o nowych poważnych sprawach. Zwraca klucze, o których właściciel już wie (naprawione znikają z listy, więc ich powrót to nowa sprawa).</summary>
    private async Task<List<string>> MailAsync(Report r, bool send, CancellationToken ct)
    {
        var open = r.Findings.Where(f => f.Tone == Danger).ToList();
        var known = r.Mailed.Where(k => open.Any(f => f.Key == k)).ToList();
        var fresh = open.Where(f => !known.Contains(f.Key)).ToList();
        if (!send || fresh.Count == 0) return known;
        var to = await settings.GetAsync(K.AdminNotificationEmail);
        if (string.IsNullOrWhiteSpace(to)) return known;
        var link = $"{PortalUrls.Public(config).TrimEnd('/')}/panel/marketing?t=kampanie";
        var items = string.Join("", fresh.Select(f => $"<li><b>{WebUtility.HtmlEncode(f.Title)}</b><br>{WebUtility.HtmlEncode(f.Text)}</li>"));
        var (ok, _) = await email.SendAsync(to, fresh.Count == 1 ? $"Reklamy: {fresh[0].Title}" : $"Reklamy: {fresh.Count} sprawy do naprawy",
            $"<p>Kontrola konta reklamowego Meta znalazła coś, co wymaga Twojej uwagi:</p><ul>{items}</ul><p><a href=\"{WebUtility.HtmlEncode(link)}\">Otwórz kampanie w Portalu</a></p>");
        return ok ? [.. known, .. fresh.Select(f => f.Key)] : known;
    }
}
