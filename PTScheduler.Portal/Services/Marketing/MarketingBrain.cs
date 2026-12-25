using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PTScheduler.Portal.Data;
using PTScheduler.Portal.Entities;
using PTScheduler.Portal.Services.Social;
using PTScheduler.Portal.Services.Studio;
using K = PTScheduler.Portal.Services.SiteSettingsService.Keys;

namespace PTScheduler.Portal.Services.Marketing;

/// <summary>
/// Kierownik marketingu (AI): co kilka godzin dostaje zwięzły obraz marketingu (bez danych klientów trenerów, bez e-maili
/// i telefonów), decyduje i działa — zatwierdza, odpowiada, zamawia treści, sprząta powtórki, wstrzymuje drogie reklamy.
/// Budżetów reklam nie rusza nigdy: uruchomienie reklamy, budżet i zakupy zostają propozycją w „Dziś”. Zamawiane treści kosztują
/// (AI w ramach miesięcznego limitu, głos lektora u dostawcy) — dlatego mają limity dzienne liczone z dziennika.
/// Każde działanie przechodzi przez <see cref="Check"/> — uprawnienia właściciela, limity na dzień i warunki (np. kontrola klatek).
/// </summary>
public class MarketingBrain(
    IDbContextFactory<PortalDbContext> dbFactory,
    SiteSettingsService settings,
    AiService ai,
    MarketingHub hub,
    InstagramService ig,
    DmService dm,
    CampaignService campaigns,
    LaunchAgent agent,
    StudioService studio,
    StudioVideos videos,
    FilmPublisher films,
    StudioSimilar similar,
    LeadService leads,
    ILogger<MarketingBrain> logger)
{
    public const string Feature = "kierownik-marketingu";
    public const int MaxActionsPerRun = 10;
    public const int MaxFilmsPerDay = 2;
    public const int MaxPlansPerDay = 1;
    public const int MaxRewritesPerDay = 3;
    public const int MaxRepliesPerRun = 8;
    public const int LogSize = 80;
    public const int MaxProposals = 8;

    // ── Uprawnienia ──────────────────────────────────────────────────

    public sealed record Permission(string Key, string Label, string Text);

    public static readonly Permission[] Permissions =
    [
        new("comments", "Odpowiada na komentarze", "Krótko i życzliwie, tylko fakty z wiedzy o Hantly. Hejt i spam pomija."),
        new("messages", "Odpowiada na wiadomości", "Tylko w ciągu 24 h od wiadomości tej osoby (zasada Meta). Pytania o pieniądze i umowy zostawia Tobie."),
        new("approve", "Zatwierdza posty, scenariusze i filmy", "Filmy tylko po kontroli klatek bez poważnych uwag; scenariusze podobne do innych — nigdy. Akceptacja scenariusza uruchamia płatne nagranie lektora."),
        new("publish", "Wstawia gotowe filmy do planu", "Rolka trafia na najbliższy dobry termin."),
        new("create", "Zamawia nowe treści", $"Najwyżej {MaxFilmsPerDay} filmy lub poradniki dziennie i raz dziennie posty na wolne terminy. To kosztuje: AI i głos lektora."),
        new("cleanup", "Usuwa powtórki", "Tylko filmy, które przegląd podobnych proponuje usunąć; nigdy opublikowanych."),
        new("pause", "Wstrzymuje drogie reklamy", "Może tylko wstrzymać działającą kampanię. Nigdy nie uruchamia i nie zwiększa budżetu."),
    ];

    public static readonly string[] AllKeys = [.. Permissions.Select(p => p.Key)];

    public sealed record Options(bool On, HashSet<string> Allowed, string Model);

    public async Task<Options> OptionsAsync()
    {
        var s = await settings.GetAllAsync(K.BrainMode, K.BrainPermissions, K.BrainModel);
        var allowed = string.IsNullOrWhiteSpace(s[K.BrainPermissions])
            ? AllKeys.ToHashSet()
            : s[K.BrainPermissions].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(AllKeys.Contains).ToHashSet();
        return new(s[K.BrainMode] == "on", allowed, s[K.BrainModel].Trim());
    }

    public Task SaveOptionsAsync(Options o) => settings.SetManyAsync(new Dictionary<string, string>
    {
        [K.BrainMode] = o.On ? "on" : "off",
        // „-” = świadomie nic (pusty zapis oznaczałby domyślnie wszystko).
        [K.BrainPermissions] = o.Allowed.Count == 0 ? "-" : string.Join(',', AllKeys.Where(o.Allowed.Contains)),
        [K.BrainModel] = o.Model.Trim(),
    });

    // ── Dziennik, raport, propozycje ─────────────────────────────────

    public sealed record LogEntry(DateTime At, string Action, string Target, string Why, bool Ok, string Result);
    /// <param name="Text">Ocena sytuacji napisana przez model (albo komunikat, dlaczego nie pracował).</param>
    /// <param name="Facts">Co naprawdę się wykonało — z dziennika, nie od modelu. Null — przebiegu nie było.</param>
    public sealed record Report(DateTime At, string Text, int Done, int Skipped, decimal CostUsd, List<string>? Facts = null);

    /// <summary>Wykonane działania po ludzku. Model pisze ocenę, zanim cokolwiek się wydarzy — dlatego fakty bierzemy z dziennika.</summary>
    public static List<string> FactsOf(IEnumerable<LogEntry> log) =>
        [.. log.Where(l => l.Ok).GroupBy(l => l.Action).Select(g =>
        {
            var targets = g.Select(l => l.Target.TrimEnd('.', ' ')).Where(t => t.Length > 0).Distinct().ToList();
            var shown = string.Join(", ", targets.Take(3)) + (targets.Count > 3 ? $" i {targets.Count - 3} więcej" : "");
            return ActionLabel(g.Key) + (g.Count() > 1 ? $" (×{g.Count()})" : "") + (shown.Length > 0 ? $": {shown}" : "");
        })];

    /// <summary>Dziennik do zapisu: najnowsze wpisy, ale nigdy nie ucinamy ostatnich dwóch dni — z nich liczą się limity dzienne.</summary>
    public static List<LogEntry> TrimLog(IEnumerable<LogEntry> log, DateTime now) =>
        [.. log.Where((l, i) => i < LogSize || l.At > now.AddDays(-2)).Take(600)];

    /// <summary>Ile razy dziś (czas polski) wykonał dane działania.</summary>
    public static int CountToday(IEnumerable<LogEntry> log, DateTime now, params string[] actions)
    {
        var today = InstagramRules.ToWarsaw(now).Date;
        return log.Count(l => l.Ok && actions.Contains(l.Action) && InstagramRules.ToWarsaw(l.At).Date == today);
    }

    private async Task AppendLogAsync(LogEntry entry)
    {
        var all = await LogAsync();
        all.Insert(0, entry);
        await settings.SetAsync(K.BrainLog, JsonSerializer.Serialize(TrimLog(all, DateTime.UtcNow)));
    }

    /// <summary>„3,20 z 5 $” — wykorzystanie miesięcznego limitu AI; null, gdy limit nie jest ustawiony.</summary>
    public async Task<string?> AiBudgetAsync()
    {
        if (!decimal.TryParse(await settings.GetAsync(K.AiMonthlyBudgetUsd), NumberStyles.Number, CultureInfo.InvariantCulture, out var budget) || budget <= 0) return null;
        return $"{(await ai.SpentThisMonthUsdAsync()).ToString("0.00", new CultureInfo("pl-PL"))} z {budget.ToString("0.##", new CultureInfo("pl-PL"))} $";
    }
    public sealed record Proposal(string Id, DateTime At, string Text, string? Link);

    private async Task<List<T>> ListAsync<T>(string key)
    {
        try { return JsonSerializer.Deserialize<List<T>>(await settings.GetAsync(key) is { Length: > 0 } raw ? raw : "[]") ?? []; }
        catch (JsonException) { return []; }
    }

    public Task<List<LogEntry>> LogAsync() => ListAsync<LogEntry>(K.BrainLog);
    public Task<List<Proposal>> ProposalsAsync() => ListAsync<Proposal>(K.BrainProposals);

    public async Task<Report?> LastReportAsync()
    {
        try { return JsonSerializer.Deserialize<Report>(await settings.GetAsync(K.BrainReport) is { Length: > 0 } raw ? raw : "null"); }
        catch (JsonException) { return null; }
    }

    public async Task DismissAsync(string proposalId)
    {
        var list = await ProposalsAsync();
        if (list.RemoveAll(p => p.Id == proposalId) > 0) await settings.SetAsync(K.BrainProposals, JsonSerializer.Serialize(list));
    }

    // ── Działania ────────────────────────────────────────────────────

    /// <summary>Jedno działanie z odpowiedzi modelu: rodzaj, cel (id), tekst (odpowiedź, uwaga, temat), uzasadnienie.</summary>
    public sealed record Act(string Do, string? Id, string? Text, string? Topic, string? Style, string? Link, string Why);

    /// <summary>Rodzaj działania → wymagane uprawnienie (null — zawsze wolno, np. propozycja dla właściciela).</summary>
    public static string? PermissionFor(string act) => act switch
    {
        "reply_comment" => "comments",
        "reply_message" => "messages",
        "approve_post" or "approve_script" or "approve_video" or "rewrite_script" => "approve",
        "publish_film" => "publish",
        "create_film" or "create_tip" or "fill_plan" => "create",
        "delete_film" => "cleanup",
        "pause_campaign" or "pause_set" => "pause",
        "propose" => null,
        _ => "?"
    };

    /// <summary>Rodzaj działania po ludzku (dziennik w panelu).</summary>
    public static string ActionLabel(string act) => act switch
    {
        "approve_post" => "Zatwierdził post",
        "approve_script" => "Zaakceptował scenariusz",
        "rewrite_script" => "Zlecił poprawkę",
        "approve_video" => "Zaakceptował wideo",
        "publish_film" => "Wstawił film do planu",
        "reply_comment" => "Odpowiedział na komentarz",
        "reply_message" => "Odpowiedział na wiadomość",
        "create_film" => "Zamówił film",
        "create_tip" => "Zamówił poradnik",
        "fill_plan" => "Przygotował posty",
        "delete_film" => "Usunął powtórkę",
        "pause_campaign" => "Wstrzymał kampanię",
        "pause_set" => "Wstrzymał zestaw testowy",
        "propose" => "Zaproponował",
        _ => "Chciał: " + act
    };

    /// <summary>Rodzaj działania jako rzeczownik — dla pominiętych (nie mogą brzmieć jak wykonane).</summary>
    public static string ActionNoun(string act) => act switch
    {
        "approve_post" => "Zatwierdzenie posta",
        "approve_script" => "Akceptacja scenariusza",
        "rewrite_script" => "Poprawka scenariusza",
        "approve_video" => "Akceptacja wideo",
        "publish_film" => "Film do planu",
        "reply_comment" => "Odpowiedź na komentarz",
        "reply_message" => "Odpowiedź na wiadomość",
        "create_film" => "Nowy film",
        "create_tip" => "Nowy poradnik",
        "fill_plan" => "Posty na wolne terminy",
        "delete_film" => "Usunięcie powtórki",
        "pause_campaign" => "Wstrzymanie kampanii",
        "pause_set" => "Wstrzymanie zestawu",
        "propose" => "Propozycja",
        "activate_campaign" or "start_campaign" or "create_campaign" => "Uruchomienie reklamy",
        "increase_budget" or "set_budget" => "Zmiana budżetu",
        _ => act
    };

    public static string ActionIcon(string act) => act switch
    {
        "approve_post" or "approve_script" or "approve_video" => "bi-check2-circle",
        "rewrite_script" => "bi-pencil",
        "publish_film" => "bi-calendar-plus",
        "reply_comment" => "bi-chat-dots",
        "reply_message" => "bi-envelope",
        "create_film" or "create_tip" or "fill_plan" => "bi-stars",
        "delete_film" => "bi-trash",
        "pause_campaign" or "pause_set" => "bi-pause-circle",
        "propose" => "bi-lightbulb",
        _ => "bi-slash-circle"
    };

    /// <summary>Działania, które kosztują pieniądze albo są poza zasięgiem kierownika — zawsze odrzucane (mogą być tylko propozycją).</summary>
    public static readonly string[] Forbidden = ["activate_campaign", "start_campaign", "increase_budget", "set_budget", "buy", "boost", "promote_post", "create_campaign", "post_in_group", "send_dm", "delete_post", "unpublish"];

    /// <summary>Czy wolno: uprawnienie, limit działań w przebiegu, filmów dziennie i odpowiedzi w przebiegu. Zwraca powód odmowy albo null.</summary>
    public static string? Check(Act a, IReadOnlySet<string> allowed, int doneThisRun, int filmsToday, int repliesThisRun,
        int plansToday = 0, int rewritesToday = 0)
    {
        if (Forbidden.Contains(a.Do)) return "Wydatki i zakupy zostają Twoją decyzją — tylko propozycja.";
        var perm = PermissionFor(a.Do);
        if (perm == "?") return "Nieznane działanie.";
        if (perm is not null && !allowed.Contains(perm)) return "Brak uprawnienia — włącz je w ustawieniach kierownika.";
        if (doneThisRun >= MaxActionsPerRun) return $"Limit {MaxActionsPerRun} działań na przebieg.";
        if (a.Do is "create_film" or "create_tip" && filmsToday >= MaxFilmsPerDay) return $"Limit {MaxFilmsPerDay} nowych filmów dziennie.";
        if (a.Do == "fill_plan" && plansToday >= MaxPlansPerDay) return "Plan postów uzupełnia najwyżej raz dziennie.";
        if (a.Do == "rewrite_script" && rewritesToday >= MaxRewritesPerDay) return $"Limit {MaxRewritesPerDay} poprawek scenariuszy dziennie.";
        if (a.Do is "reply_comment" or "reply_message")
        {
            if (repliesThisRun >= MaxRepliesPerRun) return $"Limit {MaxRepliesPerRun} odpowiedzi na przebieg.";
            if (string.IsNullOrWhiteSpace(a.Text) || a.Text.Length > 600) return "Odpowiedź pusta albo za długa.";
            if (HasForeignAddress(a.Text))
                return "Odpowiedź z własnym adresem — linki tylko przez {link}.";
        }
        if (a.Do == "propose" && string.IsNullOrWhiteSpace(a.Text)) return "Pusta propozycja.";
        return null;
    }

    /// <summary>
    /// Adres inny niż hantly.pl — także bez „https://”. Treść komentarza pisze obca osoba i może próbować nakłonić model do wklejenia swojego linku.
    /// </summary>
    public static bool HasForeignAddress(string text) =>
        System.Text.RegularExpressions.Regex.Matches(text, @"(?:https?://|www\.)\S*|(?<![\w@.-])[a-z0-9-]+(?:\.[a-z0-9-]+)*\.(?:pl|com|eu|net|org|io|info|biz|link|ly|me|app|shop|site|online|xyz|ru|co)\b",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase)
            .Any(m => !System.Text.RegularExpressions.Regex.IsMatch(m.Value, @"^(?:https?://)?(?:www\.)?hantly\.pl(?![\w.-])", System.Text.RegularExpressions.RegexOptions.IgnoreCase));

    public sealed record Plan(string Report, List<Act> Actions);

    /// <summary>Odpowiedź modelu (JSON, czasem w bloku ```json) → raport i lista działań.</summary>
    public static Plan? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        if (start < 0 || end <= start) return null;
        try
        {
            if (JsonNode.Parse(text[start..(end + 1)]) is not JsonObject o) return null;
            static string? S(JsonNode? n) => n is JsonValue v ? v.ToString().Trim() is { Length: > 0 } t ? t : null : null;
            var acts = (o["actions"] as JsonArray ?? []).OfType<JsonObject>()
                .Select(a => new Act((S(a["do"]) ?? "").ToLowerInvariant(), S(a["id"]), S(a["text"]), S(a["topic"]), S(a["style"]), S(a["link"]), S(a["why"]) ?? ""))
                .Where(a => a.Do.Length > 0).Take(MaxActionsPerRun * 2).ToList();
            return new(S(o["report"]) ?? "", acts);
        }
        catch (JsonException) { return null; }
    }

    // ── Przebieg ─────────────────────────────────────────────────────

    /// <summary>Pora pracy: 7:00–21:00 czasu polskiego (komentarze i wiadomości nie wychodzą w nocy).</summary>
    public static bool WorkingHours(DateTime utc) => InstagramRules.ToWarsaw(utc).Hour is >= 7 and < 21;

    /// <summary>Jeden przebieg naraz: „Uruchom teraz” w trakcie pracy w tle podwoiłoby odpowiedzi i ominęło limity.</summary>
    private static readonly SemaphoreSlim Gate = new(1, 1);

    /// <summary>Jeden przebieg: obraz sytuacji → decyzje modelu → wykonanie dozwolonych działań → raport i dziennik.</summary>
    public async Task<Report?> RunAsync(bool force = false, CancellationToken ct = default)
    {
        var o = await OptionsAsync();
        if (!o.On && !force) return null;
        if (!await Gate.WaitAsync(0, ct)) return new Report(DateTime.UtcNow, "Kierownik już pracuje — poczekaj, aż skończy.", 0, 0, 0);
        try { return await RunOnceAsync(o, ct); }
        finally { Gate.Release(); }
    }

    private async Task<Report> RunOnceAsync(Options o, CancellationToken ct)
    {
        if (await ai.UnavailableReasonAsync() is { } off)
        {
            var r0 = new Report(DateTime.UtcNow, $"Kierownik nie pracuje: {off}", 0, 0, 0);
            await settings.SetAsync(K.BrainReport, JsonSerializer.Serialize(r0));
            return r0;
        }

        var (situation, lookup) = await SituationAsync(o, ct);
        var result = await ai.CompleteAsync(Feature, null, SystemPrompt(o.Allowed), situation, maxTokens: 3500, ct: ct,
            modelOverride: o.Model.Length > 0 ? o.Model : null, timeoutSeconds: 120);
        var plan = Parse(result.Text);
        if (plan is null)
        {
            var bad = new Report(DateTime.UtcNow, result.Error is { } e ? $"Model nie odpowiedział: {e}" : "Model odpowiedział w złym formacie — spróbuję w następnym przebiegu.", 0, 0, result.CostUsd);
            await settings.SetAsync(K.BrainReport, JsonSerializer.Serialize(bad));
            return bad;
        }

        var log = new List<LogEntry>();
        // Do dziennika od razu po każdym działaniu: restart w trakcie nie zgubi śladu ani liczników dziennych.
        async Task RecordAsync(Act a, bool ok, string message)
        {
            var entry = new LogEntry(DateTime.UtcNow, a.Do, Target(a, lookup), a.Why, ok, Clip(message, 300));
            log.Add(entry);
            await AppendLogAsync(entry);
        }

        var before = await LogAsync();
        var filmsToday = CountToday(before, DateTime.UtcNow, "create_film", "create_tip");
        var plansToday = CountToday(before, DateTime.UtcNow, "fill_plan");
        var rewritesToday = CountToday(before, DateTime.UtcNow, "rewrite_script");
        int done = 0, replies = 0, skipped = 0;
        foreach (var a in plan.Actions)
        {
            if (Check(a, o.Allowed, done, filmsToday, replies, plansToday, rewritesToday) is { } why)
            {
                skipped++;
                if (a.Do == "propose" || Forbidden.Contains(a.Do)) await ProposeAsync(a.Text ?? a.Why, a.Link);
                await RecordAsync(a, false, why);
                continue;
            }
            string message;
            bool ok;
            try { (ok, message) = await ExecuteAsync(a, lookup, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Kierownik marketingu: działanie {Do} nie wyszło.", a.Do);
                (ok, message) = (false, "Błąd: " + ex.Message);
            }
            await RecordAsync(a, ok, message);
            if (!ok) { skipped++; continue; }
            done++;
            if (a.Do is "reply_comment" or "reply_message") replies++;
            if (a.Do is "create_film" or "create_tip") filmsToday++;
            if (a.Do == "fill_plan") plansToday++;
            if (a.Do == "rewrite_script") rewritesToday++;
        }

        var report = new Report(DateTime.UtcNow, Clip(plan.Report, 900), done, skipped, result.CostUsd, FactsOf(log));
        await settings.SetAsync(K.BrainReport, JsonSerializer.Serialize(report));
        return report;
    }

    private async Task ProposeAsync(string text, string? link)
    {
        var list = await ProposalsAsync();
        text = Clip(text.Trim(), 400);
        if (text.Length == 0 || list.Any(p => string.Equals(p.Text, text, StringComparison.OrdinalIgnoreCase))) return;
        var safeLink = link is { Length: > 0 } l && l.StartsWith("/panel/", StringComparison.Ordinal) && !l.Contains("//") ? l : null;
        list.Insert(0, new Proposal(Guid.NewGuid().ToString("N")[..12], DateTime.UtcNow, text, safeLink));
        await settings.SetAsync(K.BrainProposals, JsonSerializer.Serialize(list.Take(MaxProposals).ToList()));
    }

    /// <summary>Krótkie identyfikatory z obrazu sytuacji → prawdziwe id (komentarze Meta mają długie id; model dostaje c1, c2…).</summary>
    public sealed class Lookup
    {
        public Dictionary<string, string> Comments { get; } = [];
        public Dictionary<string, string> Labels { get; } = [];
    }

    private static string Target(Act a, Lookup lookup) =>
        a.Do == "propose" || Forbidden.Contains(a.Do) ? Clip(a.Text ?? "", 90)
        : a.Id is { } id && lookup.Labels.TryGetValue($"{a.Do}:{id}", out var label) ? label
        : a.Topic ?? a.Id ?? "";

    private async Task<(bool Ok, string Message)> ExecuteAsync(Act a, Lookup lookup, CancellationToken ct)
    {
        int Int() => int.TryParse(a.Id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0;
        switch (a.Do)
        {
            case "approve_post":
            {
                var post = await ig.PostAsync(Int());
                if (post is not { Status: InstagramPostStatus.ToApprove }) return (false, "Ten post nie czeka na akceptację.");
                return await ig.ApproveAsync(post.Id);
            }
            case "approve_script":
            {
                var v = await videos.GetAsync(Int());
                if (v is not { Status: StudioVideoStatus.ScriptReview }) return (false, "Ten scenariusz nie czeka na akceptację.");
                if (v.Similar is { Length: > 0 } && !v.AllowSimilar) return (false, "Scenariusz podobny do innego filmu — zostawiam Tobie.");
                return await videos.ApproveScriptAsync(v.Id) is { } err ? (false, err) : (true, "Zaakceptowany — nagrywam głos.");
            }
            case "rewrite_script":
            {
                var v = await videos.GetAsync(Int());
                if (v is not { Status: StudioVideoStatus.ScriptReview or StudioVideoStatus.VideoReview } || string.IsNullOrWhiteSpace(a.Text)) return (false, "Nie da się teraz poprawić.");
                return await videos.RewriteAsync(v.Id, Clip(a.Text, 500)) is { } err ? (false, err) : (true, "Poprawka zlecona.");
            }
            case "approve_video":
            {
                var v = await videos.GetAsync(Int());
                if (v is not { Status: StudioVideoStatus.VideoReview }) return (false, "Ten film nie czeka na akceptację.");
                if (v.QaJson is null || !LaunchAgent.QaPassed(v.QaJson)) return (false, "Kontrola klatek nie przeszła albo jej brak — zostawiam Tobie.");
                return await videos.ApproveVideoAsync(v.Id) is { } err ? (false, err) : (true, "Wideo zaakceptowane.");
            }
            case "publish_film":
            {
                var (ok, msg, postId) = await films.ToSocialAsync(Int());
                if (!ok || postId is not int pid) return (ok, msg);
                var (planned, planMsg) = await ig.ApproveAsync(pid);
                return planned ? (true, planMsg) : (true, $"W planie jako szkic: {planMsg}");
            }
            case "reply_comment":
            {
                if (a.Id is null || !lookup.Comments.TryGetValue(a.Id, out var commentId)) return (false, "Nie ma takiego komentarza.");
                return await hub.ReplyAsync(commentId, Clip(a.Text!, 600));
            }
            case "reply_message":
            {
                var threadId = Int();
                await using var db = await dbFactory.CreateDbContextAsync(ct);
                var t = await db.SocialThreads.AsNoTracking().FirstOrDefaultAsync(x => x.Id == threadId, ct);
                if (t is null || t.Done || !DmService.CanReply(t)) return (false, "Rozmowa zamknięta albo minęły 24 h.");
                return await dm.ReplyAsync(threadId, Clip(a.Text!, 600), ct);
            }
            case "create_film":
            {
                var brief = MarketingHub.FilmBrief(a.Topic, a.Style ?? "Z życia trenera", a.Text);
                var (id, err) = await hub.CreateFilmAsync(brief);
                if (err is not null) return (false, err);
                await videos.SetOriginAsync(id, "brain");
                return (true, $"Zamówiony film #{id} — scenariusz za kilka minut.");
            }
            case "create_tip":
            {
                if ((await hub.TipsLeftAsync()).FirstOrDefault(t => t.Key == a.Id) is null) return (false, "Nie ma takiego poradnika albo już jest.");
                var (id, err) = await hub.CreateTipAsync(a.Id!);
                return err is null ? (true, $"Nagrywam poradnik #{id}.") : (false, err);
            }
            case "fill_plan":
            {
                var (created, note) = await ig.RunAutopilotAsync(force: true, ct: ct, brief: a.Text, modeOverride: LaunchAgent.Drafts);
                return created > 0 ? (true, $"Przygotowane posty: {created} (czekają na akceptację).") : (false, note ?? "Plan jest pełny.");
            }
            case "delete_film":
            {
                var pair = (await similar.PairsAsync(ct)).FirstOrDefault(p => p.DeleteId == Int());
                if (pair is null) return (false, "Ten film nie jest proponowany do usunięcia.");
                return await similar.DeleteAsync(Int()) is { } err ? (false, err) : (true, $"Usunięty — powtórka „{pair.ToKeep?.Title}”.");
            }
            case "pause_campaign":
            {
                var c = await campaigns.GetAsync(Int());
                if (c is not { Status: AdCampaignStatus.Active }) return (false, "Ta kampania nie działa.");
                return await campaigns.PauseAsync(c.Id, ct);
            }
            case "pause_set":
            {
                // id: „<id kampanii>:<klucz zestawu>”
                var parts = (a.Id ?? "").Split(':', 2);
                if (parts.Length != 2 || !int.TryParse(parts[0], out var cid)) return (false, "Zły identyfikator zestawu.");
                var c = await campaigns.GetAsync(cid);
                if (c is not { Status: AdCampaignStatus.Active }) return (false, "Ta kampania nie działa.");
                return await campaigns.SetPausedAsync(cid, parts[1], paused: true, ct);
            }
            case "propose":
                await ProposeAsync(a.Text!, a.Link);
                return (true, "Propozycja w „Dziś”.");
            default:
                return (false, "Nieznane działanie.");
        }
    }

    // ── Obraz sytuacji ───────────────────────────────────────────────

    private async Task<(string Text, Lookup Lookup)> SituationAsync(Options o, CancellationToken ct)
    {
        var lookup = new Lookup();
        var sb = new StringBuilder();
        var now = DateTime.UtcNow;
        var pl = new CultureInfo("pl-PL");
        var local = InstagramRules.ToWarsaw(now);
        var launch = await agent.LaunchAtAsync();
        var phase = LaunchPlan.PhaseOf(launch, now);
        sb.AppendLine($"Teraz: {local.ToString("dddd d MMMM yyyy, HH:mm", pl)}. Start zapisów: {InstagramRules.ToWarsaw(launch).ToString("d MMMM", pl)} (faza: {LaunchPlan.Label(phase)}, {Math.Max(0, LaunchPlan.DaysTo(launch, now))} dni).");
        sb.AppendLine($"Automat treści: {MarketingHub.ModeLabel(await hub.AutomatAsync())}. Twoje uprawnienia: {string.Join(", ", Permissions.Where(p => o.Allowed.Contains(p.Key)).Select(p => p.Key))}.");
        if (await agent.PromoLineAsync() is { } promo) sb.AppendLine($"Promocja: {promo}.");

        if (await studio.KnowledgeAsync() is { } k)
        {
            sb.AppendLine("\n## Fakty o Hantly (tylko na tym opieraj odpowiedzi)");
            sb.AppendLine(Clip(k.OneLiner, 300));
            foreach (var f in k.Features.Take(14)) sb.AppendLine($"- {f.Name}: {Clip(f.Benefit, 140)}");
            if (k.DoNotSay.Count > 0) sb.AppendLine("Nie mów: " + Clip(string.Join("; ", k.DoNotSay), 400));
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var drafts = await ig.PostsAsync(q => q.Where(p => p.Status == InstagramPostStatus.ToApprove).OrderBy(p => p.ScheduledAt).Take(12));
        sb.AppendLine("\n## Posty do akceptacji (id | termin | braki | tytuł | opis)");
        foreach (var p in drafts)
        {
            var problems = InstagramService.Problems(p);
            sb.AppendLine($"{p.Id} | {(p.ScheduledAt is { } s ? InstagramRules.ToWarsaw(s).ToString("ddd d.MM HH:mm", pl) : "bez terminu")} | {(problems.Count == 0 ? "-" : Clip(string.Join(" ", problems), 120))} | {Clip(p.Title, 80)} | {Clip(Flat(p.Caption), 220)}");
            lookup.Labels[$"approve_post:{p.Id}"] = $"post „{Clip(p.Title, 60)}”";
        }
        if (drafts.Count == 0) sb.AppendLine("(brak)");

        var films = await db.StudioVideos.AsNoTracking().Include(v => v.Scenes)
            .Where(v => v.Status == StudioVideoStatus.ScriptReview || v.Status == StudioVideoStatus.VideoReview || v.Status == StudioVideoStatus.ReadyToPublish)
            .OrderBy(v => v.UpdatedAt).Take(12).ToListAsync(ct);
        sb.AppendLine("\n## Filmy czekające (id | stan | tytuł | podobny do | kontrola | tekst lektora)");
        foreach (var v in films)
        {
            var stage = v.Status switch { StudioVideoStatus.ScriptReview => "scenariusz", StudioVideoStatus.VideoReview => "wideo do obejrzenia", _ => "gotowy do publikacji" };
            var qa = v.Status == StudioVideoStatus.VideoReview ? (v.QaJson is null ? "brak" : LaunchAgent.QaPassed(v.QaJson) ? "OK" : "poważne uwagi") : "-";
            var lector = string.Join(" / ", v.Scenes.OrderBy(s => s.Order).Select(s => s.Text)).Trim();
            sb.AppendLine($"{v.Id} | {stage} | {Clip(MarketingHub.FilmName(v), 70)} | {(v.Similar is { Length: > 0 } sim ? Clip(sim, 60) : "-")} | {qa} | {Clip(lector, 420)}");
            foreach (var verb in new[] { "approve_script", "approve_video", "publish_film", "rewrite_script" })
                lookup.Labels[$"{verb}:{v.Id}"] = $"film „{Clip(MarketingHub.FilmName(v), 60)}”";
        }
        if (films.Count == 0) sb.AppendLine("(brak)");

        var working = await db.StudioVideos.CountAsync(v => v.Status == StudioVideoStatus.Writing || v.Status == StudioVideoStatus.Voicing || v.Status == StudioVideoStatus.Rendering, ct);
        var weekAgo = now.AddDays(-7);
        var madeWeek = await db.StudioVideos.CountAsync(v => v.CreatedAt >= weekAgo, ct);
        sb.AppendLine($"Filmy w produkcji: {working}. Filmów zamówionych w 7 dni: {madeWeek}.");
        var recent = await db.StudioVideos.AsNoTracking().Where(v => v.TipKey == null && v.Title != "").OrderByDescending(v => v.CreatedAt).Take(12).Select(v => v.Title).ToListAsync(ct);
        if (recent.Count > 0) sb.AppendLine("Ostatnie filmy (nie powtarzaj tematów): " + Clip(string.Join("; ", recent), 700));

        var plan = await ig.PostsAsync(q => q.Where(p => p.Status == InstagramPostStatus.Scheduled && p.ScheduledAt >= now && p.ScheduledAt < now.AddDays(7)));
        sb.AppendLine("\n## Plan publikacji na 7 dni");
        for (var d = 0; d < 7; d++)
        {
            var day = local.Date.AddDays(d);
            var n = plan.Count(p => InstagramRules.ToWarsaw(p.ScheduledAt!.Value).Date == day);
            sb.Append($"{day.ToString("ddd d.MM", pl)}: {n}  ");
        }
        sb.AppendLine();

        var comments = (await ig.CommentsAsync(openOnly: true)).Where(c => c.ParentId is null).OrderByDescending(c => c.At).Take(10).ToList();
        sb.AppendLine("\n## Komentarze bez odpowiedzi (id | kiedy | treść)");
        var ci = 0;
        foreach (var c in comments)
        {
            var key = $"c{++ci}";
            lookup.Comments[key] = c.Id;
            lookup.Labels[$"reply_comment:{key}"] = $"komentarz „{Clip(c.Text, 50)}”";
            sb.AppendLine($"{key} | {Ago(c.At)} | {Clip(DmService.Scrub(Flat(c.Text)), 240)}");
        }
        if (comments.Count == 0) sb.AppendLine("(brak)");

        var threads = (await dm.ThreadsAsync(openOnly: true)).Where(DmService.CanReply).Take(8).ToList();
        sb.AppendLine("\n## Wiadomości otwarte, można odpowiedzieć (id | kiedy | ostatnia wiadomość)");
        foreach (var t in threads)
        {
            lookup.Labels[$"reply_message:{t.Id}"] = "wiadomość prywatna";
            sb.AppendLine($"{t.Id} | {Ago(t.LastInboundAt ?? t.LastMessageAt)} | {Clip(DmService.Scrub(Flat(t.Snippet ?? "")), 240)}");
        }
        if (threads.Count == 0) sb.AppendLine("(brak)");

        var rows = await campaigns.ListAsync();
        var ov = await campaigns.OverviewAsync();
        sb.AppendLine($"\n## Reklamy: wydane w tym miesiącu {ov.Spent:0} zł z limitu {ov.Limit:0} zł");
        sb.AppendLine("id | nazwa | stan | budżet dzienny | wydane | kliknięcia | zapisy | koszt zapisu");
        foreach (var r in rows.Where(r => r.Campaign.Status is AdCampaignStatus.Active or AdCampaignStatus.Paused).Take(10))
        {
            lookup.Labels[$"pause_campaign:{r.Campaign.Id}"] = $"kampania „{Clip(r.Campaign.Name, 50)}”";
            sb.AppendLine($"{r.Campaign.Id} | {Clip(r.Campaign.Name, 50)} | {CampaignService.Display(r.Campaign, r.Promotion).Label} | {r.Campaign.DailyBudget:0} zł | {r.Stats.Spend:0} zł | {r.Stats.Clicks} | {r.Stats.Signups} | {(r.Stats.CostPerSignup is { } cps ? $"{cps:0} zł" : "-")}");
            foreach (var (set, results) in r.Sets)
                {
                    lookup.Labels[$"pause_set:{r.Campaign.Id}:{set.Key}"] = $"zestaw „{set.Label}” w kampanii „{Clip(r.Campaign.Name, 40)}”";
                    sb.AppendLine($"   zestaw {r.Campaign.Id}:{set.Key} ({set.Label}){(set.Paused ? " WSTRZYMANY" : "")} | wydane {set.Spend:0} zł | kliknięcia {set.Clicks} | zapisy {(results?.ToString() ?? "nieznane")} | koszt zapisu {(results > 0 && set.Spend > 0 ? $"{set.Spend / results.Value:0} zł" : "-")}");
                }
        }
        sb.AppendLine($"Lejek: wejścia z linków {ov.Clicks}, zapisy na listę {ov.WaitlistFromAds}, konta {ov.Accounts}, płacący {ov.Paid}, na liście oczekujących {ov.Waitlist}.");
        var ls = await leads.StatsAsync();
        sb.AppendLine($"Adresy z narzędzi: w serii {ls.InSeries}, po serii {ls.Finished}, założyło konto {ls.Converted}.");

        var pairs = (await similar.PairsAsync(ct)).Where(p => p.DeleteId is not null).Take(6).ToList();
        if (pairs.Count > 0)
        {
            sb.AppendLine("\n## Powtórki (id do usunięcia | zostaje | podobieństwo)");
            foreach (var p in pairs)
            {
                lookup.Labels[$"delete_film:{p.DeleteId}"] = $"film „{Clip(p.ToDelete!.Title, 50)}”";
                sb.AppendLine($"{p.DeleteId} | {Clip(p.ToKeep?.Title ?? "", 50)} | {p.Score:P0}");
            }
        }

        var tips = (await hub.TipsLeftAsync()).Take(10).ToList();
        if (tips.Count > 0) sb.AppendLine("\n## Poradniki do nagrania (klucz | tytuł)\n" + string.Join("\n", tips.Select(t => $"{t.Key} | {t.Title}")));

        var proposals = await ProposalsAsync();
        if (proposals.Count > 0) sb.AppendLine("\n## Twoje propozycje czekające na właściciela (nie powtarzaj)\n" + string.Join("\n", proposals.Select(p => "- " + Clip(p.Text, 160))));
        var lastLog = (await LogAsync()).Where(l => l.At > now.AddDays(-2)).Take(15).ToList();
        if (lastLog.Count > 0) sb.AppendLine("\n## Twoje ostatnie działania (2 dni)\n" + string.Join("\n", lastLog.Select(l => $"- {InstagramRules.ToWarsaw(l.At):d.MM HH:mm} {l.Action} {l.Target}: {(l.Ok ? "OK" : "pominięte")} — {Clip(l.Result, 100)}")));

        return (sb.ToString(), lookup);
    }

    public static string SystemPrompt(IReadOnlySet<string> allowed) => $$"""
        Jesteś kierownikiem marketingu Hantly — aplikacji dla trenerów personalnych w Polsce. Pracujesz samodzielnie co kilka godzin.
        Cel: jak najwięcej trenerów zapisanych i płacących przy niskim koszcie, spójna i życzliwa marka, regularne treści.

        Zasady, których nie łamiesz:
        - Nie wydajesz pieniędzy na reklamy ani zakupy: nie uruchamiasz reklam, nie zwiększasz budżetów, nic nie kupujesz. Pomysł na wydatek → "propose".
        - Nowe treści też kosztują (AI, głos lektora). Dziennie najwyżej {{MaxFilmsPerDay}} filmy lub poradniki, {{MaxPlansPerDay}} raz "fill_plan" i {{MaxRewritesPerDay}} poprawki — zamawiaj tylko to, czego brakuje.
        - Fakty o Hantly bierzesz tylko z sekcji „Fakty o Hantly”. Nie obiecujesz cen, terminów ani funkcji spoza niej. Nie wymyślasz opinii klientów.
        - Odpowiedzi pod komentarzami i w wiadomościach: po polsku, krótko (1–3 zdania), ciepło, rzeczowo, bez nachalnej sprzedaży,
          w formie neutralnej płciowo (bez „zrobiłeś/aś”). Link wstawiasz tylko jako {link}. Pytania o płatności, faktury, umowy, dane osobowe,
          skargi i sprawy, których nie znasz z faktów → nie odpowiadasz, tylko "propose" z krótkim opisem dla właściciela.
        - Hejt, spam, prowokacje, komentarze bez treści (same emoji) → pomijasz (bez działania).
        - Posta z brakami (kolumna „braki”) nie zatwierdzasz — nie przejdzie; najwyżej "propose", gdy czeka długo.
        - Zatwierdzasz tylko teksty dobre: poprawna polszczyzna, konkret z życia trenera, zgodne z faktami. Słaby scenariusz → "rewrite_script" z konkretną uwagą.
        - Wideo zatwierdzasz tylko z kontrolą „OK”. Scenariusz z wpisem w „podobny do” zostawiasz właścicielowi.
        - Nowe filmy zamawiasz, gdy w planie są luki albo w produkcji jest mniej niż 2. Tematy różne od ostatnich filmów, dopasowane do fazy startu.
        - Reklamę wstrzymujesz ("pause_campaign"), gdy po wydaniu co najmniej 60 zł nie ma zapisu albo koszt zapisu przekracza 60 zł.
        - Zestawy testowe: gdy każdy działający zestaw wydał co najmniej 40 zł, a jeden ma koszt zapisu ponad 2× wyższy od najlepszego
          (albo zero zapisów przy zapisach w innych) — wstrzymaj go ("pause_set"). Zawsze zostaw działający co najmniej jeden zestaw.
          Przy zapisach „nieznane” nie wstrzymuj zestawu na podstawie samych kliknięć.
          Dobrej reklamie możesz zaproponować większy budżet ("propose") — nigdy sam.
        - Lepiej zrobić mniej, ale dobrze. Najwyżej {{MaxActionsPerRun}} działań. Gdy nic nie trzeba — pusta lista.

        Dozwolone działania (tylko z uprawnień: {{string.Join(", ", AllKeys.Where(allowed.Contains))}}; "propose" zawsze):
        - {"do":"approve_post","id":"<id posta>"}
        - {"do":"approve_script","id":"<id filmu>"} · {"do":"rewrite_script","id":"<id filmu>","text":"<konkretna uwaga>"}
        - {"do":"approve_video","id":"<id filmu>"} · {"do":"publish_film","id":"<id gotowego filmu>"}
        - {"do":"reply_comment","id":"c1","text":"<odpowiedź>"} · {"do":"reply_message","id":"<id rozmowy>","text":"<odpowiedź>"}
        - {"do":"create_film","topic":"<temat>","style":"Z życia trenera|Spokojna prezentacja|Energetyczna rolka|Historia klienta|Sprzedaż","text":"<kierunek, 1–2 zdania>"}
        - {"do":"create_tip","id":"<klucz poradnika>"} · {"do":"fill_plan","text":"<kierunek postów na wolne terminy>"}
        - {"do":"delete_film","id":"<id z listy powtórek>"} · {"do":"pause_campaign","id":"<id kampanii>"}
        - {"do":"pause_set","id":"<id kampanii>:<klucz zestawu>"}
        - {"do":"propose","text":"<co i dlaczego, z liczbami>","link":"/panel/marketing?t=kampanie (opcjonalnie)"}
        Każde działanie ma też "why": jedno zdanie dlaczego.

        Odpowiedz wyłącznie JSON-em:
        {"report":"2–4 zdania po polsku: co widzisz w liczbach i co warto zrobić dalej","actions":[...]}
        W "report" nie pisz, co zostało zrobione, zatwierdzone ani wysłane: działania dopiero się wykonają, a część może zostać odrzucona.
        Listę wykonanych działań system dopisze sam.
        """;

    // ── Pomocnicze ───────────────────────────────────────────────────

    private static string Flat(string s) => System.Text.RegularExpressions.Regex.Replace(s ?? "", @"\s+", " ").Trim();

    public static string Clip(string? s, int max)
    {
        var t = (s ?? "").Trim();
        return t.Length <= max ? t : t[..(max - 1)].TrimEnd() + "…";
    }

    private static string Ago(DateTime utc)
    {
        var d = DateTime.UtcNow - utc;
        return d.TotalHours < 1 ? $"{Math.Max(1, (int)d.TotalMinutes)} min temu" : d.TotalDays < 1 ? $"{(int)d.TotalHours} h temu" : $"{(int)d.TotalDays} dni temu";
    }
}

/// <summary>Co 2 godziny (7:00–21:00) jeden przebieg kierownika marketingu, gdy jest włączony.</summary>
public class MarketingBrainWorker(IServiceScopeFactory scopes, ILogger<MarketingBrainWorker> logger) : BackgroundService
{
    public static readonly TimeSpan Every = TimeSpan.FromHours(2);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Task.Delay(TimeSpan.FromMinutes(5), ct);
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (MarketingBrain.WorkingHours(DateTime.UtcNow))
                {
                    using var scope = scopes.CreateScope();
                    await scope.ServiceProvider.GetRequiredService<MarketingBrain>().RunAsync(force: false, ct);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogError(ex, "Kierownik marketingu: przebieg nie wyszedł."); }
            await Task.Delay(Every, ct);
        }
    }
}
