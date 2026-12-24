using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using PTScheduler.Portal.Data;
using PTScheduler.Portal.Services;
using PTScheduler.Portal.Services.Marketing;
using Xunit;
using K = PTScheduler.Portal.Services.SiteSettingsService.Keys;

namespace PTScheduler.Tests;

/// <summary>Kierownik marketingu (AI): odczyt decyzji modelu, uprawnienia i limity, pieniądze zawsze poza zasięgiem.</summary>
public class MarketingBrainTests
{
    private static readonly HashSet<string> All = [.. MarketingBrain.AllKeys];

    private static MarketingBrain.Act A(string act, string? id = null, string? text = null) => new(act, id, text, null, null, null, "bo tak");

    [Fact]
    public void ParsesJsonEvenInsideCodeFence()
    {
        var plan = MarketingBrain.Parse("""
            Oto plan:
            ```json
            {"report":"Dwa posty czekały, zatwierdziłem.","actions":[
              {"do":"approve_post","id":12,"why":"dobry tekst"},
              {"do":"Reply_Comment","id":"c1","text":"Dzięki! Link: {link}","why":"pytanie o cenę"},
              {"do":"","id":"3"},
              "śmieci"
            ]}
            ```
            """);
        plan.Should().NotBeNull();
        plan!.Report.Should().Be("Dwa posty czekały, zatwierdziłem.");
        plan.Actions.Should().HaveCount(2);
        plan.Actions[0].Should().Be(new MarketingBrain.Act("approve_post", "12", null, null, null, null, "dobry tekst"));
        plan.Actions[1].Do.Should().Be("reply_comment", "rodzaj działania bez względu na wielkość liter");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Nie mam dziś pomysłów.")]
    [InlineData("{\"report\": \"urwane")]
    [InlineData("[1,2,3]")]
    public void BadAnswersGiveNoPlan(string? text) => MarketingBrain.Parse(text).Should().BeNull();

    [Theory]
    [InlineData("activate_campaign")]
    [InlineData("increase_budget")]
    [InlineData("create_campaign")]
    [InlineData("boost")]
    [InlineData("post_in_group")]
    public void MoneyAndGroupsAreNeverAllowed(string act) =>
        MarketingBrain.Check(A(act, "1"), All, 0, 0, 0).Should().NotBeNull();

    [Fact]
    public void PermissionsDecide()
    {
        MarketingBrain.Check(A("approve_post", "1"), All, 0, 0, 0).Should().BeNull();
        MarketingBrain.Check(A("approve_post", "1"), new HashSet<string> { "comments" }, 0, 0, 0).Should().Contain("uprawnienia");
        MarketingBrain.Check(A("pause_campaign", "4"), new HashSet<string>(), 0, 0, 0).Should().NotBeNull();
        MarketingBrain.Check(A("propose", text: "Podnieś budżet kampanii X do 30 zł"), new HashSet<string>(), 0, 0, 0)
            .Should().BeNull("propozycja dla właściciela jest zawsze dozwolona");
        MarketingBrain.Check(A("hack_the_planet"), All, 0, 0, 0).Should().Be("Nieznane działanie.");
        MarketingBrain.PermissionFor("delete_film").Should().Be("cleanup");
    }

    [Fact]
    public void LimitsHold()
    {
        MarketingBrain.Check(A("approve_post", "1"), All, MarketingBrain.MaxActionsPerRun, 0, 0).Should().Contain("Limit");
        MarketingBrain.Check(A("create_film"), All, 0, MarketingBrain.MaxFilmsPerDay, 0).Should().Contain("filmów dziennie");
        MarketingBrain.Check(A("create_tip", "kalendarz"), All, 0, MarketingBrain.MaxFilmsPerDay - 1, 0).Should().BeNull();
        MarketingBrain.Check(A("reply_comment", "c1", "Dzięki!"), All, 0, 0, MarketingBrain.MaxRepliesPerRun).Should().Contain("odpowiedzi");
    }

    [Fact]
    public void RepliesMustBeShortAndUseOnlyTrackedLinks()
    {
        MarketingBrain.Check(A("reply_comment", "c1", "Dzięki, wszystko w {link} 🙂"), All, 0, 0, 0).Should().BeNull();
        MarketingBrain.Check(A("reply_comment", "c1", "Wejdź na https://inna-strona.pl"), All, 0, 0, 0).Should().Contain("{link}");
        MarketingBrain.Check(A("reply_message", "5", ""), All, 0, 0, 0).Should().NotBeNull();
        MarketingBrain.Check(A("reply_message", "5", new string('a', 601)), All, 0, 0, 0).Should().NotBeNull();
    }

    [Fact]
    public void PromptNamesOnlyAllowedPermissionsAndForbidsSpending()
    {
        var prompt = MarketingBrain.SystemPrompt(new HashSet<string> { "comments", "approve" });
        prompt.Should().Contain("uprawnień: comments, approve;");
        prompt.Should().Contain("Nie wydajesz pieniędzy");
        prompt.Should().Contain("{link}");
    }

    [Theory]
    [InlineData(5, false)]   // 6:00 w Warszawie (zima, UTC+1)
    [InlineData(6, true)]    // 7:00
    [InlineData(19, true)]   // 20:00
    [InlineData(20, false)]  // 21:00
    public void WorksOnlyDuringTheDay(int utcHour, bool works) =>
        MarketingBrain.WorkingHours(new DateTime(2027, 1, 12, utcHour, 0, 0, DateTimeKind.Utc)).Should().Be(works);

    private static (ServiceProvider Sp, MarketingBrain Brain) Build()
    {
        var services = new ServiceCollection();
        var name = Guid.NewGuid().ToString();
        services.AddDbContextFactory<PortalDbContext>(o => o.UseInMemoryDatabase(name));
        services.AddLogging();
        services.AddMemoryCache();
        services.AddSingleton<Microsoft.AspNetCore.DataProtection.IDataProtectionProvider>(new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider());
        services.AddHttpClient();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddScoped<SiteSettingsService>();
        services.AddScoped<AiService>();
        var sp = services.BuildServiceProvider();
        var brain = new MarketingBrain(sp.GetRequiredService<IDbContextFactory<PortalDbContext>>(), sp.GetRequiredService<SiteSettingsService>(),
            sp.GetRequiredService<AiService>(), null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, NullLogger<MarketingBrain>.Instance);
        return (sp, brain);
    }

    [Fact]
    public async Task OptionsDefaultToOffWithAllPermissionsAndRoundTrip()
    {
        var (sp, brain) = Build();
        await using var _ = sp;
        var o = await brain.OptionsAsync();
        o.On.Should().BeFalse("kierownik startuje dopiero po włączeniu");
        o.Allowed.Should().BeEquivalentTo(MarketingBrain.AllKeys);

        await brain.SaveOptionsAsync(o with { On = true, Allowed = ["comments", "pause"], Model = " model-x " });
        var back = await brain.OptionsAsync();
        back.On.Should().BeTrue();
        back.Allowed.Should().BeEquivalentTo(["comments", "pause"]);
        back.Model.Should().Be("model-x");

        await brain.SaveOptionsAsync(back with { Allowed = [] });
        (await brain.OptionsAsync()).Allowed.Should().BeEmpty("odznaczone wszystko to nie „domyślnie wszystko”");
    }

    [Fact]
    public async Task DoesNothingWhenOffAndReportsWhenAiIsOff()
    {
        var (sp, brain) = Build();
        await using var _ = sp;
        (await brain.RunAsync()).Should().BeNull("wyłączony kierownik nie pracuje sam");

        var report = await brain.RunAsync(force: true);
        report.Should().NotBeNull();
        report!.Text.Should().StartWith("Kierownik nie pracuje");
        report.Done.Should().Be(0);
        (await brain.LastReportAsync())!.Text.Should().Be(report.Text);
    }

    [Fact]
    public async Task ProposalsCanBeDismissed()
    {
        var (sp, brain) = Build();
        await using var _ = sp;
        var settings = sp.GetRequiredService<SiteSettingsService>();
        await settings.SetAsync(K.BrainProposals, System.Text.Json.JsonSerializer.Serialize(new List<MarketingBrain.Proposal>
        {
            new("a1", DateTime.UtcNow, "Zwiększ budżet „Ciepli” do 25 zł — zapis po 9 zł.", "/panel/marketing?t=kampanie"),
            new("b2", DateTime.UtcNow, "Odpowiedz na pytanie o fakturę w wiadomościach.", null),
        }));
        (await brain.ProposalsAsync()).Should().HaveCount(2);
        await brain.DismissAsync("a1");
        (await brain.ProposalsAsync()).Select(p => p.Id).Should().Equal("b2");
    }
}
