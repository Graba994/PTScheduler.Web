using System.Net;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using PTScheduler.Portal.Data;
using PTScheduler.Portal.Services;
using PTScheduler.Portal.Services.Social;
using Xunit;
using K = PTScheduler.Portal.Services.SiteSettingsService.Keys;

namespace PTScheduler.Tests;

public class AdsTests
{
    private sealed class Fake(Func<HttpRequestMessage, string, string> respond) : HttpMessageHandler
    {
        public List<(string Url, string Body)> Calls { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            Calls.Add((request.RequestUri!.ToString(), WebUtility.UrlDecode(body)));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(respond(request, body), Encoding.UTF8, "application/json") };
        }
    }

    private sealed class Factory(HttpMessageHandler h) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(h, disposeHandler: false);
    }

    [Fact]
    public void Budget_limits_and_ids()
    {
        AdsClient.ActId("123456").Should().Be("act_123456");
        AdsClient.ActId("act_987").Should().Be("act_987");
        AdsClient.ActId("").Should().Be("");
        AdsClient.Minor(19.99m).Should().Be(1999);
        AdsClient.StatusText(3).Should().Contain("płatność");

        AdsService.Form F(decimal daily = 20, int days = 7, int ageMin = 21, int ageMax = 55, bool ig = true, bool fb = true, string mode = "traffic") =>
            new(1, mode, daily, days, ageMin, ageMax, [], ig, fb);
        AdsService.Validate(F()).Should().BeNull();
        AdsService.Validate(F(daily: 2)).Should().Contain("Budżet dzienny");
        AdsService.Validate(F(daily: 500, days: 30)).Should().Contain("Łączny budżet");
        AdsService.Validate(F(days: 0)).Should().Contain("Czas trwania");
        AdsService.Validate(F(ageMin: 40, ageMax: 30)).Should().Contain("Wiek");
        AdsService.Validate(F(ig: false, fb: false)).Should().Contain("gdzie wyświetlać");
        AdsService.Validate(F(mode: "x")).Should().NotBeNull();
    }

    [Fact]
    public void Targeting_is_poland_with_interests_and_platforms()
    {
        var json = JsonDocument.Parse(AdsClient.Targeting(21, 55, [("6003", "Trening personalny")], instagram: true, facebook: false)).RootElement;
        json.GetProperty("geo_locations").GetProperty("countries")[0].GetString().Should().Be("PL");
        json.GetProperty("publisher_platforms").EnumerateArray().Select(x => x.GetString()).Should().Equal("instagram");
        json.GetProperty("flexible_spec")[0].GetProperty("interests")[0].GetProperty("id").GetString().Should().Be("6003");
        json.GetProperty("age_min").GetInt32().Should().Be(21);
    }

    [Fact]
    public async Task Everything_is_created_paused_and_link_ad_uses_signup_button()
    {
        var fake = new Fake((req, _) => req.RequestUri!.AbsolutePath switch
        {
            var p when p.EndsWith("/campaigns") => "{\"id\":\"c1\"}",
            var p when p.EndsWith("/adsets") => "{\"id\":\"s1\"}",
            var p when p.EndsWith("/adimages") => "{\"images\":{\"bytes\":{\"hash\":\"h1\"}}}",
            var p when p.EndsWith("/adcreatives") => "{\"id\":\"cr1\"}",
            var p when p.EndsWith("/ads") => "{\"id\":\"a1\"}",
            _ => "{\"success\":true}"
        });
        var ads = new AdsClient(new Factory(fake));
        (await ads.CampaignAsync("act_1", "T", "Hantly", traffic: true)).Should().Be("c1");
        (await ads.AdSetAsync("act_1", "T", "c1", "Hantly", true, 20m, new DateTime(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc), new DateTime(2026, 12, 8, 9, 0, 0, DateTimeKind.Utc), "{}")).Should().Be("s1");
        (await ads.ImageHashAsync("act_1", "T", [1, 2, 3])).Should().Be("h1");
        (await ads.LinkCreativeAsync("act_1", "T", "Hantly", "555", "1784", "Opis", "Tytuł", "https://hantly.pl/go/abc", "h1")).Should().Be("cr1");
        (await ads.AdAsync("act_1", "T", "s1", "cr1", "Hantly")).Should().Be("a1");

        fake.Calls[0].Body.Should().Contain("objective=OUTCOME_TRAFFIC").And.Contain("status=PAUSED").And.Contain("special_ad_categories=[]");
        fake.Calls[1].Body.Should().Contain("daily_budget=2000").And.Contain("optimization_goal=LINK_CLICKS").And.Contain("status=PAUSED").And.Contain("destination_type=WEBSITE")
            .And.Contain("end_time=2026-12-08T09:00:00Z");
        fake.Calls[3].Body.Should().Contain("\"type\":\"SIGN_UP\"").And.Contain("\"link\":\"https://hantly.pl/go/abc\"").And.Contain("\"instagram_user_id\":\"1784\"");
        fake.Calls[4].Body.Should().Contain("status=PAUSED").And.Contain("{\"creative_id\":\"cr1\"}");
        fake.Calls.Should().OnlyContain(c => !c.Body.Contains("status=ACTIVE"), "nic nie startuje bez decyzji człowieka");
    }

    /// <summary>UE (DSA): bez beneficjenta i płatnika Meta odrzuca zestaw reklam („Określ osobę lub organizację promowaną w reklamie”).</summary>
    [Fact]
    public async Task Ad_set_says_who_is_promoted_and_who_pays()
    {
        var fake = new Fake((req, _) => req.RequestUri!.AbsolutePath.EndsWith("/adsets") ? "{\"id\":\"s1\"}"
            : "{\"default_dsa_beneficiary\":\"Studio Forma\",\"id\":\"act_1\"}");
        var ads = new AdsClient(new Factory(fake));
        await ads.AdSetAsync("act_1", "T", "c1", "Hantly", true, 20m, DateTime.UtcNow, DateTime.UtcNow.AddDays(7), "{}", disclosure: new("Firma Testowa", "Jan Testowy"));
        fake.Calls[0].Body.Should().Contain("dsa_beneficiary=Firma Testowa").And.Contain("dsa_payor=Jan Testowy");
        await ads.AdSetAsync("act_1", "T", "c1", "Hantly", true, 20m, DateTime.UtcNow, DateTime.UtcNow.AddDays(7), "{}", disclosure: new("Firma Testowa", ""));
        fake.Calls[1].Body.Should().NotContain("dsa_", "połowa danych to błąd, nie wysyłamy jej");
        (await ads.DefaultDisclosureAsync("act_1", "T")).Should().Be(new AdsClient.Disclosure("Studio Forma", ""));
        AdsService.CleanName("  Firma \n Testowa  sp. z o.o. ").Should().Be("Firma Testowa sp. z o.o.");
    }

    private sealed class Db : IDbContextFactory<PortalDbContext>
    {
        private readonly DbContextOptions<PortalDbContext> _o = new DbContextOptionsBuilder<PortalDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        public PortalDbContext CreateDbContext() => new(_o);
    }

    [Fact]
    public async Task Missing_advertiser_stops_the_campaign_before_anything_reaches_Meta()
    {
        var fake = new Fake((_, _) => "{\"id\":\"act_1\",\"name\":\"Konto\",\"currency\":\"PLN\",\"account_status\":1}");
        var db = new Db();
        var settings = new SiteSettingsService(db);
        var protection = new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider();
        var social = new SocialService(db, settings, null!, null!, null!, null!, protection, new ConfigurationBuilder().Build(), null!, null!, NullLogger<SocialService>.Instance);
        await settings.SetManyAsync(new Dictionary<string, string>
        {
            [K.MetaAdAccount] = "act_1", [K.MetaUserTokenExpires] = DateTime.UtcNow.AddDays(30).ToString("O"),
            [K.MetaUserToken] = protection.CreateProtector("instagram").Protect("TOKEN"),
        });
        var ads = new AdsService(db, new AdsClient(new Factory(fake)), social, null!, null!, settings, null!, new ConfigurationBuilder().Build(), NullLogger<AdsService>.Instance);

        var (ok, message, id) = await ads.CreateAsync(new AdsService.Form(1, "traffic", 20, 1, 22, 45, [], true, true));
        (ok, message, id).Should().Be((false, AdsService.DisclosureMissing, null));
        fake.Calls.Should().NotBeEmpty().And.OnlyContain(c => c.Body == "", "sprawdzamy konto, ale nic nie tworzymy");

        // firma z dokumentów prawnych podpowiada obie wartości, a wpis w panelu ma pierwszeństwo
        await settings.SetAsync(K.LegalCompany, " Firma  Testowa ");
        (await ads.DisclosureAsync()).Should().Be(new AdsClient.Disclosure("Firma Testowa", "Firma Testowa"));
        await ads.SaveDisclosureAsync("Hantly", "Jan Testowy");
        (await ads.DisclosureAsync()).Should().Be(new AdsClient.Disclosure("Hantly", "Jan Testowy"));
    }

    [Fact]
    public async Task Video_ad_uploads_film_by_url_and_uses_video_creative_with_signup_button()
    {
        var fake = new Fake((req, _) => req.RequestUri!.AbsolutePath switch
        {
            var p when p.EndsWith("/advideos") => "{\"id\":\"v1\"}",
            var p when p.EndsWith("/v1") => "{\"status\":{\"video_status\":\"ready\"},\"picture\":\"https://cdn.example/v1.jpg\"}",
            var p when p.EndsWith("/adcreatives") => "{\"id\":\"cr2\"}",
            _ => "{\"success\":true}"
        });
        var ads = new AdsClient(new Factory(fake));
        (await ads.VideoAsync("act_1", "T", "https://hantly.pl/media/film/7/podpis.mp4", "Klient odwołuje")).Should().Be("v1");
        (await ads.VideoStatusAsync("v1", "T")).Should().Be(("ready", "https://cdn.example/v1.jpg"));
        (await ads.VideoCreativeAsync("act_1", "T", "Hantly", "555", null, "Opis", "Tytuł", "https://hantly.pl/go/abc", "v1", "https://cdn.example/v1.jpg")).Should().Be("cr2");

        fake.Calls[0].Body.Should().Contain("file_url=https://hantly.pl/media/film/7/podpis.mp4");
        fake.Calls[1].Url.Should().Contain("fields=status,picture");
        fake.Calls[2].Body.Should().Contain("\"video_data\"").And.Contain("\"video_id\":\"v1\"").And.Contain("\"type\":\"SIGN_UP\"")
            .And.Contain("\"image_url\":\"https://cdn.example/v1.jpg\"").And.NotContain("instagram_user_id");
        // demo bez zakładania konta: inny przycisk niż przy rejestracji
        await ads.VideoCreativeAsync("act_1", "T", "Hantly", "555", null, "Opis", "Tytuł", "https://hantly.pl/go/abc", "v1", "https://cdn.example/v1.jpg", signUp: false);
        fake.Calls[^1].Body.Should().Contain("\"type\":\"LEARN_MORE\"").And.NotContain("SIGN_UP");
        new AdsService.Form(1, "traffic", 20, 1, 22, 45, [], true, true, Target: "/promo/START?dalej=/demo").SignUpButton.Should().BeFalse();
        new AdsService.Form(1, "traffic", 20, 1, 22, 45, [], true, true).SignUpButton.Should().BeTrue();
        fake.Calls.Should().OnlyContain(c => !c.Body.Contains("status=ACTIVE"));
    }
}
