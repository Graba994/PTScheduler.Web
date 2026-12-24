using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PTScheduler.Portal.Data;
using PTScheduler.Portal.Entities;
using PTScheduler.Portal.Services;
using PTScheduler.Portal.Services.Marketing;
using PTScheduler.Portal.Services.Social;
using Xunit;

namespace PTScheduler.Tests;

/// <summary>Automaty marketingu: „DEMO” w komentarzu, znaczek w mailach, ciepli odbiorcy Meta i seria maili z narzędzi.</summary>
public class MarketingAutomationTests
{
    private static ServiceProvider Build()
    {
        var services = new ServiceCollection();
        var name = Guid.NewGuid().ToString();
        services.AddDbContextFactory<PortalDbContext>(o => o.UseInMemoryDatabase(name));
        services.AddLogging();
        services.AddMemoryCache();
        services.AddSingleton<Microsoft.AspNetCore.DataProtection.IDataProtectionProvider>(new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider());
        services.AddHttpClient();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Portal:PublicUrl"] = "https://hantly.pl" }).Build());
        services.AddScoped<SiteSettingsService>();
        services.AddScoped<EmailService>();
        services.AddScoped<AiService>();
        services.AddScoped<InstagramAi>();
        services.AddScoped<LinkService>();
        services.AddScoped<MessagesClient>();
        services.AddScoped<FunnelService>();
        services.AddScoped<PromotionService>();
        services.AddScoped(_ => (InstagramService)null!);
        services.AddScoped<DmService>();
        services.AddScoped<LeadService>();
        return services.BuildServiceProvider();
    }

    // ── 1. „DEMO” w komentarzu ───────────────────────────────────────

    [Fact]
    public void DemoLineGoesBeforeHashtagsOnce()
    {
        var caption = "Klient odwołuje o 6:55. Znowu.\n#trener #hantly";
        var once = DemoCta.AddTo(caption);
        once.Should().Be("Klient odwołuje o 6:55. Znowu.\n\n" + DemoCta.CaptionLine + "\n\n#trener #hantly");
        DemoCta.AddTo(once).Should().Be(once, "drugi raz nie dopisujemy");
        DemoCta.AddTo("Bez hasztagów").Should().EndWith(DemoCta.CaptionLine);
        DemoCta.AddToPinned("").Should().Be(DemoCta.PinnedLine);
        DemoCta.AddToPinned("Pytania? Pisz śmiało.").Should().EndWith(DemoCta.PinnedLine);
        DemoCta.AddToPinned("Napisz DEMO pod spodem").Should().Be("Napisz DEMO pod spodem");
    }

    [Fact]
    public async Task DemoRuleIsCreatedOnceWithTrackedLinkToDemo()
    {
        await using var sp = Build();
        var dm = sp.GetRequiredService<DmService>();
        (await dm.EnsureDemoRuleAsync("Cena założycielska: −40% na zawsze")).Should().BeTrue();
        (await dm.EnsureDemoRuleAsync()).Should().BeFalse("reguła już jest — nie nadpisujemy zmian właściciela");
        var rule = await dm.DemoRuleAsync();
        rule!.Keyword.Should().Be("DEMO");
        rule.Target.Should().Be("/demo");
        rule.LinkId.Should().NotBeNull();
        rule.Message.Should().Contain(LinkService.Placeholder).And.Contain("−40% na zawsze");
        DmService.Matches("demo poproszę!", rule.Keyword).Should().BeTrue();
        DmService.Matches("demonstracja", rule.Keyword).Should().BeFalse();
    }

    [Fact]
    public async Task DemoRuleIsNotCreatedWhenSwitchedOff()
    {
        await using var sp = Build();
        await sp.GetRequiredService<SiteSettingsService>().SetAsync(SiteSettingsService.Keys.MarketingDemoCta, "false");
        (await sp.GetRequiredService<DmService>().EnsureDemoRuleAsync()).Should().BeFalse();
        (await sp.GetRequiredService<DmService>().DemoRuleAsync()).Should().BeNull();
    }

    // ── 2. Znaczek w mailach do klientów ─────────────────────────────

    [Fact]
    public void EmailBadgeIsSmallEncodedLinkOrNothing()
    {
        PTScheduler.Infrastructure.Services.EmailTemplateService.BadgeHtml(null).Should().BeEmpty();
        PTScheduler.Infrastructure.Services.EmailTemplateService.BadgeHtml(("Zrobione", "javascript:alert(1)")).Should().BeEmpty();
        var html = PTScheduler.Infrastructure.Services.EmailTemplateService.BadgeHtml(("Aplikacja zrobiona w Hantly — zrób swoją", "https://hantly.pl/?ref=ola&x=1"));
        html.Should().Contain("href=\"https://hantly.pl/?ref=ola&amp;x=1\"").And.Contain("Aplikacja zrobiona w Hantly");
    }

    // ── 3. Ciepli odbiorcy Meta ──────────────────────────────────────

    [Fact]
    public void WarmAudienceRuleUsesEngagementWithoutPixel()
    {
        var json = JsonDocument.Parse(AdsClient.EngagementRule("1784", "555", ["v1", "v2"], 180)).RootElement;
        var rules = json.GetProperty("inclusions").GetProperty("rules");
        json.GetProperty("inclusions").GetProperty("operator").GetString().Should().Be("or");
        rules.GetArrayLength().Should().Be(3);
        rules[0].GetProperty("event_sources")[0].GetProperty("type").GetString().Should().Be("ig_business");
        rules[1].GetProperty("event_sources")[0].GetProperty("type").GetString().Should().Be("page");
        rules[2].GetProperty("event_sources").GetArrayLength().Should().Be(2);
        rules[2].GetProperty("filter").GetProperty("filters")[0].GetProperty("value").GetString().Should().Be("video_view_50_percent");
        rules[0].GetProperty("retention_seconds").GetInt32().Should().Be(180 * 86400);
        json.ToString().Should().NotContain("pixel");

        var noVideos = JsonDocument.Parse(AdsClient.EngagementRule(null, "555", [], 30)).RootElement;
        noVideos.GetProperty("inclusions").GetProperty("rules").GetArrayLength().Should().Be(1);
    }

    [Fact]
    public void WarmTargetingAddsCustomAudience()
    {
        var t = JsonDocument.Parse(AdsClient.Targeting(22, 45, [], true, true, "aud1")).RootElement;
        t.GetProperty("custom_audiences")[0].GetProperty("id").GetString().Should().Be("aud1");
        JsonDocument.Parse(AdsClient.Targeting(22, 45, [], true, true)).RootElement.TryGetProperty("custom_audiences", out _).Should().BeFalse();
        AdsService.WarmSignature("ig", "pg", ["b", "a"]).Should().Be(AdsService.WarmSignature("ig", "pg", ["a", "b"]));
    }

    [Fact]
    public void WarmTemplateAndValidation()
    {
        var c = CampaignService.FromTemplate("ciepli");
        c.Warm.Should().BeTrue();
        c.Platforms.Should().Be("meta");
        c.Visual = "grafika";
        c.ImageId = 1;
        CampaignService.Validate(c).Should().BeNull();
        c.Platforms = "tiktok";
        CampaignService.Validate(c).Should().Contain("Ciepli odbiorcy");
    }

    // ── 4. Narzędzia → e-mail i seria ────────────────────────────────

    [Fact]
    public void ServerCalculatorMatchesThePageDefaults()
    {
        var r = LeadService.Rate(new LeadService.RateInput(8000, 2500, 12, 20, 46, 10, 6))!;
        r.Price.Should().Be(175);
        r.Pack8.Should().Be(1330);
        r.Pack12.Should().Be(1890);
        r.Pair.Should().Be(115);
        r.Hourly.Should().Be(87);
        r.Sessions.Should().Be(69);
        r.Revenue.Should().Be(11935);
        LeadService.Rate(new LeadService.RateInput(8000, 2500, 12, 0, 46, 10, 6)).Should().BeNull();
    }

    [Fact]
    public void SeriesTimingAndQuietHours()
    {
        var created = new DateTime(2026, 12, 24, 10, 0, 0, DateTimeKind.Utc);
        LeadService.NextAt(created, 0).Should().Be(created.AddDays(1));
        LeadService.NextAt(created, 4).Should().Be(created.AddDays(13));
        LeadService.NextAt(created, 5).Should().BeNull();
        LeadService.SendingHours(new DateTime(2026, 12, 24, 9, 0, 0, DateTimeKind.Utc)).Should().BeTrue();   // 10:00 w Polsce
        LeadService.SendingHours(new DateTime(2026, 12, 24, 22, 0, 0, DateTimeKind.Utc)).Should().BeFalse(); // 23:00
    }

    [Fact]
    public async Task AddressIsKeptOnlyWithConsentAndNeverForTrainers()
    {
        await using var sp = Build();
        var leads = sp.GetRequiredService<LeadService>();
        var rate = new LeadService.RateInput(8000, 2500, 12, 20, 46, 10, 6);
        await using (var db = await sp.GetRequiredService<IDbContextFactory<PortalDbContext>>().CreateDbContextAsync())
        {
            db.Tenants.Add(new Tenant { Slug = "ola", CompanyName = "Ola", OwnerEmail = "Trener@Studio.pl" });
            await db.SaveChangesAsync();
        }

        (await leads.CaptureAsync("zly-adres", LeadService.Calculator, true, rate, null)).Should().Be(LeadService.CaptureResult.Invalid);
        await leads.CaptureAsync("bez@zgody.pl", LeadService.Calculator, false, rate, null);
        await leads.CaptureAsync("ze@zgoda.pl", LeadService.Rules, true, null, "abc123");
        await leads.CaptureAsync("trener@studio.pl", LeadService.Survey, true, null, null);

        await using var check = await sp.GetRequiredService<IDbContextFactory<PortalDbContext>>().CreateDbContextAsync();
        var all = await check.MarketingLeads.ToListAsync();
        all.Select(l => l.Email).Should().Equal("ze@zgoda.pl");
        all[0].Tool.Should().Be(LeadService.Rules);
        all[0].NextAt.Should().NotBeNull();
        all[0].Token.Should().HaveLength(32);

        (await leads.UnsubscribeAsync(all[0].Token)).Should().BeTrue();
        (await leads.UnsubscribeAsync(all[0].Token)).Should().BeFalse();
        (await check.MarketingLeads.CountAsync()).Should().Be(0, "wypisanie usuwa adres");
    }

    [Fact]
    public void SeriesEmailsCarryUnsubscribeAndPromoAtTheEnd()
    {
        var email = new EmailService(null!, Microsoft.Extensions.Logging.Abstractions.NullLogger<EmailService>.Instance);
        for (var step = 1; step <= 5; step++)
        {
            var (subject, body) = email.LeadSeriesEmail(step, "https://hantly.pl/go/abc", "Cena założycielska −40%", "https://hantly.pl/wypisz/t");
            subject.Should().NotBeNullOrWhiteSpace();
            body.Should().Contain("https://hantly.pl/wypisz/t").And.Contain("https://hantly.pl/go/abc");
            body.Should().NotContain("(-aś)").And.NotContain("(a)");
        }
        email.LeadSeriesEmail(5, "x", "Cena założycielska −40%", "u").Body.Should().Contain("Cena założycielska −40%");
        var (s, b) = email.LeadToolEmail(LeadService.Calculator, LeadService.Rate(new(8000, 2500, 12, 20, 46, 10, 6)), "https://hantly.pl/k", "https://hantly.pl/go/x", null);
        s.Should().Contain("175");
        b.Should().Contain("330 zł").And.NotContain("wypisz");
    }
}
