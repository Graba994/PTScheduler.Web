using System.Net;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using PTScheduler.Portal.Entities;
using PTScheduler.Portal.Services.Marketing;
using PTScheduler.Portal.Services.Social;
using Xunit;

namespace PTScheduler.Tests;

/// <summary>Reklamy Meta: formularz kontaktowy (Lead Ads), miasta w kierowaniu i zestawy testowe.</summary>
public class MetaLeadsTests
{
    private sealed class Fake(Func<HttpRequestMessage, string> respond) : HttpMessageHandler
    {
        public List<(string Url, string Body)> Calls { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            Calls.Add((WebUtility.UrlDecode(request.RequestUri!.ToString()), WebUtility.UrlDecode(body)));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(respond(request), Encoding.UTF8, "application/json") };
        }
    }

    private sealed class Factory(HttpMessageHandler h) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(h, disposeHandler: false);
    }

    // ── Miasta ───────────────────────────────────────────────────────

    [Fact]
    public void CitiesReplaceCountryWithRadius()
    {
        var t = JsonDocument.Parse(AdsClient.Targeting(22, 45, [], true, true, cityKeys: ["2430536", "2430536", "2459115"])).RootElement;
        var geo = t.GetProperty("geo_locations");
        geo.TryGetProperty("countries", out _).Should().BeFalse("z miastami nie kierujemy na całą Polskę");
        var cities = geo.GetProperty("cities").EnumerateArray().ToList();
        cities.Should().HaveCount(2, "powtórzone miasto liczy się raz");
        cities[0].GetProperty("radius").GetInt32().Should().Be(AdsClient.CityRadiusKm);
        cities[0].GetProperty("distance_unit").GetString().Should().Be("kilometer");

        JsonDocument.Parse(AdsClient.Targeting(22, 45, [], true, true)).RootElement.GetProperty("geo_locations")
            .GetProperty("countries")[0].GetString().Should().Be("PL");
    }

    [Fact]
    public void WarmAndLookalikeGoTogether()
    {
        var t = JsonDocument.Parse(AdsClient.Targeting(22, 45, [], true, true, null, null, ["warm1", "look1"])).RootElement;
        t.GetProperty("custom_audiences").EnumerateArray().Select(a => a.GetProperty("id").GetString()).Should().Equal("warm1", "look1");
    }

    [Fact]
    public async Task CityKeyPrefersExactNameAndReturnsNullWhenUnknown()
    {
        var fake = new Fake(req => req.RequestUri!.Query.Contains("q=Gda")
            ? """{"data":[{"key":"111","name":"Gdańsk Oliwa","type":"city"},{"key":"222","name":"Gdańsk","type":"city"}]}"""
            : """{"data":[]}""");
        var client = new AdsClient(new Factory(fake));
        (await client.CityKeyAsync("Gdańsk", "T")).Should().Be("222");
        (await client.CityKeyAsync("Atlantyda", "T")).Should().BeNull();
        fake.Calls[0].Url.Should().Contain("type=adgeolocation").And.Contain("country_code=PL").And.Contain("[\"city\"]");
    }

    // ── Formularz kontaktowy ─────────────────────────────────────────

    [Fact]
    public async Task LeadFormAsksWhomYouTrainAndForEmailWithOptionalConsentAndPrivacyLink()
    {
        var fake = new Fake(_ => """{"id":"form1"}""");
        var client = new AdsClient(new Factory(fake));
        (await client.LeadFormAsync("555", "PAGE", "Hantly · test", "https://hantly.pl/polityka-prywatnosci", "https://hantly.pl/go/abc")).Should().Be("form1");
        var (url, body) = fake.Calls.Single();
        url.Should().Contain("/555/leadgen_forms");
        var questions = JsonDocument.Parse(System.Text.RegularExpressions.Regex.Match(body, @"questions=(\[.*?\}\])&").Groups[1].Value).RootElement;
        questions.GetArrayLength().Should().Be(2, "jedno pytanie i e-mail — bez imienia i telefonu");
        questions[0].GetProperty("key").GetString().Should().Be(LeadRole.Question);
        questions[0].GetProperty("options").EnumerateArray().Select(o => o.GetProperty("key").GetString()).Should().Contain(LeadRole.None).And.HaveCount(4);
        questions[1].GetProperty("type").GetString().Should().Be("EMAIL");
        body.Should().Contain("is_optimized_for_quality=true", "ekran „sprawdź i wyślij” odsiewa przypadkowe kliknięcia");
        body.Should().Contain("https://hantly.pl/polityka-prywatnosci");
        body.Should().Contain($"\"key\":\"{AdsClient.ConsentKey}\"").And.Contain("\"is_required\":false").And.Contain("\"is_checked_by_default\":false");
        body.Should().Contain("\"website_url\":\"https://hantly.pl/go/abc\"");
        body.Should().Contain("access_token=PAGE");
    }

    [Fact]
    public async Task FormIsCreatedEvenWhenMetaRefusesTheReviewScreen()
    {
        var fake = new Fake(req => req.Content!.ReadAsStringAsync().Result.Contains("is_optimized_for_quality")
            ? """{"error":{"message":"Invalid parameter","code":100}}""" : """{"id":"form2"}""");
        (await new AdsClient(new Factory(fake)).LeadFormAsync("555", "PAGE", "Hantly", "https://hantly.pl/p", "https://hantly.pl/go/x")).Should().Be("form2");
        fake.Calls.Should().HaveCount(2);

        var no = new Fake(_ => """{"error":{"message":"Brak zgody na formularze","code":200}}""");
        await new AdsClient(new Factory(no)).Invoking(c => c.LeadFormAsync("555", "PAGE", "Hantly", "https://hantly.pl/p", "https://hantly.pl/go/x"))
            .Should().ThrowAsync<PTScheduler.Portal.Services.InstagramApiException>();
    }

    [Theory]
    [InlineData("nie", "nie")]
    [InlineData("Nie jestem trenerem", "nie")]
    [InlineData("nie_jestem_trenerem", "nie")]
    [InlineData("Klientów 1:1 albo w parach", "klienci")]
    [InlineData("online", "online")]
    [InlineData("coś innego", null)]
    [InlineData("", null)]
    public void AnswerIsReadByKeyOrByText(string answer, string? role) => LeadRole.Of(answer).Should().Be(role);

    [Fact]
    public async Task LeadCarriesRoleAndGroupAndAddressesComeEvenWithoutTheGroup()
    {
        const string row = """{"id":"L1","created_time":"2026-12-29T09:00:00+0000","adset_id":"s2","field_data":[{"name":"rola","values":["grupy"]},{"name":"email","values":["a@b.pl"]}]}""";
        var lead = AdsClient.ParseLead(JsonDocument.Parse(row).RootElement);
        (lead.Role, lead.AdSetId, lead.Email).Should().Be(("grupy", "s2", "a@b.pl"));

        var fake = new Fake(req => req.RequestUri!.Query.Contains("adset_id") ? """{"error":{"message":"Requires ads permission","code":200}}""" : $$"""{"data":[{{row}}]}""");
        (await new AdsClient(new Factory(fake)).LeadsAsync("form1", "PAGE", DateTime.UtcNow)).Should().ContainSingle();
        fake.Calls.Should().HaveCount(2, "adresy są ważniejsze niż podział na grupy");
    }

    [Fact]
    public void OnlyTrainersCountAndAddressIsNotKept()
    {
        var s = new MetaLeadImport.State { AsksRole = true };
        AdsClient.Lead L(string id, string? role, string? set) => new(id, DateTime.UtcNow, $"{id}@example.com", true, role, set);
        foreach (var l in new[] { L("1", "klienci", "s1"), L("2", "nie", "s2"), L("3", "online", "s2"), L("4", null, "s1") }) s.Count(l);
        (s.Answers(), s.Trainers()).Should().Be((4, 3), "bez odpowiedzi zakładamy trenera");
        (s.TrainersOf("s1"), s.TrainersOf("s2"), s.TrainersOf("s3")).Should().Be((2, 1, 0));
        s.ToJson().Should().NotContain("example.com");
        MetaLeadImport.State.Parse(s.ToJson()).Trainers().Should().Be(3);
        s.Count(L("5", "grupy", null));
        s.TrainersOf("s1").Should().BeNull("bez grupy przy każdym zgłoszeniu podział byłby zgadywaniem");
        new MetaLeadImport.State().TrainersOf("s1").Should().BeNull();
    }

    [Fact]
    public void LeadRowsGiveEmailConsentAndTime()
    {
        var l = AdsClient.ParseLead(JsonDocument.Parse("""
            {"id":"L1","created_time":"2026-12-24T10:15:00+0000",
             "field_data":[{"name":"email","values":[" Trener@Example.com "]}],
             "custom_disclaimer_responses":[{"checkbox_key":"seria","is_checked":"1"}]}
            """).RootElement);
        l.Should().Be(new AdsClient.Lead("L1", new DateTime(2026, 12, 24, 10, 15, 0, DateTimeKind.Utc), "Trener@Example.com", true));

        var noConsent = AdsClient.ParseLead(JsonDocument.Parse("""
            {"id":"L2","created_time":"2026-12-24T11:00:00+0100","field_data":[{"name":"email","values":["a@b.pl"]}],
             "custom_disclaimer_responses":[{"checkbox_key":"seria","is_checked":""}]}
            """).RootElement);
        noConsent.Consent.Should().BeFalse();
        noConsent.CreatedUtc.Should().Be(new DateTime(2026, 12, 24, 10, 0, 0, DateTimeKind.Utc));
        AdsClient.ParseLead(JsonDocument.Parse("""{"id":"L3","field_data":[]}""").RootElement).Email.Should().BeNull();
    }

    [Fact]
    public async Task LeadAdOptimizesForFormsAndButtonOpensTheForm()
    {
        var fake = new Fake(req => req.RequestUri!.AbsolutePath switch
        {
            var p when p.EndsWith("/campaigns") => """{"id":"c1"}""",
            var p when p.EndsWith("/adsets") => """{"id":"s1"}""",
            var p when p.EndsWith("/adcreatives") => """{"id":"cr1"}""",
            var p when p.EndsWith("/leads") => """{"data":[{"id":"L2","created_time":"2026-12-24T12:00:00+0000","field_data":[{"name":"email","values":["b@b.pl"]}]},{"id":"L1","created_time":"2026-12-24T11:00:00+0000","field_data":[{"name":"email","values":["a@a.pl"]}]}]}""",
            var p when p.EndsWith("/insights") => """{"data":[{"spend":"41.50","impressions":"3000","clicks":"90","inline_link_clicks":"60","actions":[{"action_type":"link_click","value":"60"},{"action_type":"lead","value":"5"},{"action_type":"onsite_conversion.lead_grouped","value":"5"}]}]}""",
            _ => """{"success":true}"""
        });
        var client = new AdsClient(new Factory(fake));
        await client.CampaignAsync("act_1", "T", "Hantly", "OUTCOME_LEADS");
        await client.AdSetAsync("act_1", "T", "c1", "Hantly", true, 10m, DateTime.UtcNow, DateTime.UtcNow.AddDays(7), "{}", leadPageId: "555");
        await client.LinkCreativeAsync("act_1", "T", "Hantly", "555", null, "Opis", "Tytuł", "https://hantly.pl/go/abc", "h1", leadFormId: "form1");
        var leads = await client.LeadsAsync("form1", "PAGE", new DateTime(2026, 12, 24, 10, 0, 0, DateTimeKind.Utc));
        var insights = await client.InsightsAsync("s1", "T");

        fake.Calls[0].Body.Should().Contain("objective=OUTCOME_LEADS").And.Contain("status=PAUSED");
        fake.Calls[1].Body.Should().Contain("optimization_goal=LEAD_GENERATION").And.Contain("destination_type=ON_AD")
            .And.Contain("promoted_object={\"page_id\":\"555\"}").And.NotContain("destination_type=WEBSITE");
        fake.Calls[2].Body.Should().Contain("\"lead_gen_form_id\":\"form1\"").And.Contain("\"type\":\"SIGN_UP\"");
        fake.Calls[3].Url.Should().Contain("/form1/leads").And.Contain("time_created").And.Contain("GREATER_THAN");
        leads.Select(l => l.Id).Should().Equal(["L1", "L2"], "najstarsze pierwsze — znacznik postępu idzie do przodu");
        insights.Leads.Should().Be(5);
        insights.LinkClicks.Should().Be(60);
        fake.Calls.Should().OnlyContain(c => !c.Body.Contains("status=ACTIVE"));
    }

    [Fact]
    public void MetaFormLeadsHaveTheirOwnLabelAndLandOnDemo()
    {
        LeadService.PagePath(LeadService.MetaForm).Should().Be("/demo");
        LeadService.ToolLabel(LeadService.MetaForm).Should().Contain("Meta");
        LeadService.Tools.Should().NotContain(LeadService.MetaForm, "formularz na stronie nie przyjmuje adresów „z Meta”");
    }

    // ── Zestawy testowe ──────────────────────────────────────────────

    [Fact]
    public void BudgetSplitNeverExceedsTheTotal()
    {
        AdsService.SplitBudget(20m, 3).Should().Be(6.66m);
        (AdsService.SplitBudget(20m, 3) * 3).Should().BeLessThanOrEqualTo(20m);
        AdsService.SplitBudget(30m, 1).Should().Be(30m);

        AdsService.Form F(decimal daily, int sets) => new(1, "traffic", daily, 7, 22, 45, [], true, true,
            Sets: [.. Enumerable.Range(0, sets).Select(i => new AdsService.SetPlan($"s{i}", $"S{i}", [], []))]);
        AdsService.Validate(F(15m, 3)).Should().BeNull();
        AdsService.Validate(F(12m, 3)).Should().Contain("na grupę");
        AdsService.Validate(new AdsService.Form(1, "boost", 20, 7, 22, 45, [], true, true, LeadForm: true)).Should().Contain("Formularz");
    }

    [Fact]
    public void OldPromotionsReadAsOneSetAndNewOnesKeepTheirResults()
    {
        var old = new AdPromotion { AdSetId = "s1", AdId = "a1", Spend = 12m, Clicks = 4, SetsJson = "" };
        AdsService.SetsOf(old).Should().ContainSingle().Which.AdSetId.Should().Be("s1");
        AdsService.SetsOf(new AdPromotion()).Should().BeEmpty();

        var rows = new List<AdsService.SetRow> { new("zainteresowania", "Zainteresowania", "s1", "a1", 40m, 1000, 30, 4), new("szeroko", "Szeroko", "s2", "a2", 40m, 1200, 20, 0, Paused: true) };
        var p = new AdPromotion { SetsJson = JsonSerializer.Serialize(rows) };
        var back = AdsService.SetsOf(p);
        back.Should().HaveCount(2);
        back[0].Leads.Should().Be(4);
        back[1].Paused.Should().BeTrue();
    }

    [Fact]
    public void SetsAreComparedByTheirOwnLinks()
    {
        List<AdsService.SetRow> rows =
        [
            new("zainteresowania", "Zainteresowania", "s1", "a1", 40m, 1000, 30, LinkId: 11),
            new("ciepli", "Ciepli i podobni", "s2", "a2", 40m, 900, 25, LinkId: 12),
            new("szeroko", "Szeroko", "s3", "a3", 40m, 1500, 60, LinkId: 13),
        ];
        var p = new AdPromotion { LinkId = 11, SetsJson = JsonSerializer.Serialize(rows) };
        AdsService.LinksOf(p).Should().Equal([11, 12, 13], "link główny to link pierwszego zestawu — liczy się raz");

        var stats = CampaignService.SetStatsOf(p, new Dictionary<int, int> { [11] = 2, [12] = 5 });
        stats.Select(s => s.Results).Should().Equal(2, 5, 0);
        stats[1].CostPerResult.Should().Be(8m);
        stats[2].CostPerResult.Should().BeNull();
        CampaignService.CheapestSet(stats).Should().Be("ciepli", "najwięcej kliknięć nie znaczy najtańsze zapisy");
        CampaignService.CheapestSet(CampaignService.SetStatsOf(p, new Dictionary<int, int> { [11] = 2 })).Should().BeNull("jeden zestaw z wynikiem to za mało do porównania");
    }

    [Fact]
    public void SharedLinkIsHonestlyUnknownAndFormsUseMetaCounts()
    {
        List<AdsService.SetRow> rows = [new("zainteresowania", "Zainteresowania", "s1", "a1", 40m, Leads: 4), new("szeroko", "Szeroko", "s2", "a2", 40m)];
        var json = JsonSerializer.Serialize(rows);
        CampaignService.SetStatsOf(new AdPromotion { LinkId = 7, SetsJson = json }, new Dictionary<int, int> { [7] = 9 })
            .Should().OnlyContain(s => s.Results == null, "wspólny link nie mówi, z którego zestawu jest zapis");
        CampaignService.SetStatsOf(new AdPromotion { LeadFormId = "f1", SetsJson = json }, new Dictionary<int, int>())
            .Select(s => s.Results).Should().Equal(4, 0);
        var asked = new MetaLeadImport.State { AsksRole = true, Roles = new() { ["nie"] = 3, ["klienci"] = 2 }, SetLeads = new() { ["s1"] = 4, ["s2"] = 1 }, SetTrainers = new() { ["s1"] = 1, ["s2"] = 1 } };
        var withRole = new AdPromotion { LeadFormId = "f1", SetsJson = json, LeadStateJson = asked.ToJson() };
        CampaignService.SetStatsOf(withRole, new Dictionary<int, int>()).Select(s => s.Results).Should().Equal(new int?[] { 1, 1 }, "liczymy trenerów, nie formularze");
        CampaignService.FormTrainersOf(withRole).Should().Be(2);
        CampaignService.FormTrainersOf(new AdPromotion { LeadFormId = "f1" }).Should().BeNull();
        CampaignService.SetStatsOf(new AdPromotion { AdSetId = "s1" }, new Dictionary<int, int>()).Should().BeEmpty();
    }

    [Fact]
    public void PersonFromTheFormWhoLaterSignsUpCountsOnce()
    {
        var s = new CampaignService.Stats(Clicks: 20, Waitlist: 0, Accounts: 3, Paid: 1, Spend: 100m, Impressions: 1000, Leads: 10);
        s.Signups.Should().Be(10);
        (s.Trainers, s.CostPerTrainer).Should().Be((10, 10m), "formularz bez pytania: każdy adres liczymy jak dotąd");
        var asked = s with { FormTrainers = 4 };
        (asked.Trainers, asked.CostPerTrainer, asked.NotTrainers).Should().Be((4, 25m, 6));
        (s with { FormTrainers = 1 }).Trainers.Should().Be(3, "założone konto to też trener");
        (s with { FormTrainers = 0, Accounts = 0 }).CostPerTrainer.Should().BeNull();
        new CampaignService.Stats(20, 4, 3, 1, 70m, 1000).Signups.Should().Be(7);
    }

    [Fact]
    public async Task LeadsAreReadPageByPage()
    {
        var fake = new Fake(req => req.RequestUri!.Query.Contains("after=NEXT")
            ? """{"data":[{"id":"L1","created_time":"2026-12-24T09:00:00+0000","field_data":[]}],"paging":{"cursors":{"after":"END"}}}"""
            : """{"data":[{"id":"L2","created_time":"2026-12-24T10:00:00+0000","field_data":[]}],"paging":{"cursors":{"after":"NEXT"},"next":"https://graph.facebook.com/x"}}""");
        var leads = await new AdsClient(new Factory(fake)).LeadsAsync("form1", "PAGE", new DateTime(2026, 12, 24, 0, 0, 0, DateTimeKind.Utc));
        leads.Select(l => l.Id).Should().Equal("L1", "L2");
        fake.Calls.Should().HaveCount(2, "ostatnia strona nie ma pola next");
    }

    [Fact]
    public void WizardRulesForFormAndTestSets()
    {
        AdCampaign C(Action<AdCampaign> change)
        {
            var c = CampaignService.FromTemplate("odliczanie");
            c.ImageId = 1;
            change(c);
            return c;
        }
        CampaignService.Validate(C(c => c.Goal = "formularz")).Should().BeNull();
        CampaignService.Validate(C(c => { c.Goal = "formularz"; c.Platforms = "meta,google"; })).Should().Contain("tylko w reklamach Meta");
        CampaignService.Validate(C(c => { c.TestSets = true; c.DailyBudget = 10; })).Should().BeNull("przy małym budżecie powstanie po prostu jedna grupa");
        CampaignService.Validate(C(c => { c.TestSets = true; c.Warm = true; })).Should().Contain("ciepli");
        CampaignService.Validate(C(c => { c.TestSets = true; c.Platforms = "google"; })).Should().Contain("tylko w reklamach Meta");
        CampaignService.Validate(C(c => c.TestSets = true)).Should().BeNull();
        CampaignService.GoalOf("formularz").Target.Should().Be("/demo");
        CampaignService.CitiesOf(C(c => c.Cities = "Kraków, Gdańsk, Kraków")).Should().Equal("Kraków", "Gdańsk");
    }

    [Theory]
    [InlineData(5, 1)]
    [InlineData(30, 1)]
    [InlineData(39.99, 1)]
    [InlineData(40, 2)]
    [InlineData(60, 3)]
    [InlineData(500, 3)]
    public void SmallBudgetIsNotSplitIntoManyGroups(decimal daily, int groups)
    {
        CampaignService.SetCount(daily).Should().Be(groups);
        AdsService.SplitBudget(daily, groups).Should().BeGreaterThanOrEqualTo(Math.Min(daily, CampaignService.PerSet));
    }

    [Fact]
    public void FormLearnsOnTrainersSoTheBroadGroupComesEarlier()
    {
        CampaignService.SetOrder(CampaignService.FormGoal).Should().Equal("zainteresowania", "szeroko", "ciepli");
        CampaignService.SetOrder("rejestracje").Should().Equal("zainteresowania", "ciepli", "szeroko");
        CampaignService.SetsText(CampaignService.FormGoal, 30).Should().Be("trenerzy (zainteresowania i stanowiska)");
        CampaignService.GoalsInOrder[0].Key.Should().Be(CampaignService.FormGoal);
        CampaignService.GoalOf("nieznany").Key.Should().Be("lista", "kolejność w kreatorze nie zmienia celu domyślnego");
    }

    [Fact]
    public void ManagerMayPauseALosingSetButNeverStartOne()
    {
        MarketingBrain.PermissionFor("pause_set").Should().Be("pause");
        var all = MarketingBrain.AllKeys.ToHashSet();
        MarketingBrain.Check(new("pause_set", "3:szeroko", null, null, null, null, "drogi"), all, 0, 0).Should().BeNull();
        MarketingBrain.Check(new("resume_set", "3:szeroko", null, null, null, null, "tani"), all, 0, 0).Should().NotBeNull();
        MarketingBrain.SystemPrompt(all).Should().Contain("pause_set");
    }
}
