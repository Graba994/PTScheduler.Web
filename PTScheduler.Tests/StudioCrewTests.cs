using System.Net;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PTScheduler.Portal.Data;
using PTScheduler.Portal.Services;
using PTScheduler.Portal.Services.Studio;
using Xunit;
using C = PTScheduler.Portal.Services.Studio.CrewRules;
using K = PTScheduler.Portal.Services.SiteSettingsService.Keys;

namespace PTScheduler.Tests;

/// <summary>Ekipa filmowa AI: przebieg narady, twarde zasady tekstu lektora, limit kosztu i dobór modeli z żywej listy.</summary>
public class StudioCrewTests
{
    /// <summary>Udawany OpenRouter: odpowiada wg treści promptu systemowego i liczy zapytania.</summary>
    private sealed class Router(Func<string, string, string, object?> answer, decimal cost = 0.05m) : HttpMessageHandler, IHttpClientFactory
    {
        public List<(string Model, string System, string User, bool Reasoning)> Calls { get; } = [];
        public HttpClient CreateClient(string name) => new(this, false);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct)).RootElement;
            string Msg(int i) => body.GetProperty("messages")[i].GetProperty("content").GetString()!;
            var model = body.GetProperty("model").GetString()!;
            var reasoning = body.TryGetProperty("reasoning", out _);
            lock (Calls) Calls.Add((model, Msg(0), Msg(1), reasoning));
            var a = answer(model, Msg(0), Msg(1));
            if (a is HttpStatusCode code) return new(code) { Content = new StringContent("{\"error\":{\"message\":\"zły parametr\"}}") };
            return new(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new { choices = new[] { new { message = new { content = a is null ? "" : JsonSerializer.Serialize(a) } } }, usage = new { cost, prompt_tokens = 10, completion_tokens = 10 } }), Encoding.UTF8, "application/json")
            };
        }
    }

    private static async Task<(StudioCrew Crew, Router Router)> Build(Func<string, string, string, object?> answer, decimal cost = 0.05m, Action<Dictionary<string, string>>? extra = null)
    {
        var (services, router) = await BuildAll(answer, cost, extra);
        return (services.GetRequiredService<StudioCrew>(), router);
    }

    private static async Task<(IServiceProvider Services, Router Router)> BuildAll(Func<string, string, string, object?> answer, decimal cost = 0.05m, Action<Dictionary<string, string>>? extra = null)
    {
        var router = new Router(answer, cost);
        var name = Guid.NewGuid().ToString();
        var services = new ServiceCollection();
        services.AddDbContextFactory<PortalDbContext>(o => o.UseInMemoryDatabase(name));
        services.AddLogging();
        services.AddSingleton<Microsoft.AspNetCore.DataProtection.IDataProtectionProvider>(new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider());
        services.AddSingleton<IHttpClientFactory>(router);
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddScoped<SiteSettingsService>();
        services.AddScoped<EmailService>();
        services.AddScoped<AiService>();
        services.AddScoped(_ => (InstagramService)null!); // nieużywane w naradach
        services.AddScoped(_ => (TenantService)null!);
        services.AddScoped(_ => (TenantDemoService)null!);
        services.AddScoped(_ => (PublicDemoService)null!);
        services.AddStudioReklam(backgroundServices: false);
        var sp = services.BuildServiceProvider().CreateScope().ServiceProvider;
        var values = new Dictionary<string, string> { [K.AiEnabled] = "true", [K.AiModel] = "test/baza", [K.StudioCrewModels] = "{\"scenarzysta\":\"a/pioro\",\"rezyser\":\"b/oko\",\"krytyk\":\"c/lupa\"}" };
        extra?.Invoke(values);
        await sp.GetRequiredService<SiteSettingsService>().SetManyAsync(values);
        await sp.GetRequiredService<AiService>().SetApiKeyAsync("klucz-testowy");
        return (sp, router);
    }

    private static readonly SpotCatalog.Spot Film = SpotCatalog.Find("odwolanie")!;
    private static readonly string[] Good = ["Klient odwołuje trening?", "W Hantly ktoś inny może już wziąć ten termin.", "Zobacz demo, zajrzyj od razu."];

    private static object? Table(string system, string[]? final = null, int score = 9) =>
        system.Contains("trzy wyraźnie różne wersje") ? new { say = "Trzy na stole.", versions = new[] { new { name = "a", lines = Good }, new { name = "b", lines = Good.Select(l => l).ToArray() } } }
        : system.Contains("Napisz wersję końcową") ? new { say = "Biorę uwagi.", lines = final ?? Good }
        : system.Contains("Ustaw lektora") ? new { say = "Z uśmiechem.", speech = new[] { "[playful] " + (final ?? Good)[0], "[confident] Zmienione słowa, tego nie wolno.", (final ?? Good)[2] } }
        : new { say = "Moje zdanie.", best = 1, score, fixes = score < 8 ? new[] { "linia 1: krócej" } : [] };

    [Fact]
    public async Task Crew_talks_with_different_models_and_every_line_is_saved_live()
    {
        var (crew, router) = await Build((_, s, _) => Table(s));
        var snapshots = new List<int>();
        var thinking = new List<string>();
        var m = (await crew.OpenAsync(x => { snapshots.Add(x.Remarks.Count); thinking.AddRange(x.Thinking); return Task.CompletedTask; }))!;
        var text = await crew.NarrationAsync(m, Film, SpotEnding.Demo, null, null, null, expressive: true, default);

        text.Lines.Should().Equal(Good);
        text.Speech[0].Should().Be("[playful] " + Good[0]);
        text.Speech[1].Should().Be(Good[1], "reżyser głosu nie może zmieniać słów");
        m.Minutes.Remarks.Select(r => r.Role).Distinct().Should().BeEquivalentTo(C.Roles.Select(r => r.Key).Where(r => r != C.Artist), "przy stole odzywa się każdy; gotowa reklama nie ma ilustracji, więc bez Grafika");
        m.Minutes.Remarks[0].Role.Should().Be(C.Writer);
        snapshots.Should().BeInAscendingOrder().And.Contain(1, "wypowiedzi trafiają do bazy pojedynczo, żeby rozmowę było widać na żywo");
        thinking.Should().Contain([C.Writer, C.Director, C.Trainer, C.Critic, C.VoiceDirector]);
        m.Minutes.Thinking.Should().BeEmpty();
        router.Calls.Select(c => c.Model).Should().Contain(["a/pioro", "b/oko", "c/lupa", "test/baza"]);
        router.Calls.Should().OnlyContain(c => c.Reasoning);
        m.Minutes.CostUsd.Should().Be(0.05m * router.Calls.Count);
        C.FromJson(C.ToJson(m.Minutes))!.Remarks.Should().HaveCount(m.Minutes.Remarks.Count);
    }

    [Fact]
    public async Task Code_has_the_last_word_on_length_numbers_and_ending()
    {
        var bad = new[] { "Klient odwołuje trening, a Ty masz pustą godzinę, telefon w ręku i dwadzieścia wiadomości do napisania przed kolacją", "Hantly da znać 5 osobom", "Zarejestruj się w Hantly" };
        var (crew, router) = await Build((_, s, _) => Table(s, bad, score: 5));
        var m = (await crew.OpenAsync())!;
        var text = await crew.NarrationAsync(m, Film, SpotEnding.Demo, null, null, null, false, default);
        var slots = C.Slots(Film, SpotEnding.Demo);
        C.Problems(text.Lines, slots, SpotEnding.Demo).Should().BeEmpty();
        text.Lines[0].Should().Be(slots[0].Draft, "za długa linia wraca do sprawdzonej wersji");
        text.Lines[1].Should().NotContain("5");
        text.Lines[^1].Should().NotContain("Zarejestruj");
        router.Calls.Count(c => c.System.Contains("Napisz wersję końcową")).Should().Be(StudioCrew.MaxRounds, "poprawki mają koniec");
        router.Calls.Last(c => c.System.Contains("Napisz wersję końcową")).User.Should().Contain("To MUSI być poprawione");
    }

    [Fact]
    public async Task Budget_ends_the_debate_but_not_the_film()
    {
        var (crew, router) = await Build((_, s, _) => Table(s), cost: 0.4m, v => v[K.StudioCrewMaxUsd] = "0.5");
        var m = (await crew.OpenAsync())!;
        var text = await crew.NarrationAsync(m, Film, SpotEnding.Demo, null, null, null, true, default);
        router.Calls.Should().HaveCountLessThan(6);
        m.Minutes.Note.Should().Contain("limitu 0.50 $", "widać, czemu rozmowa się urwała");
        C.Problems(text.Lines, C.Slots(Film, SpotEnding.Demo), SpotEnding.Demo).Should().BeEmpty();
    }

    [Fact]
    public async Task Silent_writer_leaves_the_catalogue_text()
    {
        var (crew, _) = await Build((_, _, _) => null);
        var m = (await crew.OpenAsync())!;
        (await crew.NarrationAsync(m, Film, SpotEnding.Signup, null, null, null, true, default)).Lines.Should().Equal(C.Slots(Film, SpotEnding.Signup).Select(s => s.Draft));
        m.Minutes.Note.Should().Contain("sprawdzony tekst");
    }

    [Fact]
    public async Task Model_without_reasoning_support_is_asked_again_without_it()
    {
        var n = 0;
        var (crew, router) = await Build((_, s, _) => n++ == 0 ? HttpStatusCode.BadRequest : new { say = "ok" });
        var a = await crew.AskAsync((await crew.OpenAsync())!, C.Writer, "s", "u", 100, default);
        a.Text.Should().Contain("ok");
        router.Calls.Select(c => c.Reasoning).Should().Equal(true, false);
    }

    [Fact]
    public async Task Film_review_stops_when_everyone_is_happy_and_is_limited()
    {
        var scores = new Queue<int>([6, 9, 9, 9, 9, 9]);
        var (crew, _) = await Build((_, s, _) => { lock (scores) { var x = scores.Dequeue(); return new { say = "Opinia.", score = x, fixes = x < 8 ? new[] { "scena 1: mocniej" } : [] }; } });
        var m = (await crew.OpenAsync())!;
        var revisions = new List<string>();
        var done = await crew.ReviewAsync(m, new AdRules.Draft { Title = "a" }, d => d.Title, new StudioRules.Knowledge(), false,
            (_, fixes) => { revisions.Add(fixes); return Task.FromResult<(AdRules.Draft?, string, StudioCrew.Answer)>((new AdRules.Draft { Title = "b" }, "Poprawione.", new("", "a/pioro", 0, null))); }, default);
        done.Title.Should().Be("b");
        revisions.Should().ContainSingle().Which.Should().Contain("scena 1: mocniej");
        m.Minutes.Remarks.Should().HaveCount(7, "trzy opinie, poprawka i trzy zgody");
    }

    /// <summary>Cały nowy film: pomysły → wybór → scenariusz → uwagi → poprawka → zgoda → fakty i redakcja, a zapis rozmowy zostaje przy filmie.</summary>
    [Fact]
    public async Task New_film_is_written_by_the_whole_crew()
    {
        object Script(string first) => new
        {
            say = "Wchodzę w to.", title = "Czwarta wolna", description = "Zapisy bez pisania. hantly.pl #shorts", pinnedComment = "Co Was męczy?", tags = new[] { "trener" }, hooks = new[] { "a" },
            scenes = new[] { ("hook", first), ("fact", "Hantly pokazuje klientom wolny termin."), ("outro", "Zajrzyj na hantly.pl.") }
                .Select((x, i) => new { index = i, kind = x.Item1, headline = "Etykieta", icon = "🏋️", text = x.Item2, story = new { template = "ad-benefits" } }).ToArray(),
        };
        var reviews = 0;
        var (services, router) = await BuildAll((model, s, u) =>
            u.Contains("zaproponuj 4") ? new { concepts = Enumerable.Range(0, 4).Select(i => new { format = "scenka", hook = $"Hak {i}", story = "Historia.", feature = "Grafik", emotion = "ulga" }).ToArray() }
            : u.StartsWith("Koncepcje:") ? new { say = "Drugi pomysł.", best = 2, score = 8, fixes = Array.Empty<string>() }
            : u.StartsWith("Scenariusz:") ? new { say = "Opinia.", score = Interlocked.Increment(ref reviews) <= 3 ? 6 : 9, fixes = reviews <= 3 ? new[] { "scena 0: konkretniej" } : [] }
            : u.StartsWith("Ekipa przeczytała") ? Script("Zwolniła ci się czwarta.")
            : u.StartsWith("Sprawdź fakty") ? Script("Zwolniła ci się czwarta. Kto wpada?")
            : Script("Masz dziurę w grafiku."), extra: v => v[K.StudioKnowledge] = JsonSerializer.Serialize(new StudioRules.Knowledge { OneLiner = "Aplikacja dla trenerów", Features = [new() { Name = "Grafik", Benefit = "Klient rezerwuje w aplikacji" }] }, StudioRules.Json));

        var live = 0;
        var draft = await services.GetRequiredService<AdWriter>().WriteAsync("grafik", false, null, null, default, null, _ => { live++; return Task.CompletedTask; });

        draft.Scenes[0].Text.Should().StartWith("Zwolniła ci się czwarta.");
        router.Calls.Single(c => c.User.StartsWith("Zrób reklamę.")).User.Should().Contain("Hak 2", "scenarzysta pisze to, co wybrała ekipa");
        draft.Crew!.Remarks.Select(r => r.Phase).Distinct().Should().Equal("Pomysły", "Scenariusz", "Czytamy scenariusz", "Poprawki", "Czytamy poprawki", "Korekta");
        draft.Crew.Remarks.Should().Contain(r => r.Say == "Wchodzę w to.");
        live.Should().BeGreaterThan(draft.Crew.Remarks.Count);
        router.Calls.Where(c => c.User.StartsWith("Scenariusz:")).Select(c => c.Model).Distinct().Should().BeEquivalentTo(["test/baza", "b/oko", "c/lupa"], "każdy ocenia własnym modelem");
        router.Calls.Single(c => c.User.StartsWith("Sprawdź fakty")).Model.Should().Be("c/lupa", "ostatnią korektę robi krytyk na mocnym modelu");
    }

    [Fact]
    public async Task Critic_proofreads_the_final_lines_and_code_guards_the_fixes()
    {
        var typo = new[] { "Klient odwołuje trenning?", "W Hantly ktoś inny może już wziąć ten termin.", "Zobacz demo, zajrzyj od razu." };
        var fixedLines = new[] { "Klient odwołuje trening?", "Your termin w Hantly może wziąć ktoś inny.", new string('a', 200) };
        var (crew, _) = await Build((_, s, _) => s.Contains("Teraz jesteś korektorem") ? new { say = "Literówka w pierwszej linii.", lines = fixedLines } : Table(s, typo));
        var m = (await crew.OpenAsync())!;
        var text = await crew.NarrationAsync(m, Film, SpotEnding.Demo, null, null, null, false, default);
        text.Lines.Should().Equal(fixedLines[0], typo[1], typo[2]);
        m.Minutes.Remarks[^1].Should().BeEquivalentTo(new { Role = C.Critic, Phase = "Korekta", Say = "Literówka w pierwszej linii." });
    }

    [Fact]
    public async Task Emotion_tags_never_reach_the_written_text()
    {
        var tagged = new[] { "[confident] Klient odwołuje trening?", "Confident: W Hantly ktoś inny może już wziąć ten termin.", "(warmly) Zobacz demo, zajrzyj od razu." };
        var (crew, _) = await Build((_, s, _) => s.Contains("Ustaw lektora") ? new { say = "Zaczynam [playful], potem confident.", speech = tagged } : Table(s, tagged));
        var m = (await crew.OpenAsync())!;
        var text = await crew.NarrationAsync(m, Film, SpotEnding.Demo, null, null, null, true, default);
        text.Lines.Should().Equal(Good);
        text.Speech.Should().Equal("[confident] " + Good[0], "[confident] " + Good[1], "[warmly] " + Good[2]);
        C.FromJson(C.ToJson(m.Minutes))!.Remarks[^1].Say.Should().Be("Zaczynam żartobliwie, potem pewnie.");
    }

    [Fact]
    public async Task Switched_off_crew_does_not_meet_unless_asked()
    {
        var (crew, _) = await Build((_, _, _) => null, extra: v => v[K.StudioCrew] = "false");
        (await crew.OpenAsync()).Should().BeNull();
        (await crew.OpenAsync(force: true)).Should().NotBeNull("„Lektor od ekipy” to świadomy wybór");
    }

    [Fact]
    public void English_word_in_a_line_is_a_problem()
    {
        var slots = C.Slots(Film, SpotEnding.Demo);
        var lines = slots.Select(x => x.Draft).ToList();
        lines[0] = "Your klient odwołuje?";
        C.Problems(lines, slots, SpotEnding.Demo).Should().ContainSingle().Which.Should().Contain("your");
    }

    public static TheoryData<string, SpotEnding> Endings => new()
    {
        { "glowny", SpotEnding.Demo }, { "glowny", SpotEnding.Signup }, { "glowny", SpotEnding.Comment }, { "strona", SpotEnding.Demo }, { "strona", SpotEnding.Signup }, { "strona", SpotEnding.Comment },
        { "grupowe", SpotEnding.Demo }, { "online", SpotEnding.Signup }, { "odwolanie", SpotEnding.Signup }, { "odwolanie", SpotEnding.Comment }, { "pakiet", SpotEnding.Demo }, { "pakiet", SpotEnding.Comment }, { "grafik", SpotEnding.Signup },
    };

    [Theory, MemberData(nameof(Endings))]
    public void Catalogue_text_passes_the_same_rules_as_the_crew(string key, SpotEnding ending)
    {
        var spot = SpotCatalog.Find(key)!;
        var slots = C.Slots(spot, ending);
        C.Problems([.. slots.Select(s => s.Draft)], slots, ending).Should().BeEmpty();
        slots.Should().OnlyContain(s => s.Shows.Length > 10 && s.MaxChars >= 25);
    }

    [Fact]
    public void Votes_decide_and_the_director_breaks_a_tie()
    {
        static (string, C.Opinion) V(string role, int? best) => (role, new C.Opinion("x", best, 8, []));
        C.Winner([V(C.Trainer, 2), V(C.Critic, 2), V(C.Director, 0)]).Should().Be(2);
        C.Winner([V(C.Trainer, 2), V(C.Director, 1)]).Should().Be(1);
        C.Winner([V(C.Trainer, null)]).Should().Be(0);
        C.ParseOpinion("""{"say":"Dobra","best":7,"score":15,"fixes":[]}""", 3)!.Should().BeEquivalentTo(new { Best = (int?)null, Score = 10 });
        C.ParseOpinion("bez sensu").Should().BeNull();
    }

    // ── Modele ───────────────────────────────────────────────────────

    private static readonly DateTime Now = new(2027, 1, 10, 0, 0, 0, DateTimeKind.Utc);
    private static string List(params (string Id, int AgeDays, decimal In, decimal Out)[] models) => JsonSerializer.Serialize(new
    {
        data = models.Select(m => new { id = m.Id, name = m.Id, created = new DateTimeOffset(Now.AddDays(-m.AgeDays)).ToUnixTimeSeconds(), pricing = new { prompt = (m.In / 1_000_000m).ToString(System.Globalization.CultureInfo.InvariantCulture), completion = (m.Out / 1_000_000m).ToString(System.Globalization.CultureInfo.InvariantCulture) } })
    });

    [Fact]
    public void Strong_models_come_from_the_live_list_and_different_families()
    {
        var models = AiModels.Parse(List(("anthropic/claude-nowy", 30, 5, 25), ("anthropic/claude-sredni", 20, 3, 15), ("anthropic/claude-stary-drogi", 500, 10, 35),
            ("openai/gpt-nowy", 10, 2, 20), ("openai/gpt-nowy-mini", 5, 1, 30), ("openai/gpt-nowy:free", 5, 1, 30), ("openai/gpt-nowy-pro", 10, 30, 180),
            ("google/gemini-nowy-pro", 15, 2, 12), ("google/gemini-nowy-flash-image", 15, 2, 30), ("openrouter/auto", 1, -1_000_000, -1_000_000)));
        models.Should().NotContain(m => m.Id == "openrouter/auto", "router nie ma ceny");
        var top = AiModels.Suggest(models, AiModels.Levels[0], Now);
        top[C.Writer].Id.Should().Be("anthropic/claude-nowy", "świeży model wygrywa ze starszym droższym");
        top[C.Director].Id.Should().Be("openai/gpt-nowy", "bez wersji mini, darmowych i ponad progiem ceny");
        top[C.Critic].Id.Should().Be("google/gemini-nowy-pro");
        top[C.VoiceDirector].Id.Should().Be("anthropic/claude-sredni", "tu wystarczy tańszy");
        top.Values.Select(m => m.Family).Distinct().Should().HaveCount(3);
        AiModels.Estimate(top.ToDictionary(x => x.Key, x => x.Value.Id), models).Should().BeInRange(0.3m, 3m);
        AiModels.Suggest(models, AiModels.Levels[1], Now)[C.Writer].OutPerM.Should().BeLessThanOrEqualTo(16m);
    }
}
