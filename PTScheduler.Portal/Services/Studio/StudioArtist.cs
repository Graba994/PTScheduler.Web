using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PTScheduler.Portal.Data;
using PTScheduler.Portal.Entities;
using PTScheduler.Portal.Services.Social;
using C = PTScheduler.Portal.Services.Studio.CrewRules;
using R = PTScheduler.Portal.Services.Studio.StudioRules;

namespace PTScheduler.Portal.Services.Studio;

/// <summary>
/// Grafik ekipy filmowej: po gotowym scenariuszu ustala jeden styl i jedną postać na cały film, wybiera sceny na ilustrację (najwyżej
/// <see cref="AdRules.MaxArtScenes"/>), maluje je — następne na wzór pierwszej — i pokazuje reżyserowi, który może każdą odesłać raz do poprawki.
/// Obrazki są gotowe przed akceptacją scenariusza. Prawdziwych ekranów aplikacji Grafik nie rusza. Malowanie samo w sobie: <see cref="StudioArt"/>.
/// </summary>
public class StudioArtist(IDbContextFactory<PortalDbContext> dbFactory, StudioCrew crew, StudioArt art, StudioVideos videos, ILogger<StudioArtist> logger)
{
    /// <summary>Ujęcia, które Grafik może zamienić w ilustrację: sama typografia i dymek maskotki. Ekrany, porównania i finał zostają.</summary>
    private static readonly string[] Convertible = ["ad-kinetic", "ad-mascot"];

    private static List<(int Order, JsonObject Story)> Shots(IReadOnlyList<AdRules.DraftScene> scenes) =>
        [.. scenes.Select((s, i) => (i, s.Story)).Where(x => StudioArt.FileFor(x.i, x.Story) is not null).Select(x => (x.i, x.Story))];

    /// <summary>Dalszy ciąg narady: plan obrazu → malowanie → ocena reżysera → poprawki. Błąd nie zatrzymuje filmu (brakujące obrazki dorobi render).</summary>
    public async Task IllustrateAsync(string dir, AdRules.Draft draft, Func<C.Minutes, Task> save, CancellationToken ct)
    {
        if (draft.Crew is not { } minutes || !(await crew.OptionsAsync()).Paint) return;
        var m = await crew.ResumeAsync(minutes, save);
        try
        {
            if (await art.UnavailableAsync() is { } reason) { Note(m, $"Grafik nie malował: {reason}"); return; }
            await PlanAsync(m, draft, ct);
            var shots = Shots(draft.Scenes);
            if (shots.Count == 0) return;
            await PaintAllAsync(m, dir, shots, ct);
            await ReviewAsync(m, dir, draft, shots, ct);
            StudioArt.Clean(dir, shots);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Studio: Grafik przerwał pracę.");
            Note(m, "Grafik nie skończył obrazków — brakujące powstaną przy składaniu filmu.");
        }
        finally { await StudioCrew.CloseAsync(m); }
    }

    private static void Note(StudioCrew.Meeting m, string text) => m.Minutes.Note = m.Minutes.Note is { Length: > 0 } old && old != text ? $"{old} {text}" : text;

    // ── Plan ─────────────────────────────────────────────────────────

    private async Task PlanAsync(StudioCrew.Meeting m, AdRules.Draft draft, CancellationToken ct)
    {
        var free = AdRules.MaxArtScenes - Shots(draft.Scenes).Count;
        var candidates = draft.Scenes.Select((s, i) => (Scene: s, Index: i)).Where(x => x.Index < draft.Scenes.Count - 1
            && (AdRules.Template(x.Scene.Story) == StudioArt.Template || free > 0 && Headline(x.Scene) is not null)).ToList();
        if (candidates.Count == 0) return;

        await StudioCrew.ThinkAsync(m, "Plan obrazu", C.Artist);
        var list = string.Join("\n", draft.Scenes.Select((s, i) => $"[{i}] {AdRules.Template(s.Story)}{(candidates.Any(c => c.Index == i) ? " — MOŻESZ TU MALOWAĆ" : "")} | lektor: {s.Text}"
            + (AdRules.Str(s.Story["art"]) is { Length: > 0 } a ? $" | opis scenarzysty: {a}{(StudioArt.Mascot(s.Story) ? " (z Hantelkiem)" : "")}" : "")));
        var answer = await crew.AskAsync(m, C.Artist, StudioCrew.System(C.Artist, $$"""
            Scenariusz jest gotowy. Zaplanuj ilustracje: pełnoekranowe obrazy w pionie 9:16, na które wejdzie krótki nagłówek i napisy.
            - Maluj tylko w scenach oznaczonych „MOŻESZ TU MALOWAĆ”, najwyżej {{AdRules.MaxArtScenes}} w filmie. Sceny ad-scene już czekają na obraz; inną weź tylko, gdy obraz powie więcej niż typografia.
            - „look”: PO ANGIELSKU, 2–4 zdania wspólne dla całego filmu — jedna powracająca postać (płeć, wiek, włosy, strój, sylwetka), miejsce, światło, paleta. To dzięki temu widz pozna ją w każdej scenie.
            - „art”: PO ANGIELSKU, 1–2 zdania: co dokładnie widać w tej scenie, emocja, kadr. Obraz ma dopowiadać słowa lektora, nie powtarzać ich dosłownie.
            - Bez napisów, liter i logo. Bez ekranów aplikacji — telefon może być odwrócony albo świecić na twarz.
            - „hantelek”: true, gdy bohaterem obrazu jest maskotka.
            W „say” powiedz ekipie po polsku, jaki masz pomysł na obraz. Odpowiedź:
            {"say":"…","look":"…","scenes":[{"index":0,"art":"…","hantelek":false}]}
            """), $"Film „{draft.Title}”.\n{list}", 4000, ct);
        if (C.ParseArtPlan(answer.Text) is not { } plan) { m.Minutes.Thinking.Remove(C.Artist); return; }

        foreach (var shot in plan.Shots.Where(s => candidates.Any(c => c.Index == s.Scene)).OrderByDescending(s => AdRules.Template(draft.Scenes[s.Scene].Story) == StudioArt.Template))
        {
            var scene = draft.Scenes[shot.Scene];
            if (AdRules.Template(scene.Story) != StudioArt.Template)
            {
                if (free-- <= 0 || Headline(scene) is not { } headline) continue;
                var mood = AdRules.Str(scene.Story["mood"]);
                scene.Story = new JsonObject { ["template"] = StudioArt.Template, ["headline"] = headline, ["align"] = "bottom", ["mood"] = mood.Length > 0 ? mood : "happy" };
            }
            scene.Story["art"] = shot.Art;
            scene.Story["hantelek"] = shot.Mascot;
        }
        if (plan.Look.Length > 0) foreach (var s in draft.Scenes.Where(s => AdRules.Template(s.Story) == StudioArt.Template)) s.Story["look"] = plan.Look;
        await StudioCrew.SayAsync(m, C.Artist, plan.Say.Length > 0 ? plan.Say : "Mam plan na obraz, biorę się do malowania.", answer);
    }

    /// <summary>Nagłówek ilustracji z tekstu, który już przeszedł korektę — Grafik nie pisze niczego dla widza. Null: sceny nie da się zamienić.</summary>
    private static string? Headline(AdRules.DraftScene s)
    {
        if (!Convertible.Contains(AdRules.Template(s.Story))) return null;
        var text = AdRules.Template(s.Story) == "ad-mascot" ? AdRules.Str(s.Story["bubble"])
            : string.Join(" ", (s.Story["lines"] as JsonArray ?? []).Select(AdRules.Str).Where(l => l.Length > 0));
        return text.Trim() is { Length: > 0 and <= 44 } t ? t : null;
    }

    // ── Malowanie ────────────────────────────────────────────────────

    private async Task PaintAllAsync(StudioCrew.Meeting m, string dir, List<(int Order, JsonObject Story)> shots, CancellationToken ct)
    {
        // Najpierw obrazek z człowiekiem: z niego następne biorą postać i światło.
        var first = true;
        foreach (var (order, story) in shots.OrderBy(s => StudioArt.Mascot(s.Story)).ThenBy(s => s.Order))
        {
            var say = first && shots.Count > 1 ? $"Scena {order + 1}. Z tego obrazka biorę postać i światło do następnych." : $"Scena {order + 1} namalowana.";
            if (!await PaintAsync(m, dir, shots, order, story, "Malowanie", say, ct)) continue;
            first = false;
        }
    }

    private async Task<bool> PaintAsync(StudioCrew.Meeting m, string dir, List<(int Order, JsonObject Story)> shots, int order, JsonObject story, string phase, string say, CancellationToken ct)
    {
        if (m.OverBudget)
        {
            const string stop = "Narada doszła do limitu kosztu — brakujące obrazki powstaną przy składaniu filmu.";
            if (m.Minutes.Note?.Contains(stop, StringComparison.Ordinal) != true) Note(m, stop);
            return false;
        }
        await StudioCrew.ThinkAsync(m, phase, C.Artist);
        var p = await art.PaintAsync(dir, order, story, StudioArt.KeyFrame(dir, shots, order), ct);
        m.Pay(p.CostUsd);
        if (p.File is null)
        {
            Note(m, $"Scena {order + 1} jest bez obrazka: {p.Error}");
            m.Minutes.Thinking.Remove(C.Artist);
            return false;
        }
        await StudioCrew.SayAsync(m, C.Artist, say, new(null, p.Model, p.CostUsd, null), image: p.File);
        return true;
    }

    // ── Ocena reżysera ───────────────────────────────────────────────

    private async Task ReviewAsync(StudioCrew.Meeting m, string dir, AdRules.Draft draft, List<(int Order, JsonObject Story)> shots, CancellationToken ct)
    {
        var painted = shots.Where(s => File.Exists(Path.Combine(dir, StudioArt.FileFor(s.Order, s.Story)!))).ToList();
        if (painted.Count == 0 || m.OverBudget) return;
        await StudioCrew.ThinkAsync(m, "Oglądamy obrazki", C.Director);
        var images = new List<string>();
        foreach (var (order, story) in painted)
            images.Add(Convert.ToBase64String(StudioArt.Small(await File.ReadAllBytesAsync(Path.Combine(dir, StudioArt.FileFor(order, story)!), ct), 960)));
        var answer = await crew.AskAsync(m, C.Director, StudioCrew.System(C.Director, """
            Grafik pokazuje ilustracje do filmu. Obejrzyj każdą i odeślij do poprawki tylko to, co widz zauważy:
            zdeformowane dłonie, twarze albo sprzęt; litery, napisy lub logo na obrazie; ekran aplikacji; inna osoba albo inny strój niż na pozostałych obrazkach (ma to być ta sama postać);
            Hantelek niepodobny do siebie (fioletowy hantelek z buzią, miętowa opaska, ciemne talerze po bokach); obraz nie na temat sceny; brak spokojnego miejsca na nagłówek i napisy.
            Kwestie gustu zostaw. „problem” po polsku (widzi go właściciel), „fix” PO ANGIELSKU, konkretnie dla modelu obrazów. Odpowiedź:
            {"say":"…","images":[{"scene":1,"ok":true,"problem":"","fix":""}]}
            """), "Obrazy w kolejności:\n" + string.Join("\n", painted.Select((p, i) =>
                $"{i + 1}. scena {p.Order + 1} | lektor: {draft.Scenes[p.Order].Text} | miało być: {AdRules.Str(p.Story["art"])}{(StudioArt.Mascot(p.Story) ? " (z Hantelkiem)" : "")}")), 4000, ct, imagesJpegBase64: images);
        if (answer.Text is null)
        {
            m.Minutes.Thinking.Remove(C.Director);
            if (!m.OverBudget) Note(m, "Reżyser nie obejrzał obrazków (jego model nie odpowiedział albo nie widzi obrazów) — zerknij na nie uważniej.");
            return;
        }
        // sceny w odpowiedzi są numerowane tak jak dla człowieka, od 1
        var bad = C.ParseArtReview(answer.Text).Where(v => !v.Ok && painted.Any(p => p.Order == v.Scene - 1)).ToList();
        var say = C.Say(answer.Text);
        await StudioCrew.SayAsync(m, C.Director, say.Length > 0 ? say : bad.Count == 0 ? "Obrazki są dobre." : "Kilka rzeczy do poprawki.", answer,
            fixes: [.. bad.Select(b => $"scena {b.Scene}: {(b.Problem.Length > 0 ? b.Problem : "do poprawki")}")]);
        foreach (var b in bad)
        {
            var (order, story) = painted.First(p => p.Order == b.Scene - 1);
            StudioArt.Again(story, b.Fix.Length > 0 ? b.Fix : b.Problem);
            if (!await PaintAsync(m, dir, shots, order, story, "Poprawki", $"Scena {b.Scene} jeszcze raz, z uwagą reżysera.", ct)) StudioArt.Undo(story);
        }
    }

    // ── Prośby właściciela ───────────────────────────────────────────

    /// <summary>„Inny obrazek”: nowe podejście (z uwagą albo bez) w kolejce; poprzedni obrazek zostaje do cofnięcia.</summary>
    public async Task<string?> RepaintAsync(int videoId, int sceneId, string? note)
    {
        if (await art.UnavailableAsync() is { } reason) return reason;
        return await ChangeAsync(videoId, sceneId, (v, order, story) =>
        {
            if (StudioArt.FileFor(order, story) is not { } file) return "Ta scena nie ma opisu obrazka.";
            var fix = DmService.Scrub((note ?? "").Trim());
            if (File.Exists(Path.Combine(videos.Dir(v), file))) StudioArt.Again(story, fix);
            else { if (fix.Length > 0) StudioArt.SetFix(story, fix); story.Remove("artError"); }
            return null;
        }) is { } error ? error : await Enqueue();

        async Task<string?> Enqueue() { await StudioJobs.EnqueueAsync(dbFactory, ArtJobHandler.JobType, videoId); return null; }
    }

    /// <summary>„Wróć do poprzedniego”: zamienia bieżący obrazek z poprzednim, bez malowania.</summary>
    public Task<string?> UndoAsync(int videoId, int sceneId) => ChangeAsync(videoId, sceneId, (v, order, story) =>
        StudioArt.PreviousFile(order, story) is { } file && File.Exists(Path.Combine(videos.Dir(v), file)) && StudioArt.Undo(story) ? null : "Nie ma już poprzedniego obrazka.");

    private async Task<string?> ChangeAsync(int videoId, int sceneId, Func<StudioVideo, int, JsonObject, string?> change)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var v = await db.StudioVideos.Include(x => x.Scenes).FirstOrDefaultAsync(x => x.Id == videoId);
        if (v?.Scenes.FirstOrDefault(s => s.Id == sceneId) is not { } scene) return "Nie ma takiej sceny — odśwież stronę.";
        if (v.Status is StudioVideoStatus.Writing or StudioVideoStatus.Voicing or StudioVideoStatus.Rendering) return "Poczekaj, aż skończy się bieżący etap.";
        var story = AdRules.StoryOf(JsonNode.Parse(scene.StoryJson));
        if (change(v, scene.Order, story) is { } error) return error;
        scene.StoryJson = story.ToJsonString(R.Json);
        await db.SaveChangesAsync();
        return null;
    }
}

/// <summary>„art”: maluje brakujące obrazki filmu na prośbę właściciela. Niepowodzenie nie psuje filmu — wraca poprzedni obrazek i powód.</summary>
public class ArtJobHandler(IDbContextFactory<PortalDbContext> dbFactory, StudioVideos videos, StudioArt art) : IStudioJobHandler
{
    public const string JobType = "art";
    public string Type => JobType;

    public async Task HandleAsync(StudioJob job, CancellationToken ct)
    {
        var tried = new HashSet<string>();
        while (!ct.IsCancellationRequested)
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var v = await db.StudioVideos.Include(x => x.Scenes).FirstOrDefaultAsync(x => x.Id == job.VideoId, ct) ?? throw new StudioJobFatalException("Film został usunięty.");
            var dir = videos.Dir(v);
            var shots = v.Scenes.OrderBy(s => s.Order).Select(s => (Scene: s, Story: AdRules.StoryOf(JsonNode.Parse(s.StoryJson)))).ToList();
            var all = shots.Select(s => (s.Scene.Order, s.Story)).ToList();
            // lista czytana od nowa po każdym obrazku — w tym czasie mogła dojść prośba o kolejny
            var next = shots.FirstOrDefault(s => StudioArt.FileFor(s.Scene.Order, s.Story) is { } f && !File.Exists(Path.Combine(dir, f)) && tried.Add(f));
            if (next.Scene is null) { StudioArt.Clean(dir, all); return; }

            var asked = next.Scene.StoryJson;
            string? error;
            try { error = (await art.PaintAsync(dir, next.Scene.Order, next.Story, StudioArt.KeyFrame(dir, all, next.Scene.Order), ct)).Error; }
            catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException) { error = ex.Message; }
            if (error is null) continue;

            await db.Entry(next.Scene).ReloadAsync(ct);
            if (next.Scene.StoryJson != asked) continue; // w międzyczasie zmieniona — zajmie się nią następny obrót
            if (StudioArt.PreviousFile(next.Scene.Order, next.Story) is { } back && File.Exists(Path.Combine(dir, back))) StudioArt.Undo(next.Story);
            next.Story["artError"] = AdRules.Cut(error, 300);
            next.Scene.StoryJson = next.Story.ToJsonString(R.Json);
            await db.SaveChangesAsync(ct);
        }
    }
}
