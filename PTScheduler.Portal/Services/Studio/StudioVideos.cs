using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PTScheduler.Portal.Data;
using PTScheduler.Portal.Entities;
using R = PTScheduler.Portal.Services.Studio.StudioRules;

namespace PTScheduler.Portal.Services.Studio;

/// <summary>
/// Filmy reklamowe 9:16 — potok z dwiema akceptacjami właściciela:
/// write (AI) → ScriptReview → [akceptacja tekstu] → voice → render → qa → VideoReview → [akceptacja wideo] → ReadyToPublish.
/// Każdy etap można odrzucić z uwagą (AI poprawia tylko to). Publikacja zawsze ręczna: mp4 + opis.txt do pobrania.
/// Pliki filmu: {Studio:DataDir}/episodes/{Slug}/ (ten sam katalog renderer widzi jako /data/episodes/{Slug}).
/// </summary>
public class StudioVideos(
    IDbContextFactory<PortalDbContext> dbFactory,
    StudioJobs jobs,
    StudioMedia media,
    StudioScreens screens,
    AiService ai,
    RendererClient renderer,
    IConfiguration config)
{
    private string DataDir => config["Studio:DataDir"] is { Length: > 0 } d ? d : "/opt/ptscheduler/studio";
    public string Dir(StudioVideo v) => Path.Combine(DataDir, "episodes", v.Slug);
    public string VideoFile(StudioVideo v) => Path.Combine(Dir(v), "video.mp4");

    // ── Odczyt ───────────────────────────────────────────────────────

    public async Task<StudioVideo?> GetAsync(int id)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.StudioVideos.AsNoTracking().Include(v => v.Scenes.OrderBy(s => s.Order)).FirstOrDefaultAsync(v => v.Id == id);
    }

    /// <summary>Filmy po promocjach (do listy w Studiu).</summary>
    public async Task<Dictionary<int, StudioVideo>> ByPromotionAsync(IEnumerable<int> promotionIds)
    {
        var ids = promotionIds.ToList();
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.StudioVideos.AsNoTracking().Where(v => v.PromotionId != null && ids.Contains(v.PromotionId.Value))
            .ToDictionaryAsync(v => v.PromotionId!.Value);
    }

    /// <summary>Gotowy film jest na serwerze albo w domu.</summary>
    public bool HasVideo(StudioVideo v) => File.Exists(VideoFile(v)) || v.VideoHost == StudioVideo.HostHome;

    /// <summary>Plik filmu leży w domu (Portal go przekazuje).</summary>
    public bool AtHome(StudioVideo v) => !File.Exists(VideoFile(v)) && v.VideoHost == StudioVideo.HostHome;

    /// <summary>Film dla przeglądarki albo Meta: z dysku serwera albo strumieniem z domu (z obsługą Range).</summary>
    public async Task<IResult> VideoResultAsync(StudioVideo v, HttpContext ctx, string? downloadName)
    {
        if (File.Exists(VideoFile(v))) return Results.File(VideoFile(v), "video/mp4", downloadName, enableRangeProcessing: true);
        if (v.VideoHost == StudioVideo.HostHome && await renderer.ProxyHomeAsync(ctx, $"episodes/{v.Slug}/video.mp4", "video/mp4", downloadName) is { } r)
            return r;
        return Results.NotFound();
    }

    // ── Nowy film ────────────────────────────────────────────────────

    /// <summary>Film z AI (zadanie „write”) albo ręczny (gotowy szablon scen do wypełnienia).</summary>
    public async Task<(int VideoId, string? Error)> CreateAsync(int promotionId, string brief, bool garmin, bool manual, ShortStory? story = null, bool shortCut = false)
    {
        if (!manual && await ai.UnavailableReasonAsync() is { } reason) return (0, $"{reason} Możesz napisać scenariusz sam.");
        await using var db = await dbFactory.CreateDbContextAsync();
        var v = new StudioVideo
        {
            PromotionId = promotionId, Slug = AdRules.NewSlug(DateTime.UtcNow), Brief = brief.Trim(), Garmin = garmin, Manual = manual,
            Status = manual ? StudioVideoStatus.ScriptReview : StudioVideoStatus.Writing,
            Title = manual ? "Reklama Hantly 💪" : "",
        };
        if (manual && story is not null)
        {
            v.Title = story.Title;
            v.Description = $"{story.Hook} {story.Result} Zobacz Hantly na hantly.pl";
            v.TagsJson = JsonSerializer.Serialize(new[] { "hantly", "trenerpersonalny", "treningpersonalny" });
            v.Scenes = StoryScenes(story, shortCut);
        }
        else if (manual) v.Scenes = ManualTemplate();
        db.StudioVideos.Add(v);
        await db.SaveChangesAsync();
        if (!manual) await jobs.EnqueueAsync("write", v.Id);
        return (v.Id, null);
    }

    /// <summary>Szablon ręcznego scenariusza: hak, Hantelek, ekran, asystent, korzyści, CTA.</summary>
    public static List<StudioScene> ManualTemplate() =>
    [
        Scene(0, "hook", "Hak", "😩", "Znowu wieczór na odpisywaniu klientom?",
            new JsonObject { ["template"] = "ad-hook", ["messages"] = new JsonArray("Masz jutro coś wolnego?", "Można przełożyć na 19?"), ["big"] = "23:07", ["line"] = "Grafik w *wiadomościach*", ["mood"] = "sleep" }),
        Scene(1, "fact", "Hantelek", "👋", "Spokojnie, mam to.",
            new JsonObject { ["template"] = "ad-mascot", ["bubble"] = "Cześć! Jestem Twoim asystentem w Hantly.", ["mood"] = "hello", ["name"] = "Hantelek · asystent AI" }),
        Scene(2, "fact", "Zapisy", "📱", "Klienci zapisują się sami, kiedy im pasuje.",
            new JsonObject { ["template"] = "ad-screen", ["screen"] = "", ["caption"] = "Zapisy *bez telefonu*", ["callouts"] = new JsonArray(), ["scroll"] = 0, ["side"] = "right", ["mood"] = "happy" }),
        Scene(3, "fact", "Asystent", "🤖", "A ja podpowiadam, do kogo dziś napisać.",
            new JsonObject { ["template"] = "ad-assistant", ["title"] = "Asystent pisze *za Ciebie*", ["agent"] = "Hantelek", ["messages"] = new JsonArray(
                new JsonObject { ["from"] = "ai", ["text"] = "Ania nie była od 3 tygodni. Napisać do niej?" }, new JsonObject { ["from"] = "me", ["text"] = "Tak, krótko i ciepło" }), ["mood"] = "hello" }),
        Scene(4, "fact", "Korzyści", "✅", "Grafik, płatności i plany w jednym miejscu.",
            new JsonObject { ["template"] = "ad-benefits", ["title"] = "Wszystko w *jednym miejscu*", ["items"] = new JsonArray("Grafik i zapisy 24/7", "Płatności i pakiety", "Plany treningowe"), ["mood"] = "happy" }),
        Scene(5, "outro", "Start", "🚀", "Zacznij za darmo na hantly.pl.",
            new JsonObject { ["template"] = "ad-cta", ["headline"] = "Ty trenujesz. *Hantly* prowadzi resztę.", ["price"] = "0 zł", ["button"] = "Zacznij za darmo", ["note"] = "plan startowy · bez karty" }),
    ];

    public sealed record ShortStory(string Mode, string Title, string Question, string Hook, string Reply, string Action, string Cue, string Result, string Opening);
    public static readonly ShortStory[] Stories =
    [
        new("snooze", "Nocna zmiana", "Jest wolny termin na jutro?", "Kto tu pracuje po dwudziestej trzeciej?",
            "Ja? Mam już piżamę. A grafik wciąż przyjmuje zapisy.", "Hantly przyjmuje zapisy. Budzik? Ma dziś wolne!", "Ma", "Dobranoc, trenerze. Do rana!", "23:07"),
        new("lift", "Dzień ciężarów", "Pamiętasz mój rekord?", "Najcięższy sprzęt na siłowni? Notes z wynikami.",
            "Dlatego historię treningów trzymam w Hantly.", "Jeszcze pięć kilo i… rekord! Zapisuję wynik.", "rekord", "Pięćdziesiąt pięć kilo. Notes też może odpocząć.", "50 kg"),
        new("send", "Wolny termin", "Dziś jednak nie dam rady.", "Odwołany trening? Niech ten termin nie leży odłogiem.",
            "Hantly podpowiada, kto zwykle trenuje o tej porze.", "Zwolniła się godzina? Zaproszenie leci do klienta!", "leci", "Samolot papierowy. Rezerwacja online.", "16:00"),
        new("calendar", "Zapisy po godzinach", "Masz jutro coś wolnego?", "Jeszcze przed snem ustalasz z klientami godziny treningów?",
            "Tu Hantelek! Pokażę ci, jak zostawić zapisy klientom.", "Ola otwiera twój grafik i rezerwuje czwartek na osiemnastą.", "rezerwuje", "Ty już odpoczywasz. Ola ma termin.", "23:07"),
        new("pass", "Ile wejść zostało?", "To już ostatni trening?", "Ile treningów zostało Marcie? Też szukasz tego w wiadomościach?",
            "Tu Hantelek! Zerknijmy razem do jej pakietu.", "Za nami szóste spotkanie z ośmiu. Zostają jeszcze dwa wejścia.", "Zostają", "Oboje wiecie, kiedy odnowić pakiet.", "6 / 8"),
        new("strength", "Rekord w przysiadzie", "Ile było ostatnio?", "Pamiętasz, z jakim ciężarem twój klient robił ostatnio przysiady?",
            "Tu Hantelek! Zobacz, co mówi historia treningów.", "Było pięćdziesiąt kilo. Dziś nowy rekord! Pięćdziesiąt pięć.", "nowy", "Pokaż klientowi jego postęp.", "50 kg")
    ];

    public static List<StudioScene> StoryScenes(ShortStory story, bool shortCut)
    {
        var scenes = new List<StudioScene>();
        scenes.Add(Scene(0, "hook", "Pytanie", "💬", story.Hook, new JsonObject
        {
            ["template"] = "ad-hook", ["messages"] = new JsonArray(story.Question),
            ["big"] = story.Opening,
            ["line"] = story.Title, ["mood"] = "think"
        }));
        if (!shortCut) scenes.Add(Scene(scenes.Count, "fact", "Hantelek", "👋", story.Reply,
            new JsonObject { ["template"] = "ad-mascot", ["bubble"] = story.Reply, ["mood"] = story.Mode switch { "snooze" => "sleep", "lift" => "think", "send" => "remind", _ => "hello" }, ["name"] = "Hantelek" }));
        scenes.Add(Scene(scenes.Count, "fact", story.Title, "🎬", story.Action,
            new JsonObject { ["template"] = "ad-story", ["mode"] = story.Mode, ["cue"] = story.Cue }));
        if (!shortCut) scenes.Add(Scene(scenes.Count, "fact", "Efekt", "💪", story.Result,
            new JsonObject { ["template"] = "ad-mascot", ["bubble"] = story.Result, ["mood"] = story.Mode switch { "snooze" => "sleep", "send" => "happy", _ => "celebrate" }, ["name"] = "Hantelek" }));
        scenes.Add(Scene(scenes.Count, "outro", "Hantly", "🚀", "Sprawdź, jak to działa na Hantly kropka pe el.",
            new JsonObject { ["template"] = "ad-cta", ["headline"] = "Zobacz *Hantly* w akcji", ["button"] = "Sprawdź Hantly", ["note"] = "Dla trenerów personalnych" }));
        return scenes;
    }

    private static StudioScene Scene(int order, string kind, string headline, string icon, string text, JsonObject story) => new()
    {
        Order = order, Kind = kind, Number = kind == "fact" ? order : null, Headline = headline, Icon = icon, Text = text,
        StoryJson = story.ToJsonString(R.Json), NeedsVoice = true,
    };

    // ── Akceptacje i poprawki ────────────────────────────────────────

    /// <summary>Akceptacja tekstu → głos (tylko sceny ze zmienionym tekstem) → render.</summary>
    public async Task<string?> ApproveScriptAsync(int id)
    {
        if (await media.VoiceUnavailableAsync() is { } reason) return reason;
        if (await SetStatusAsync(id, StudioVideoStatus.Voicing, [StudioVideoStatus.ScriptReview, StudioVideoStatus.VideoReview, StudioVideoStatus.ReadyToPublish, StudioVideoStatus.Failed]) is { } err) return err;
        await jobs.EnqueueAsync("voice", id);
        return null;
    }

    /// <summary>„Przepisz” z uwagą — AI zmienia tylko to, czego dotyczy uwaga (także po obejrzeniu wideo).</summary>
    public async Task<string?> RewriteAsync(int id, string comment)
    {
        if (string.IsNullOrWhiteSpace(comment)) return "Napisz, co poprawić.";
        await using var db = await dbFactory.CreateDbContextAsync();
        var v = await db.StudioVideos.FirstOrDefaultAsync(x => x.Id == id);
        if (v is null) return "Nie ma takiego filmu.";
        if (v.TipKey is not null) return "Poradnik poprawiasz ręcznie — zmień tekst lektora albo napis w scenie i zapisz.";
        if (v.Status is StudioVideoStatus.Writing or StudioVideoStatus.Voicing or StudioVideoStatus.Rendering) return "Poczekaj, aż skończy się bieżący etap.";
        if (await ai.UnavailableReasonAsync() is { } reason) return reason;
        v.ReviewComment = comment.Trim();
        v.Status = StudioVideoStatus.Writing;
        v.LastError = null;
        v.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await jobs.EnqueueAsync("write", id);
        return null;
    }

    /// <summary>Ponowny render po zmianie samej animacji — głos zostaje (chyba że zmienił się tekst sceny).</summary>
    public async Task<string?> RerenderAsync(int id)
    {
        var v = await GetAsync(id);
        if (v is null) return "Nie ma takiego filmu.";
        if (v.Scenes.Any(s => s.NeedsVoice) || !File.Exists(Path.Combine(Dir(v), "timeline.json"))) return await ApproveScriptAsync(id);
        if (await SetStatusAsync(id, StudioVideoStatus.Rendering, [StudioVideoStatus.ScriptReview, StudioVideoStatus.VideoReview, StudioVideoStatus.ReadyToPublish, StudioVideoStatus.Failed]) is { } err) return err;
        await jobs.EnqueueAsync("render", id);
        return null;
    }

    /// <summary>Muzyka i głośność tego filmu (null — ustawienia ogólne Studia). Nowy dźwięk wymaga ponownego renderu.</summary>
    public async Task<string?> SaveSoundAsync(int id, string? music, double? volume)
    {
        if (music is not null && !StudioMedia.IsMusicChoice(music)) return "Nie ma takiej muzyki.";
        await using var db = await dbFactory.CreateDbContextAsync();
        var v = await db.StudioVideos.FirstOrDefaultAsync(x => x.Id == id);
        if (v is null) return "Nie ma takiego filmu.";
        v.Music = music;
        v.MusicVolume = volume is double d ? Math.Clamp(d, 0, 0.5) : null;
        await db.SaveChangesAsync();
        return null;
    }

    public Task<string?> ApproveVideoAsync(int id) =>
        SetStatusAsync(id, StudioVideoStatus.ReadyToPublish, [StudioVideoStatus.VideoReview]);

    public async Task<string?> MarkPublishedAsync(int id)
    {
        var err = await SetStatusAsync(id, StudioVideoStatus.Published, [StudioVideoStatus.ReadyToPublish]);
        if (err is null)
        {
            await using var db = await dbFactory.CreateDbContextAsync();
            await db.StudioVideos.Where(v => v.Id == id).ExecuteUpdateAsync(u => u.SetProperty(v => v.PublishedAt, DateTime.UtcNow));
        }
        return err;
    }

    /// <summary>Ponów etap, który się nie udał (status Failed) — od miejsca, w którym stanął.</summary>
    public async Task<string?> RetryAsync(int id)
    {
        var v = await GetAsync(id);
        if (v is null || v.Status != StudioVideoStatus.Failed) return "Ten film nie czeka na ponowienie.";
        if (v.TipKey is not null && TipShots(v).Count < v.Scenes.Count(s => s.StoryJson.Contains("\"tip-step\"", StringComparison.Ordinal)))
        {
            // poradnik stanął na zrzutach z konta demo — robot jeszcze raz
            await SetStatusAsync(id, StudioVideoStatus.Writing, [StudioVideoStatus.Failed]);
            await jobs.EnqueueAsync(TipVideos.JobType, id);
            return null;
        }
        if (v.Scenes.Count == 0)
        {
            await SetStatusAsync(id, StudioVideoStatus.Writing, [StudioVideoStatus.Failed]);
            await jobs.EnqueueAsync("write", id);
            return null;
        }
        return v.Scenes.Any(s => s.NeedsVoice) || !File.Exists(Path.Combine(Dir(v), "timeline.json")) ? await ApproveScriptAsync(id) : await RerenderAsync(id);
    }

    private async Task<string?> SetStatusAsync(int id, StudioVideoStatus to, StudioVideoStatus[] from)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var v = await db.StudioVideos.FirstOrDefaultAsync(x => x.Id == id);
        if (v is null) return "Nie ma takiego filmu.";
        if (!from.Contains(v.Status)) return "Ten krok nie jest teraz dostępny — odśwież stronę.";
        v.Status = to;
        v.LastError = null;
        v.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return null;
    }

    // ── Ręczna edycja ────────────────────────────────────────────────

    public sealed record SceneEdit(int Id, string Headline, string Icon, string Text, string StoryJson);

    /// <summary>
    /// Zapis scenariusza z panelu. Zmiana tekstu lektora = nowy głos tej sceny; zmiana samego ujęcia = tylko ponowny render.
    /// Zwraca błąd, gdy ujęcie nie jest poprawnym JSON-em albo ma nieznany szablon.
    /// </summary>
    public async Task<string?> SaveScenesAsync(int id, string title, string description, string pinned, IReadOnlyList<SceneEdit> edits)
    {
        foreach (var (e, i) in edits.Select((e, i) => (e, i)))
        {
            JsonObject? story;
            try { story = JsonNode.Parse(e.StoryJson) as JsonObject; } catch (JsonException) { return $"Scena {i + 1}: ujęcie nie jest poprawnym JSON-em."; }
            if (story is null || !AdRules.EditableTemplates.Contains(AdRules.Template(story))) return $"Scena {i + 1}: nieznane ujęcie — dozwolone: {string.Join(", ", AdRules.EditableTemplates)}.";
            if (string.IsNullOrWhiteSpace(e.Text)) return $"Scena {i + 1}: pusty tekst lektora.";
        }
        await using var db = await dbFactory.CreateDbContextAsync();
        var v = await db.StudioVideos.Include(x => x.Scenes).FirstOrDefaultAsync(x => x.Id == id);
        if (v is null) return "Nie ma takiego filmu.";
        if (v.Status is StudioVideoStatus.Writing or StudioVideoStatus.Voicing or StudioVideoStatus.Rendering) return "Poczekaj, aż skończy się bieżący etap.";
        v.Title = title.Trim();
        v.Description = description.Trim();
        v.PinnedComment = pinned.Trim();
        foreach (var e in edits)
        {
            if (v.Scenes.FirstOrDefault(s => s.Id == e.Id) is not { } s) continue;
            if (s.Text.Trim() != e.Text.Trim()) { s.Text = e.Text.Trim(); s.SpeechText = ""; s.NeedsVoice = true; }
            if (AdRules.Pace(JsonNode.Parse(s.StoryJson) as JsonObject) != AdRules.Pace(JsonNode.Parse(e.StoryJson) as JsonObject))
                s.NeedsVoice = true;
            s.Headline = AdRules.Cut(e.Headline.Trim(), 60);
            s.Icon = AdRules.Cut(e.Icon.Trim(), 8);
            s.StoryJson = JsonNode.Parse(e.StoryJson)!.ToJsonString(R.Json);
        }
        v.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return null;
    }

    public async Task DeleteAsync(int id)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var v = await db.StudioVideos.FirstOrDefaultAsync(x => x.Id == id);
        if (v is null) return;
        var dir = Dir(v);
        await db.StudioJobs.Where(j => j.VideoId == id && j.Status == StudioJobStatus.Pending).ExecuteDeleteAsync();
        if (v.PromotionId is { } pid) await db.StudioPromotions.Where(p => p.Id == pid).ExecuteDeleteAsync();
        db.StudioVideos.Remove(v);
        await db.SaveChangesAsync();
        if (Directory.Exists(dir) && Path.GetFileName(dir).StartsWith("reklama-", StringComparison.Ordinal)) Directory.Delete(dir, recursive: true);
        if (v.Slug.StartsWith("reklama-", StringComparison.Ordinal)) await renderer.DeleteHomeAsync($"episodes/{v.Slug}");
    }

    // ── Pliki ────────────────────────────────────────────────────────

    /// <summary>Zrzuty kroków poradnika w katalogu filmu (tip-N.png → wymiary).</summary>
    public Dictionary<string, (int W, int H)> TipShots(StudioVideo v)
    {
        var dir = Dir(v);
        if (!Directory.Exists(dir)) return [];
        return Directory.EnumerateFiles(dir, "tip-*.png").Select(f => (Name: Path.GetFileName(f), Size: TipVideos.PngSize(f)))
            .Where(x => RendererClient.IsTipShot(x.Name) && x.Size is not null).ToDictionary(x => x.Name, x => x.Size!.Value);
    }

    /// <summary>Plik kroku poradnika do podglądu w panelu; null = brak albo zła nazwa.</summary>
    public string? TipShotPath(StudioVideo v, string file) =>
        RendererClient.IsTipShot(file) && File.Exists(Path.Combine(Dir(v), file)) ? Path.Combine(Dir(v), file) : null;

    public static List<string> List(string json) => JsonSerializer.Deserialize<List<string>>(string.IsNullOrWhiteSpace(json) ? "[]" : json) ?? [];

    public async Task<string> DescriptionTxtAsync(StudioVideo v, string website) =>
        AdRules.DescriptionTxt(v, List(v.TagsJson), List(v.HooksJson), website, v.Garmin);

    /// <summary>Zapisuje episode.json dla renderera (zrzuty z wymiarami, dźwięk wg ustawień).</summary>
    public async Task<string> WriteEpisodeAsync(StudioVideo v, string website, CancellationToken ct)
    {
        var state = await screens.StateAsync();
        var sizes = (state?.Screens ?? []).Where(s => File.Exists(Path.Combine(screens.ScreensDir, s.File)))
            .ToDictionary(s => s.File, s => (s.W, s.H));
        // RODO / Garmin: zrzut spoza dozwolonych nie trafi do filmu (telefon pokaże planszę)
        var allowed = StudioScreens.Usable(state, v.Garmin).Select(s => s.File).ToHashSet();
        foreach (var key in sizes.Keys.Where(k => !allowed.Contains(k)).ToList()) sizes.Remove(key);
        var sound = StudioMedia.SoundSection(await media.SoundOptionsAsync(), media.AvailableSounds(), v.Id, v.Music, StudioMedia.MoodFor(v), v.MusicVolume);
        var json = AdRules.EpisodeJson(v, v.Scenes.OrderBy(s => s.Order).ToList(), website, StudioScreens.Dir, sizes, sound, TipShots(v));
        Directory.CreateDirectory(Dir(v));
        await File.WriteAllTextAsync(Path.Combine(Dir(v), "episode.json"), json, ct);
        return json;
    }
}

// ── Zadania kolejki ──────────────────────────────────────────────────

/// <summary>„write”: scenariusz od AI (albo poprawka z uwagą) → ScriptReview.</summary>
public class WriteVideoJobHandler(IDbContextFactory<PortalDbContext> dbFactory, AdWriter writer, StudioNotifier notifier) : IStudioJobHandler
{
    public string Type => "write";

    public async Task HandleAsync(StudioJob job, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var v = await db.StudioVideos.Include(x => x.Scenes).FirstOrDefaultAsync(x => x.Id == job.VideoId, ct)
            ?? throw new StudioJobFatalException("Film został usunięty.");
        var previous = v.Scenes.Count > 0 && v.ReviewComment is not null ? ToDraft(v) : null;
        var existing = previous is null ? await ExistingAsync(db, v.Id, ct) : [];
        var draft = await writer.WriteAsync(v.Brief, v.Garmin, previous, v.ReviewComment, ct, existing);

        // Bez powtórek: za podobny do zrobionego → jedno ponowienie z konkretną uwagą (koszt tylko przy powtórce), potem ostrzeżenie.
        string? similar = null;
        if (previous is null && AdRules.MostSimilar(AdRules.Summary(draft), existing) is { Score: >= AdRules.SimilarThreshold } hit)
        {
            draft = await writer.WriteAsync(v.Brief, v.Garmin, null,
                $"Za podobny do filmu „{hit.Film.Title}” (hak: {hit.Film.Hook}). Zrób wyraźnie inny temat, hak i układ ujęć.", ct, existing);
            if (AdRules.MostSimilar(AdRules.Summary(draft), existing) is { Score: >= AdRules.SimilarThreshold } again)
                similar = $"#{again.Film.Id} „{again.Film.Title}” — {again.Score:P0}";
        }

        var old = v.Scenes.OrderBy(s => s.Order).ToList();
        db.StudioScenes.RemoveRange(v.Scenes);
        v.Scenes = draft.Scenes.Select((s, i) =>
        {
            // ten sam tekst w tym samym miejscu = głos zostaje
            var same = i < old.Count && old[i].Text.Trim() == s.Text.Trim() && !old[i].NeedsVoice &&
                AdRules.Pace(JsonNode.Parse(old[i].StoryJson) as JsonObject) == AdRules.Pace(s.Story);
            return new StudioScene
            {
                Order = i, Kind = s.Kind, Number = s.Number, Headline = s.Headline, Icon = s.Icon, Text = s.Text,
                StoryJson = s.Story.ToJsonString(R.Json), NeedsVoice = !same, SpeechText = same ? old[i].SpeechText : "",
            };
        }).ToList();
        v.Title = draft.Title;
        v.Description = draft.Description;
        v.TagsJson = JsonSerializer.Serialize(draft.Tags);
        v.HooksJson = JsonSerializer.Serialize(draft.Hooks);
        v.SourcesJson = JsonSerializer.Serialize(new[] { await writer.WebsiteAsync() });
        v.PinnedComment = draft.PinnedComment;
        v.Music ??= draft.Music; // własny wybór w filmie ma pierwszeństwo przed propozycją scenarzysty
        v.Similar = previous is null ? similar : v.Similar;
        v.ReviewComment = null;
        v.LastError = null;
        v.Status = StudioVideoStatus.ScriptReview;
        v.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        await notifier.NotifyAsync("Studio reklam: scenariusz czeka na akceptację", $"„{v.Title}” — przeczytaj i zaakceptuj albo poproś o poprawkę.", v.Id);
    }

    /// <summary>Ostatnie 30 reklam (bez poradników i odrzuconych) — do promptu i kontroli powtórek.</summary>
    public static async Task<List<AdRules.FilmSummary>> ExistingAsync(PortalDbContext db, int exceptId, CancellationToken ct)
    {
        var films = await db.StudioVideos.AsNoTracking().Include(x => x.Scenes)
            .Where(x => x.Id != exceptId && x.TipKey == null && x.Status != StudioVideoStatus.Rejected && x.Scenes.Any())
            .OrderByDescending(x => x.CreatedAt).Take(30).ToListAsync(ct);
        return films.Select(f => AdRules.Summary(f.Id, f.Title, f.Brief, f.Scenes.OrderBy(s => s.Order).Select(s => (s.Text, s.StoryJson)))).ToList();
    }

    public static AdRules.Draft ToDraft(StudioVideo v) => new()
    {
        Title = v.Title, Description = v.Description, PinnedComment = v.PinnedComment,
        Tags = StudioVideos.List(v.TagsJson), Hooks = StudioVideos.List(v.HooksJson),
        Scenes = v.Scenes.OrderBy(s => s.Order).Select(s => new AdRules.DraftScene
        {
            Kind = s.Kind, Number = s.Number, Headline = s.Headline, Icon = s.Icon, Text = s.Text, Story = AdRules.StoryOf(JsonNode.Parse(s.StoryJson)),
        }).ToList(),
    };
}

/// <summary>„voice”: tekst dla lektora (liczby słownie) + nagranie scen ze zmienionym tekstem → render.</summary>
public class VoiceJobHandler(IDbContextFactory<PortalDbContext> dbFactory, AdWriter writer, StudioMedia media, RendererClient renderer,
    StudioVideos videos, StudioJobs jobs, ILogger<VoiceJobHandler> logger) : IStudioJobHandler
{
    public string Type => "voice";

    public async Task HandleAsync(StudioJob job, CancellationToken ct)
    {
        if (await media.VoiceUnavailableAsync() is { } reason) throw new StudioJobFatalException(reason);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var v = await db.StudioVideos.Include(x => x.Scenes).FirstOrDefaultAsync(x => x.Id == job.VideoId, ct)
            ?? throw new StudioJobFatalException("Film został usunięty.");
        var scenes = v.Scenes.OrderBy(s => s.Order).ToList();
        if (scenes.Count == 0) throw new StudioJobFatalException("Film nie ma scen.");

        var missing = scenes.Where(s => string.IsNullOrWhiteSpace(s.SpeechText)).ToList();
        if (missing.Count > 0)
        {
            Dictionary<int, string> speech = [];
            try { speech = await writer.SpeechAsync(missing.Select(s => (s.Order, s.Text)).ToList(), ct); }
            catch (InvalidOperationException ex) { logger.LogWarning(ex, "Studio: tekst dla lektora bez AI — lektor przeczyta oryginał."); }
            foreach (var s in missing) s.SpeechText = speech.GetValueOrDefault(s.Order) ?? s.Text;
            await db.SaveChangesAsync(ct);
        }

        // Po zmianie liczby scen stare nagrania nie pasują do pozycji — nagrywamy wszystko.
        var all = !File.Exists(Path.Combine(DirOf(v), "timeline.json")) || TimelineCount(DirOf(v)) != scenes.Count;
        var voice = StudioMedia.RendererVoice(await media.VoiceAsync());
        await renderer.TtsAsync(v.Slug, voice, await media.CredentialsAsync(),
            scenes.Select((s, i) => new RendererClient.TtsScene(i, s.SpeechText, all || s.NeedsVoice, AdRules.Pace(JsonNode.Parse(s.StoryJson) as JsonObject))), ct);

        foreach (var s in scenes) s.NeedsVoice = false;
        v.Status = StudioVideoStatus.Rendering;
        v.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        await jobs.EnqueueAsync("render", v.Id);
    }

    private string DirOf(StudioVideo v) => videos.Dir(v);

    internal static int TimelineCount(string dir)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "timeline.json")));
            return doc.RootElement.TryGetProperty("audio", out var a) ? a.GetArrayLength() : -1;
        }
        catch (Exception ex) when (ex is IOException or JsonException) { return -1; }
    }
}

/// <summary>„render”: episode.json → video.mp4; potem kontrola klatek (jeśli włączona) albo od razu do akceptacji.</summary>
public class RenderJobHandler(IDbContextFactory<PortalDbContext> dbFactory, StudioVideos videos, AdWriter writer, RendererClient renderer,
    StudioMedia media, AiService ai, StudioJobs jobs, StudioNotifier notifier) : IStudioJobHandler
{
    public string Type => "render";

    public async Task HandleAsync(StudioJob job, CancellationToken ct)
    {
        var v = await videos.GetAsync(job.VideoId ?? 0) ?? throw new StudioJobFatalException("Film został usunięty.");
        await videos.WriteEpisodeAsync(v, await writer.WebsiteAsync(), ct);
        var r = await renderer.RenderAsync(v.Slug, ct);

        var qa = (await media.SoundOptionsAsync()).Qa && await ai.UnavailableReasonAsync() is null;
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var e = await db.StudioVideos.FirstAsync(x => x.Id == v.Id, ct);
        e.VideoSeconds = Math.Round(r.DurationSeconds, 1);
        e.RenderedAt = DateTime.UtcNow;
        e.VideoHost = r.Home ? StudioVideo.HostHome : "";
        // Nowy film powstał w domu — stara wersja z serwera tylko zajmowałaby miejsce (i zasłaniała nową).
        if (r.Home && File.Exists(videos.VideoFile(v))) File.Delete(videos.VideoFile(v));
        e.QaJson = null;
        e.Status = qa ? StudioVideoStatus.Rendering : StudioVideoStatus.VideoReview;
        e.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        if (qa) await jobs.EnqueueAsync("qa", v.Id);
        else await notifier.NotifyAsync("Studio reklam: film czeka na akceptację", $"„{v.Title}” ({r.DurationSeconds:0} s) — obejrzyj i zaakceptuj.", v.Id);
    }
}

/// <summary>„qa”: AI ogląda klatki kontrolne i zgłasza usterki. Błąd kontroli nie blokuje filmu.</summary>
public class QaJobHandler(IDbContextFactory<PortalDbContext> dbFactory, StudioVideos videos, AdWriter writer, RendererClient renderer,
    StudioNotifier notifier, ILogger<QaJobHandler> logger) : IStudioJobHandler
{
    public string Type => "qa";

    public async Task HandleAsync(StudioJob job, CancellationToken ct)
    {
        var v = await videos.GetAsync(job.VideoId ?? 0) ?? throw new StudioJobFatalException("Film został usunięty.");
        string qa;
        try
        {
            var stills = await renderer.StillsAsync(v.Slug, ct);
            var episode = await File.ReadAllTextAsync(Path.Combine(videos.Dir(v), "episode.json"), ct);
            qa = await writer.ReviewFramesAsync(episode, stills.Stills, ct);
        }
        catch (Exception ex) when (ex is RendererException or InvalidOperationException or JsonException or IOException)
        {
            logger.LogWarning(ex, "Studio: kontrola klatek pominięta.");
            qa = JsonSerializer.Serialize(new { ok = true, summary = $"Kontrola klatek się nie udała ({ex.Message}) — obejrzyj film sam.", issues = Array.Empty<object>() });
        }
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var e = await db.StudioVideos.FirstAsync(x => x.Id == v.Id, ct);
        e.QaJson = qa;
        e.Status = StudioVideoStatus.VideoReview;
        e.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        await notifier.NotifyAsync("Studio reklam: film czeka na akceptację", $"„{v.Title}” ({v.VideoSeconds:0} s) — obejrzyj i zaakceptuj.", v.Id);
    }
}
