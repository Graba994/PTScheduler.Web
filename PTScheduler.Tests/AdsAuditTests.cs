using System.Net;
using System.Text;
using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using PTScheduler.Portal.Data;
using PTScheduler.Portal.Entities;
using PTScheduler.Portal.Services;
using PTScheduler.Portal.Services.Social;
using Xunit;
using A = PTScheduler.Portal.Services.Social.AdsAudit;
using K = PTScheduler.Portal.Services.SiteSettingsService.Keys;

namespace PTScheduler.Tests;

/// <summary>Kontrola konta reklamowego: Portal porównuje swój plan z tym, co jest w Mecie, i umie najwyżej wstrzymać.</summary>
public class AdsAuditTests
{
    private static readonly DateTime Now = new(2027, 1, 10, 12, 0, 0, DateTimeKind.Utc);
    private static readonly HashSet<string> AllGranted = ["ads_management", "ads_read", "leads_retrieval", "pages_manage_ads"];
    private static readonly AdsClient.Account Good = new("act_1", "Konto", "PLN", 1, null, 100m, true);

    private static AdPromotion Promo(Action<AdPromotion>? change = null)
    {
        var p = new AdPromotion
        {
            Id = 7, Title = "Film", Status = AdPromotionStatus.Active, CampaignId = "c1", AdSetId = "s1", AdId = "a1", DailyBudget = 30, Days = 10,
            ActivatedAt = Now.AddDays(-2), EndAt = Now.AddDays(8), Impressions = 500, InsightsAt = Now, LeadFormId = "f1",
            LeadStateJson = new MetaLeadImport.State { AsksRole = true }.ToJson(),
        };
        change?.Invoke(p);
        return p;
    }

    private static AdsClient.MetaCampaign Camp(string status = "ACTIVE", string effective = "ACTIVE", string id = "c1", string name = "Hantly") => new(id, name, status, effective, 0, []);
    private static AdsClient.MetaSet Set(string id = "s1", decimal daily = 30, string status = "ACTIVE", int end = 8, string country = "PL", bool widened = false, string? learning = null) =>
        new(id, id, status, status, daily, Now.AddDays(end), [country], widened, learning, []);
    private static AdsClient.MetaAd Ad(string effective = "ACTIVE", params string[] reasons) => new("a1", "s1", effective, [.. reasons]);

    private static List<A.Finding> Judge(AdPromotion? p = null, AdsClient.MetaCampaign? meta = null, AdsClient.MetaSet[]? sets = null, AdsClient.MetaAd[]? ads = null, string goal = "formularz", bool gone = false) =>
        A.Judge(new(AllGranted, Now.AddDays(40), Good, true, true,
            [new(p ?? Promo(), new AdCampaign { Id = 3, Name = "Trenerzy", Goal = goal }, gone ? null : meta ?? Camp(), [.. sets ?? [Set()]], [.. ads ?? [Ad()]])], []), Now);

    [Fact]
    public void Campaign_that_matches_the_plan_has_no_remarks() => Judge().Should().BeEmpty();

    [Fact]
    public void Money_leaks_are_serious_and_can_only_be_paused()
    {
        Judge(Promo(p => p.Status = AdPromotionStatus.Paused)).Single().Should().BeEquivalentTo(new { Tone = A.Danger, Fix = "pause:7", CampaignId = (int?)3 });
        Judge(Promo(p => p.Status = AdPromotionStatus.Paused), Camp("PAUSED", "PAUSED")).Should().BeEmpty();
        var more = Judge(sets: [Set(daily: 60)]).Single();
        more.Title.Should().Contain("60\u00a0zł").And.Contain("30\u00a0zł");
        (more.Tone, more.Fix).Should().Be((A.Danger, "pause:7"));
        Judge(sets: [Set() with { EndUtc = null }]).Single().Tone.Should().Be(A.Danger);
        Judge(sets: [Set(end: 20)]).Single().Should().BeEquivalentTo(new { Tone = A.Warn, Fix = "pause:7" });

        var two = Promo(p => { p.DailyBudget = 40; p.SetsJson = """[{"Key":"zainteresowania","Label":"Zainteresowania","AdSetId":"s1","AdId":"a1"},{"Key":"szeroko","Label":"Szeroko","AdSetId":"s2","AdId":"a2","Paused":true}]"""; });
        Judge(two, sets: [Set(daily: 20), Set("s2", 20)]).Should().ContainSingle(f => f.Fix == "pause-set:7:szeroko" && f.Tone == A.Danger);
        Judge(two, sets: [Set(daily: 20), Set("s2", 20, "PAUSED")]).Should().BeEmpty();
    }

    [Fact]
    public void Rejected_ad_says_why()
    {
        var f = Judge(ads: [Ad("DISAPPROVED", "Zdrowie i uroda: tekst sugeruje cechy osoby.")]).Single();
        f.Tone.Should().Be(A.Danger);
        f.Text.Should().Contain("Zdrowie i uroda");
        Judge(ads: [Ad("PENDING_BILLING_INFO")]).Single().Link.Should().Be(A.BillingLink);
        Judge(ads: [Ad("PENDING_REVIEW")], p: Promo(p => p.ActivatedAt = Now.AddHours(-5))).Single().Tone.Should().Be(A.Info, "pierwsza doba to norma");
        Judge(ads: [Ad("PENDING_REVIEW")], p: Promo(p => p.ActivatedAt = Now.AddHours(-60))).Single().Tone.Should().Be(A.Warn);
        Judge(Promo(p => p.Impressions = 0)).Single().Title.Should().Contain("nikt jej nie zobaczył");
    }

    [Fact]
    public void Stopped_or_deleted_in_Meta_only_needs_a_note_here()
    {
        Judge(meta: Camp("PAUSED", "PAUSED")).Single().Fix.Should().Be("mark:7");
        Judge(gone: true).Single().Fix.Should().Be("mark:7");
    }

    [Fact]
    public void Precision_problems_are_named()
    {
        Judge(sets: [Set(widened: true)]).Single().Title.Should().Contain("poszerza");
        Judge(sets: [Set(country: "DE")]).Single().Title.Should().Contain("poza Polską");
        Judge(sets: [Set(daily: 10), Set("s2", 10), Set("s3", 10)]).Single().Should().BeEquivalentTo(new { Tone = A.Info });
        Judge(Promo(p => p.LeadFormId = null), goal: "demo").Single().Title.Should().Contain("kliknięcia, a nie trenerów");
        var crowd = new MetaLeadImport.State { AsksRole = true, Roles = new() { ["nie"] = 8, ["klienci"] = 4 } };
        Judge(Promo(p => p.LeadStateJson = crowd.ToJson())).Single().Title.Should().Contain("8 z 12");
        crowd.Roles["klienci"] = 9;
        Judge(Promo(p => p.LeadStateJson = crowd.ToJson())).Should().BeEmpty();
    }

    [Fact]
    public void Account_and_permissions()
    {
        List<A.Finding> Of(HashSet<string>? granted = null, AdsClient.Account? account = null, bool? terms = true, bool form = false, AdsClient.MetaCampaign[]? foreign = null, DateTime? exp = null) =>
            A.Judge(new(granted ?? AllGranted, exp ?? Now.AddDays(40), account ?? Good, true, terms, form ? [new(Promo(), null, Camp(), [Set()], [Ad()])] : [], [.. foreign ?? []]), Now);
        Of().Should().BeEmpty();
        Of(granted: ["ads_management", "ads_read"]).Single().Tone.Should().Be(A.Warn, "bez kampanii z formularzem jeszcze nic się nie psuje");
        Of(granted: ["ads_management", "ads_read"], form: true).Single().Tone.Should().Be(A.Danger, "adresy nie docierają");
        Of(granted: ["leads_retrieval", "pages_manage_ads"]).Single().Tone.Should().Be(A.Danger);
        Of(terms: false).Single().Link.Should().Be(AdsService.LeadTermsUrl);
        Of(terms: null).Should().BeEmpty("czego Meta nie poda, tego nie zgadujemy");
        Of(account: Good with { Status = 3 }).Single().Title.Should().Contain("nieopłacone");
        Of(account: Good with { Currency = "EUR" }).Single().Tone.Should().Be(A.Danger);
        Of(account: Good with { SpendCap = 100 }).Single().Tone.Should().Be(A.Danger);
        Of(account: Good with { SpendCap = 150 }, form: true).Single().Title.Should().Contain("50\u00a0zł");
        Of(account: Good with { SpendCap = 900 }, form: true).Should().BeEmpty();
        Of(foreign: [Camp(id: "x", name: "Stara reklama")]).Single().Should().BeEquivalentTo(new { Tone = A.Info, Fix = (string?)null });
        Of(exp: Now.AddDays(3)).Single().Title.Should().Contain("wygasa 13 stycznia");
        Of(exp: Now.AddMinutes(50)).Single().Should().Match<A.Finding>(f => f.Tone == A.Warn && f.Title.Contains("13:50") && f.Text.Contains("na godzinę"));
        Of(exp: Now.AddMinutes(50), form: true).Single().Tone.Should().Be(A.Danger, "za godzinę adresy przestaną przychodzić");
    }

    // ── Cały przebieg z udawaną Metą ─────────────────────────────────

    private sealed class Fake(Func<HttpRequestMessage, string> respond) : HttpMessageHandler, IHttpClientFactory
    {
        public List<(string Method, string Path)> Calls { get; } = [];
        public HttpClient CreateClient(string name) => new(this, false);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls.Add((request.Method.Method, request.RequestUri!.AbsolutePath));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(respond(request), Encoding.UTF8, "application/json") });
        }
    }

    private sealed class Db : IDbContextFactory<PortalDbContext>
    {
        private readonly DbContextOptions<PortalDbContext> _o = new DbContextOptionsBuilder<PortalDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        public PortalDbContext CreateDbContext() => new(_o);
    }

    private static async Task<(A Audit, Db Db, SiteSettingsService Settings)> BuildAsync(Fake fake)
    {
        var db = new Db();
        var settings = new SiteSettingsService(db);
        var protection = new EphemeralDataProtectionProvider();
        var config = new ConfigurationBuilder().Build();
        await settings.SetManyAsync(new Dictionary<string, string>
        {
            [K.MetaAdAccount] = "act_1", [K.MetaUserTokenExpires] = DateTime.UtcNow.AddDays(30).ToString("O"),
            [K.MetaUserToken] = protection.CreateProtector("instagram").Protect("TOKEN"),
        });
        var social = new SocialService(db, settings, null!, null!, null!, null!, protection, config, null!, null!, NullLogger<SocialService>.Instance);
        var client = new AdsClient(fake);
        var ads = new AdsService(db, client, social, null!, null!, settings, null!, config, NullLogger<AdsService>.Instance);
        await using var ctx = db.CreateDbContext();
        ctx.AdPromotions.Add(Promo(p => { p.ActivatedAt = DateTime.UtcNow.AddDays(-2); p.EndAt = DateTime.UtcNow.AddDays(8); }));
        ctx.AdCampaigns.Add(new AdCampaign { Id = 3, Name = "Trenerzy", Goal = "formularz", PromotionId = 7, Status = AdCampaignStatus.Active });
        await ctx.SaveChangesAsync();
        return (new A(db, client, ads, null!, social, settings, null!, config, NullLogger<A>.Instance), db, settings);
    }

    private static string Meta(HttpRequestMessage r, string status, string effectiveAd) => r.RequestUri!.AbsolutePath switch
    {
        var p when p.EndsWith("/me/permissions") => """{"data":[{"permission":"ads_management","status":"granted"},{"permission":"ads_read","status":"granted"},{"permission":"leads_retrieval","status":"declined"},{"permission":"pages_manage_ads","status":"granted"}]}""",
        var p when p.EndsWith("/act_1/campaigns") => $$"""{"data":[{"id":"c1","name":"Hantly","status":"{{status}}","effective_status":"{{status}}"},{"id":"c9","name":"Obca","status":"ACTIVE","effective_status":"ACTIVE","daily_budget":"2500"}]}""",
        var p when p.EndsWith("/c1/adsets") => $$$"""{"data":[{"id":"s1","name":"S","status":"ACTIVE","effective_status":"ACTIVE","daily_budget":"3000","end_time":"{{{DateTime.UtcNow.AddDays(8):yyyy-MM-ddTHH:mm:ss}}}+0000","targeting":{"geo_locations":{"countries":["PL"]},"targeting_automation":{"advantage_audience":0}},"learning_stage_info":{"status":"LEARNING"}}]}""",
        var p when p.EndsWith("/c1/ads") => """{"data":[{"id":"a1","adset_id":"s1","effective_status":"STAN","ad_review_feedback":{"global":{"Zdrowie":"Za mocna obietnica"}}}]}""".Replace("STAN", effectiveAd),
        _ => """{"id":"act_1","name":"Konto","currency":"PLN","account_status":1,"amount_spent":"12000","spend_cap":"0","funding_source_details":{"id":"1"}}""",
    };

    [Fact]
    public async Task Check_reads_Meta_saves_the_report_and_changes_nothing()
    {
        var fake = new Fake(r => Meta(r, "ACTIVE", "DISAPPROVED"));
        var (audit, _, settings) = await BuildAsync(fake);
        var r = await audit.RunAsync();
        r.Problem.Should().BeNull();
        r.Campaigns.Should().Be(1);
        r.Findings.Select(f => f.Key).Should().BeEquivalentTo("zgoda-formularze", "odrzucona:7", "obca:c9");
        r.Findings.Single(f => f.Key == "odrzucona:7").Text.Should().Contain("Za mocna obietnica");
        r.For(3).Should().ContainSingle();
        r.ToneOf(A.Money).Should().BeNull();
        (await A.ReadAsync(settings))!.Findings.Should().HaveCount(3);
        fake.Calls.Should().OnlyContain(c => c.Method == "GET", "kontrola tylko czyta");
    }

    [Fact]
    public async Task Marking_fixes_only_the_state_here_and_no_unknown_action_works()
    {
        var fake = new Fake(r => Meta(r, "PAUSED", "ACTIVE"));
        var (audit, db, _) = await BuildAsync(fake);
        var stopped = (await audit.RunAsync()).Findings.Single(f => f.CampaignId == 3);
        (await audit.FixAsync(stopped.Fix!)).Ok.Should().BeTrue();
        await using var ctx = db.CreateDbContext();
        (await ctx.AdPromotions.SingleAsync()).Status.Should().Be(AdPromotionStatus.Paused);
        (await ctx.AdCampaigns.SingleAsync()).Status.Should().Be(AdCampaignStatus.Paused);
        (await audit.LastAsync())!.For(3).Should().BeEmpty("po poprawce kontrola idzie jeszcze raz");
        fake.Calls.Should().OnlyContain(c => c.Method == "GET");
        foreach (var bad in new[] { "start:7", "activate:7", "pause", "pause:x", "" }) (await audit.FixAsync(bad)).Ok.Should().BeFalse(bad);
    }

    [Fact]
    public async Task When_Meta_is_silent_the_last_report_stays()
    {
        var down = false;
        var fake = new Fake(r => down ? """{"error":{"message":"Service temporarily unavailable","code":2}}""" : Meta(r, "ACTIVE", "DISAPPROVED"));
        var (audit, _, _) = await BuildAsync(fake);
        await audit.RunAsync();
        down = true;
        var r = await audit.RunAsync();
        r.Problem.Should().NotBeNullOrEmpty();
        r.Findings.Should().HaveCount(3);
    }

    [Fact]
    public async Task Lost_connection_is_a_finding()
    {
        var (audit, _, _) = await BuildAsync(new Fake(_ => """{"error":{"message":"Session expired","code":190}}"""));
        (await audit.RunAsync()).Findings.Single().Should().BeEquivalentTo(new { Tone = A.Danger, Link = A.ChannelsLink });
    }
}
