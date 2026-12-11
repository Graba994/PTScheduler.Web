using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PTScheduler.Portal.Data;
using PTScheduler.Portal.Services;
using PTScheduler.Portal.Services.Seo;
using Xunit;

namespace PTScheduler.Tests;

/// <summary>Wyszukiwarki: kody weryfikacji Google/Bing, profile marki i dane strukturalne strony głównej.</summary>
public class SeoServiceTests
{
    [Theory]
    [InlineData("<meta name=\"google-site-verification\" content=\"AbC_123-xyzXYZabc\" />", "AbC_123-xyzXYZabc")]
    [InlineData("  AbC_123-xyzXYZabc ", "AbC_123-xyzXYZabc")]
    [InlineData("<meta name='msvalidate.01' content='0123456789ABCDEF0123'>", "0123456789ABCDEF0123")]
    [InlineData("\"><script>alert(1)</script>", null)]
    [InlineData("krótki", null)]
    [InlineData("", null)]
    public void VerificationCode_FromTagOrValue(string input, string? expected) => SeoService.VerificationCode(input).Should().Be(expected);

    [Fact]
    public void OrganizationJsonLd_IsValidJson_WithProfiles()
    {
        var html = SeoService.OrganizationJsonLd("https://hantly.pl", ["https://www.instagram.com/hantly.pl"]);
        html.Should().StartWith("<script type=\"application/ld+json\">").And.EndWith("</script>");
        var json = html["<script type=\"application/ld+json\">".Length..^"</script>".Length];
        using var doc = JsonDocument.Parse(json);
        var org = doc.RootElement.GetProperty("@graph")[0];
        org.GetProperty("@type").GetString().Should().Be("Organization");
        org.GetProperty("logo").GetString().Should().Be("https://hantly.pl/brand/icon-512.png");
        org.GetProperty("sameAs")[0].GetString().Should().Be("https://www.instagram.com/hantly.pl");
    }

    [Fact]
    public async Task Save_StoresCleanValues_AndRejectsBadInput()
    {
        var services = new ServiceCollection();
        services.AddDbContextFactory<PortalDbContext>(o => o.UseInMemoryDatabase(Guid.NewGuid().ToString()));
        services.AddMemoryCache();
        services.AddLogging();
        services.AddHttpClient();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddScoped<SiteSettingsService>();
        services.AddScoped<SeoService>();
        using var sp = services.BuildServiceProvider();
        using var scope = sp.CreateScope();
        var seo = scope.ServiceProvider.GetRequiredService<SeoService>();

        (await seo.HeadAsync()).Should().BeEquivalentTo(new SeoService.Head(null, null, []));
        (await seo.SaveAsync("zły\"kod", null, null)).Ok.Should().BeFalse();
        (await seo.SaveAsync(null, null, "instagram.com/hantly")).Ok.Should().BeFalse();

        var (ok, _) = await seo.SaveAsync("<meta name=\"google-site-verification\" content=\"AbC_123-xyzXYZabc\" />", "",
            "https://www.instagram.com/hantly.pl\n\nhttps://www.instagram.com/hantly.pl\nhttps://www.facebook.com/hantly");
        ok.Should().BeTrue();
        (await seo.HeadAsync()).Should().BeEquivalentTo(new SeoService.Head("AbC_123-xyzXYZabc", null,
            ["https://www.instagram.com/hantly.pl", "https://www.facebook.com/hantly"]));
    }

    [Fact]
    public void PublicPaths_IncludeToolsAndGuides_Once()
    {
        var paths = SeoService.PublicPaths.ToList();
        paths.Should().OnlyHaveUniqueItems();
        paths.Should().Contain(SeoService.Tools.Select(t => t.Path)).And.Contain(SeoPages.All.Keys).And.Contain("/");
    }

    [Fact]
    public async Task IndexNow_KeyCreatedOnce_AndLocalAddressRefused()
    {
        var services = new ServiceCollection();
        services.AddDbContextFactory<PortalDbContext>(o => o.UseInMemoryDatabase(Guid.NewGuid().ToString()));
        services.AddMemoryCache();
        services.AddLogging();
        services.AddHttpClient();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddScoped<SiteSettingsService>();
        services.AddScoped<SeoService>();
        using var sp = services.BuildServiceProvider();
        using var scope = sp.CreateScope();
        var seo = scope.ServiceProvider.GetRequiredService<SeoService>();

        (await seo.IndexNowKeyAsync(create: false)).Should().BeNull();
        var key = await seo.IndexNowKeyAsync(create: true);
        key.Should().MatchRegex("^[0-9a-f]{32}$");
        (await seo.IndexNowKeyAsync(create: true)).Should().Be(key);
        (await seo.SubmitIndexNowAsync("http://127.0.0.1:5090/")).Ok.Should().BeFalse(); // bez wysyłania w świat
    }
}
