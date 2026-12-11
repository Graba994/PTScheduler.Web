using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PTScheduler.Portal.Data;
using PTScheduler.Portal.Entities;
using PTScheduler.Portal.Services;
using PTScheduler.Portal.Services.Studio;
using Xunit;

namespace PTScheduler.Tests;

/// <summary>Studio reklam — poradniki 30 s: katalog scenariuszy, sceny filmu, zrzuty kroków w episode.json.</summary>
public partial class StudioTipsTests
{
    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "PTScheduler.Portal")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Nie znaleziono katalogu repozytorium.");
    }

    [Fact]
    public void Catalog_HasManyTips_WithUniqueKeysAndSaneSteps()
    {
        var all = TipCatalog.All;
        all.Count.Should().BeGreaterThanOrEqualTo(20, "wiele scenariuszy do wyboru");
        all.Select(t => t.Key).Should().OnlyHaveUniqueItems();
        all.Select(t => t.Number).Should().Equal(Enumerable.Range(1, all.Count));
        all.Should().Contain(t => t.As == "client", "poradniki także dla klientów trenera");
        foreach (var t in all)
        {
            t.Key.Should().MatchRegex("^[a-z0-9-]+$");
            t.As.Should().BeOneOf("trainer", "owner", "client");
            t.Category.Should().NotBeNullOrWhiteSpace();
            t.Title.Should().NotBeNullOrWhiteSpace();
            t.Hook.Should().NotBeNullOrWhiteSpace();
            t.Done.Length.Should().BeInRange(1, 70, $"finał „{t.Key}” mieści się w kadrze");
            t.Steps.Count.Should().BeInRange(1, 8, t.Key);
            t.Steps[0].Path.Should().NotBeNullOrWhiteSpace($"pierwszy krok „{t.Key}” otwiera stronę");
            foreach (var s in t.Steps)
            {
                TipCatalog.StripStars(s.Caption).Length.Should().BeInRange(1, 34, $"napis kroku w „{t.Key}”");
                s.Say.Should().NotBeNullOrWhiteSpace();
                if (s.Path is not null) s.Path.Should().StartWith("/").And.NotStartWith("//");
                if (s.Action is not null) s.Action.Should().BeOneOf("click", "fill", "select", "look");
            }
            // ok. 30 s: lektor czyta ok. 2,6 słowa na sekundę
            AdRules.Length(new[] { t.Hook, t.Done }.Concat(t.Steps.Select(s => s.Say))).Seconds.Should().BeLessThanOrEqualTo(40, t.Key);
        }
    }

    [Fact]
    public void Catalog_EveryPathExistsInTrainerApp()
    {
        var templates = Directory.EnumerateFiles(Path.Combine(Root(), "PTScheduler.Web", "Components"), "*.razor", SearchOption.AllDirectories)
            .SelectMany(f => PageDirective().Matches(File.ReadAllText(f)).Select(m => m.Groups[1].Value))
            .Select(p => new Regex("^" + Regex.Replace(Regex.Escape(p), @"\\\{[^}]+}", "[^/]+") + "$", RegexOptions.IgnoreCase))
            .ToList();
        var paths = TipCatalog.All.SelectMany(t => t.Steps).Select(s => s.Path).OfType<string>()
            .Select(p => p.Split('?')[0]).Distinct().ToList();
        paths.Should().NotBeEmpty();
        paths.Where(p => !templates.Any(r => r.IsMatch(p))).Should().BeEmpty("robot poradnika odwiedza tylko istniejące ekrany");
    }

    [Fact]
    public void Scenes_IntroStepsDone_WithShotPerStep()
    {
        var tip = TipCatalog.Find("dodaj-klienta")!;
        var scenes = TipCatalog.Scenes(tip);
        scenes.Should().HaveCount(tip.Steps.Count + 2);
        string Tpl(StudioScene s) => AdRules.Template(AdRules.StoryOf(JsonNode.Parse(s.StoryJson)));
        Tpl(scenes[0]).Should().Be("tip-intro");
        Tpl(scenes[^1]).Should().Be("tip-done");
        scenes.Skip(1).SkipLast(1).Select(Tpl).Should().OnlyContain(t => t == "tip-step");
        scenes.Select(s => s.Kind).Should().Equal(new[] { "hook" }.Concat(tip.Steps.Select(_ => "fact")).Append("outro"));
        var step = AdRules.StoryOf(JsonNode.Parse(scenes[2].StoryJson));
        AdRules.Str(step["shot"]).Should().Be("tip-2.png");
        step["total"]!.GetValue<int>().Should().Be(tip.Steps.Count);
        scenes[2].Text.Should().Be(tip.Steps[1].Say);
        scenes.Should().OnlyContain(s => s.NeedsVoice && s.Headline.Length <= 22);
        scenes.Select(s => AdRules.Template(AdRules.StoryOf(JsonNode.Parse(s.StoryJson)))).Should().OnlyContain(t => AdRules.EditableTemplates.Contains(t));
    }

    [Theory]
    [InlineData(1, "1 krok")]
    [InlineData(3, "3 kroki")]
    [InlineData(5, "5 kroków")]
    [InlineData(12, "12 kroków")]
    [InlineData(22, "22 kroki")]
    public void Steps_PolishPlural(int n, string text) => TipCatalog.Steps(n).Should().Be(text);

    [Theory]
    [InlineData("tip-1.png", true)]
    [InlineData("tip-12.png", true)]
    [InlineData("tip-.png", false)]
    [InlineData("tip-1.jpg", false)]
    [InlineData("../tip-1.png", false)]
    [InlineData("video.mp4", false)]
    public void IsTipShot_OnlyStepFiles(string name, bool ok) => RendererClient.IsTipShot(name).Should().Be(ok);

    [Fact]
    public void EpisodeJson_ListsOnlyExistingTipShots()
    {
        var v = new StudioVideo { Slug = "reklama-tip", Title = "Poradnik #1" };
        var scenes = TipCatalog.Scenes(TipCatalog.Find("dodaj-klienta")!);
        var json = AdRules.EpisodeJson(v, scenes, "https://hantly.pl", "hantly", new Dictionary<string, (int, int)>(), new { sfx = Array.Empty<string>() },
            new Dictionary<string, (int, int)> { ["tip-1.png"] = (780, 1688), ["tip-9.png"] = (780, 1688) });
        var root = JsonNode.Parse(json)!;
        var tips = root["tipShots"]!.AsObject();
        tips.Select(p => p.Key).Should().Equal("tip-1.png");
        tips["tip-1.png"]!["h"]!.GetValue<int>().Should().Be(1688);
        root["scenes"]![1]!["story"]!["template"]!.GetValue<string>().Should().Be("tip-step");
    }

    [Fact]
    public void MergeTexts_KeepsShotAndBox()
    {
        var original = new JsonObject { ["template"] = "tip-step", ["shot"] = "tip-1.png", ["box"] = new JsonObject { ["x"] = 0.1 }, ["caption"] = "Klienci" };
        var edited = new JsonObject { ["template"] = "tip-step", ["shot"] = "inny.png", ["box"] = null, ["caption"] = "Klienci → *Dodaj*" };
        var merged = AdRules.MergeTexts(original, edited);
        AdRules.Str(merged["shot"]).Should().Be("tip-1.png");
        merged["box"]!["x"]!.GetValue<double>().Should().Be(0.1);
        AdRules.Str(merged["caption"]).Should().Be("Klienci → *Dodaj*");
    }

    [Fact]
    public void PngSize_ReadsHeader()
    {
        var path = Path.Combine(Path.GetTempPath(), $"tip-{Guid.NewGuid():N}.png");
        byte[] head = [0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R', 0, 0, 3, 12, 0, 0, 6, 152];
        File.WriteAllBytes(path, head);
        try { TipVideos.PngSize(path).Should().Be((780, 1688)); }
        finally { File.Delete(path); }
        TipVideos.PngSize(Path.Combine(Path.GetTempPath(), "nie-ma-takiego.png")).Should().BeNull();
    }

    private static ServiceProvider Build()
    {
        var services = new ServiceCollection();
        var name = Guid.NewGuid().ToString();
        services.AddDbContextFactory<PortalDbContext>(o => o.UseInMemoryDatabase(name));
        services.AddLogging();
        services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
        services.AddHttpClient();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Studio:DataDir"] = Path.Combine(Path.GetTempPath(), "studio-tips-" + name) }).Build());
        services.AddScoped<SiteSettingsService>();
        services.AddScoped<EmailService>();
        services.AddScoped<AiService>();
        services.AddScoped(_ => (InstagramService)null!);
        services.AddScoped(_ => (TenantService)null!);
        services.AddScoped(_ => (TenantDemoService)null!);
        services.AddScoped(_ => (PublicDemoService)null!);
        services.AddStudioReklam(backgroundServices: false);
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task Create_MakesTipVideo_AndQueuesRobot_NoAi()
    {
        using var sp = Build();
        using var scope = sp.CreateScope();
        var tips = scope.ServiceProvider.GetRequiredService<TipVideos>();
        var (id, error) = await tips.CreateAsync("klient-rezerwacja");
        error.Should().BeNull();

        var db = await scope.ServiceProvider.GetRequiredService<IDbContextFactory<PortalDbContext>>().CreateDbContextAsync();
        var v = await db.StudioVideos.Include(x => x.Scenes).FirstAsync(x => x.Id == id);
        v.TipKey.Should().Be("klient-rezerwacja");
        v.Status.Should().Be(StudioVideoStatus.Writing);
        v.Title.Should().StartWith("Poradnik #");
        v.Scenes.Should().HaveCount(TipCatalog.Find("klient-rezerwacja")!.Steps.Count + 2);
        (await db.StudioJobs.SingleAsync()).Type.Should().Be("tipshots");
        (await db.StudioPromotions.SingleAsync()).Kind.Should().Be(StudioKind.Video);
        (await tips.MadeAsync()).Should().ContainKey("klient-rezerwacja");

        // poradnika nie przepisuje AI — poprawki tylko ręcznie
        v.Status = StudioVideoStatus.ScriptReview;
        await db.SaveChangesAsync();
        (await scope.ServiceProvider.GetRequiredService<StudioVideos>().RewriteAsync(id, "krócej")).Should().Contain("ręcznie");
        (await tips.CreateAsync("nie-ma")).Error.Should().NotBeNull();
    }

    [GeneratedRegex("@page\\s+\"([^\"]+)\"")]
    private static partial Regex PageDirective();
}
