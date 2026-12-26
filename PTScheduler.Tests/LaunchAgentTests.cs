using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PTScheduler.Portal.Data;
using PTScheduler.Portal.Entities;
using PTScheduler.Portal.Services;
using PTScheduler.Portal.Services.Marketing;
using PTScheduler.Portal.Services.Social;
using PTScheduler.Portal.Services.Studio;
using Xunit;

namespace PTScheduler.Tests;

/// <summary>Agent startu: fazy kampanii, kolejne tematy bez powtórek, briefy i bezpieczny przebieg bez AI.</summary>
public class LaunchAgentTests
{
    private static readonly DateTime Launch = LaunchAgent.DefaultLaunchUtc; // 1 stycznia 00:00 czasu polskiego

    [Theory]
    [InlineData("2026-12-01T10:00:00Z", LaunchPlan.Phase.Teaser, 31)]
    [InlineData("2026-12-17T10:00:00Z", LaunchPlan.Phase.Teaser, 15)]
    [InlineData("2026-12-18T10:00:00Z", LaunchPlan.Phase.Countdown, 14)]
    [InlineData("2026-12-31T22:30:00Z", LaunchPlan.Phase.Countdown, 1)] // 31.12 23:30 w Polsce
    [InlineData("2026-12-31T23:30:00Z", LaunchPlan.Phase.Launch, 0)]    // 1.01 00:30 w Polsce
    [InlineData("2027-01-08T10:00:00Z", LaunchPlan.Phase.Launch, -7)]
    [InlineData("2027-01-09T10:00:00Z", LaunchPlan.Phase.Growth, -8)]
    public void Phases_CountedInPolishDays(string now, LaunchPlan.Phase phase, int days)
    {
        var n = DateTime.Parse(now, null, System.Globalization.DateTimeStyles.AdjustToUniversal);
        LaunchPlan.DaysTo(Launch, n).Should().Be(days);
        LaunchPlan.PhaseOf(Launch, n).Should().Be(phase);
    }

    [Fact]
    public void NextTopic_GoesThroughAll_ThenOldest()
    {
        var topics = LaunchPlan.Topics(LaunchPlan.Phase.Countdown);
        var used = new List<string>();
        for (var i = 0; i < topics.Length; i++) used.Insert(0, LaunchPlan.NextTopic(LaunchPlan.Phase.Countdown, used).Key);
        used.Should().OnlyHaveUniqueItems().And.HaveCount(topics.Length);
        LaunchPlan.NextTopic(LaunchPlan.Phase.Countdown, used).Key.Should().Be(used[^1], "po wszystkich — najdawniej użyty");
        foreach (var p in Enum.GetValues<LaunchPlan.Phase>())
            LaunchPlan.Topics(p).Select(t => t.Key).Should().OnlyHaveUniqueItems().And.NotBeEmpty();
    }

    [Fact]
    public void Briefs_HaveCountdownPromoAndRightCta()
    {
        var topic = LaunchPlan.Topics(LaunchPlan.Phase.Countdown)[0];
        var countdown = LaunchPlan.Brief(LaunchPlan.Phase.Countdown, topic, 5, "Cena założycielska: -40% na zawsze, zostało 12 miejsc", "https://hantly.pl");
        countdown.Should().Contain("5 dni").And.Contain("-40%").And.Contain("https://hantly.pl/start");
        var teaser = LaunchPlan.Brief(LaunchPlan.Phase.Teaser, LaunchPlan.Topics(LaunchPlan.Phase.Teaser)[0], 30, "Cena -40%", "https://hantly.pl");
        teaser.Should().NotContain("-40%", "w fazie zaciekawienia bez ceny").And.Contain("/start");
        LaunchPlan.Brief(LaunchPlan.Phase.Launch, LaunchPlan.Topics(LaunchPlan.Phase.Launch)[0], 0, null, "https://hantly.pl")
            .Should().Contain("Zapisy są otwarte").And.NotContain("/start");
        LaunchPlan.PostBrief(LaunchPlan.Phase.Countdown, 1, null, "https://hantly.pl").Should().Contain("1 dzień");
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("""{"ok":true,"issues":[]}""", true)]
    [InlineData("""{"ok":false,"issues":[{"scene":1,"severity":"niska","problem":"x"}]}""", true)]
    [InlineData("""{"ok":false,"issues":[{"scene":1,"severity":"wysoka","problem":"tekst ucięty"}]}""", false)]
    [InlineData("zepsuty", false)]
    public void QaPassed_BlocksSeriousIssuesOnly(string? qa, bool ok) => LaunchAgent.QaPassed(qa).Should().Be(ok);

    [Fact]
    public void TopicOf_ReadsOrigin()
    {
        LaunchAgent.TopicOf("agent:t-chaos").Should().Be("t-chaos");
        LaunchAgent.TopicOf(null).Should().BeNull();
        LaunchAgent.TopicOf("panel").Should().BeNull();
    }

    private static ServiceProvider Build()
    {
        var services = new ServiceCollection();
        var name = Guid.NewGuid().ToString();
        services.AddDbContextFactory<PortalDbContext>(o => o.UseInMemoryDatabase(name));
        services.AddLogging();
        services.AddMemoryCache();
        services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
        services.AddHttpClient();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["Studio:DataDir"] = Path.Combine(Path.GetTempPath(), "launch-agent-" + name) }).Build());
        services.AddScoped<SiteSettingsService>();
        services.AddScoped<EmailService>();
        services.AddScoped<AiService>();
        services.AddScoped<FunnelService>();
        services.AddScoped<PromotionService>();
        services.AddScoped<RegistrationLockService>();
        services.AddScoped(_ => (InstagramService)null!);
        services.AddScoped(_ => (TenantService)null!);
        services.AddScoped(_ => (TenantDemoService)null!);
        services.AddScoped(_ => (PublicDemoService)null!);
        services.AddScoped(_ => (FilmPublisher)null!);
        services.AddStudioReklam(backgroundServices: false);
        services.AddScoped<InstagramAi>();
        services.AddScoped<LinkService>();
        services.AddScoped<MessagesClient>();
        services.AddScoped<DmService>();
        services.AddScoped<LaunchAgent>();
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task Run_WhenOff_DoesNothing_AndWithoutAiOrVoice_SkipsSafely()
    {
        using var sp = Build();
        using var scope = sp.CreateScope();
        var agent = scope.ServiceProvider.GetRequiredService<LaunchAgent>();

        (await agent.RunAsync()).Should().Equal("Agent jest wyłączony.");

        await agent.SaveOptionsAsync(new LaunchAgent.Options(LaunchAgent.Drafts, null, 1, 1, true, Posts: false));
        var log = await agent.RunAsync();
        log.Should().Contain(l => l.StartsWith("Reklama pominięta")).And.Contain(l => l.StartsWith("Poradnik pominięty"));
        (await agent.LogAsync()).Should().HaveCount(log.Count);

        await using var db = await scope.ServiceProvider.GetRequiredService<IDbContextFactory<PortalDbContext>>().CreateDbContextAsync();
        (await db.StudioVideos.CountAsync()).Should().Be(0, "bez AI i głosu agent nie zleca filmów");
        (await agent.LaunchAtAsync()).Should().Be(LaunchAgent.DefaultLaunchUtc);
    }

    [Fact]
    public async Task Options_RoundTrip_WithLimits()
    {
        using var sp = Build();
        using var scope = sp.CreateScope();
        var agent = scope.ServiceProvider.GetRequiredService<LaunchAgent>();
        var at = new DateTime(2027, 1, 15, 8, 0, 0, DateTimeKind.Utc);
        await agent.SaveOptionsAsync(new LaunchAgent.Options("auto", at, 99, -3, false, true));
        var o = await agent.OptionsAsync();
        o.Should().BeEquivalentTo(new LaunchAgent.Options(LaunchAgent.Auto, at, 7, 0, false, true));
        (await agent.LaunchAtAsync()).Should().Be(at);
        await agent.SaveOptionsAsync(o with { Mode = "cokolwiek" });
        (await agent.OptionsAsync()).Mode.Should().Be(LaunchAgent.Off);
    }
}
