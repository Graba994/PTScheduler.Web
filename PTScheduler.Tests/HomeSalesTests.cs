using FluentAssertions;
using PTScheduler.Portal.Components.Home;
using PTScheduler.Portal.Entities;
using PTScheduler.Portal.Services;
using Xunit;

namespace PTScheduler.Tests;

/// <summary>Strona główna: 3 plany na pierwszy rzut oka, krótkie karty i „Wyślij mi link”.</summary>
public class HomeSalesTests
{
    private static readonly Plan Start = new() { Id = "start", Name = "Start", MonthlyPrice = 0, MaxClients = 10, MaxTrainers = 1, EmailReminders = true, SortOrder = 1 };
    private static readonly Plan Starter = new() { Id = "starter", Name = "Starter", MonthlyPrice = 49, MaxClients = 30, MaxTrainers = 1, EmailReminders = true, PaymentsEnabled = true, SortOrder = 2 };
    private static readonly Plan Pro = new() { Id = "pro", Name = "Pro", MonthlyPrice = 99, MaxClients = 9999, MaxTrainers = 1, EmailReminders = true, PaymentsEnabled = true, TrainingPlansEnabled = true, IsFeatured = true, SortOrder = 3 };
    private static readonly Plan Business = new() { Id = "business", Name = "Business", MonthlyPrice = 199, MaxClients = 9999, MaxTrainers = 5, EmailReminders = true, PaymentsEnabled = true, TrainingPlansEnabled = true, FinancialReports = true, SortOrder = 4 };

    [Fact]
    public void Shows_free_featured_and_top_plan_and_keeps_order()
    {
        HomeShared.MainPlans([Start, Starter, Pro, Business]).Select(p => p.Name).Should().Equal("Start", "Pro", "Business");
        HomeShared.MainPlans([Start, Pro]).Should().HaveCount(2);
    }

    [Fact]
    public void Higher_plan_lists_only_what_it_adds()
    {
        var (lead, points) = HomeShared.Highlights(Pro, Start);
        lead.Should().Be("Wszystko z planu Start, a także:");
        points.Should().Contain("Płatności online").And.Contain("Nielimitowani klienci")
            .And.NotContain("Przypomnienia e-mail");
        HomeShared.Highlights(Start, null).Points.Should().HaveCountLessThanOrEqualTo(5);
    }

    [Fact]
    public void For_whom_reads_from_plan_limits()
    {
        HomeShared.ForWhom(Start).Should().StartWith("Na start");
        HomeShared.ForWhom(Pro).Should().Contain("płatności online").And.Contain("bez limitu klientów");
        HomeShared.ForWhom(Business).Should().StartWith("Studio z zespołem: do 5 trenerów");
        HomeShared.ForWhom(new Plan { Name = "Pro2", MonthlyPrice = 99, MaxClients = 50, MaxTrainers = 2, PaymentsEnabled = true })
            .Should().Be("Trener z pełnym grafikiem: płatności online, do 50 klientów, do 2 trenerów");
    }

    [Theory]
    [InlineData("ola@studio.pl", true)]
    [InlineData("Ola <ola@studio.pl>", false)]
    [InlineData("ola@studio", false)]
    [InlineData("", false)]
    public void Email_check(string value, bool ok) => HomeLinks.IsEmail(value).Should().Be(ok);

    [Fact]
    public void Register_link_carries_name_and_safe_color_only()
    {
        HomeLinks.RegisterLink("https://hantly.pl/", "Kasia & Fit", "violet")
            .Should().Be("https://hantly.pl/register?nazwa=Kasia%20%26%20Fit&kolor=violet&utm_source=link-email");
        HomeLinks.RegisterLink("https://hantly.pl", null, "\"><script>").Should().Be("https://hantly.pl/register?utm_source=link-email");
        HomeLinks.Clean("  Studio\u0007 Siła  ", 40).Should().Be("Studio Siła");
    }

    private static readonly Plan Trial = new() { Id = "pro", Name = "Pro", MonthlyPrice = 119, TrialDays = 14, CustomLogo = true, PaymentsEnabled = true };

    [Fact]
    public void Header_promises_trial_without_card_only_when_free_plan_exists()
    {
        HomeShared.HeroFacts([Start, Trial], Trial).Should().StartWith("14 dni planu Pro za darmo, bez karty").And.Contain("Potem od 0 zł");
        HomeShared.HeroFacts([Start, Trial], null).Should().StartWith("Plan za 0 zł, bez karty");
        // Bez darmowego planu karta jest potrzebna od razu — nie obiecujemy nic o karcie ani o 0 zł.
        HomeShared.HeroFacts([Trial], Trial).Should().NotContain(f => f.Contains("bez karty") || f.Contains("0 zł"));

        var offer = HomeShared.TrialOffer([Start, Trial], Trial)!;
        offer.Title.Should().Be("Zacznij od 14 dni planu Pro za darmo");
        offer.Text.Should().Contain("planie Start za 0 zł (do 10 klientów)");
        offer.PlanId.Should().Be("start", "okres próbny bez karty daje tylko darmowe konto");
        HomeShared.TrialOffer([Trial], Trial).Should().BeNull();
        HomeShared.TrialOffer([Start, Trial], null).Should().BeNull();
    }

    [Fact]
    public void Choice_section_names_cheapest_plan_with_logo_and_payments()
    {
        var solo = new Plan { Name = "Solo", MonthlyPrice = 59, CustomLogo = true, PaymentsEnabled = true };
        HomeChoice.LowestWithBrandAndPayments([Start, Trial, solo])!.Name.Should().Be("Solo");
        HomeChoice.LowestWithBrandAndPayments([Trial, solo]).Should().BeNull("każdy plan ma już logo i płatności");
    }

    [Fact]
    public void Launch_date_at_midnight_is_shown_without_hour()
    {
        RegistrationLockService.FriendlyDay(new DateTime(2026, 12, 31, 23, 0, 0, DateTimeKind.Utc)).Should().Be("1 stycznia");
        RegistrationLockService.FriendlyDay(new DateTime(2027, 1, 1, 9, 30, 0, DateTimeKind.Utc)).Should().Be("1 stycznia, 10:30");
    }

    [Fact]
    public void Funnel_skips_optional_demo_and_hides_impossible_rates()
    {
        FunnelService.Stage S(string key, int count, bool optional = false) => new(key, key, "", count, optional);
        List<FunnelService.Stage> f = [S("visit", 200), S("demo", 50, true), S("view", 40), S("start", 30), S("account", 6), S("published", 8)];

        FunnelService.Rate(f, 0).Should().BeNull();
        FunnelService.Rate(f, 1).Should().Be(25);
        FunnelService.Rate(f, 2).Should().Be(20, "kreator liczymy względem wejść, nie względem demo");
        FunnelService.Rate(f, 5).Should().BeNull("więcej zgłoszeń niż kont to starsze dane, nie 133%");
        FunnelService.WorstDrop(f)!.Key.Should().Be("account");
        FunnelService.WorstDrop([S("visit", 200), S("demo", 1, true), S("view", 10), S("start", 10)]).Should().BeNull();
    }

    [Fact]
    public void Every_event_sent_by_the_page_is_accepted_by_the_server()
    {
        var js = File.ReadAllText(Path.Combine(RepoRoot(), "PTScheduler.Portal", "wwwroot", "landing.js"));
        var keys = System.Text.RegularExpressions.Regex.Matches(js, @"track\('(\w+)'\)").Select(m => m.Groups[1].Value).Distinct().ToList();
        keys.Should().Contain(["price", "signup", "more"]);
        FunnelService.Landing.Keys.Should().Contain(keys);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "PTScheduler.Portal"))) dir = dir.Parent;
        return dir!.FullName;
    }
}
