using System.Globalization;
using System.Text.Json;
using static PTScheduler.Portal.Services.Social.MetaApi;

namespace PTScheduler.Portal.Services.Social;

/// <summary>
/// Meta Marketing API: konto reklamowe, kampania → zestaw reklam → kreacja → reklama, wyniki i włącz/wyłącz.
/// Wszystko powstaje jako WSTRZYMANE (PAUSED) — uruchomienie to osobna, świadoma decyzja w panelu.
/// Wymaga tokenu użytkownika z uprawnieniami ads_management i ads_read.
/// </summary>
public class AdsClient(IHttpClientFactory httpFactory, IConfiguration? config = null)
{
    public const string Version = "v24.0";
    private string Graph => (config?["Social:FacebookGraphUrl"] is { Length: > 0 } g ? g : "https://graph.facebook.com").TrimEnd('/');

    public sealed record Account(string Id, string Name, string Currency, int Status, string? DisableReason, decimal Spent, bool HasFunding, decimal SpendCap = 0);
    public sealed record Interest(string Id, string Name, long? Size);
    public sealed record Insights(decimal Spend, int Impressions, int Reach, int Clicks, int LinkClicks, int Engagements, int Leads = 0);
    /// <summary>Adres z formularza kontaktowego Meta: id, kiedy, e-mail i czy zaznaczono zgodę na serię maili.</summary>
    /// <param name="Role">Odpowiedź na „Kogo trenujesz?” (<see cref="LeadRole"/>); null — formularz bez pytania.</param>
    /// <param name="AdSetId">Z której grupy odbiorców przyszło zgłoszenie; null — Meta tego nie podała.</param>
    public sealed record Lead(string Id, DateTime CreatedUtc, string? Email, bool Consent, string? Role = null, string? AdSetId = null);
    /// <summary>Promień wokół miasta w kierowaniu reklam (km).</summary>
    public const int CityRadiusKm = 25;
    /// <summary>Klucz pola zgody w formularzu kontaktowym.</summary>
    public const string ConsentKey = "seria";

    /// <summary>Konto reklamowe w formacie act_123 (przyjmuje też samą liczbę).</summary>
    public static string ActId(string raw)
    {
        var digits = new string((raw ?? "").Where(char.IsDigit).ToArray());
        return digits.Length == 0 ? "" : $"act_{digits}";
    }

    /// <summary>Budżet w jednostkach waluty (zł) → najmniejsze jednostki API (grosze).</summary>
    public static long Minor(decimal amount) => (long)Math.Round(amount * 100m, MidpointRounding.AwayFromZero);

    /// <summary>Kwota z API (najmniejsze jednostki, tekst) → jednostki waluty; null — brak pola.</summary>
    private static decimal? Major(string? minor) => decimal.TryParse(minor, NumberStyles.Any, CultureInfo.InvariantCulture, out var v) ? v / 100m : null;

    /// <summary>Opis stanu konta reklamowego (account_status) po polsku.</summary>
    public static string StatusText(int status) => status switch
    {
        1 => "aktywne",
        2 => "wyłączone",
        3 => "nieopłacone — uzupełnij płatność w Menedżerze reklam",
        7 => "w weryfikacji ryzyka",
        8 => "czeka na rozliczenie",
        9 => "w okresie karencji",
        100 => "do zamknięcia",
        101 => "zamknięte",
        _ => $"stan {status}"
    };

    private Task<JsonElement> Get(string path, string query, string token, CancellationToken ct) =>
        SendAsync(httpFactory, HttpMethod.Get, $"{Graph}/{Version}/{path}?{query}{(query.Length > 0 ? "&" : "")}access_token={Uri.EscapeDataString(token)}", null, ct);

    private Task<JsonElement> Post(string path, Dictionary<string, string> form, string token, CancellationToken ct)
    {
        form["access_token"] = token;
        return SendAsync(httpFactory, HttpMethod.Post, $"{Graph}/{Version}/{path}", form, ct);
    }

    public async Task<Account> AccountAsync(string act, string token, CancellationToken ct = default)
    {
        var j = await Get(act, "fields=id,name,currency,account_status,disable_reason,amount_spent,spend_cap,funding_source_details", token, ct);
        var spent = Major(Str(j, "amount_spent")) ?? 0m;
        return new Account(Str(j, "id") ?? act, Str(j, "name") ?? act, Str(j, "currency") ?? "PLN", Int(j, "account_status"), Str(j, "disable_reason"),
            spent, j.TryGetProperty("funding_source_details", out var f) && f.ValueKind == JsonValueKind.Object, Major(Str(j, "spend_cap")) ?? 0m);
    }

    /// <summary>
    /// Informacja o reklamodawcy wymagana w UE (rozporządzenie DSA): kogo promuje reklama i kto za nią płaci.
    /// Meta pokazuje ją publicznie przy reklamie, a bez niej odrzuca zestaw reklam kierowany do Polski.
    /// </summary>
    public sealed record Disclosure(string Beneficiary, string Payor)
    {
        /// <summary>Najdłuższa nazwa, jaką wysyłamy.</summary>
        public const int MaxLength = 200;
        public bool Complete => Beneficiary.Length > 0 && Payor.Length > 0;
    }

    /// <summary>Domyślny beneficjent i płatnik ustawieni na koncie reklamowym w Menedżerze reklam (puste, gdy ich nie ma).</summary>
    public async Task<Disclosure> DefaultDisclosureAsync(string act, string token, CancellationToken ct = default)
    {
        var j = await Get(act, "fields=default_dsa_beneficiary,default_dsa_payor", token, ct);
        return new(Str(j, "default_dsa_beneficiary")?.Trim() ?? "", Str(j, "default_dsa_payor")?.Trim() ?? "");
    }

    /// <summary>Konta reklamowe widoczne dla tokenu (do wyboru w panelu).</summary>
    public async Task<List<(string Id, string Name, string Currency)>> AccountsAsync(string token, CancellationToken ct = default)
    {
        var j = await Get("me/adaccounts", "fields=id,name,currency&limit=50", token, ct);
        var list = new List<(string, string, string)>();
        if (j.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Array)
            foreach (var a in d.EnumerateArray()) list.Add((Str(a, "id") ?? "", Str(a, "name") ?? "", Str(a, "currency") ?? ""));
        return list;
    }

    public async Task<List<Interest>> InterestsAsync(string query, string token, CancellationToken ct = default)
    {
        var j = await Get("search", $"type=adinterest&q={Uri.EscapeDataString(query)}&limit=10&locale=pl_PL", token, ct);
        var list = new List<Interest>();
        if (j.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Array)
            foreach (var i in d.EnumerateArray())
                list.Add(new(Str(i, "id") ?? "", Str(i, "name") ?? "", i.TryGetProperty("audience_size_upper_bound", out var u) && u.TryGetInt64(out var n) ? n : null));
        return list;
    }

    /// <summary>Stanowisko z profilu zapisujemy obok zainteresowań z tym przedrostkiem w id (kampania trzyma jedną listę odbiorców).</summary>
    public const string JobPrefix = "stanowisko:";
    public static bool IsJob(string id) => id.StartsWith(JobPrefix, StringComparison.Ordinal);
    /// <summary>Nazwa do pokazania w panelu.</summary>
    public static string AudienceLabel(string id, string name) => IsJob(id) ? $"{name} (stanowisko)" : name;

    /// <summary>Stanowiska pracy z profili („Personal trainer”) — wyszukiwarka odbiorców konta reklamowego.</summary>
    public async Task<List<Interest>> JobTitlesAsync(string act, string query, string token, CancellationToken ct = default)
    {
        var j = await Get($"{act}/targetingsearch", $"q={Uri.EscapeDataString(query)}&limit_type=work_positions&limit=10&locale=pl_PL", token, ct);
        var list = new List<Interest>();
        if (j.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Array)
            foreach (var i in d.EnumerateArray())
                if (Str(i, "id") is { Length: > 0 } id && Str(i, "type") is null or "work_positions")
                    list.Add(new(JobPrefix + Str(i, "id"), Str(i, "name") ?? "", i.TryGetProperty("audience_size_upper_bound", out var u) && u.TryGetInt64(out var n) ? n : null));
        return list;
    }

    /// <summary>Kampania (wstrzymana). traffic → OUTCOME_TRAFFIC, boost → OUTCOME_ENGAGEMENT.</summary>
    public Task<string> CampaignAsync(string act, string token, string name, bool traffic, CancellationToken ct = default) =>
        CampaignAsync(act, token, name, traffic ? "OUTCOME_TRAFFIC" : "OUTCOME_ENGAGEMENT", ct);

    /// <summary>Kampania (wstrzymana) z podanym celem Meta (OUTCOME_TRAFFIC, OUTCOME_ENGAGEMENT, OUTCOME_LEADS).</summary>
    public async Task<string> CampaignAsync(string act, string token, string name, string objective, CancellationToken ct = default) =>
        Str(await Post($"{act}/campaigns", new()
        {
            ["name"] = name,
            ["objective"] = objective,
            ["status"] = "PAUSED",
            ["special_ad_categories"] = "[]",
            ["buying_type"] = "AUCTION",
            ["is_adset_budget_sharing_enabled"] = "false"
        }, token, ct), "id") ?? throw new InstagramApiException("Meta nie zwróciła id kampanii.");

    /// <summary>
    /// Grupa odbiorców zestawu reklam: wiek, zainteresowania, platformy, własne grupy (ciepli, podobni) i miejsce —
    /// cała Polska albo miasta z promieniem <see cref="CityRadiusKm"/> km (klucze miast z <see cref="CityKeyAsync"/>).
    /// </summary>
    public static string Targeting(int ageMin, int ageMax, IEnumerable<(string Id, string Name)> interests, bool instagram, bool facebook,
        string? customAudienceId = null, IEnumerable<string>? cityKeys = null, IEnumerable<string>? moreAudiences = null)
    {
        var platforms = new List<string>();
        if (facebook) platforms.Add("facebook");
        if (instagram) platforms.Add("instagram");
        var cities = (cityKeys ?? []).Where(k => k.Length > 0).Distinct().ToList();
        var t = new Dictionary<string, object>
        {
            ["geo_locations"] = cities.Count == 0
                ? new { countries = new[] { "PL" } }
                : new { cities = cities.Select(k => new { key = k, radius = CityRadiusKm, distance_unit = "kilometer" }).ToArray() },
            ["age_min"] = ageMin,
            ["age_max"] = ageMax,
            ["publisher_platforms"] = platforms,
            ["targeting_automation"] = new { advantage_audience = 0 }
        };
        // Jeden element flexible_spec: zainteresowania LUB stanowiska (osobne elementy oznaczałyby „jedno i drugie naraz”).
        var picked = interests.ToList();
        var spec = new Dictionary<string, object>();
        if (picked.Where(i => !IsJob(i.Id)).Select(i => new { id = i.Id, name = i.Name }).ToList() is { Count: > 0 } topics) spec["interests"] = topics;
        if (picked.Where(i => IsJob(i.Id)).Select(i => new { id = i.Id[JobPrefix.Length..], name = i.Name }).ToList() is { Count: > 0 } jobs) spec["work_positions"] = jobs;
        if (spec.Count > 0) t["flexible_spec"] = new[] { spec };
        var audiences = new[] { customAudienceId }.Concat(moreAudiences ?? []).OfType<string>().Where(a => a.Length > 0).Distinct().ToList();
        if (audiences.Count > 0) t["custom_audiences"] = audiences.Select(id => new { id }).ToArray();
        return JsonSerializer.Serialize(t);
    }

    /// <summary>Klucz miasta w Meta (wyszukiwarka lokalizacji, tylko Polska). Null — Meta nie zna takiego miasta.</summary>
    public async Task<string?> CityKeyAsync(string city, string token, CancellationToken ct = default)
    {
        var j = await Get("search", $"type=adgeolocation&location_types=%5B%22city%22%5D&country_code=PL&limit=5&q={Uri.EscapeDataString(city)}", token, ct);
        if (!j.TryGetProperty("data", out var d) || d.ValueKind != JsonValueKind.Array) return null;
        var items = d.EnumerateArray().Where(x => Str(x, "type") is null or "city").ToList();
        var exact = items.FirstOrDefault(x => string.Equals(Str(x, "name"), city, StringComparison.OrdinalIgnoreCase));
        var pick = exact.ValueKind == JsonValueKind.Object ? exact : items.FirstOrDefault();
        return pick.ValueKind == JsonValueKind.Object ? Str(pick, "key") : null;
    }

    /// <summary>
    /// „Podobni” (lookalike) do grupy źródłowej — 2% najbardziej podobnych osób w Polsce. Meta wymaga co najmniej ~100 osób w źródle.
    /// </summary>
    public async Task<string> LookalikeAsync(string act, string token, string name, string originAudienceId, CancellationToken ct = default) =>
        Str(await Post($"{act}/customaudiences", new()
        {
            ["name"] = name, ["subtype"] = "LOOKALIKE", ["origin_audience_id"] = originAudienceId,
            ["lookalike_spec"] = JsonSerializer.Serialize(new { country = "PL", ratio = 0.02 })
        }, token, ct), "id") ?? throw new InstagramApiException("Meta nie zwróciła id grupy podobnych.");

    /// <summary>
    /// Formularz kontaktowy (Lead Ads) na stronie FB: pytanie „Kogo trenujesz?”, e-mail, osobny nieobowiązkowy checkbox zgody na serię maili,
    /// link do polityki prywatności i ekran „dziękujemy” z przyciskiem do demo. Wymaga tokenu strony (pages_manage_ads, leads_retrieval).
    /// Pytanie i ekran „sprawdź i wyślij” odsiewają przypadkowe kliknięcia, więc Meta uczy się na trenerach, a nie na osobach, które tylko ćwiczą.
    /// </summary>
    public async Task<string> LeadFormAsync(string pageId, string pageToken, string name, string privacyUrl, string thanksUrl, CancellationToken ct = default)
    {
        var form = new Dictionary<string, string>
        {
            ["name"] = name,
            ["locale"] = "PL_PL",
            ["questions"] = JsonSerializer.Serialize(new object[]
            {
                new { type = "CUSTOM", key = LeadRole.Question, label = "Kogo trenujesz?", options = LeadRole.All.Select(r => new { key = r.Key, value = r.Label }).ToArray() },
                new { type = "EMAIL" }
            }),
            ["privacy_policy"] = JsonSerializer.Serialize(new { url = privacyUrl, link_text = "Polityka prywatności Hantly" }),
            ["follow_up_action_url"] = thanksUrl,
            ["is_optimized_for_quality"] = "true",
            ["context_card"] = JsonSerializer.Serialize(new
            {
                title = "Hantly — aplikacja dla trenera", style = "PARAGRAPH_STYLE",
                content = new[] { "Prowadzisz treningi albo zajęcia? Wyślemy Ci link do konta demo: grafik, zapisy klientów, przypomnienia i płatności. Bez zakładania konta." }
            }),
            ["custom_disclaimer"] = JsonSerializer.Serialize(new
            {
                title = "Krótkie porady na maila",
                body = new { text = "Możesz też dostać 5 krótkich maili z poradami dla trenera (przez 2 tygodnie). Wypiszesz się jednym kliknięciem." },
                checkboxes = new[] { new { key = ConsentKey, text = "Chcę dostawać porady i informacje o Hantly e-mailem", is_required = false, is_checked_by_default = false } }
            }),
            ["thank_you_page"] = JsonSerializer.Serialize(new
            {
                title = "Gotowe — sprawdź skrzynkę", body = "Link do demo jest już w drodze. Możesz też otworzyć demo od razu.",
                button_type = "VIEW_WEBSITE", button_text = "Otwórz demo", website_url = thanksUrl
            }),
        };
        async Task<string?> CreateAsync() => Str(await Post($"{pageId}/leadgen_forms", form, pageToken, ct), "id");
        string? id;
        try { id = await CreateAsync(); }
        catch (InstagramApiException)
        {
            // Ekran „sprawdź i wyślij” to dodatek: gdy Meta go nie przyjmie, formularz powstaje bez niego. Prawdziwy powód odmowy i tak wróci.
            form.Remove("is_optimized_for_quality");
            id = await CreateAsync();
        }
        return id ?? throw new InstagramApiException("Meta nie zwróciła id formularza.");
    }

    /// <summary>Odczyt e-maila, odpowiedzi „Kogo trenujesz?” i zgody z jednego wiersza leads (field_data + custom_disclaimer_responses).</summary>
    public static Lead ParseLead(JsonElement l)
    {
        string? mail = null, role = null;
        if (l.TryGetProperty("field_data", out var fd) && fd.ValueKind == JsonValueKind.Array)
            foreach (var f in fd.EnumerateArray())
            {
                if (!f.TryGetProperty("values", out var v) || v.ValueKind != JsonValueKind.Array || v.GetArrayLength() == 0 || v[0].ValueKind != JsonValueKind.String) continue;
                if (string.Equals(Str(f, "name"), "email", StringComparison.OrdinalIgnoreCase)) mail = v[0].GetString()?.Trim();
                else role ??= LeadRole.Of(v[0].GetString());
            }
        var consent = false;
        if (l.TryGetProperty("custom_disclaimer_responses", out var cd) && cd.ValueKind == JsonValueKind.Array)
            foreach (var r in cd.EnumerateArray())
                if (Str(r, "checkbox_key") == ConsentKey)
                    consent = r.TryGetProperty("is_checked", out var c) && (c.ValueKind == JsonValueKind.True || (c.ValueKind == JsonValueKind.String && c.GetString() is "1" or "true"));
        // Meta: „2026-12-24T10:00:00+0000” — strefa bez dwukropka.
        var raw = System.Text.RegularExpressions.Regex.Replace(Str(l, "created_time") ?? "", @"([+-]\d{2})(\d{2})$", "$1:$2");
        var created = DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) ? at.UtcDateTime : DateTime.UtcNow;
        return new(Str(l, "id") ?? "", created, mail, consent, role, Str(l, "adset_id"));
    }

    /// <summary>Adresy z formularza zapisane po <paramref name="sinceUtc"/> (najstarsze pierwsze).</summary>
    public async Task<List<Lead>> LeadsAsync(string formId, string pageToken, DateTime sinceUtc, CancellationToken ct = default)
    {
        var since = new DateTimeOffset(DateTime.SpecifyKind(sinceUtc, DateTimeKind.Utc)).ToUnixTimeSeconds();
        var filter = Uri.EscapeDataString(JsonSerializer.Serialize(new[] { new { field = "time_created", @operator = "GREATER_THAN", value = since } }));
        var list = new List<Lead>();
        string? after = null;
        var fields = LeadFields;
        // Meta oddaje najnowsze pierwsze — bez kolejnych stron najstarsze adresy przepadłyby przy większym ruchu.
        for (var page = 0; page < 50; page++)
        {
            Task<JsonElement> PageAsync() =>
                Get($"{formId}/leads", $"fields={fields}&limit=100&filtering={filter}" + (after is null ? "" : $"&after={Uri.EscapeDataString(after)}"), pageToken, ct);
            JsonElement j;
            try { j = await PageAsync(); }
            catch (InstagramApiException) when (fields != LeadBase)
            {
                fields = LeadBase; // bez zgody na reklamy Meta nie poda grupy odbiorców, a adresy są ważniejsze
                j = await PageAsync();
            }
            if (j.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Array)
                foreach (var l in d.EnumerateArray()) list.Add(ParseLead(l));
            after = j.TryGetProperty("paging", out var pg) && pg.TryGetProperty("next", out _) && pg.TryGetProperty("cursors", out var cur) ? Str(cur, "after") : null;
            if (after is null) break;
        }
        return [.. list.OrderBy(l => l.CreatedUtc)];
    }

    private const string LeadBase = "id,created_time,field_data,custom_disclaimer_responses";
    private const string LeadFields = LeadBase + ",adset_id";

    /// <summary>Jedno zgłoszenie po id (ponowienie nieudanego maila). Null — odpowiedź bez zgłoszenia.</summary>
    public async Task<Lead?> LeadAsync(string leadId, string pageToken, CancellationToken ct = default)
    {
        JsonElement j;
        try { j = await Get(leadId, $"fields={LeadFields}", pageToken, ct); }
        catch (InstagramApiException) { j = await Get(leadId, $"fields={LeadBase}", pageToken, ct); }
        return Str(j, "id") is null ? null : ParseLead(j);
    }

    /// <summary>Zestaw reklam (wstrzymany): dzienny budżet, termin, grupa odbiorców.</summary>
    public async Task<string> AdSetAsync(string act, string token, string campaignId, string name, bool traffic, decimal dailyBudget,
        DateTime startUtc, DateTime endUtc, string targetingJson, CancellationToken ct = default, string? leadPageId = null,
        Disclosure? disclosure = null)
    {
        var form = new Dictionary<string, string>
        {
            ["name"] = name,
            ["campaign_id"] = campaignId,
            ["daily_budget"] = Minor(dailyBudget).ToString(CultureInfo.InvariantCulture),
            ["billing_event"] = "IMPRESSIONS",
            ["optimization_goal"] = traffic ? "LINK_CLICKS" : "POST_ENGAGEMENT",
            ["bid_strategy"] = "LOWEST_COST_WITHOUT_CAP",
            ["start_time"] = startUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
            ["end_time"] = endUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
            ["targeting"] = targetingJson,
            ["status"] = "PAUSED"
        };
        if (disclosure is { Complete: true })
        {
            form["dsa_beneficiary"] = disclosure.Beneficiary;
            form["dsa_payor"] = disclosure.Payor;
        }
        if (leadPageId is { Length: > 0 })
        {
            // Formularz kontaktowy: Meta szuka osób, które go wypełnią, a formularz otwiera się w aplikacji (bez wejścia na stronę).
            form["optimization_goal"] = "LEAD_GENERATION";
            form["destination_type"] = "ON_AD";
            form["promoted_object"] = JsonSerializer.Serialize(new { page_id = leadPageId });
        }
        else if (traffic) form["destination_type"] = "WEBSITE";
        return Str(await Post($"{act}/adsets", form, token, ct), "id") ?? throw new InstagramApiException("Meta nie zwróciła id zestawu reklam.");
    }

    /// <summary>
    /// Reguła grupy „ciepłych odbiorców” bez piksela: osoby zaangażowane w profil na Instagramie i stronę na Facebooku
    /// oraz widzowie co najmniej połowy naszych filmów reklamowych — z ostatnich <paramref name="days"/> dni.
    /// </summary>
    public static string EngagementRule(string? igUserId, string? pageId, IEnumerable<string> videoIds, int days)
    {
        var retention = Math.Clamp(days, 1, 365) * 86400;
        object Rule(object[] sources, string evt) => new
        {
            event_sources = sources, retention_seconds = retention,
            filter = new { @operator = "and", filters = new[] { new { field = "event", @operator = "eq", value = evt } } }
        };
        var rules = new List<object>();
        if (igUserId is { Length: > 0 }) rules.Add(Rule([new { id = igUserId, type = "ig_business" }], "ig_business_profile_all"));
        if (pageId is { Length: > 0 }) rules.Add(Rule([new { id = pageId, type = "page" }], "page_engaged"));
        var videos = videoIds.Where(v => v.Length > 0).Distinct().Select(v => (object)new { id = v, type = "video" }).ToArray();
        if (videos.Length > 0) rules.Add(Rule(videos, "video_view_50_percent"));
        return JsonSerializer.Serialize(new { inclusions = new { @operator = "or", rules } });
    }

    /// <summary>Grupa odbiorców z zaangażowania (bez piksela i list klientów) → id.</summary>
    public async Task<string> CustomAudienceAsync(string act, string token, string name, string ruleJson, CancellationToken ct = default) =>
        Str(await Post($"{act}/customaudiences", new()
        {
            ["name"] = name, ["description"] = "Hantly: widzowie filmów i zaangażowani w profil (bez piksela)", ["rule"] = ruleJson, ["prefill"] = "1"
        }, token, ct), "id") ?? throw new InstagramApiException("Meta nie zwróciła id grupy odbiorców.");

    /// <summary>Obraz do kreacji (bajty, base64) → image_hash.</summary>
    public async Task<string> ImageHashAsync(string act, string token, byte[] jpeg, CancellationToken ct = default)
    {
        var j = await Post($"{act}/adimages", new() { ["bytes"] = Convert.ToBase64String(jpeg) }, token, ct);
        if (j.TryGetProperty("images", out var images) && images.ValueKind == JsonValueKind.Object)
            foreach (var img in images.EnumerateObject())
                if (Str(img.Value, "hash") is { } hash) return hash;
        throw new InstagramApiException("Meta nie przyjęła grafiki reklamy.");
    }

    /// <summary>Kreacja „ruch na stronę”: grafika, tekst, link (śledzący) i przycisk „Zarejestruj się”.</summary>
    public async Task<string> LinkCreativeAsync(string act, string token, string name, string pageId, string? instagramUserId, string message,
        string headline, string link, string imageHash, CancellationToken ct = default, string? leadFormId = null, bool signUp = true)
    {
        var spec = new Dictionary<string, object>
        {
            ["page_id"] = pageId,
            ["link_data"] = new
            {
                link, message, name = headline, image_hash = imageHash,
                call_to_action = Cta(link, leadFormId, signUp)
            }
        };
        if (instagramUserId is { Length: > 0 }) spec["instagram_user_id"] = instagramUserId;
        return Str(await Post($"{act}/adcreatives", new() { ["name"] = name, ["object_story_spec"] = JsonSerializer.Serialize(spec) }, token, ct), "id")
               ?? throw new InstagramApiException("Meta nie zwróciła id kreacji.");
    }

    /// <summary>Film do kreacji: Meta sama pobiera plik z publicznego (podpisanego) adresu → id filmu.</summary>
    public async Task<string> VideoAsync(string act, string token, string fileUrl, string title, CancellationToken ct = default) =>
        Str(await Post($"{act}/advideos", new() { ["file_url"] = fileUrl, ["name"] = title }, token, ct), "id")
        ?? throw new InstagramApiException("Meta nie przyjęła filmu reklamy.");

    /// <summary>Stan przetwarzania filmu: gotowy (ready), błąd (error) albo w toku; okładka z Meta, gdy już jest.</summary>
    public async Task<(string Status, string? Picture)> VideoStatusAsync(string videoId, string token, CancellationToken ct = default)
    {
        var j = await Get(videoId, "fields=status,picture", token, ct);
        var status = j.TryGetProperty("status", out var st) && st.ValueKind == JsonValueKind.Object ? Str(st, "video_status") ?? "" : "";
        return (status, Str(j, "picture"));
    }

    /// <summary>Kreacja „ruch na stronę” z filmem: film, okładka, tekst, link (śledzący) i przycisk „Zarejestruj się”.</summary>
    public async Task<string> VideoCreativeAsync(string act, string token, string name, string pageId, string? instagramUserId, string message,
        string headline, string link, string videoId, string imageUrl, CancellationToken ct = default, string? leadFormId = null, bool signUp = true)
    {
        var spec = new Dictionary<string, object>
        {
            ["page_id"] = pageId,
            ["video_data"] = new
            {
                video_id = videoId, message, title = headline, image_url = imageUrl,
                call_to_action = Cta(link, leadFormId, signUp)
            }
        };
        if (instagramUserId is { Length: > 0 }) spec["instagram_user_id"] = instagramUserId;
        return Str(await Post($"{act}/adcreatives", new() { ["name"] = name, ["object_story_spec"] = JsonSerializer.Serialize(spec) }, token, ct), "id")
               ?? throw new InstagramApiException("Meta nie zwróciła id kreacji.");
    }

    /// <summary>
    /// Przycisk reklamy: „Zarejestruj się” (konto, lista) albo „Dowiedz się więcej”, gdy reklama prowadzi do demo (link albo formularz Meta) —
    /// tam nic się nie zakłada, więc „Zarejestruj się” zniechęcałoby i obiecywało nie to.
    /// </summary>
    private static object Cta(string link, string? leadFormId, bool signUp) => leadFormId is { Length: > 0 }
        ? new { type = signUp ? "SIGN_UP" : "LEARN_MORE", value = (object)new { lead_gen_form_id = leadFormId } }
        : new { type = signUp ? "SIGN_UP" : "LEARN_MORE", value = (object)new { link } };

    /// <summary>Kreacja „podbicie posta”: istniejący post z Facebooka (object_story_id) albo z Instagrama (source_instagram_media_id).</summary>
    public async Task<string> PostCreativeAsync(string act, string token, string name, string? facebookPostId, string? instagramMediaId,
        string? instagramUserId, CancellationToken ct = default)
    {
        var form = new Dictionary<string, string> { ["name"] = name };
        if (facebookPostId is { Length: > 0 }) form["object_story_id"] = facebookPostId;
        else
        {
            form["source_instagram_media_id"] = instagramMediaId ?? throw new InstagramApiException("Brak posta do podbicia.");
            if (instagramUserId is { Length: > 0 }) form["instagram_user_id"] = instagramUserId;
        }
        return Str(await Post($"{act}/adcreatives", form, token, ct), "id") ?? throw new InstagramApiException("Meta nie zwróciła id kreacji.");
    }

    public async Task<string> AdAsync(string act, string token, string adSetId, string creativeId, string name, CancellationToken ct = default) =>
        Str(await Post($"{act}/ads", new()
        {
            ["name"] = name, ["adset_id"] = adSetId, ["creative"] = JsonSerializer.Serialize(new { creative_id = creativeId }), ["status"] = "PAUSED"
        }, token, ct), "id") ?? throw new InstagramApiException("Meta nie zwróciła id reklamy.");

    // ── Odczyt stanu konta (kontrola, bez zmian) ─────────────────────

    /// <summary>Kampania tak, jak widzi ją Meta. <paramref name="Status"/> — włączona czy wstrzymana, <paramref name="Effective"/> — co się z nią naprawdę dzieje.</summary>
    public sealed record MetaCampaign(string Id, string Name, string Status, string Effective, decimal Daily, List<string> Issues);
    /// <param name="Widened">Meta sama poszerza odbiorców poza wybraną grupę.</param>
    /// <param name="Learning">Etap nauki: LEARNING, SUCCESS albo FAIL (za mało wyników).</param>
    public sealed record MetaSet(string Id, string Name, string Status, string Effective, decimal Daily, DateTime? EndUtc, List<string> Countries, bool Widened, string? Learning, List<string> Issues);
    /// <param name="Reasons">Powody odrzucenia albo problemy zgłoszone przez Meta.</param>
    public sealed record MetaAd(string Id, string? AdSetId, string Effective, List<string> Reasons);

    /// <summary>Zgody, które ma połączenie z Metą (same przyznane).</summary>
    public async Task<HashSet<string>> PermissionsAsync(string token, CancellationToken ct = default) =>
        [.. Rows(await Get("me/permissions", "limit=200", token, ct)).Where(p => Str(p, "status") == "granted").Select(p => Str(p, "permission") ?? "")];

    /// <summary>Czy strona ma zaakceptowane warunki formularzy (bez nich Meta nie pozwala tworzyć formularzy). Null — Meta tego nie podała.</summary>
    public async Task<bool?> LeadTermsAsync(string pageId, string pageToken, CancellationToken ct = default) =>
        (await Get(pageId, "fields=leadgen_tos_accepted", pageToken, ct)).TryGetProperty("leadgen_tos_accepted", out var v)
            ? v.ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => null } : null;

    private const string CampaignFields = "id,name,status,effective_status,daily_budget,issues_info";

    /// <summary>Kampanie na koncie reklamowym (bez usuniętych i zarchiwizowanych), także te spoza Portalu.</summary>
    public async Task<List<MetaCampaign>> CampaignsAsync(string act, string token, CancellationToken ct = default) =>
        [.. Rows(await Get($"{act}/campaigns", $"fields={CampaignFields}&limit=200", token, ct)).Select(CampaignOf)];

    public async Task<MetaCampaign> CampaignOfAsync(string campaignId, string token, CancellationToken ct = default) =>
        CampaignOf(await Get(campaignId, $"fields={CampaignFields}", token, ct));

    private static MetaCampaign CampaignOf(JsonElement c) =>
        new(Str(c, "id") ?? "", Str(c, "name") ?? "", Str(c, "status") ?? "", Str(c, "effective_status") ?? "", Major(Str(c, "daily_budget")) ?? 0m, Issues(c));

    public async Task<List<MetaSet>> SetsAsync(string campaignId, string token, CancellationToken ct = default) =>
        [.. Rows(await Get($"{campaignId}/adsets", "fields=id,name,status,effective_status,daily_budget,end_time,targeting,learning_stage_info,issues_info&limit=50", token, ct)).Select(s =>
        {
            var target = s.TryGetProperty("targeting", out var t) && t.ValueKind == JsonValueKind.Object ? t : default;
            List<string> countries = target.ValueKind == JsonValueKind.Object && target.TryGetProperty("geo_locations", out var geo) && geo.ValueKind == JsonValueKind.Object
                && geo.TryGetProperty("countries", out var list) && list.ValueKind == JsonValueKind.Array ? [.. list.EnumerateArray().Select(x => x.GetString() ?? "")] : [];
            var widened = target.ValueKind == JsonValueKind.Object && target.TryGetProperty("targeting_automation", out var auto) && Int(auto, "advantage_audience") == 1;
            var learning = s.TryGetProperty("learning_stage_info", out var stage) ? Str(stage, "status") : null;
            return new MetaSet(Str(s, "id") ?? "", Str(s, "name") ?? "", Str(s, "status") ?? "", Str(s, "effective_status") ?? "", Major(Str(s, "daily_budget")) ?? 0m,
                Str(s, "end_time") is { Length: > 0 } ? Date(s, "end_time") : null, countries, widened, learning, Issues(s));
        })];

    public async Task<List<MetaAd>> AdsOfAsync(string campaignId, string token, CancellationToken ct = default) =>
        [.. Rows(await Get($"{campaignId}/ads", "fields=id,adset_id,effective_status,ad_review_feedback,issues_info&limit=50", token, ct)).Select(a =>
        {
            // {"global":{"Nazwa zasady":"Wyjaśnienie"}} — nazwa mówi, o co chodzi; pełny tekst właściciel zobaczy w Mecie.
            List<string> reasons = a.TryGetProperty("ad_review_feedback", out var fb) && fb.ValueKind == JsonValueKind.Object && fb.TryGetProperty("global", out var g) && g.ValueKind == JsonValueKind.Object
                ? [.. g.EnumerateObject().Select(x => x.Value.ValueKind == JsonValueKind.String && x.Value.GetString() is { Length: > 0 } why ? $"{x.Name}: {why}" : x.Name)] : [];
            return new MetaAd(Str(a, "id") ?? "", Str(a, "adset_id"), Str(a, "effective_status") ?? "", [.. reasons, .. Issues(a)]);
        })];

    private static IEnumerable<JsonElement> Rows(JsonElement j) =>
        j.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Array ? d.EnumerateArray() : [];

    private static List<string> Issues(JsonElement e) =>
        e.TryGetProperty("issues_info", out var list) && list.ValueKind == JsonValueKind.Array
            ? [.. list.EnumerateArray().Select(i => Str(i, "error_summary") ?? Str(i, "error_message") ?? "").Where(x => x.Length > 0).Distinct()] : [];

    /// <summary>ACTIVE / PAUSED dla kampanii, zestawu albo reklamy.</summary>
    public Task SetStatusAsync(string objectId, string token, bool active, CancellationToken ct = default) =>
        Post(objectId, new() { ["status"] = active ? "ACTIVE" : "PAUSED" }, token, ct);

    /// <summary>Wyniki kampanii albo zestawu reklam (ten sam adres dla obu) — z liczbą wypełnionych formularzy.</summary>
    public async Task<Insights> InsightsAsync(string objectId, string token, CancellationToken ct = default)
    {
        var j = await Get($"{objectId}/insights", "fields=spend,impressions,reach,clicks,inline_link_clicks,inline_post_engagement,actions&date_preset=maximum", token, ct);
        if (!j.TryGetProperty("data", out var d) || d.ValueKind != JsonValueKind.Array || d.GetArrayLength() == 0) return new(0, 0, 0, 0, 0, 0);
        var r = d[0];
        var leads = 0;
        if (r.TryGetProperty("actions", out var actions) && actions.ValueKind == JsonValueKind.Array)
            foreach (var a in actions.EnumerateArray())
                if (Str(a, "action_type") is "lead" or "onsite_conversion.lead_grouped" or "leadgen_grouped"
                    && int.TryParse(Str(a, "value"), NumberStyles.Any, CultureInfo.InvariantCulture, out var n))
                    leads = Math.Max(leads, n);
        return new(decimal.TryParse(Str(r, "spend"), NumberStyles.Any, CultureInfo.InvariantCulture, out var s) ? s : 0m,
            Int(r, "impressions"), Int(r, "reach"), Int(r, "clicks"), Int(r, "inline_link_clicks"), Int(r, "inline_post_engagement"), leads);
    }
}
