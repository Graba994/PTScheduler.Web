using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PTScheduler.Portal.Components.Home;
using PTScheduler.Portal.Data;
using PTScheduler.Portal.Entities;
using PTScheduler.Portal.Services;
using PTScheduler.Portal.Services.Social;
using PTScheduler.Portal.Services.Studio;
using Xunit;

namespace PTScheduler.Tests;

/// <summary>Strona ofertowa, etap 2: film z aplikacji, nagłówek pasujący do reklamy, „Kto to robi”.</summary>
public class HomeLandingStage2Tests
{
    private static ServiceProvider Build()
    {
        var services = new ServiceCollection();
        var name = Guid.NewGuid().ToString();
        services.AddDbContextFactory<PortalDbContext>(o => o.UseInMemoryDatabase(name));
        services.AddLogging();
        services.AddMemoryCache();
        services.AddScoped<SiteSettingsService>();
        services.AddScoped<LandingAngleService>();
        return services.BuildServiceProvider();
    }

    private static Task<PortalDbContext> Db(IServiceProvider sp) =>
        sp.GetRequiredService<IDbContextFactory<PortalDbContext>>().CreateDbContextAsync();

    [Fact]
    public void Film_captions_start_exactly_where_the_film_changes_screens()
    {
        var tour = File.ReadAllText(Path.Combine(Root(), "studio", "src", "tour", "Tour.tsx"));
        var frames = Regex.Match(tour, @"CHAPTERS = \[([\d, ]+)\]").Groups[1].Value.Split(',').Select(x => int.Parse(x.Trim())).ToArray();
        HomeFilm.Chapters.Select(c => (int)Math.Round(c.At * 30)).Should().Equal(frames);
        frames.Last().Should().BeLessThan(int.Parse(Regex.Match(tour, @"frames: (\d+)").Groups[1].Value));
    }

    [Fact]
    public void Every_picture_used_by_the_new_sections_exists()
    {
        var files = HomeSite.Styles.SelectMany(s => new[] { $"/img/lp/strona-{s.Key}.webp", $"/img/lp/strona-{s.Key}-tel.webp" })
            .Concat(HomeGroups.Steps.Select(s => s.Image))
            .Concat(LandingAngles.All.SelectMany(a => a.Screens).Select(s => s.Image))
            .Concat(["/img/lp/film-hantly.mp4", "/img/lp/film-hantly.webm", "/img/lp/film-hantly.webp", "/img/lp/import-klienci.webp", "/img/lp/zajecia-trener.webp"]);
        files.Distinct().Where(f => !File.Exists(Path.Combine(Root(), "PTScheduler.Portal", "wwwroot", f.TrimStart('/')))).Should().BeEmpty();
    }

    [Fact]
    public void Group_demo_always_offers_exactly_one_next_move() =>
        HomeGroups.Steps.Should().OnlyContain(s => (s.Tap != null && s.TapLabel != null) ^ (s.Next != null));

    [Theory]
    [InlineData("grupy", null, "grupy")]
    [InlineData("excel", null, "excel")]
    [InlineData("demo", null, null)]
    [InlineData(null, null, null)]
    [InlineData("demo", "strona", "strona")]   // ogólna kampania z filmem o stronie trenera
    [InlineData("online", "grupowe", "grupy")] // film mówi najdokładniej, co ktoś zobaczył
    [InlineData("grupy", "glowny", "grupy")]   // film ogólny nie zmienia tematu kampanii
    [InlineData(null, "grafik", null)]         // to samo, co zwykły nagłówek
    public void Header_follows_film_then_campaign(string? template, string? spot, string? expected)
    {
        var origin = spot is null ? null : SpotCatalog.OriginOf(spot, SpotCatalog.Wide, SpotEnding.Demo);
        LandingAngles.Of(template, origin)?.Key.Should().Be(expected);
        if (expected is null) LandingAngles.Of(template, origin).Should().BeNull();
    }

    [Fact]
    public void Address_variant_works_for_every_link_target_and_nothing_else()
    {
        foreach (var (path, _) in LinkService.Targets.Where(t => t.Path.Contains("dla=")))
        {
            LandingAngles.Find(path[(path.IndexOf("dla=") + 4)..]).Should().NotBeNull(path);
            LinkService.Redirect(path, "abcd12").Should().Be(path + "&src=abcd12");
        }
        LandingAngles.Find("Grupy ").Should().NotBeNull();
        LandingAngles.Find("<script>").Should().BeNull();
        LandingAngles.Find(null).Should().BeNull();
    }

    [Fact]
    public void Campaign_can_lead_to_the_home_page_also_with_a_promotion()
    {
        CampaignService.GoalOf("strona").Target.Should().Be("/");
        CampaignService.TargetOf(new AdCampaign { Goal = "strona" }).Should().Be("/");
        CampaignService.TargetOf(new AdCampaign { Goal = "strona", PromoCode = "START27" }).Should().Be("/promo/START27?dalej=/");
        CampaignService.GoalOf("nieznany").Key.Should().Be("lista");
    }

    [Fact]
    public async Task Visitor_from_campaign_link_gets_header_of_that_campaign()
    {
        using var sp = Build();
        await using (var db = await Db(sp))
        {
            db.TrackedLinks.AddRange(
                new TrackedLink { Id = 11, Code = "grupa1", Channel = "reklama", Label = "Kampania: pilates" },
                new TrackedLink { Id = 12, Code = "zestaw", Channel = "reklama", Label = "Zestaw B" },
                new TrackedLink { Id = 13, Code = "bio123", Channel = "bio", Label = "Link w bio" });
            db.StudioVideos.Add(new StudioVideo { Id = 5, Slug = "s", Origin = SpotCatalog.OriginOf("strona", SpotCatalog.Wide, SpotEnding.Demo) });
            db.AdPromotions.Add(new AdPromotion { Id = 7, LinkId = 99, SetsJson = """[{"Key":"b","Label":"B","LinkId":12}]""" });
            db.AdCampaigns.AddRange(
                new AdCampaign { Id = 1, Name = "Pilates", Template = "grupy", LinksJson = """{"google":11}""" },
                new AdCampaign { Id = 2, Name = "Strona", Template = "demo", Visual = "film", FilmId = 5, PromotionId = 7 });
            await db.SaveChangesAsync();
        }
        using var scope = sp.CreateScope();
        var angles = scope.ServiceProvider.GetRequiredService<LandingAngleService>();
        (await angles.ForAsync(null, "GRUPA1"))!.Key.Should().Be("grupy");
        (await angles.ForAsync(null, "zestaw"))!.Key.Should().Be("strona", "link zestawu testowego należy do promocji kampanii");
        (await angles.ForAsync(null, "bio123")).Should().BeNull();
        (await angles.ForAsync(null, "zmyslony")).Should().BeNull();
        (await angles.ForAsync("online", "grupa1"))!.Key.Should().Be("online", "wariant wpisany w adresie ma pierwszeństwo");
    }

    [Fact]
    public async Task Author_section_starts_with_the_approved_text_and_the_panel_has_the_last_word()
    {
        using var sp = Build();
        using var scope = sp.CreateScope();
        var settings = scope.ServiceProvider.GetRequiredService<SiteSettingsService>();
        var start = await SiteAuthor.LoadAsync(settings);
        start.Visible.Should().BeTrue();
        start.HasPhoto.Should().BeFalse();
        start.Name.Should().Be("Patryk");
        start.Paragraphs.Should().HaveCount(4);
        start.Text.Length.Should().BeLessThan(SiteAuthor.MaxText, "inaczej Panel uciąłby tekst przy zapisie");

        await SiteAuthor.SaveAsync(settings, false, start.Name, start.Text);
        (await SiteAuthor.LoadAsync(settings)).Visible.Should().BeFalse();
        await SiteAuthor.SetPhotoAsync(settings, [1, 2, 3]);
        (await SiteAuthor.PhotoAsync(settings, admin: false)).Should().BeNull("zdjęcie nie jest publiczne przed włączeniem sekcji");
        (await SiteAuthor.PhotoAsync(settings, admin: true)).Should().Equal(1, 2, 3);

        await SiteAuthor.SaveAsync(settings, true, "Jan", "  ");
        (await SiteAuthor.LoadAsync(settings)).Visible.Should().BeFalse();
        await SiteAuthor.SaveAsync(settings, true, " Jan ", "Pierwszy akapit.\r\n\r\nDrugi akapit.");
        var a = await SiteAuthor.LoadAsync(settings);
        a.Visible.Should().BeTrue();
        a.HasPhoto.Should().BeTrue();
        a.Paragraphs.Should().Equal("Pierwszy akapit.", "Drugi akapit.");
        (await SiteAuthor.PhotoAsync(settings, admin: false)).Should().NotBeNull();

        await SiteAuthor.SetPhotoAsync(settings, null);
        (await SiteAuthor.LoadAsync(settings)).HasPhoto.Should().BeFalse();
    }

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "PTScheduler.Portal"))) dir = dir.Parent;
        return dir!.FullName;
    }
}
