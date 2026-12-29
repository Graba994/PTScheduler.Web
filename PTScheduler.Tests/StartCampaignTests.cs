using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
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
using A = PTScheduler.Portal.Services.Marketing.CampaignAnalyst;
using K = PTScheduler.Portal.Services.SiteSettingsService.Keys;
using S = PTScheduler.Portal.Services.Marketing.StartCampaign;

namespace PTScheduler.Tests;

/// <summary>Kampania Start: scenariusze, prowadzenie krok po kroku, zamknięcie na stałe, analiza ekipy i analityk AI.</summary>
public class StartCampaignTests
{
    private static readonly DateTime Dec28 = new(2026, 12, 28, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Opens = new(2026, 12, 31, 23, 0, 0, DateTimeKind.Utc);

    // ── Scenariusze ──────────────────────────────────────────────────

    public static TheoryData<string> ScriptKeys => [.. S.Scripts.Select(s => s.Key)];

    [Theory, MemberData(nameof(ScriptKeys))]
    public void Script_fits_the_time_and_speaks_plain_polish(string key)
    {
        var s = S.FindScript(key)!;
        s.Beats[0].At.Should().Be(0);
        s.Beats.Select(b => b.At).Should().BeInAscendingOrder().And.OnlyHaveUniqueItems();
        for (var i = 0; i < s.Beats.Length; i++)
        {
            var room = (i + 1 < s.Beats.Length ? s.Beats[i + 1].At : s.Seconds) - s.Beats[i].At;
            s.Beats[i].Say.Length.Should().BeLessThanOrEqualTo((int)(room * 16), $"scena {i + 1} „{s.Beats[i].Say}” ma {room} s na lektora");
        }
        s.Hook.Length.Should().BeLessThanOrEqualTo(65, "hak ma być krótki");
        s.Facts.Should().HaveCountGreaterThanOrEqualTo(3, "każda obietnica ma pokrycie w aplikacji");

        var all = string.Join(" ", s.Beats.SelectMany(b => new[] { b.See, b.Say }).Concat([s.Title, s.Pain, s.Benefit, s.Works, s.Watch]).Concat(s.Facts));
        PolishText.ForeignWords(all).Should().BeEmpty();
        all.Should().NotContainAny("(a)", "łeś ", "łaś ", "Pan ", "Pani ");
        s.Beats[^1].Say.Should().Contain("Hantly");
        s.Beats.Should().OnlyContain(b => !Regex.IsMatch(b.Say, @"\d"), "lektor dostaje liczby słowami");
    }

    [Fact]
    public void Short_brief_fits_the_database_and_expands_to_the_whole_script()
    {
        foreach (var s in S.Scripts)
        {
            var brief = S.BriefOf(s, true, new string('u', 900));
            brief.Length.Should().BeLessThan(2000, "tyle mieści pole filmu");
            AdStory.IsScript(brief).Should().BeTrue();
            AdStory.IsIntro(brief).Should().BeFalse();
        }
        var full = S.Expand(S.BriefOf(S.FindScript("luty")!, true, "Pokaż salę crossową."));
        full.Should().Contain("Styczeń: komplet. Luty: robi się cicho.").And.Contain("Uwaga właściciela (najważniejsza): Pokaż salę crossową.").And.Contain("darmowego konta");
        S.Expand(S.BriefOf(S.FindScript("grupy")!, false)).Should().Contain("zaproszenie do demo").And.NotContain("Uwaga właściciela");
        S.Expand($"{AdStory.ScriptMarker} [nieznany:demo]").Should().Be($"{AdStory.ScriptMarker} [nieznany:demo]");
    }

    // ── Etapy ────────────────────────────────────────────────────────

    [Fact]
    public void Every_stage_gives_a_campaign_the_wizard_accepts()
    {
        S.Stages.Select(s => s.Key).Should().OnlyHaveUniqueItems();
        S.Stages.Select(s => s.Template).Should().OnlyHaveUniqueItems("po szablonie poznajemy etap");
        foreach (var s in S.Stages)
        {
            CampaignService.TemplateOf(s.Template).Should().NotBeNull(s.Name);
            s.Scripts.Should().OnlyContain(k => S.FindScript(k) != null);
            s.Spots.Should().OnlyContain(k => SpotCatalog.Find(k) != null);
            if (s.Audience is not null) TrainerAudience.Find(s.Audience).Key.Should().Be(s.Audience);
            S.StartUtc(s).Should().BeBefore(S.EndsUtc.AddDays(-s.Days + 1), "etap ma się zmieścić w planie");
            var c = S.Prefill(s, 7);
            if (!s.NeedsFilm) c.ImageId = 1;
            CampaignService.Validate(c, 1500).Should().BeNull(s.Name);
            c.Headline.Length.Should().BeLessThanOrEqualTo(40, s.Name);
            (c.Goal, c.DailyBudget, c.Days).Should().Be((s.Goal, s.Daily, s.Days));
        }
        S.Prefill(S.Find("ciepli")!, 7).Warm.Should().BeTrue();
        S.Prefill(S.Find("google")!, null).FilmId.Should().BeNull();
    }

    private static CampaignService.Row Row(S.Stage s, AdCampaignStatus status, DateTime? active = null, decimal spend = 0, int clicks = 0, bool promo = true, string sets = "[]", int accounts = 0) =>
        new(new AdCampaign { Id = 5, Template = s.Template, Name = s.Name, Status = status, DailyBudget = s.Daily, Days = s.Days, FilmId = 7, Headline = "Nagłówek", Body = "Treść", Error = status == AdCampaignStatus.Failed ? "Powód" : null },
            promo ? new AdPromotion { ActivatedAt = active, EndAt = (active ?? Dec28).AddDays(s.Days), Status = status == AdCampaignStatus.Active ? AdPromotionStatus.Active : AdPromotionStatus.Paused, Spend = spend, Clicks = clicks, SetsJson = sets } : null,
            new(clicks, 0, accounts, 0, spend, 1000), []);

    private static S.Step Step(string key, StudioVideoStatus? film = null, CampaignService.Row? row = null, DateTime? at = null, DateTime? opens = null, S.Live[]? cold = null, bool confirmed = false) =>
        S.StepOf(new(S.Find(key)!, film is { } f ? new(7, "Film", f) : null, row, Confirmed: confirmed), at ?? Dec28, opens, cold ?? []);

    [Fact]
    public void Stage_leads_by_the_hand_from_script_to_results()
    {
        Step("styczen").Should().BeEquivalentTo(new { Kind = S.Kind.Order, Yours = true, Href = (string?)null });
        Step("polska").Title.Should().Be("Zamów gotowy film", "główna kampania nie ma scenariusza do oddania");
        Step("online").Should().BeEquivalentTo(new { Kind = S.Kind.Later, Yours = false }, "do startu więcej niż tydzień");
        Step("styczen", StudioVideoStatus.Writing).Kind.Should().Be(S.Kind.Wait);
        Step("styczen", StudioVideoStatus.ScriptReview).Should().BeEquivalentTo(new { Kind = S.Kind.Script, Href = "/panel/studio/film/7" });
        Step("styczen", StudioVideoStatus.Rendering).Kind.Should().Be(S.Kind.Wait);
        Step("styczen", StudioVideoStatus.VideoReview).Kind.Should().Be(S.Kind.Video);
        Step("styczen", StudioVideoStatus.Failed).Kind.Should().Be(S.Kind.Fix);
        Step("styczen", StudioVideoStatus.ReadyToPublish).Should().BeEquivalentTo(new { Kind = S.Kind.Build, Href = "/panel/marketing/kampania?plan=styczen" });

        var s = S.Find("styczen")!;
        Step("styczen", row: Row(s, AdCampaignStatus.Draft)).Kind.Should().Be(S.Kind.Finish);
        Step("styczen", row: Row(s, AdCampaignStatus.Failed)).Should().BeEquivalentTo(new { Kind = S.Kind.Fix, Text = "Powód" });
        var jan2 = new DateTime(2027, 1, 2, 10, 0, 0, DateTimeKind.Utc);
        Step("styczen", row: Row(s, AdCampaignStatus.Paused), at: jan2).Should().BeEquivalentTo(new { Kind = S.Kind.Activate, Href = "/panel/marketing/kampania/5" });
        Step("styczen", row: Row(s, AdCampaignStatus.Paused), at: jan2).Text.Should().Contain("30 zł dziennie").And.Contain("420 zł");
        Step("styczen", row: Row(s, AdCampaignStatus.Active, jan2), at: jan2.AddDays(1)).Title.Should().Contain("nic nie zmieniaj");
        Step("styczen", row: Row(s, AdCampaignStatus.Active, jan2), at: jan2.AddDays(4)).Title.Should().Contain("zbiera wyniki");
        Step("styczen", row: Row(s, AdCampaignStatus.Ended, jan2)).Kind.Should().Be(S.Kind.Done);
    }

    [Fact]
    public void Signup_campaign_waits_until_registration_opens()
    {
        var s = S.Find("ciepli")!;
        var ready = Row(s, AdCampaignStatus.Paused);
        var jan6 = new DateTime(2027, 1, 6, 12, 0, 0, DateTimeKind.Utc);
        Step("ciepli", row: ready, opens: Opens).Should().BeEquivalentTo(new { Kind = S.Kind.Later, Yours = false });
        Step("ciepli", row: ready, at: jan6, opens: jan6.AddDays(5)).When.Should().Be(jan6.AddDays(5), "przesunięte otwarcie przesuwa też kampanię");
        Step("ciepli", row: ready, at: jan6, opens: S.NoDate).Should().BeEquivalentTo(new { Kind = S.Kind.Later, When = (DateTime?)null }, "zapisy zamknięte bez daty");
        Step("polska", row: Row(S.Find("polska")!, AdCampaignStatus.Paused), opens: Opens).Kind.Should().Be(S.Kind.Activate, "formularz i demo działają bez zakładania konta");
    }

    [Fact]
    public void Cold_ads_on_Meta_collect_trainers_not_clicks()
    {
        S.Stages.Where(s => s.Cold).Should().OnlyContain(s => s.Goal == CampaignService.FormGoal && s.Platforms == "meta" && !s.Signup);
        S.Find("ciepli")!.Signup.Should().BeTrue("te osoby już nas znają, więc od razu zakładają konto");
        foreach (var s in S.Stages.Where(s => s.Goal == CampaignService.FormGoal))
        {
            (s.Body ?? "").Should().NotContain("Zacznij za darmo", "po formularzu przychodzi link do demo, a nie konto");
            s.Scripts.Select(k => S.FindScript(k)!.Beats[^1].Say).Should().OnlyContain(say => say.Contains("demo"));
        }
    }

    [Fact]
    public void Only_two_campaigns_to_new_people_run_at_once()
    {
        var jan9 = new DateTime(2027, 1, 9, 10, 0, 0, DateTimeKind.Utc);
        S.Live Cold(string k, DateTime from) => new(S.Find(k)!, null, Row(S.Find(k)!, AdCampaignStatus.Active, from));
        var cold = new[] { Cold("polska", Dec28), Cold("styczen", jan9.AddDays(-8)) };
        var step = Step("grupy", row: Row(S.Find("grupy")!, AdCampaignStatus.Paused), at: jan9, cold: cold);
        step.Kind.Should().Be(S.Kind.Later);
        step.When.Should().Be(Dec28.AddDays(10), "miejsce zwalnia ta, która kończy się pierwsza");
        Step("ciepli", row: Row(S.Find("ciepli")!, AdCampaignStatus.Paused), at: jan9, cold: cold).Kind.Should().Be(S.Kind.Activate, "ciepli odbiorcy nie konkurują z nowymi");
    }

    [Fact]
    public void Manual_package_and_real_review_need_a_human()
    {
        var feb = new DateTime(2027, 2, 9, 10, 0, 0, DateTimeKind.Utc);
        Step("polecenia", at: feb).Kind.Should().Be(S.Kind.Confirm);
        Step("polecenia", at: feb, confirmed: true).Kind.Should().Be(S.Kind.Build);
        var g = S.Find("google")!;
        var jan = new DateTime(2027, 1, 5, 10, 0, 0, DateTimeKind.Utc);
        Step("google", at: jan).Kind.Should().Be(S.Kind.Build, "bez filmu");
        Step("google", row: Row(g, AdCampaignStatus.Paused, promo: false), at: jan).Kind.Should().Be(S.Kind.Upload);
        Step("google", row: Row(g, AdCampaignStatus.Paused, clicks: 3, promo: false), at: jan).Kind.Should().Be(S.Kind.Running);
    }

    [Fact]
    public void Now_shows_one_step_problems_first()
    {
        S.Step[] steps = [Step("styczen"), Step("ciepli", StudioVideoStatus.ScriptReview), Step("grupy", StudioVideoStatus.Failed), Step("online")];
        S.NowOf(steps)!.Kind.Should().Be(S.Kind.Fix);
        S.NowOf(steps[..2])!.Stage.Key.Should().Be("ciepli", "decyzja, na którą czeka ekipa, przed nową pracą");
        S.NowOf([Step("google"), Step("styczen")])!.Stage.Key.Should().Be("styczen", "film na 1 stycznia jest pilniejszy niż kampania na 4 stycznia");
        S.NowOf([steps[3]]).Should().BeNull();
        S.NextOf(steps, Dec28)!.Stage.Key.Should().Be("online");
    }

    [Fact]
    public void Plan_closes_itself_only_when_nothing_runs()
    {
        var after = S.EndsUtc.AddHours(2);
        List<S.Live> all = [.. S.Stages.Select(s => new S.Live(s, null, null))];
        S.ShouldClose(all, Dec28).Should().BeFalse();
        S.ShouldClose(all, after).Should().BeTrue();
        var miasta = S.Find("miasta")!;
        S.ShouldClose([.. all.Skip(1), new(miasta, null, Row(miasta, AdCampaignStatus.Active, after.AddDays(-3)))], after).Should().BeFalse("reklama jeszcze wydaje pieniądze");

        var jan2 = new DateTime(2027, 1, 2, 10, 0, 0, DateTimeKind.Utc);
        var done = S.Stages.Select(s => s.Key == "styczen" ? new S.Live(s, null, Row(s, AdCampaignStatus.Ended, jan2)) : new S.Live(s, null, null, Skipped: true)).ToList();
        S.ShouldClose(done, jan2.AddDays(15)).Should().BeFalse("spływają jeszcze zapisy");
        S.ShouldClose(done, jan2.AddDays(18)).Should().BeTrue();
        S.ShouldClose([.. S.Stages.Select(s => new S.Live(s, null, null, Skipped: true))], Dec28).Should().BeFalse("samo pominięcie wszystkiego to jeszcze nie koniec");
    }

    // ── Serwis: zamawianie, zamknięcie, analiza ──────────────────────

    private sealed class Router(Func<string, string, object?> answer) : HttpMessageHandler, IHttpClientFactory
    {
        public List<(string Model, string System, string User)> Calls { get; } = [];
        public HttpClient CreateClient(string name) => new(this, false);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct)).RootElement;
            string Msg(int i) => body.GetProperty("messages")[i].GetProperty("content").GetString()!;
            lock (Calls) Calls.Add((body.GetProperty("model").GetString()!, Msg(0), Msg(1)));
            return new(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new { choices = new[] { new { message = new { content = JsonSerializer.Serialize(answer(Msg(0), Msg(1))) } } }, usage = new { cost = 0.02m, prompt_tokens = 10, completion_tokens = 10 } }), Encoding.UTF8, "application/json")
            };
        }
    }

    private static async Task<(IServiceProvider Services, Router Router)> Build(Func<string, string, object?> answer)
    {
        var router = new Router(answer);
        var name = Guid.NewGuid().ToString();
        var services = new ServiceCollection();
        services.AddDbContextFactory<PortalDbContext>(o => o.UseInMemoryDatabase(name));
        services.AddLogging();
        services.AddSingleton<Microsoft.AspNetCore.DataProtection.IDataProtectionProvider>(new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider());
        services.AddSingleton<IHttpClientFactory>(router);
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddScoped<SiteSettingsService>();
        services.AddScoped<EmailService>();
        services.AddScoped<AiService>();
        services.AddScoped<RegistrationLockService>();
        services.AddScoped(_ => (InstagramService)null!);
        services.AddScoped(_ => (TenantService)null!);
        services.AddScoped(_ => (TenantDemoService)null!);
        services.AddScoped(_ => (PublicDemoService)null!);
        services.AddScoped(p => new CampaignService(p.GetRequiredService<IDbContextFactory<PortalDbContext>>(), null!, null!, null!, null!, null!, p.GetRequiredService<AiService>(),
            p.GetRequiredService<SiteSettingsService>(), p.GetRequiredService<RegistrationLockService>(), p.GetRequiredService<Microsoft.Extensions.Logging.ILogger<CampaignService>>()));
        services.AddStudioReklam(backgroundServices: false);
        services.AddScoped<StartCampaignService>();
        var sp = services.BuildServiceProvider().CreateScope().ServiceProvider;
        await using (var db = await sp.GetRequiredService<IDbContextFactory<PortalDbContext>>().CreateDbContextAsync()) await db.Database.EnsureCreatedAsync();
        await sp.GetRequiredService<SiteSettingsService>().SetManyAsync(new Dictionary<string, string>
        {
            [K.AiEnabled] = "true", [K.AiModel] = "test/baza", [K.StudioCrewModels] = "{\"rezyser\":\"b/oko\"}",
            [K.StudioKnowledge] = JsonSerializer.Serialize(new StudioRules.Knowledge { OneLiner = "Aplikacja dla trenerów", Features = [new() { Name = "Grafik", Benefit = "Klient rezerwuje w aplikacji" }] }),
        });
        await sp.GetRequiredService<AiService>().SetApiKeyAsync("klucz-testowy");
        return (sp, router);
    }

    private static object Analysis(params object[] stages) => new { understanding = "Kampania do trenerów.", summary = "Dopiero się zaczyna.", next = "Oddaj scenariusz ekipie.", stages };

    [Fact]
    public async Task Script_goes_to_the_crew_once_and_nothing_changes_after_closing()
    {
        var (sp, router) = await Build((_, _) => Analysis(new { key = "polska", mark = "dobrze", why = "Jasny odbiorca.", @do = "Zostaw." }));
        var plan = sp.GetRequiredService<StartCampaignService>();

        (await plan.OrderAsync("styczen", "luty", null)).Ok.Should().BeFalse("scenariusz z innego etapu");
        var (ok, message) = await plan.OrderAsync("styczen", "styczen", "Bez cudzysłowów na ekranie.");
        ok.Should().BeTrue(message);
        (await plan.OrderAsync("styczen", "pieniadze", null)).Ok.Should().BeFalse("etap ma już film");
        var view = await plan.ViewAsync();
        var film = view.Of("styczen").Live.Film!;
        film.Status.Should().Be(StudioVideoStatus.Writing);
        view.Of("styczen").Step.Kind.Should().Be(S.Kind.Wait);
        view.Warnings.Should().BeEmpty("scenariusz mówi to samo co domyślny Cennik");
        await using (var db = await sp.GetRequiredService<IDbContextFactory<PortalDbContext>>().CreateDbContextAsync())
        {
            var v = await db.StudioVideos.SingleAsync();
            (v.Origin, v.AllowSimilar).Should().Be(("plan:styczen", true));
            v.Brief.Should().Contain("Bez cudzysłowów");
        }
        (await plan.StageOfAsync(film.Id, null))!.Key.Should().Be("styczen");
        (await plan.PrefillAsync("styczen")).Error.Should().Contain("Najpierw zatwierdź film");

        // Analityk: model reżysera ekipy, gdy nikt nie wybrał własnego.
        (await plan.AnalyzeAsync()).Ok.Should().BeTrue();
        router.Calls[^1].Model.Should().Be("b/oko");
        router.Calls[^1].User.Should().Contain("Pierwszy poniedziałek stycznia").And.Contain("Zajęcia grupowe");

        (await plan.CloseAsync(byOwner: true)).Ok.Should().BeTrue();
        (await plan.OrderAsync("grupy", "grupy", null)).Should().Be((false, StartCampaignService.ClosedText));
        (await plan.UseSpotAsync("polska", "glowny")).Should().Be((false, StartCampaignService.ClosedText));
        (await plan.SkipAsync("online", true)).Should().Be((false, StartCampaignService.ClosedText));
        (await plan.CloseAsync(byOwner: true)).Ok.Should().BeFalse();
        (await plan.PrefillAsync("google")).Error.Should().Be(StartCampaignService.ClosedText);
        (await plan.StageOfAsync(film.Id, null)).Should().BeNull("po zamknięciu nic nie odsyła do planu");

        // Po zamknięciu powstaje jeszcze jedna, końcowa analiza — i na tym koniec.
        (await plan.AnalyzeAsync()).Ok.Should().BeTrue();
        (await plan.ViewAsync()).Report!.Final.Should().BeTrue();
        (await plan.AnalyzeAsync()).Ok.Should().BeFalse();
    }

    [Fact]
    public async Task Plan_closes_itself_after_the_deadline()
    {
        var (sp, _) = await Build((_, _) => Analysis());
        var plan = sp.GetRequiredService<StartCampaignService>();
        await plan.TickAsync(Dec28, mayAnalyze: true);
        (await plan.OpenAsync()).Should().BeTrue();
        await plan.TickAsync(S.EndsUtc.AddHours(12), mayAnalyze: false);
        (await plan.OpenAsync()).Should().BeFalse();
        (await plan.ViewAsync()).State.ByOwner.Should().BeFalse();
    }

    [Fact]
    public void Warns_when_the_price_list_says_something_else()
    {
        Plan[] plans = [new() { Id = "start", Name = "Start", MaxClients = 5 }, new() { Id = "pro", Name = "Pro", MonthlyPrice = 119, TrialDays = 7 }];
        StartCampaignService.OfferWarnings(plans, "pro")["ciepli"].Should().Contain("5 klientów").And.Contain("7 dni");
        StartCampaignService.OfferWarnings(plans, "")["ciepli"].Should().Contain("okres próbny");
    }

    [Fact]
    public void Best_campaign_of_the_stage_wins()
    {
        var s = S.Find("polska")!;
        CampaignService.Row R(int id, AdCampaignStatus st) { var r = Row(s, st); r.Campaign.Id = id; return r; }
        StartCampaignService.Pick([R(1, AdCampaignStatus.Failed), R(2, AdCampaignStatus.Active), R(3, AdCampaignStatus.Draft)])!.Campaign.Id.Should().Be(2);
        StartCampaignService.Pick([R(1, AdCampaignStatus.Ended), R(3, AdCampaignStatus.Draft)])!.Campaign.Id.Should().Be(1, "etap zakończony zostaje zakończony");
        StartCampaignService.Pick([]).Should().BeNull();
    }

    // ── Analityk: ostatnie słowo ma kod ──────────────────────────────

    private static StartCampaignService.View ViewWith(DateTime now, params S.Live[] live)
    {
        List<S.Live> all = [.. S.Stages.Select(s => live.FirstOrDefault(l => l.Stage == s) ?? new S.Live(s, null, null))];
        var steps = S.StepsOf(all, now, null);
        return new(new(), [.. all.Select((l, i) => new StartCampaignService.Item(l, steps[i], S.Enough(l, now)))], null, null, [], null);
    }

    private const string TwoSets = """[{"Key":"a","Label":"Zainteresowania","AdSetId":"1","AdId":"1","Spend":18.09,"Clicks":37},{"Key":"b","Label":"Szeroko","AdSetId":"2","AdId":"2","Spend":4.12,"Clicks":14}]""";

    [Fact]
    public void Analyst_cannot_stop_an_ad_after_one_day()
    {
        var polska = S.Find("polska")!;
        var early = ViewWith(Dec28.AddDays(1), new S.Live(polska, null, Row(polska, AdCampaignStatus.Active, Dec28, 22.21m, 51, sets: TwoSets)));
        var json = "```json\n" + JsonSerializer.Serialize(Analysis(
            new { key = "polska", mark = "zatrzymaj", why = "Zero zapisów.", @do = "Wyłącz ją." },
            new { key = "styczen", mark = "zatrzymaj", why = "Za długi hak.", @do = "Skróć hak." },
            new { key = "wymyslony", mark = "dobrze", why = "x", @do = "y" })) + "\n```";
        var r = A.Parse(json, early, Dec28.AddDays(1))!;
        r.Stages.Should().HaveCount(2, "etapu spoza planu nie ma");
        r.Stages[0].Mark.Should().Be(A.Wait);
        r.Stages[0].Do.Should().Contain("nic nie zmieniaj").And.Contain("31 grudnia").And.NotContain("Wyłącz");
        r.Stages[1].Mark.Should().Be(A.Change, "nieuruchomionej nie da się wstrzymać");

        var rich = TwoSets.Replace("18.09", "61.5").Replace("4.12", "48");
        var later = ViewWith(Dec28.AddDays(5), new S.Live(polska, null, Row(polska, AdCampaignStatus.Active, Dec28, 109.5m, 200, sets: rich)));
        A.Parse(json, later, Dec28.AddDays(5))!.Stages[0].Should().BeEquivalentTo(new { Mark = A.Stop, Do = "Wyłącz ją." });
        A.Parse("nie wiem", early, Dec28).Should().BeNull();
        A.Parse("{}", early, Dec28).Should().BeNull();
    }

    [Fact]
    public void Analyst_gets_numbers_texts_and_the_known_gaps()
    {
        var polska = S.Find("polska")!;
        var row = Row(polska, AdCampaignStatus.Active, Dec28, 22.21m, 51, sets: TwoSets) with { Sets = CampaignService.SetStatsOf(new AdPromotion { SetsJson = TwoSets }, new Dictionary<int, int>()) };
        var text = A.Describe(ViewWith(Dec28.AddDays(1), new S.Live(polska, new(7, "Najwięcej dźwigasz po treningu", StudioVideoStatus.ReadyToPublish, null, "Tekst lektora."), row)), Dec28.AddDays(1), Opens);
        text.Should().Contain("Tekst lektora.").And.Contain("22,21 zł").And.Contain("grupa „Szeroko”").And.Contain("za wcześnie")
            .And.Contain("na liście oczekujących").And.Contain("dopiero od 28 grudnia").And.Contain("My się chyba znamy");
        text.Length.Should().BeLessThan(16000);
        PolishText.ForeignWords(A.Label(A.Wait, true) + A.Label(A.Good, false)).Should().BeEmpty();
    }

    [Fact]
    public void Analysis_runs_daily_only_while_an_ad_works()
    {
        var polska = S.Find("polska")!;
        var idle = ViewWith(Dec28);
        var running = ViewWith(Dec28.AddDays(1), new S.Live(polska, null, Row(polska, AdCampaignStatus.Active, Dec28)));
        StartCampaignService.AnalysisDue(idle, Dec28).Should().BeFalse();
        StartCampaignService.AnalysisDue(running, Dec28.AddDays(1)).Should().BeTrue();
        var read = running with { Report = new(Dec28.AddDays(1), "", "s", [], "n") };
        StartCampaignService.AnalysisDue(read, Dec28.AddDays(1).AddHours(5)).Should().BeFalse();
        StartCampaignService.AnalysisDue(read, Dec28.AddDays(2)).Should().BeTrue();
    }

    // ── Ekipa: analiza gotowego scenariusza ──────────────────────────

    [Fact]
    public async Task Crew_analyses_the_ready_script_instead_of_inventing_concepts()
    {
        object Opinion(string say, params string[] fixes) => new { say, score = 9, fixes };
        var draft = new
        {
            say = "Mam to.", title = "Styczeń", description = "Opis hantly.pl", tags = new[] { "trener" }, hooks = new[] { "Hak" }, pinnedComment = "Pytanie?",
            scenes = new[] { ("hook", "Pierwszy poniedziałek stycznia."), ("fact", "Wysyłasz jeden link."), ("fact", "Ola wybiera środę."), ("outro", "Hantly, zacznij za darmo.") }
                .Select((x, i) => new { index = i, kind = x.Item1, headline = "Etykieta", icon = "🏋️", text = x.Item2, story = new { template = x.Item1 == "outro" ? "ad-cta" : "ad-kinetic", lines = new[] { "Ty", "*trenujesz*" }, headline = "Zacznij" } }),
        };
        var (sp, router) = await Build((system, user) =>
            system.Contains("Zdecyduj, które uwagi ekipy bierzemy") ? Opinion("Bierzemy pomysł z jednym telefonem.", "Scena 1: jedna wiadomość na raz")
            : system.Contains("Czytacie scenariusz wstępny") ? Opinion("Znam to z sali.")
            : system.Contains("Czytacie gotowy scenariusz") ? Opinion("Dobre.") : draft);
        var brief = S.BriefOf(S.FindScript("styczen")!, true, "Krótko.");
        var film = await sp.GetRequiredService<AdWriter>().WriteAsync(brief, false, null, null, default, [new(1, "Inny film", "Hak", "opis")]);

        film.Crew!.Remarks.Select(r => r.Phase).Distinct().First().Should().Be("Analiza scenariusza");
        film.Crew.Remarks.Select(r => r.Phase).Should().NotContain("Pomysły");
        film.Crew.Remarks.Where(r => r.Phase == "Analiza scenariusza").Select(r => r.Role).Should().Equal(CrewRules.Trainer, CrewRules.Critic, CrewRules.Artist, CrewRules.Director);
        var ask = router.Calls.Single(c => c.User.StartsWith("Zrób reklamę.")).User;
        ask.Should().Contain("Ola wybiera pierwszą wizytę").And.Contain("Scena 1: jedna wiadomość na raz").And.Contain("Krótko.")
            .And.NotContain("Inny film", "scenariusz jest wybrany świadomie").And.NotContain("DEMO w komentarzu", "reklama ma własne zakończenie");
    }
}
