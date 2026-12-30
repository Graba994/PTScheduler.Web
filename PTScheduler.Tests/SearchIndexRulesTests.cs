using FluentAssertions;
using Microsoft.Extensions.Configuration;
using PTScheduler.Portal.Services;
using PTScheduler.Web.Services;
using Xunit;

namespace PTScheduler.Tests;

/// <summary>Search Console: aplikacja trenera indeksuje tylko stronę publiczną, demo wcale; Portal podaje adresy https.</summary>
public class SearchIndexRulesTests
{
    [Theory]
    [InlineData("/", false, null)]
    [InlineData("/legal/privacy", false, null)]
    [InlineData("/legal/terms/", false, null)]
    [InlineData("/Account/Login", false, "noindex")]
    [InlineData("/Account/Register", false, "noindex")]
    [InlineData("/calendar", false, "noindex")]
    [InlineData("/", true, "noindex, nofollow")]
    [InlineData("/Account/Login", true, "noindex, nofollow")]
    public void TrainerApp_OnlyPublicPagesIndexable(string path, bool demo, string? expected) =>
        SearchIndexRules.RobotsHeader(path, demo).Should().Be(expected);

    [Fact]
    public void TrainerApp_RobotsAndSitemap()
    {
        var robots = SearchIndexRules.RobotsTxt("https://anna.hantly.pl", demo: false);
        robots.Should().Contain("Disallow: /demo/").And.Contain("Sitemap: https://anna.hantly.pl/sitemap.xml");
        SearchIndexRules.RobotsTxt("https://test.hantly.pl", demo: true).Should().Be("User-agent: *\nDisallow:\n"); // robot ma zobaczyć noindex
        SearchIndexRules.SitemapXml("https://anna.hantly.pl/").Should().Contain("<loc>https://anna.hantly.pl/</loc>")
            .And.Contain("<loc>https://anna.hantly.pl/legal/privacy</loc>").And.NotContain("Account");
    }

    [Theory]
    [InlineData(null, "http://hantly.pl", "https://hantly.pl")]           // za serwerem pośredniczącym zapytanie wygląda na http
    [InlineData(null, "http://hantly.pl:80", "https://hantly.pl")]
    [InlineData("http://hantly.pl/", "http://x", "https://hantly.pl")]
    [InlineData("https://hantly.pl/", "http://x", "https://hantly.pl")]
    [InlineData(null, "http://127.0.0.1:5090", "http://127.0.0.1:5090")]  // lokalnie bez zmian
    [InlineData(null, "http://localhost:5090", "http://localhost:5090")]
    public void Portal_PublicBase_IsHttps(string? configured, string request, string expected)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Portal:PublicUrl"] = configured }).Build();
        PortalUrls.ForRequest(config, request).Should().Be(expected);
    }
}
