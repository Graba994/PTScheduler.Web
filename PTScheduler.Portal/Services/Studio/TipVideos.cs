using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using PTScheduler.Portal.Data;
using PTScheduler.Portal.Entities;
using R = PTScheduler.Portal.Services.Studio.StudioRules;

namespace PTScheduler.Portal.Services.Studio;

/// <summary>
/// Katalog poradników „jak to zrobić w Hantly” (Services/Studio/Tips.json, wbudowany w Portal).
/// Każdy krok to strona, przycisk (selektor dla robota) i to, co mówi lektor. Robot: studio/server/tips.mjs.
/// </summary>
public static class TipCatalog
{
    public sealed class Step
    {
        [JsonPropertyName("path")] public string? Path { get; set; }
        [JsonPropertyName("target")] public string? Target { get; set; }
        [JsonPropertyName("action")] public string? Action { get; set; }
        [JsonPropertyName("value")] public string? Value { get; set; }
        /// <summary>false = robot tylko pokazuje dotyk, nie klika (nic nie zapisujemy na koncie demo).</summary>
        [JsonPropertyName("go")] public bool? Go { get; set; }
        [JsonPropertyName("wait")] public int? Wait { get; set; }
        [JsonPropertyName("caption")] public string Caption { get; set; } = "";
        [JsonPropertyName("say")] public string Say { get; set; } = "";
    }

    public sealed class Tip
    {
        [JsonPropertyName("key")] public string Key { get; set; } = "";
        [JsonPropertyName("category")] public string Category { get; set; } = "";
        /// <summary>trainer | owner | client — czyimi oczami robot przechodzi kroki.</summary>
        [JsonPropertyName("as")] public string As { get; set; } = "trainer";
        [JsonPropertyName("title")] public string Title { get; set; } = "";
        [JsonPropertyName("hook")] public string Hook { get; set; } = "";
        [JsonPropertyName("steps")] public List<Step> Steps { get; set; } = [];
        [JsonPropertyName("done")] public string Done { get; set; } = "";
        [JsonPropertyName("doneLine")] public string DoneLine { get; set; } = "";
        /// <summary>Numer w serii („Poradnik #7”) — kolejność w katalogu.</summary>
        [JsonIgnore] public int Number { get; set; }
    }

    private sealed class File
    {
        [JsonPropertyName("tips")] public List<Tip> Tips { get; set; } = [];
    }

    private static readonly Lazy<IReadOnlyList<Tip>> Loaded = new(Load);

    public static IReadOnlyList<Tip> All => Loaded.Value;

    public static Tip? Find(string? key) => All.FirstOrDefault(t => t.Key == key);

    private static IReadOnlyList<Tip> Load()
    {
        using var stream = typeof(TipCatalog).Assembly.GetManifestResourceStream("Studio.Tips.json")
            ?? throw new InvalidOperationException("Brak katalogu poradników (Studio.Tips.json).");
        var tips = JsonSerializer.Deserialize<File>(stream)?.Tips ?? [];
        for (var i = 0; i < tips.Count; i++) tips[i].Number = i + 1;
        return tips;
    }

    /// <summary>Rola dla robota: właściciel wchodzi jak trener (inny link), klient — widokiem klienta.</summary>
    public static string RobotRole(Tip t) => t.As == "client" ? "client" : "trainer";

    public static string RoleLabel(Tip t) => t.As switch
    {
        "client" => "aplikacja klienta",
        "owner" => "ustawienia studia",
        _ => "widok trenera",
    };

    /// <summary>„1 krok”, „3 kroki”, „5 kroków”.</summary>
    public static string Steps(int n) => n == 1 ? "1 krok" : n % 10 is >= 2 and <= 4 && n % 100 is < 12 or > 14 ? $"{n} kroki" : $"{n} kroków";

    public static string StripStars(string s) => s.Replace("*", "");

    /// <summary>Kroki dla robota (tylko to, czego potrzebuje — bez tekstów lektora).</summary>
    public static IEnumerable<object> RobotSteps(Tip t) => t.Steps.Select(s => new
    {
        path = s.Path, target = s.Target, action = s.Action, value = s.Value, go = s.Go, wait = s.Wait,
    });

    /// <summary>Sceny filmu: otwarcie, po jednej scenie na krok (zrzut wpisze zadanie „tipshots”), finał.</summary>
    public static List<StudioScene> Scenes(Tip t)
    {
        var scenes = new List<StudioScene>
        {
            Scene(0, "hook", null, "Poradnik", "💡", t.Hook, new JsonObject
            {
                ["template"] = "tip-intro", ["number"] = t.Number, ["title"] = t.Title,
                ["line"] = $"{Steps(t.Steps.Count)} · {RoleLabel(t)}", ["mood"] = "hello",
            }),
        };
        for (var i = 0; i < t.Steps.Count; i++)
        {
            var s = t.Steps[i];
            scenes.Add(Scene(i + 1, "fact", i + 1, AdRules.Cut(StripStars(s.Caption), 22), "👆", s.Say, new JsonObject
            {
                ["template"] = "tip-step", ["shot"] = $"tip-{i + 1}.png", ["box"] = null,
                ["step"] = i + 1, ["total"] = t.Steps.Count, ["caption"] = s.Caption,
            }));
        }
        scenes.Add(Scene(t.Steps.Count + 1, "outro", null, "Gotowe", "✅", t.Done, new JsonObject
        {
            ["template"] = "tip-done", ["headline"] = t.Done, ["line"] = t.DoneLine, ["mood"] = "celebrate",
        }));
        return scenes;
    }

    private static StudioScene Scene(int order, string kind, int? number, string headline, string icon, string text, JsonObject story) => new()
    {
        Order = order, Kind = kind, Number = number, Headline = headline, Icon = icon, Text = text.Trim(),
        StoryJson = story.ToJsonString(R.Json), NeedsVoice = true,
    };

    public static List<string> Tags(Tip t) =>
        ["hantly", "poradnik", t.As == "client" ? "trening" : "trenerpersonalny", "fitness", "aplikacjadlatrenera"];

    public static string Description(Tip t, string website) =>
        $"{t.Hook} {StripStars(t.DoneLine)}.\n\nPoradnik #{t.Number}: {t.Title} — wszystko w aplikacji Hantly. {website}".Trim();
}

/// <summary>
/// Poradniki wideo (ok. 30 s): film z katalogu → zadanie „tipshots” (robot zbiera prawdziwe kroki z konta demo)
/// → akceptacja tekstu → głos → render. Dalej jak każdy film ze Studia.
/// </summary>
public class TipVideos(
    IDbContextFactory<PortalDbContext> dbFactory,
    StudioService studio,
    StudioJobs jobs,
    AdWriter writer)
{
    public const string JobType = "tipshots";

    /// <summary>Ostatni film z każdego poradnika (do karty w Studiu).</summary>
    public async Task<Dictionary<string, StudioVideo>> MadeAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var list = await db.StudioVideos.AsNoTracking().Where(v => v.TipKey != null).OrderByDescending(v => v.Id).ToListAsync();
        return list.GroupBy(v => v.TipKey!).ToDictionary(g => g.Key, g => g.First());
    }

    public async Task<(int VideoId, string? Error)> CreateAsync(string key)
    {
        if (TipCatalog.Find(key) is not { } tip) return (0, "Nie ma takiego poradnika.");
        var website = await writer.WebsiteAsync();
        var (promotionId, error) = await studio.CreateAsync(StudioKind.Video, $"Poradnik #{tip.Number}: {tip.Title}", garmin: false, manual: true);
        if (error is not null) return (0, error);
        await using var db = await dbFactory.CreateDbContextAsync();
        var v = new StudioVideo
        {
            PromotionId = promotionId, Slug = AdRules.NewSlug(DateTime.UtcNow), Brief = $"Poradnik #{tip.Number}: {tip.Title}",
            Manual = true, TipKey = tip.Key, Status = StudioVideoStatus.Writing,
            Title = AdRules.Cut($"Poradnik #{tip.Number}: {tip.Title}", 100),
            Description = TipCatalog.Description(tip, website),
            TagsJson = JsonSerializer.Serialize(TipCatalog.Tags(tip)),
            SourcesJson = JsonSerializer.Serialize(new[] { website }),
            PinnedComment = "Jaki poradnik nagrać następny? Napisz w komentarzu 👇",
            Scenes = TipCatalog.Scenes(tip),
        };
        db.StudioVideos.Add(v);
        await db.SaveChangesAsync();
        await jobs.EnqueueAsync(JobType, v.Id);
        return (v.Id, null);
    }

    /// <summary>Nowe zrzuty kroków (np. po zmianie wyglądu aplikacji) — teksty zostają.</summary>
    public async Task<string?> RecaptureAsync(int id)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var v = await db.StudioVideos.FirstOrDefaultAsync(x => x.Id == id);
        if (v?.TipKey is null) return "To nie jest poradnik.";
        if (v.Status is StudioVideoStatus.Writing or StudioVideoStatus.Voicing or StudioVideoStatus.Rendering) return "Poczekaj, aż skończy się bieżący etap.";
        v.Status = StudioVideoStatus.Writing;
        v.LastError = null;
        v.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await jobs.EnqueueAsync(JobType, id);
        return null;
    }

    /// <summary>Szerokość i wysokość z nagłówka PNG (IHDR); null = to nie PNG.</summary>
    public static (int W, int H)? PngSize(string path)
    {
        try
        {
            using var f = System.IO.File.OpenRead(path);
            var head = new byte[24];
            if (f.Read(head, 0, 24) < 24 || head[0] != 0x89 || head[1] != (byte)'P' || head[12] != (byte)'I' || head[13] != (byte)'H') return null;
            return (System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(head.AsSpan(16)), System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(head.AsSpan(20)));
        }
        catch (IOException) { return null; }
    }
}

/// <summary>„tipshots”: robot przechodzi kroki poradnika na koncie demo; położenie przycisków trafia do scen → akceptacja tekstu.</summary>
public class TipShotsJobHandler(
    IDbContextFactory<PortalDbContext> dbFactory,
    StudioScreens screens,
    RendererClient renderer,
    StudioNotifier notifier,
    ILogger<TipShotsJobHandler> logger) : IStudioJobHandler
{
    public string Type => TipVideos.JobType;

    public async Task HandleAsync(StudioJob job, CancellationToken ct)
    {
        StudioVideo v;
        await using (var db = await dbFactory.CreateDbContextAsync(ct))
            v = await db.StudioVideos.AsNoTracking().FirstOrDefaultAsync(x => x.Id == job.VideoId, ct) ?? throw new StudioJobFatalException("Film został usunięty.");
        var tip = TipCatalog.Find(v.TipKey) ?? throw new StudioJobFatalException($"Nie ma poradnika „{v.TipKey}” w katalogu.");

        var health = await renderer.HealthAsync(ct) ?? throw new RendererException("Renderer nie odpowiada — sprawdź Panel → Aktualizacje → Renderer filmów.");
        if (health.Busy is { Length: > 0 } || health.Queued > 0)
            throw new InvalidOperationException($"Renderer pracuje ({health.Busy ?? "kolejka"}) — link wejścia wygasłby w kolejce, spróbuję za chwilę.");

        var access = await screens.DemoAccessAsync();
        // Link ważny 2 minuty — wydany tuż przed wejściem. Właściciel: ustawienia studia (zwykłe wejście administratora).
        var target = tip.As switch { "client" => "demo-client", "owner" => "owner", _ => "demo-trainer" };
        var token = TenantSso.CreateToken(access.Tenant.Slug, "studio", target, access.Secret, DateTimeOffset.UtcNow);
        var entry = tip.As == "owner" ? TenantSso.Url(access.PublicBase, token) : TenantSso.DemoUrl(access.PublicBase, token);
        if (tip.As == "owner")
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            db.TenantEvents.Add(new TenantEvent { TenantId = access.Tenant.Id, EventType = TenantEventTypes.AdminSso, Detail = $"Studio reklam — poradnik „{tip.Title}” (konto demo)" });
            await db.SaveChangesAsync(ct);
        }

        var r = await renderer.TipAsync(v.Slug, TipCatalog.RobotRole(tip), entry, access.HideEmails, TipCatalog.RobotSteps(tip), ct);
        if (r.Shots.Count != tip.Steps.Count)
            throw new InvalidOperationException($"Robot zrobił {r.Shots.Count} z {tip.Steps.Count} zrzutów.");

        await using (var db = await dbFactory.CreateDbContextAsync(ct))
        {
            var e = await db.StudioVideos.Include(x => x.Scenes).FirstAsync(x => x.Id == v.Id, ct);
            foreach (var s in e.Scenes)
            {
                var story = AdRules.StoryOf(JsonNode.Parse(s.StoryJson));
                if (AdRules.Template(story) != "tip-step") continue;
                var shot = r.Shots.FirstOrDefault(x => x.File == AdRules.Str(story["shot"]));
                story["box"] = shot?.Box is { } b ? new JsonObject { ["x"] = b.X, ["y"] = b.Y, ["w"] = b.W, ["h"] = b.H } : null;
                s.StoryJson = story.ToJsonString(R.Json);
            }
            e.Status = StudioVideoStatus.ScriptReview;
            e.LastError = null;
            e.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
        }
        logger.LogInformation("Studio: poradnik {Key} — {Count} kroków z konta demo.", tip.Key, r.Shots.Count);
        await notifier.NotifyAsync("Studio reklam: poradnik czeka na akceptację", $"„{v.Title}” — kroki z konta demo gotowe. Przejrzyj tekst i zaakceptuj.", v.Id);
    }
}
