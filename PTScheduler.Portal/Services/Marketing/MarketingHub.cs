using Microsoft.EntityFrameworkCore;
using PTScheduler.Portal.Data;
using PTScheduler.Portal.Entities;
using PTScheduler.Portal.Services.Social;
using PTScheduler.Portal.Services.Studio;

namespace PTScheduler.Portal.Services.Marketing;

/// <summary>
/// Marketing w jednym miejscu: kolejka „Czeka na Ciebie” (posty, filmy, komentarze, wiadomości, kampanie, kanały),
/// lista „W drodze”, jeden Automat (agent startu + autopilot postów) i tworzenie z okna „Utwórz”.
/// Nic tu nie wydaje pieniędzy — kampanie uruchamia się dalej na ich stronie, po potwierdzeniu kwoty.
/// </summary>
public class MarketingHub(
    IDbContextFactory<PortalDbContext> dbFactory,
    InstagramService ig,
    DmService dm,
    CampaignService campaigns,
    GroupService groups,
    LaunchAgent agent,
    StudioService studio,
    StudioVideos videos,
    TipVideos tips,
    StudioSimilar similar,
    SiteSettingsService settings)
{
    // ── Kolejka ──────────────────────────────────────────────────────

    /// <summary>Rodzaj sprawy — decyduje o przycisku w kolejce.</summary>
    public enum TodoKind { Post, Script, Video, Publish, Comment, Messages, Campaign, Group, Problem, Similar, Undelivered }

    /// <summary>Jedna sprawa do załatwienia. <paramref name="Key"/> — id posta, filmu, kampanii, komentarza albo zakładka.</summary>
    public sealed record Todo(TodoKind Kind, string Key, string Title, string Detail, string? Suggestion = null, InstagramPost? Post = null, StudioVideo? Video = null);

    public sealed record InFlight(string Label, string Title, string Detail, InstagramPost? Post = null, StudioVideo? Video = null);

    public sealed record Today(List<Todo> Todo, List<InFlight> Flight);

    public const int MaxComments = 5;

    public async Task<Today> TodayAsync()
    {
        var todo = new List<Todo>();
        var flight = new List<InFlight>();

        // Problemy z kanałami i publikacją — na samej górze.
        var o = await ig.OverviewAsync();
        foreach (var t in o.Tips.Where(t => t.Tone == "danger"))
            todo.Add(new(TodoKind.Problem, t.Tab ?? "polaczenie", t.Text, "Kanały i publikacja"));
        if (await AdsAudit.ReadAsync(settings) is { } audit && audit.Findings.Where(f => f.Tone == AdsAudit.Danger).ToList() is { Count: > 0 } urgent)
            todo.Add(new(TodoKind.Problem, "kampanie", urgent.Count == 1 ? urgent[0].Title : $"Reklamy w Mecie: {urgent.Count} {Pl(urgent.Count, "sprawa", "sprawy", "spraw")} do naprawy",
                urgent.Count == 1 ? urgent[0].Text : string.Join(" · ", urgent.Take(3).Select(f => f.Title))));

        await using var db = await dbFactory.CreateDbContextAsync();

        // Filmy: scenariusz, wideo, publikacja.
        var films = await db.StudioVideos.AsNoTracking()
            .Where(v => v.Status == StudioVideoStatus.ScriptReview || v.Status == StudioVideoStatus.VideoReview || v.Status == StudioVideoStatus.ReadyToPublish
                        || v.Status == StudioVideoStatus.Failed || v.Status == StudioVideoStatus.Writing || v.Status == StudioVideoStatus.Voicing || v.Status == StudioVideoStatus.Rendering)
            .OrderBy(v => v.UpdatedAt).Take(40).ToListAsync();
        foreach (var v in films)
        {
            var name = FilmName(v);
            switch (v.Status)
            {
                case StudioVideoStatus.ScriptReview: todo.Add(new(TodoKind.Script, v.Id.ToString(), name,
                    v.Similar is { Length: > 0 } like ? $"Scenariusz gotowy, ale podobny do {like} — przeczytaj albo usuń" : "Scenariusz gotowy — przeczytaj i zaakceptuj", Video: v)); break;
                case StudioVideoStatus.VideoReview: todo.Add(new(TodoKind.Video, v.Id.ToString(), name, QaLine(v.QaJson), Video: v)); break;
                case StudioVideoStatus.ReadyToPublish: todo.Add(new(TodoKind.Publish, v.Id.ToString(), name, "Zaakceptowany — wstaw do planu publikacji", Video: v)); break;
                case StudioVideoStatus.Failed: todo.Add(new(TodoKind.Problem, $"film:{v.Id}", name, "Film utknął — ponów albo sprawdź powód", Video: v)); break;
                default: flight.Add(new(v.TipKey is null ? "Film" : "Poradnik", name, StageLine(v.Status), Video: v)); break;
            }
        }

        // Posty od automatu do akceptacji.
        var drafts = await ig.PostsAsync(q => q.Where(p => p.Status == InstagramPostStatus.ToApprove).OrderBy(p => p.ScheduledAt).Take(20));
        todo.AddRange(drafts.Select(p => new Todo(TodoKind.Post, p.Id.ToString(), PostName(p), PostLine(p), Post: p)));

        // Ktoś napisał DEMO, a wiadomość z linkiem nie doszła — jedna pozycja na wszystkich.
        if (await dm.UndeliveredAsync() is { Count: > 0 } lost)
            todo.Add(new(TodoKind.Undelivered, "wiadomosci-z-regul", UndeliveredTitle(lost.Count), UndeliveredLine(lost)));

        // Komentarze — z gotową odpowiedzią, jeśli AI już ją przygotowało. Te z reguły „komentarz → wiadomość” obsługuje reguła.
        var comments = (await ig.CommentsAsync(openOnly: true)).Where(c => c.ParentId is null && (c.RuleId is null || c.PrivateReplyAt is not null)).OrderByDescending(c => c.At).Take(MaxComments).ToList();
        todo.AddRange(comments.Select(c => new Todo(TodoKind.Comment, c.Id, $"@{c.Username}", c.Text, c.Suggestion)));

        var dms = await dm.OpenCountAsync();
        var human = await db.SocialThreads.CountAsync(t => !t.Done && t.HumanReason != null);
        if (dms > 0) todo.Add(new(TodoKind.Messages, "wiadomosci", $"{dms} {Pl(dms, "wiadomość czeka", "wiadomości czekają", "wiadomości czeka")} na odpowiedź",
            human > 0 ? $"W tym dla człowieka: {human} — asystent AI tam nie odpowie" : "Odpowiedzi podpowie AI"));

        // Kampanie: wstrzymane (gotowe do uruchomienia) i z błędem.
        foreach (var r in (await campaigns.ListAsync()).Where(r => r.Campaign.Status is AdCampaignStatus.Paused or AdCampaignStatus.Failed))
        {
            var c = r.Campaign;
            if (c.Status == AdCampaignStatus.Paused && r.Promotion is null) continue; // paczka do wgrania ręcznie — nie czeka na decyzję
            todo.Add(new(TodoKind.Campaign, c.Id.ToString(), c.Name,
                c.Status == AdCampaignStatus.Failed ? "Meta odrzuciła kampanię — sprawdź powód" : $"Gotowa, wstrzymana · {c.DailyBudget:0.##} zł/dzień — ruszy po Twoim potwierdzeniu"));
        }

        // Podobne filmy — jedna pozycja na wszystkie pary z propozycją usunięcia.
        var pairs = (await similar.PairsAsync()).Count(p => p.DeleteId is not null);
        if (pairs > 0) todo.Add(new(TodoKind.Similar, "filmy", $"{pairs} {Pl(pairs, "para podobnych filmów", "pary podobnych filmów", "par podobnych filmów")}",
            "Mówią prawie to samo — przejrzyj i usuń zbędne (z propozycją, który)"));

        foreach (var g in await groups.DueTodayAsync())
            todo.Add(new(TodoKind.Group, g.Id.ToString(), g.Name, "Dziś można się promować w tej grupie — AI napisze post"));

        // Najbliższe zaplanowane posty — „W drodze”.
        var next = await ig.PostsAsync(q => q.Where(p => p.Status == InstagramPostStatus.Scheduled && p.ScheduledAt != null).OrderBy(p => p.ScheduledAt).Take(3));
        flight.AddRange(next.Select(p => new InFlight("Post", PostName(p), $"Zaplanowany: {IgWhen(p.ScheduledAt)}", Post: p)));

        return new(todo.OrderBy(t => Order(t.Kind)).ToList(), flight);
    }

    /// <summary>Filmy czekające na decyzję (scenariusz, wideo, publikacja) — licznik na zakładce.</summary>
    public async Task<int> FilmsWaitingAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.StudioVideos.CountAsync(v => v.Status == StudioVideoStatus.ScriptReview || v.Status == StudioVideoStatus.VideoReview || v.Status == StudioVideoStatus.ReadyToPublish);
    }

    /// <summary>Kolejność w kolejce: najpierw to, co blokuje, potem szybkie decyzje.</summary>
    public static int Order(TodoKind k) => k switch
    {
        TodoKind.Problem => 0,
        TodoKind.Undelivered => 1,
        TodoKind.Post => 2,
        TodoKind.Script => 3,
        TodoKind.Video => 4,
        TodoKind.Publish => 5,
        TodoKind.Comment => 6,
        TodoKind.Messages => 7,
        TodoKind.Campaign => 8,
        TodoKind.Similar => 9,
        _ => 10
    };

    public static string UndeliveredTitle(int n) => $"Wiadomość z linkiem nie dotarła do {n} {Pl(n, "osoby", "osób", "osób")}";

    /// <summary>Kto czeka i dlaczego (najczęstszy powód).</summary>
    public static string UndeliveredLine(IReadOnlyList<InstagramComment> lost)
    {
        var names = lost.Select(c => c.Username).Where(u => u.Length > 0).Distinct().Take(3).Select(u => "@" + u).ToList();
        var more = lost.Count - names.Count;
        var who = names.Count == 0 ? "" : string.Join(", ", names) + (more > 0 ? $" i {more} {Pl(more, "inna osoba", "inne osoby", "innych osób")}" : "") + ". ";
        return who + lost.Where(c => c.ReplyError is not null).GroupBy(c => c.ReplyError!).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();
    }

    /// <summary>Ponawia wszystkie niedostarczone wiadomości z reguł.</summary>
    public async Task<(bool Ok, string Message)> RetryUndeliveredAsync()
    {
        var (sent, left) = await dm.RetryAsync();
        if (left.Count == 0) return (true, $"Wysłane: {sent}");
        return (false, sent > 0 ? $"Wysłane: {sent}. Nadal nie doszło: {left.Count}." : "Sprawdzone przed chwilą — nadal nie dochodzi.");
    }

    /// <summary>Koniec prób dla wszystkich z tej pozycji.</summary>
    public async Task SkipUndeliveredAsync()
    {
        foreach (var c in await dm.UndeliveredAsync()) await ig.MarkDoneAsync(c.Id);
    }

    public static string FilmName(StudioVideo v) =>
        v.TipKey is { } k && TipCatalog.Find(k) is { } tip ? $"Poradnik: {tip.Title}"
        : AdStory.IsIntro(v.Brief) ? $"Cześć, jestem Hantly{(string.IsNullOrWhiteSpace(v.Title) ? "" : $" · {v.Title}")}"
        : string.IsNullOrWhiteSpace(v.Title) ? "Nowy film" : v.Title;

    public static string StageLine(StudioVideoStatus s) => s switch
    {
        StudioVideoStatus.Writing => "AI pisze scenariusz — zwykle 1–2 min",
        StudioVideoStatus.Voicing => "Nagrywam głos",
        StudioVideoStatus.Rendering => "Składam film — kilka minut",
        _ => ""
    };

    /// <summary>Wynik kontroli klatek jednym zdaniem.</summary>
    public static string QaLine(string? qaJson)
    {
        var n = 0;
        if (!string.IsNullOrWhiteSpace(qaJson))
        {
            try { n = (System.Text.Json.Nodes.JsonNode.Parse(qaJson)?["issues"] as System.Text.Json.Nodes.JsonArray)?.Count ?? 0; }
            catch (System.Text.Json.JsonException) { }
        }
        var ok = LaunchAgent.QaPassed(qaJson);
        return n == 0 ? "Wideo gotowe — obejrzyj i zaakceptuj"
            : $"Wideo gotowe · kontrola: {n} {Pl(n, "uwaga", "uwagi", "uwag")}{(ok ? "" : ", w tym poważna")}";
    }

    public static string PostName(InstagramPost p) => string.IsNullOrWhiteSpace(p.Title) ? "Post bez tytułu" : p.Title;

    private static string PostLine(InstagramPost p) =>
        $"{(p.Source == "autopilot" || p.Source == "agent" ? "Automat · " : "")}{(p.ScheduledAt is { } at ? $"na {IgWhen(at)}" : "bez terminu — dostanie najbliższy wolny")}";

    private static string IgWhen(DateTime? utc) => utc is { } u ? InstagramRules.ToWarsaw(u).ToString("ddd d.MM, HH:mm", new System.Globalization.CultureInfo("pl-PL")) : "";

    public static string Pl(int n, string one, string few, string many) =>
        n == 1 ? one : n % 10 is >= 2 and <= 4 && n % 100 is < 12 or > 14 ? few : many;

    // ── Akcje z kolejki ──────────────────────────────────────────────

    /// <summary>Zatwierdza wszystkie posty od automatu (każdy na swój termin albo najbliższy wolny).</summary>
    public async Task<(int Approved, List<string> Errors)> ApproveAllPostsAsync()
    {
        var errors = new List<string>();
        var n = 0;
        foreach (var p in await ig.PostsAsync(q => q.Where(x => x.Status == InstagramPostStatus.ToApprove)))
        {
            var (ok, msg) = await ig.ApproveAsync(p.Id);
            if (ok) n++; else errors.Add($"{PostName(p)}: {msg}");
        }
        return (n, errors);
    }

    /// <summary>Odpowiedź na komentarz z kolejki i oznaczenie go jako załatwionego.</summary>
    public async Task<(bool Ok, string Message)> ReplyAsync(string commentId, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return (false, "Odpowiedź jest pusta.");
        var r = await ig.ReplyAsync(commentId, text.Trim());
        if (r.Ok) await ig.MarkDoneAsync(commentId);
        return r;
    }

    public Task SkipCommentAsync(string commentId) => ig.MarkDoneAsync(commentId);

    public Task<(string? Text, string? Error)> SuggestAsync(string commentId) => ig.SuggestReplyAsync(commentId);

    // ── Automat ──────────────────────────────────────────────────────

    /// <summary>Tryb Automatu: „off”, „drafts”, „auto” — albo „mixed”, gdy agent i autopilot postów mają różne tryby.</summary>
    public const string Mixed = "mixed";

    public static string Combine(string agentMode, string autopilotMode) => agentMode == autopilotMode ? agentMode : Mixed;

    public static string ModeLabel(string mode) => mode switch
    {
        LaunchAgent.Drafts => "szkice do akceptacji",
        LaunchAgent.Auto => "sam publikuje",
        Mixed => "własne ustawienia",
        _ => "wyłączony"
    };

    public async Task<string> AutomatAsync() => Combine((await agent.OptionsAsync()).Mode, (await ig.AutopilotAsync()).Mode);

    /// <summary>Jeden przełącznik dla filmów (agent startu) i postów (autopilot). Liczby i dni zostają bez zmian.</summary>
    public async Task SetAutomatAsync(string mode)
    {
        if (mode is not (LaunchAgent.Off or LaunchAgent.Drafts or LaunchAgent.Auto)) return;
        await agent.SaveOptionsAsync(await agent.OptionsAsync() with { Mode = mode });
        await ig.SaveAutopilotAsync(await ig.AutopilotAsync() with { Mode = mode });
        if (mode != LaunchAgent.Off) await dm.EnsureDemoRuleAsync(await agent.PromoLineAsync());
    }

    // ── „Napisz DEMO w komentarzu” ───────────────────────────────────

    /// <param name="Undelivered">Do ilu osób wiadomość z reguły nie dotarła.</param>
    public sealed record DemoState(bool On, CommentRule? Rule, int Undelivered = 0);

    /// <summary>Stan wezwania DEMO; przy włączonym — reguła powstaje od razu, jeśli jej jeszcze nie ma.</summary>
    public async Task<DemoState> DemoAsync()
    {
        var on = await settings.GetAsync(SiteSettingsService.Keys.MarketingDemoCta) != "false";
        if (on) await dm.EnsureDemoRuleAsync(await agent.PromoLineAsync());
        return new(on, await dm.DemoRuleAsync(), on ? (await dm.UndeliveredAsync()).Count : 0);
    }

    /// <summary>Wezwanie DEMO w filmach i opisach; włączenie tworzy regułę (jeśli jej nie ma), wyłączenie wyłącza i regułę.</summary>
    public async Task SetDemoAsync(bool on)
    {
        await settings.SetAsync(SiteSettingsService.Keys.MarketingDemoCta, on ? "true" : "false");
        if (on) await dm.EnsureDemoRuleAsync(await agent.PromoLineAsync());
        if (await dm.DemoRuleAsync() is { } r && r.Enabled != on)
            await dm.SaveRuleAsync(r.Id, r.Keyword, r.Message, r.PublicReply, r.Target, on);
    }

    // ── Utwórz ───────────────────────────────────────────────────────

    public static readonly string[] Topics = ["Grafik i rezerwacje", "Aplikacja z logo trenera", "Plany treningowe", "Pakiety i rozliczenia", "Asystent AI", "Pierwszy dzień z Hantly"];

    public static readonly Dictionary<string, string> Directions = new()
    {
        ["Z życia trenera"] = "Pokaż zwyczajną sytuację z sali. Zakończ krótką, celną puentą.",
        ["Spokojna prezentacja"] = "Daj czas na obejrzenie aplikacji. Oszczędne napisy, łagodne tempo i mało efektów.",
        ["Energetyczna rolka"] = "Krótkie, rytmiczne zdania. Pokaż efekt już w pierwszym ujęciu.",
        ["Poradnik"] = "Przeprowadź trenera przez jedną czynność w aplikacji krok po kroku.",
        ["Historia klienta"] = "Opowiedz jeden dzień z perspektywy klienta. Użyj fikcyjnej sytuacji, bez udawanych opinii.",
        ["Sprzedaż"] = "Pokaż problem, rozwiązanie na ekranie i jeden prosty krok na koniec."
    };

    /// <summary>Opis zlecenia filmu z tematu, stylu i własnego zdania (jak w Studiu).</summary>
    public static string FilmBrief(string? topic, string direction, string? text)
    {
        var subject = string.IsNullOrWhiteSpace(topic) ? "" : $"Temat: {topic.Trim()}. ";
        var style = Directions.TryGetValue(direction, out var d) ? $"Styl: {direction}. {d}" : "";
        return $"{subject}{style}\n{text?.Trim()}".Trim();
    }

    /// <summary>Film z AI: materiał w Studiu + film; zwraca id filmu.</summary>
    /// <param name="allowSimilar">Checkbox „Pozwól na podobny” — bez kontroli powtórek.</param>
    public async Task<(int VideoId, string? Error)> CreateFilmAsync(string brief, bool garmin = false, bool allowSimilar = false)
    {
        var (id, error) = await studio.CreateAsync(StudioKind.Video, brief, garmin, false);
        if (error is not null) return (0, error);
        var (videoId, videoError) = await videos.CreateAsync(id, brief, garmin, false, allowSimilar: allowSimilar);
        if (videoError is not null) { await studio.DeleteAsync(id); return (0, videoError); }
        return (videoId, null);
    }

    /// <summary>Seria „Cześć, jestem Hantly”: po jednym filmie na wariant korzyści.</summary>
    public async Task<(int Made, string? Error)> CreateIntroSeriesAsync()
    {
        var made = 0;
        foreach (var v in AdStory.IntroSeries)
        {
            var brief = AdStory.IntroBrief(v);
            var (videoId, error) = await CreateFilmAsync(brief);
            if (error is not null) return (made, error);
            await videos.SetOriginAsync(videoId, $"intro:{v.Key}");
            made++;
        }
        return (made, null);
    }

    /// <summary>Poradniki, których jeszcze nie ma (do wyboru w „Utwórz”).</summary>
    public async Task<List<TipCatalog.Tip>> TipsLeftAsync()
    {
        var made = await tips.MadeAsync();
        return TipCatalog.All.Where(t => !made.ContainsKey(t.Key)).ToList();
    }

    public Task<(int VideoId, string? Error)> CreateTipAsync(string key) => tips.CreateAsync(key);

    public Task<int> CreatePostAsync() => ig.CreatePostAsync(InstagramPostKind.Image);
}

/// <summary>Zakładki Marketingu: stare adresy (?t=przeglad, agent, autopilot…) prowadzą w nowe miejsca.</summary>
public static class MarketingTabs
{
    public static readonly string[] Known =
    [
        "dzis", "kalendarz", "plan", "filmy", "biblioteka", "pomysly", "komentarze", "wiadomosci", "grupy", "obserwacja",
        "kampanie", "promocje", "wyniki", "statystyki", "linki", "automat", "polaczenie", "marka", "studio",
    ];

    public static string Resolve(string? tab) => tab switch
    {
        null or "" or "przeglad" => "dzis",
        "agent" or "autopilot" => "automat",
        _ when Known.Contains(tab) => tab,
        _ => "dzis"
    };
}
