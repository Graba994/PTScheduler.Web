using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PTScheduler.Portal.Data;
using PTScheduler.Portal.Entities;
using PTScheduler.Portal.Services;
using PTScheduler.Portal.Services.Studio;
using Xunit;
using C = PTScheduler.Portal.Services.Studio.CrewRules;
using K = PTScheduler.Portal.Services.SiteSettingsService.Keys;

namespace PTScheduler.Tests;

/// <summary>Grafik w ekipie: jeden styl na film, ocena reżysera, limit kosztu, „Inny obrazek” i cofnięcie, bez ruszania prawdziwych ekranów.</summary>
public sealed class StudioArtistTests : IDisposable
{
    private readonly string _data = Path.Combine(Path.GetTempPath(), "studio-art-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { if (Directory.Exists(_data)) Directory.Delete(_data, recursive: true); }

    private const string Png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==";

    /// <summary>Udawany OpenRouter: teksty wg promptu systemowego, obrazki zawsze ten sam piksel (chyba że mają się nie udać).</summary>
    private sealed class Router(Func<string, string, object?> answer, decimal paintCost) : HttpMessageHandler, IHttpClientFactory
    {
        public List<(string Prompt, int References)> Paintings { get; } = [];
        public List<(string System, string User, int Images)> Asked { get; } = [];
        public bool PaintFails { get; set; }
        public HttpClient CreateClient(string name) => new(this, false);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct)).RootElement;
            static (string Text, int Images) Read(JsonElement content) => content.ValueKind == JsonValueKind.String ? (content.GetString()!, 0)
                : (content.EnumerateArray().First(p => p.GetProperty("type").GetString() == "text").GetProperty("text").GetString()!, content.EnumerateArray().Count(p => p.GetProperty("type").GetString() == "image_url"));
            var messages = body.GetProperty("messages");
            object message;
            decimal cost = 0.01m;
            if (body.TryGetProperty("modalities", out _))
            {
                Paintings.Add(Read(messages[0].GetProperty("content")));
                if (PaintFails) return new(HttpStatusCode.PaymentRequired) { Content = new StringContent("{\"error\":{\"message\":\"brak środków\"}}") };
                cost = paintCost;
                message = new { content = "", images = new[] { new { image_url = new { url = "data:image/png;base64," + Png } } } };
            }
            else
            {
                var (user, images) = Read(messages[1].GetProperty("content"));
                Asked.Add((messages[0].GetProperty("content").GetString()!, user, images));
                message = new { content = answer(Asked[^1].System, user) is { } a ? JsonSerializer.Serialize(a) : "" };
            }
            return new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new { choices = new[] { new { message } }, usage = new { cost, prompt_tokens = 1, completion_tokens = 1 } }), Encoding.UTF8, "application/json") };
        }
    }

    private async Task<(IServiceProvider Services, Router Router)> Build(Func<string, string, object?> answer, decimal paintCost = 0.1m, Dictionary<string, string>? settings = null)
    {
        var router = new Router(answer, paintCost);
        var name = Guid.NewGuid().ToString();
        var services = new ServiceCollection();
        services.AddDbContextFactory<PortalDbContext>(o => o.UseInMemoryDatabase(name));
        services.AddLogging();
        services.AddSingleton<Microsoft.AspNetCore.DataProtection.IDataProtectionProvider>(new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider());
        services.AddSingleton<IHttpClientFactory>(router);
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Studio:DataDir"] = _data }).Build());
        services.AddScoped<SiteSettingsService>();
        services.AddScoped<EmailService>();
        services.AddScoped<AiService>();
        services.AddScoped(_ => (InstagramService)null!); // nieużywane przy obrazkach
        services.AddScoped(_ => (TenantService)null!);
        services.AddScoped(_ => (TenantDemoService)null!);
        services.AddScoped(_ => (PublicDemoService)null!);
        services.AddStudioReklam(backgroundServices: false);
        var sp = services.BuildServiceProvider().CreateScope().ServiceProvider;
        await sp.GetRequiredService<SiteSettingsService>().SetManyAsync(new Dictionary<string, string>(settings ?? []) { [K.AiEnabled] = "true", [K.AiModel] = "test/baza", [K.BrandImageModel] = "test/pedzel" });
        await sp.GetRequiredService<AiService>().SetApiKeyAsync("klucz-testowy");
        return (sp, router);
    }

    private static AdRules.DraftScene Scene(string template, Action<JsonObject>? more = null)
    {
        var story = new JsonObject { ["template"] = template };
        more?.Invoke(story);
        return new() { Text = "Lektor mówi coś konkretnego.", Headline = "Etykieta", Story = story };
    }

    /// <summary>0 — typografia, 1 — ekran aplikacji, 2 — ilustracja od scenarzysty, 3 — dymek Hantelka, 4 — finał.</summary>
    private static AdRules.Draft Film() => new()
    {
        Title = "Czwarta wolna", Crew = new C.Minutes { Remarks = [new(C.Writer, "Scenariusz", "Gotowe.", null, [], "a/b", 0.2m)] },
        Scenes =
        [
            Scene("ad-kinetic", s => s["lines"] = new JsonArray("Klient *odwołał.*", "Znowu.")),
            Scene("ad-screen", s => s["screen"] = "grafik.png"),
            Scene("ad-scene", s => { s["art"] = "A trainer alone in an empty gym"; s["headline"] = "Pusta *sala*"; }),
            Scene("ad-mascot", s => s["bubble"] = "Spokojnie, mam to."),
            Scene("ad-cta"),
        ],
    };

    private const string Look = "Recurring hero: a 35-year-old female trainer with short red hair, violet hoodie. Warm evening light.";

    private static object? Table(string system, string user, bool reject = false) =>
        system.Contains("Zaplanuj ilustracje") ? new { say = "Jedna trenerka, wieczorne światło.", look = Look, scenes = new object[]
            {
                new { index = 0, art = "The trainer looks at her phone in the dark locker room", hantelek = false },
                new { index = 1, art = "An app screen with a calendar view", hantelek = false },
                new { index = 2, art = "The same trainer sits on a bench in an empty gym", hantelek = false },
                new { index = 3, art = "Hantelek catches a falling calendar page", hantelek = true },
            } }
        : system.Contains("Grafik pokazuje ilustracje") ? new { say = "Druga ma sześć palców.", images = new object[] { new { scene = 1, ok = true, problem = "", fix = "" }, new { scene = 3, ok = !reject, problem = "sześć palców", fix = "Draw exactly five fingers" } } }
        : null;

    [Fact]
    public async Task Artist_plans_one_look_paints_from_the_first_picture_and_fixes_what_director_rejects()
    {
        var (sp, router) = await Build((s, u) => Table(s, u, reject: true));
        var draft = Film();
        var saved = 0;
        var dir = Path.Combine(_data, "episodes", "film");
        await sp.GetRequiredService<StudioArtist>().IllustrateAsync(dir, draft, _ => { saved++; return Task.CompletedTask; }, default);

        draft.Scenes.Select(s => AdRules.Template(s.Story)).Should().Equal(["ad-scene", "ad-screen", "ad-scene", "ad-scene", "ad-cta"], "prawdziwy ekran i finał zostają nietknięte");
        draft.Scenes[0].Story["headline"]!.ToString().Should().Be("Klient *odwołał.* Znowu.", "tekst dla widza jest z korekty, nie od Grafika");
        draft.Scenes[1].Story.ContainsKey("art").Should().BeFalse();
        draft.Scenes.Where(s => AdRules.Template(s.Story) == "ad-scene").Should().OnlyContain(s => s.Story["look"]!.ToString() == Look);

        router.Paintings.Should().HaveCount(4, "trzy obrazki i jedna poprawka");
        router.Paintings.Should().OnlyContain(p => p.Prompt.Contains("short red hair"));
        router.Paintings[0].References.Should().Be(0);
        router.Paintings[1].Should().Match<(string Prompt, int References)>(p => p.References == 1 && p.Prompt.Contains("earlier frame of the same film"));
        router.Paintings[2].Should().Match<(string Prompt, int References)>(p => p.References == 2 && p.Prompt.Contains("The first attached image is Hantelek") && p.Prompt.Contains("The second attached image is an earlier frame"));
        router.Paintings[3].Prompt.Should().Contain("Draw exactly five fingers");
        router.Asked.Single(a => a.System.Contains("Grafik pokazuje ilustracje")).Images.Should().Be(3);

        var minutes = draft.Crew!;
        minutes.Remarks.Where(r => r.Image is not null).Should().HaveCount(4).And.OnlyContain(r => r.Role == C.Artist && File.Exists(Path.Combine(dir, r.Image!)), "poprzednia wersja poprawionego obrazka zostaje do cofnięcia");
        minutes.Remarks.Single(r => r.Role == C.Director).Fixes.Should().Equal("scena 3: sześć palców");
        minutes.CostUsd.Should().Be(0.2m + 2 * 0.01m + 4 * 0.1m, "obrazki liczą się do kosztu narady");
        minutes.Thinking.Should().BeEmpty();
        saved.Should().BeGreaterThan(5);
        C.FromJson(C.ToJson(minutes))!.Remarks.Count(r => r.Image is not null).Should().Be(4);
    }

    [Fact]
    public async Task Meeting_limit_stops_painting_but_not_the_film()
    {
        var (sp, router) = await Build((s, u) => Table(s, u), paintCost: 0.3m, new() { [K.StudioCrewMaxUsd] = "0.5" });
        var draft = Film();
        await sp.GetRequiredService<StudioArtist>().IllustrateAsync(Path.Combine(_data, "f"), draft, _ => Task.CompletedTask, default);
        router.Paintings.Should().ContainSingle();
        draft.Crew!.Note.Should().Contain("limitu kosztu");
        router.Asked.Should().NotContain(a => a.System.Contains("Grafik pokazuje ilustracje"));
    }

    [Fact]
    public async Task Failed_painting_leaves_a_reason_and_a_script()
    {
        var (sp, router) = await Build((s, u) => Table(s, u));
        router.PaintFails = true;
        var draft = Film();
        await sp.GetRequiredService<StudioArtist>().IllustrateAsync(Path.Combine(_data, "f"), draft, _ => Task.CompletedTask, default);
        draft.Crew!.Note.Should().Contain("brak środków");
        draft.Crew.Remarks.Should().NotContain(r => r.Image != null);
        draft.Scenes.Should().HaveCount(5);
    }

    [Fact]
    public async Task Switched_off_artist_costs_nothing()
    {
        var (sp, router) = await Build((s, u) => Table(s, u), settings: new() { [K.StudioCrewArt] = "false" });
        var draft = Film();
        await sp.GetRequiredService<StudioArtist>().IllustrateAsync(Path.Combine(_data, "f"), draft, _ => Task.CompletedTask, default);
        (router.Asked.Count + router.Paintings.Count).Should().Be(0);
        AdRules.Template(draft.Scenes[0].Story).Should().Be("ad-kinetic");
    }

    // ── Prośby właściciela ───────────────────────────────────────────

    private static async Task<(StudioVideo Video, StudioScene Scene)> Saved(IServiceProvider sp, StudioVideoStatus status = StudioVideoStatus.ScriptReview)
    {
        await using var db = sp.GetRequiredService<IDbContextFactory<PortalDbContext>>().CreateDbContext();
        var v = new StudioVideo { Slug = "reklama-x", Title = "Film", Status = status, Scenes = [new() { Order = 0, Text = "Tekst.", Headline = "H", StoryJson = """{"template":"ad-scene","art":"A trainer alone in an empty gym","headline":"Pusta sala"}""" }] };
        db.StudioVideos.Add(v);
        await db.SaveChangesAsync();
        return (v, v.Scenes.First());
    }

    private static async Task<JsonObject> Story(IServiceProvider sp, int sceneId)
    {
        await using var db = sp.GetRequiredService<IDbContextFactory<PortalDbContext>>().CreateDbContext();
        return AdRules.StoryOf(JsonNode.Parse((await db.StudioScenes.SingleAsync(s => s.Id == sceneId)).StoryJson));
    }

    [Fact]
    public async Task Owner_can_ask_for_another_picture_and_go_back()
    {
        var (sp, router) = await Build((_, _) => null);
        var (v, scene) = await Saved(sp);
        var artist = sp.GetRequiredService<StudioArtist>();
        var jobs = sp.GetRequiredService<StudioJobs>();
        var dir = sp.GetRequiredService<StudioVideos>().Dir(v);
        async Task<string> File1() => StudioArt.FileFor(0, await Story(sp, scene.Id))!;

        (await artist.RepaintAsync(v.Id, scene.Id, null)).Should().BeNull();
        await jobs.ProcessNextAsync(default);
        var first = await File1();
        File.Exists(Path.Combine(dir, first)).Should().BeTrue();

        (await artist.RepaintAsync(v.Id, scene.Id, "jaśniej, tel. 600 700 800")).Should().BeNull();
        await jobs.ProcessNextAsync(default);
        var second = await File1();
        second.Should().NotBe(first);
        router.Paintings[^1].Prompt.Should().Contain("jaśniej").And.NotContain("600 700 800", "numery telefonów nie idą do AI");
        Directory.GetFiles(dir, "art-*.png").Should().HaveCount(2, "poprzedni zostaje do cofnięcia");

        (await artist.UndoAsync(v.Id, scene.Id)).Should().BeNull();
        (await File1()).Should().Be(first);
        router.Paintings.Should().HaveCount(2, "cofnięcie niczego nie maluje");
    }

    [Fact]
    public async Task Failed_repaint_brings_back_the_old_picture_and_does_not_break_the_film()
    {
        var (sp, router) = await Build((_, _) => null);
        var (v, scene) = await Saved(sp, StudioVideoStatus.ReadyToPublish);
        var artist = sp.GetRequiredService<StudioArtist>();
        var jobs = sp.GetRequiredService<StudioJobs>();
        await artist.RepaintAsync(v.Id, scene.Id, null);
        await jobs.ProcessNextAsync(default);
        var first = StudioArt.FileFor(0, await Story(sp, scene.Id));

        router.PaintFails = true;
        await artist.RepaintAsync(v.Id, scene.Id, "inaczej");
        await jobs.ProcessNextAsync(default);
        var story = await Story(sp, scene.Id);
        StudioArt.FileFor(0, story).Should().Be(first);
        story["artError"]!.ToString().Should().Contain("brak środków");
        (await sp.GetRequiredService<StudioVideos>().GetAsync(v.Id))!.Status.Should().Be(StudioVideoStatus.ReadyToPublish);
    }

    [Fact]
    public async Task Painting_waits_for_the_running_stage()
    {
        var (sp, _) = await Build((_, _) => null);
        var (v, scene) = await Saved(sp, StudioVideoStatus.Rendering);
        (await sp.GetRequiredService<StudioArtist>().RepaintAsync(v.Id, scene.Id, null)).Should().Contain("Poczekaj");
    }

    // ── Zasady ───────────────────────────────────────────────────────

    private static JsonObject Art(string art, string? look = null) { var o = new JsonObject { ["template"] = "ad-scene", ["art"] = art }; if (look is not null) o["look"] = look; return o; }

    [Fact]
    public void Pictures_of_older_films_keep_their_file_names() =>
        StudioArt.FileFor(2, Art("A tired trainer in an empty gym at night")).Should().Be("art-2-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes("A tired trainer in an empty gym at night")))[..10].ToLowerInvariant() + ".png");

    [Fact]
    public void Each_attempt_has_its_own_file_and_undo_goes_both_ways()
    {
        var s = Art("A trainer alone in an empty gym");
        var first = StudioArt.FileFor(0, s);
        StudioArt.Undo(s).Should().BeFalse();
        StudioArt.Again(s, null);
        var second = StudioArt.FileFor(0, s);
        StudioArt.PreviousFile(0, s).Should().Be(first);
        StudioArt.Undo(s).Should().BeTrue();
        StudioArt.FileFor(0, s).Should().Be(first);
        StudioArt.Again(s, "jaśniej");
        var third = StudioArt.FileFor(0, s);
        new[] { first, second, third }.Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void Rewritten_script_keeps_the_picture_of_an_unchanged_scene_and_the_look_of_the_film()
    {
        var old = new[] { Art("A trainer alone in an empty gym", Look), Art("A trainer in a park at dawn", Look) };
        StudioArt.Again(old[0], "jaśniej");
        var now = new[] { Art("A trainer alone in an empty gym", "inny styl od AI"), Art("A trainer on a rooftop at dawn"), new JsonObject { ["template"] = "ad-cta" } };
        StudioArt.Carry(old, now);
        StudioArt.FileFor(0, now[0]).Should().Be(StudioArt.FileFor(0, old[0]));
        now[1]["look"]!.ToString().Should().Be(Look);
        now[2].ContainsKey("look").Should().BeFalse();
    }

    [Fact]
    public void Writers_and_viewers_never_see_the_artists_notes()
    {
        var d = Film();
        d.Scenes[2].Story["look"] = "Calm confident trainer";
        StudioArt.Again(d.Scenes[2].Story, "Draw five fingers");
        AdWriter.DraftJson(d).Should().NotContain("confident").And.NotContain("five fingers").And.Contain("empty gym");
        AdRules.ForeignWords(d).Should().BeEmpty();
        AdRules.MergeTexts(d.Scenes[2].Story, new JsonObject { ["look"] = "po polsku", ["headline"] = "Nowy *nagłówek*" })["look"]!.ToString().Should().Be("Calm confident trainer");
    }

    [Fact]
    public void Director_gets_a_model_that_can_see()
    {
        var now = new DateTime(2027, 1, 10, 0, 0, 0, DateTimeKind.Utc);
        AiModels.Model M(string id, decimal price, bool sees) => new(id, id, now.AddDays(-10), 2, price, sees);
        var picked = AiModels.Suggest([M("openai/gpt-slepy", 25, false), M("openai/gpt-widzi", 15, true), M("anthropic/claude", 20, true), M("google/gemini", 12, true)], AiModels.Levels[0], now);
        picked[C.Director].Id.Should().Be("openai/gpt-widzi");
        picked.Should().ContainKey(C.Artist);
        AiModels.Parse("""{"data":[{"id":"a/b","created":1,"pricing":{"prompt":"0.000001","completion":"0.000002"},"architecture":{"input_modalities":["text"],"output_modalities":["text"]}}]}""").Single().Sees.Should().BeFalse();
    }
}
