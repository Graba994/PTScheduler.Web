using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using PTScheduler.Portal.Data;
using PTScheduler.Portal.Entities;
using PTScheduler.Portal.Services.Social;
using PTScheduler.Portal.Services.Studio;
using Xunit;

namespace PTScheduler.Tests;

/// <summary>
/// Gotowe reklamy: opis w Portalu (SpotCatalog) musi zgadzać się z tym, co renderuje studio/src/spot, a obietnice z filmu — z aplikacją.
/// </summary>
public class SpotsTests
{
    private static readonly string Root = FindRoot();
    private static string FindRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !Directory.Exists(Path.Combine(d.FullName, "studio", "src"))) d = d.Parent;
        return d?.FullName ?? throw new DirectoryNotFoundException("studio/src");
    }

    private static JsonElement Script(string key) =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(Root, "studio", "src", "spot", "spots", key + ".json"))).RootElement;

    public static TheoryData<string> Keys => new(SpotCatalog.All.Select(s => s.Key));

    [Theory, MemberData(nameof(Keys))]
    public void Every_catalogue_entry_matches_the_renderer_script(string key)
    {
        var spot = SpotCatalog.Find(key)!;
        var script = Script(key);
        script.GetProperty("id").GetString().Should().Be(key);
        var scenes = script.GetProperty("scenes").EnumerateArray().ToList();
        (scenes.Sum(s => s.GetProperty("frames").GetInt32()) / 30.0).Should().BeApproximately(spot.Seconds, 0.05, "długość na karcie = długość filmu");
        scenes.Should().OnlyContain(s => s.GetProperty("frames").GetInt32() % 15 == 0, "cięcia wypadają na uderzenie muzyki");
        scenes[^1].GetProperty("kind").GetString().Should().Be("cta");
        File.Exists(Path.Combine(Root, "studio", "public", "spots", "audio", key + ".mp3")).Should().BeTrue("każdy spot ma swoją muzykę");
        File.ReadAllText(Path.Combine(Root, "studio", "src", "spot", "spots.ts")).Should().Contain($"./spots/{key}.json");
    }

    [Fact]
    public void Every_script_is_in_the_catalogue() =>
        Directory.EnumerateFiles(Path.Combine(Root, "studio", "src", "spot", "spots"), "*.json").Select(Path.GetFileNameWithoutExtension)
            .Should().BeEquivalentTo(SpotCatalog.All.Select(s => s.Key));

    [Theory, MemberData(nameof(Keys))]
    public void Audience_is_named_from_the_first_second(string key)
    {
        var script = Script(key);
        script.GetProperty("audience").GetString().Should().StartWith("aplikacja d", "od razu widać, co to jest i dla kogo");
        TrainerAudience.Groups.Should().Contain(g => g.Key == SpotCatalog.Find(key)!.Audience);
    }

    [Theory, MemberData(nameof(Keys))]
    public void Caption_fits_instagram_rules(string key)
    {
        var spot = SpotCatalog.Find(key)!;
        spot.Tags.Length.Should().BeInRange(3, 5, "Instagram przyjmuje najwyżej 5 hashtagów");
        spot.Tags.Should().OnlyHaveUniqueItems().And.OnlyContain(t => System.Text.RegularExpressions.Regex.IsMatch(t, "^[a-z0-9]+$"));
        spot.Caption.Should().Contain("hantly.pl").And.NotContain("#");
        (spot.Caption + spot.Text + File.ReadAllText(Path.Combine(Root, "studio", "src", "spot", "spots", key + ".json")))
            .Should().NotContainAny("(a)", "łeś ", "łaś ", "zapisany/a");
    }

    /// <summary>Powiadomienie w filmie to słowo w słowo to, co wysyła aplikacja (SlotWatchNotifier).</summary>
    [Fact]
    public void Notification_in_the_film_is_the_real_one()
    {
        var app = File.ReadAllText(Path.Combine(Root, "PTScheduler.Web", "Services", "SlotWatchNotifier.cs"));
        foreach (var key in new[] { "glowny", "odwolanie" })
        {
            var push = Script(key).GetProperty("scenes").EnumerateArray().First(s => s.TryGetProperty("push", out _)).GetProperty("push");
            app.Should().Contain($"Title = \"{push.GetProperty("title").GetString()}\"");
            app.Should().Contain($"Title = \"{push.GetProperty("action").GetString()}\"");
            app.Should().Contain(push.GetProperty("body").GetString()!.Split(") ")[1]);
        }
    }

    /// <summary>Obraz renderera nie zadziała bez ekranów i muzyki: Dockerfile je kopiuje, .dockerignore przepuszcza.</summary>
    [Fact]
    public void Renderer_image_contains_the_assets()
    {
        File.ReadAllText(Path.Combine(Root, "studio", "Dockerfile")).Should().Contain("COPY studio/public/spots");
        File.ReadAllLines(Path.Combine(Root, ".dockerignore")).Should().Contain("!studio/public/spots/");
        var code = File.ReadAllText(Path.Combine(Root, "studio", "src", "spot", "Spot.tsx"));
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(code, "\"((?:book|pack|work|debt|group|wait|act|calendar)(?:-\\d)?)\""))
            if (m.Groups[1].Value is var n && (n.Contains('-') || n is "debt" or "act" or "calendar"))
                File.Exists(Path.Combine(Root, "studio", "public", "spots", "ui", n + ".webp")).Should().BeTrue(n);
    }

    [Fact]
    public void Origin_round_trips_and_rejects_other_films()
    {
        var r = SpotCatalog.FromOrigin(SpotCatalog.OriginOf("glowny", "4x5", SpotEnding.Signup))!;
        (r.Spot.Key, r.Aspect, r.Ending, r.RendererKey).Should().Be(("glowny", "4x5", SpotEnding.Signup, "glowny-start"));
        var dm = SpotCatalog.FromOrigin(SpotCatalog.OriginOf("strona", "9x16", SpotEnding.Comment, voice: true))!;
        (dm.Ending, dm.RendererKey, dm.Voice).Should().Be((SpotEnding.Comment, "strona-dm", true));
        SpotCatalog.FromOrigin("spot:pakiet:9x16:demo")!.RendererKey.Should().Be("pakiet", "filmy zamówione wcześniej zostają bez zmian");
        SpotCatalog.FromOrigin(SpotCatalog.OriginOf("pakiet", "cokolwiek", SpotEnding.Demo))!.Aspect.Should().Be("9x16");
        foreach (var o in new[] { null, "", "agent:tip", "intro:grafik", "spot:nieznany:9x16:demo", "spot:glowny" }) SpotCatalog.FromOrigin(o).Should().BeNull();
        SpotCatalog.All.Should().OnlyContain(s => SpotCatalog.OriginOf(s.Key, "9x16", SpotEnding.Signup, true, true).Length <= 40, "kolumna Origin ma 40 znaków");
        var json = JsonDocument.Parse(SpotCatalog.EpisodeJson(new StudioVideo { Slug = "reklama-1" }, r)).RootElement;
        (json.GetProperty("format").GetString(), json.GetProperty("spot").GetString(), json.GetProperty("aspect").GetString()).Should().Be(("spot", "glowny-start", "4x5"));
    }

    private sealed class Db : IDbContextFactory<PortalDbContext>
    {
        private readonly DbContextOptions<PortalDbContext> _o = new DbContextOptionsBuilder<PortalDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        public PortalDbContext CreateDbContext() => new(_o);
    }

    [Fact]
    public async Task Ordering_goes_straight_to_render_and_does_not_repeat_the_same_version()
    {
        var db = new Db();
        var spots = new SpotVideos(db, new StudioJobs(db, null!, null!, Microsoft.Extensions.Logging.Abstractions.NullLogger<StudioJobs>.Instance), null!, null!);
        var (a, err) = await spots.CreateAsync("glowny", "9x16", SpotEnding.Demo);
        err.Should().BeNull();
        (await spots.CreateAsync("glowny", "9x16", SpotEnding.Demo)).VideoId.Should().Be(a, "ta sama wersja nie renderuje się dwa razy");
        (await spots.CreateAsync("glowny", "4x5", SpotEnding.Demo)).VideoId.Should().NotBe(a);
        (await spots.CreateAsync("nie-ma", "9x16", SpotEnding.Demo)).Error.Should().NotBeNull();
        await using var ctx = db.CreateDbContext();
        var v = await ctx.StudioVideos.FirstAsync(x => x.Id == a);
        v.Status.Should().Be(StudioVideoStatus.Rendering);
        v.Description.Should().Contain("Zobacz demo");
        (await ctx.StudioJobs.Where(j => j.VideoId == a).Select(j => j.Type).ToListAsync()).Should().Equal("render");
        v.Status = StudioVideoStatus.Failed;
        await ctx.SaveChangesAsync();
        (await spots.CreateAsync("glowny", "9x16", SpotEnding.Demo)).VideoId.Should().NotBe(a, "po błędzie można zamówić od nowa");
    }

    [Fact]
    public async Task Signup_ending_changes_the_caption()
    {
        var db = new Db();
        var (id, _) = await new SpotVideos(db, new StudioJobs(db, null!, null!, Microsoft.Extensions.Logging.Abstractions.NullLogger<StudioJobs>.Instance), null!, null!).CreateAsync("online", "9x16", SpotEnding.Signup);
        await using var ctx = db.CreateDbContext();
        (await ctx.StudioVideos.FirstAsync(x => x.Id == id)).Description.Should().Contain("Zacznij za darmo: hantly.pl").And.NotContain("demo");
    }

    /// <summary>Zakończenie „Napisz DEMO”: opis prosi o to samo co film, a publikacja nie dopisuje wezwania drugi raz.</summary>
    [Fact]
    public void Comment_ending_asks_for_the_comment_once()
    {
        foreach (var spot in SpotCatalog.All)
        {
            var caption = SpotCatalog.CaptionOf(spot, SpotEnding.Comment);
            caption.Should().Contain(PTScheduler.Portal.Services.Marketing.DemoCta.CaptionLine).And.NotContain("hantly.pl");
            PTScheduler.Portal.Services.Marketing.DemoCta.AddTo(caption).Should().Be(caption);
        }
        File.ReadAllText(Path.Combine(Root, "studio", "src", "spot", "spots.ts")).Should().Contain("ending(\"dm\"").And.Contain("ending(\"start\"");
        File.ReadAllText(Path.Combine(Root, "studio", "server", "server.mjs")).Should().Contain("-(start|dm)$", "lektor szuka scenariusza bez dopisku zakończenia");
    }

    /// <summary>Film o stronie: style to istniejące szablony, ekrany i klatki sprzętu są w paczce (folder „props”, bo „obj” pomijają git i Docker), a liczba szablonów w opisie jest prawdziwa.</summary>
    [Fact]
    public void Site_film_shows_real_templates()
    {
        var scene = Script("strona").GetProperty("scenes")[0];
        var templates = PTScheduler.Application.DTOs.SiteWidgets.Templates;
        string Asset(params string[] p) => Path.Combine([Root, "studio", "public", "spots", .. p]);
        foreach (var style in scene.GetProperty("styles").EnumerateArray().Select(x => x.GetProperty("key").GetString()!))
        {
            templates.Should().Contain(t => t.Key == style);
            foreach (var device in new[] { "pc", "tel" }) File.Exists(Asset("ui", $"site-{style}-{device}.webp")).Should().BeTrue(style);
        }
        foreach (var thing in new[] { "kettlebell", "mat", "glove", "bells" })
            foreach (var frame in Enumerable.Range(0, 21).Select(i => i.ToString("00")).Append("end"))
                File.Exists(Asset("props", thing, frame + ".webp")).Should().BeTrue($"{thing}/{frame}");
        for (var i = 1; i <= 5; i++) File.Exists(Asset("ui", $"visit-{i}.webp")).Should().BeTrue();
        SpotCatalog.Find("strona")!.Caption.Should().Contain($"{templates.Count} gotowych szablonów");
        // każde stuknięcie w obrazie ma swój dźwięk: styl, pakiet, rezerwacja
        int[] At(string name) => [.. scene.GetProperty(name).EnumerateArray().Select(x => x.ValueKind == JsonValueKind.Number ? x.GetInt32() : x.GetProperty("at").GetInt32())];
        At("taps").Should().Equal(At("styles").Where(x => x > 0).Concat(At("offers")).Concat(At("visit")));
        At("taps").Should().OnlyContain(x => x % 15 == 0, "stuknięcia wypadają na uderzenia");
    }

    /// <summary>
    /// Tekst lektora mieści się w montażu przy spokojnym tempie (ok. 15 znaków na sekundę) — te same zasady co placeVoice w rendererze:
    /// linia może wejść 0,7 s w następną, a renderer przyspiesza najwyżej o 15%.
    /// </summary>
    [Theory, MemberData(nameof(Keys))]
    public void Narration_fits_the_edit_and_reads_well(string key)
    {
        var spot = SpotCatalog.Find(key)!;
        foreach (var ending in Enum.GetValues<SpotEnding>())
        {
            var lines = SpotCatalog.VoiceScenes(spot, ending);
            double free = 0;
            for (var i = 0; i < lines.Count; i++)
            {
                var from = Math.Max(SpotCatalog.At(lines[i]) / 30.0, free);
                var room = (i + 1 < lines.Count ? SpotCatalog.At(lines[i + 1]) / 30.0 + 0.7 : spot.Seconds - 0.3) - from;
                var need = lines[i].Text.Length / 15.0;
                (need / 1.15).Should().BeLessThan(room, $"„{lines[i].Text}” ma {room:0.0} s");
                free = from + Math.Min(need, room) + 4 / 30.0;
            }
            lines.Should().OnlyContain(l => !l.Text.Any(char.IsDigit) && l.SpeechText == l.Text && l.NeedsVoice, "liczby i skróty lektor czyta różnie, a gotowy tekst nie przechodzi przez AI");
            string.Join(" ", lines.Select(l => l.Text)).Should().Contain("Hantly").And.NotContainAny("(a)", "łeś ", "łaś ");
            (lines[^1].Text.Contains("demo") || lines[^1].Text.Contains("działa")).Should().Be(ending != SpotEnding.Signup);
            lines[^1].Text.Contains("Napisz demo").Should().Be(ending == SpotEnding.Comment);
        }
    }

    [Fact]
    public void Voice_version_sends_its_lines_to_the_renderer()
    {
        var origin = SpotCatalog.OriginOf("odwolanie", "4x5", SpotEnding.Signup, voice: true);
        origin.Length.Should().BeLessThanOrEqualTo(40);
        var r = SpotCatalog.FromOrigin(origin)!;
        (r.Voice, r.Ending, r.Aspect).Should().Be((true, SpotEnding.Signup, "4x5"));
        SpotCatalog.FromOrigin(SpotCatalog.OriginOf("odwolanie", "4x5", SpotEnding.Signup))!.Voice.Should().BeFalse();
        var v = new StudioVideo { Slug = "reklama-1", Scenes = SpotCatalog.VoiceScenes(r.Spot, SpotEnding.Signup) };
        v.Scenes.Reverse(); // kolejność z bazy nie ma znaczenia — nagrania idą wg Order
        var voice = JsonDocument.Parse(SpotCatalog.EpisodeJson(v, r)).RootElement.GetProperty("voice");
        voice.EnumerateArray().Select(x => x.GetProperty("at").GetInt32()).Should().Equal(3, 78, 168);
        voice[2].GetProperty("text").GetString().Should().Be("Hantly. Zacznij za darmo.");
        var silent = JsonDocument.Parse(SpotCatalog.EpisodeJson(v, r with { Voice = false })).RootElement;
        (silent.TryGetProperty("voice", out var none) && none.ValueKind == JsonValueKind.Array).Should().BeFalse();
    }

    [Theory]
    [InlineData("Nieznany format filmu: spot", true)]
    [InlineData("ENOENT: no such file or directory, open '/data/episodes/x/timeline.json'", true)]
    [InlineData("Cannot read properties of undefined (reading 'length')", true)]
    [InlineData("Renderer nie odpowiada", false)]
    public void Old_renderer_gets_a_clear_message(string message, bool old) => RenderJobHandler.IsOldRenderer(message).Should().Be(old);

    /// <summary>Renderer aktualizuje się osobno; numer umiejętności musi się zgadzać po obu stronach, inaczej ostrzeżenie kłamie.</summary>
    [Fact]
    public void Portal_and_renderer_agree_on_the_api_number()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !Directory.Exists(Path.Combine(root.FullName, "studio", "server"))) root = root.Parent;
        File.ReadAllText(Path.Combine(root!.FullName, "studio", "server", "server.mjs")).Should().Contain($"const API = {RendererClient.RequiredApi};");
        RendererClient.Outdated(new(true, null, 0, null, 0, 0, "abc1234")).Should().BeTrue("wersja sprzed numerów");
        RendererClient.Outdated(new(true, null, 0, null, 0, 0, "abc1234", RendererClient.RequiredApi)).Should().BeFalse();
        RendererClient.Outdated(null).Should().BeFalse("brak odpowiedzi to inny problem");
    }
}

/// <summary>Dobór odbiorców: trenerzy, a nie wszyscy, którzy ćwiczą.</summary>
public class TrainerAudienceTests
{
    private static AdsClient.Interest I(string id, string name) => new(id, name, null);

    [Fact]
    public void Broad_fitness_is_left_out_and_jobs_come_first()
    {
        var picked = TrainerAudience.Pick(TrainerAudience.Find("personalni"),
        [
            I("1", "Fitness"), I("2", "Personal trainer"), I("3", "Siłownia"), I("4", "National Academy of Sports Medicine"),
            I("stanowisko:9", "Personal Trainer"), I("2", "Personal trainer"), I("5", "Kulturystyka")
        ]);
        picked.Select(p => p.Id).Should().Equal("stanowisko:9", "2", "4");
    }

    [Fact]
    public void Interests_and_jobs_are_joined_with_or()
    {
        var t = JsonDocument.Parse(AdsClient.Targeting(22, 55, [("2", "Personal trainer"), ("stanowisko:9", "Personal Trainer")], true, true)).RootElement;
        var spec = t.GetProperty("flexible_spec");
        spec.GetArrayLength().Should().Be(1, "dwa elementy znaczyłyby „i zainteresowanie, i stanowisko”");
        spec[0].GetProperty("interests")[0].GetProperty("id").GetString().Should().Be("2");
        spec[0].GetProperty("work_positions")[0].GetProperty("id").GetString().Should().Be("9");
        AdsClient.AudienceLabel("stanowisko:9", "Personal Trainer").Should().Be("Personal Trainer (stanowisko)");
    }

    [Fact]
    public void Jobs_alone_do_not_send_empty_interests()
    {
        var spec = JsonDocument.Parse(AdsClient.Targeting(22, 55, [("stanowisko:9", "Personal Trainer")], true, true)).RootElement.GetProperty("flexible_spec")[0];
        spec.TryGetProperty("interests", out _).Should().BeFalse();
    }

    [Fact]
    public void Poland_campaign_is_ready_to_go_with_film_and_test_sets()
    {
        var c = CampaignService.FromTemplate(CampaignService.Poland);
        (c.Goal, c.Visual, c.TestSets, c.Cities).Should().Be((CampaignService.FormGoal, "film", true, ""));
        CampaignService.Validate(c).Should().Be("Wybierz film ze Studia.");
        c.FilmId = 1;
        CampaignService.Validate(c).Should().BeNull();
        CampaignService.Total(c).Should().Be(300);
        CampaignService.TemplateOf(CampaignService.Poland)!.Variants.Should().OnlyContain(v => v.Headline.Length <= 40 && v.Body.Length <= 150, "tyle widać bez „więcej”");
    }
}
