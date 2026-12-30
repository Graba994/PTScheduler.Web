using FluentAssertions;
using PTScheduler.Portal.Components.Pages.Panel.Instagram;
using PTScheduler.Portal.Entities;
using PTScheduler.Portal.Services.Marketing;
using Xunit;

namespace PTScheduler.Tests;

/// <summary>Nowy Marketing: stare adresy zakładek, jeden Automat, kolejka „Czeka na Ciebie” i zlecenie filmu z „Utwórz”.</summary>
public class MarketingHubTests
{
    [Theory]
    [InlineData(null, "dzis")]
    [InlineData("", "dzis")]
    [InlineData("przeglad", "dzis")]
    [InlineData("agent", "automat")]
    [InlineData("autopilot", "automat")]
    [InlineData("plan", "plan")]
    [InlineData("kampanie", "kampanie")]
    [InlineData("polaczenie", "polaczenie")]
    [InlineData("filmy", "filmy")]
    [InlineData("cos-innego", "dzis")]
    public void OldTabAddressesLeadToNewPlaces(string? tab, string expected) =>
        MarketingTabs.Resolve(tab).Should().Be(expected);

    [Fact]
    public void EveryTabUsedByPanelSearchIsKnown()
    {
        var tabs = PTScheduler.Portal.Services.PanelNav.SearchEntries()
            .Select(e => e.Href)
            .Where(h => h.StartsWith("/panel/marketing?t=", StringComparison.Ordinal))
            .Select(h => h["/panel/marketing?t=".Length..]);
        tabs.Should().OnlyContain(t => MarketingTabs.Known.Contains(t));
    }

    [Theory]
    [InlineData("drafts", "drafts", "drafts")]
    [InlineData("off", "off", "off")]
    [InlineData("auto", "drafts", MarketingHub.Mixed)]
    public void AutomatIsOneModeOnlyWhenBothAgree(string agent, string autopilot, string expected) =>
        MarketingHub.Combine(agent, autopilot).Should().Be(expected);

    [Fact]
    public void AutomatLabelsArePlainPolish()
    {
        MarketingHub.ModeLabel("off").Should().Be("wyłączony");
        MarketingHub.ModeLabel("drafts").Should().Be("szkice do akceptacji");
        MarketingHub.ModeLabel("auto").Should().Be("sam publikuje");
        MarketingHub.ModeLabel(MarketingHub.Mixed).Should().Be("własne ustawienia");
    }

    [Fact]
    public void ProblemsComeFirstThenQuickDecisions()
    {
        var order = Enum.GetValues<MarketingHub.TodoKind>().OrderBy(MarketingHub.Order).ToList();
        order[0].Should().Be(MarketingHub.TodoKind.Problem);
        order[1].Should().Be(MarketingHub.TodoKind.Undelivered, "osoba, która napisała DEMO, czeka na link");
        order[2].Should().Be(MarketingHub.TodoKind.Post);
        MarketingHub.Order(MarketingHub.TodoKind.Comment).Should().BeLessThan(MarketingHub.Order(MarketingHub.TodoKind.Campaign));
    }

    [Fact]
    public void FilmBriefCarriesTopicStyleAndOwnWords()
    {
        var brief = MarketingHub.FilmBrief("Asystent AI", "Sprzedaż", "Klienci odwołują w ostatniej chwili.");
        brief.Should().StartWith("Temat: Asystent AI. Styl: Sprzedaż.");
        brief.Should().Contain(MarketingHub.Directions["Sprzedaż"]);
        brief.Should().EndWith("Klienci odwołują w ostatniej chwili.");

        MarketingHub.FilmBrief("", "Z życia trenera", null).Should().StartWith("Styl: Z życia trenera.");
    }

    [Theory]
    [InlineData(null, "Wideo gotowe — obejrzyj i zaakceptuj")]
    [InlineData("""{"issues":[]}""", "Wideo gotowe — obejrzyj i zaakceptuj")]
    [InlineData("""{"issues":[{"severity":"niska","text":"a"}]}""", "Wideo gotowe · kontrola: 1 uwaga")]
    [InlineData("""{"issues":[{"severity":"wysoka","text":"a"},{"severity":"niska","text":"b"}]}""", "Wideo gotowe · kontrola: 2 uwagi, w tym poważna")]
    public void QaLineSaysHowManyIssues(string? qa, string expected) =>
        MarketingHub.QaLine(qa).Should().Be(expected);

    [Fact]
    public void FilmNamesAreFriendly()
    {
        MarketingHub.FilmName(new StudioVideo { Title = "" }).Should().Be("Nowy film");
        MarketingHub.FilmName(new StudioVideo { Title = "Klient odwołuje o 6:55" }).Should().Be("Klient odwołuje o 6:55");
    }

    [Theory]
    [InlineData(StudioVideoStatus.Writing, "work")]
    [InlineData(StudioVideoStatus.ScriptReview, "review")]
    [InlineData(StudioVideoStatus.VideoReview, "review")]
    [InlineData(StudioVideoStatus.ReadyToPublish, "ready")]
    [InlineData(StudioVideoStatus.Published, "published")]
    [InlineData(StudioVideoStatus.Failed, "work")]
    public void FilmsAreGroupedForTheFilter(StudioVideoStatus status, string group) =>
        MkFilms.Group(status).Should().Be(group);

    [Theory]
    [InlineData(1, "post")]
    [InlineData(3, "posty")]
    [InlineData(5, "postów")]
    [InlineData(12, "postów")]
    [InlineData(22, "posty")]
    public void PolishPlurals(int n, string expected) =>
        MarketingHub.Pl(n, "post", "posty", "postów").Should().Be(expected);
}
