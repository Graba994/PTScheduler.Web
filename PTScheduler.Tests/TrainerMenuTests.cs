using FluentAssertions;
using PTScheduler.Domain.Constants;
using PTScheduler.Web.Components.Layout;
using PTScheduler.Web.Services;
using Xunit;

namespace PTScheduler.Tests;

/// <summary>Menu trenera w sześciu obszarach i ustawienia ułożone według ważności.</summary>
public class TrainerMenuTests
{
    private static List<TrainerNav.Section> Full(bool owner = true) => TrainerNav.Build(owner, _ => true);

    [Fact]
    public void Menu_has_six_areas_in_order()
    {
        Full().Select(s => s.Label).Should().Equal("Dziś", "Kalendarz", "Klienci", "Treningi", "Wiadomości", "Biznes");
    }

    [Fact]
    public void Areas_outside_the_plan_disappear()
    {
        var basic = TrainerNav.Build(owner: true, _ => false);
        basic.Select(s => s.Key).Should().Equal("dzis", "calendar", "clients", "chat");
        basic.Single(s => s.Key == "calendar").Tabs.Should().NotContain(t => t.Href == "/trainer/series");
        basic.Single(s => s.Key == "clients").Tabs.Should().NotContain(t => t.Href == "/trainer/activity");
    }

    [Fact]
    public void Assistant_does_not_get_week_template()
    {
        Full(owner: false).Single(s => s.Key == "calendar").Tabs.Should().NotContain(t => t.Href == "/trainer/szablon-tygodnia");
        Full().Single(s => s.Key == "calendar").Tabs.Should().Contain(t => t.Href == "/trainer/szablon-tygodnia");
    }

    [Theory]
    [InlineData("dzis", "dzis", "/dzis")]
    [InlineData("app", "dzis", "/app")]
    [InlineData("zaleglosci", "dzis", "/uwaga")]
    [InlineData("trainer/retencja?x=1", "dzis", "/uwaga")]
    [InlineData("trainer/availability", "calendar", "/trainer/availability")]
    [InlineData("trainer/szablon-tygodnia", "calendar", "/trainer/szablon-tygodnia")]
    [InlineData("sessions/42", "calendar", "/calendar")]
    [InlineData("sessions", "calendar", "/calendar")]
    [InlineData("clients/7", "clients", "/clients")]
    [InlineData("trainer/pairs", "clients", "/zajecia")]
    [InlineData("zajecia", "clients", "/zajecia")]
    [InlineData("zajecia/3/2026-12-23", "clients", "/zajecia")]
    [InlineData("plans/new", "training", "/plans")]
    [InlineData("finance/hidden", "business", "/finance")]
    public void Address_lights_up_its_area_and_tab(string path, string section, string tab)
    {
        var (s, t) = TrainerNav.Match(Full(), path);
        s!.Key.Should().Be(section);
        t!.Href.Should().Be(tab);
    }

    [Fact]
    public void Settings_pages_are_not_an_area()
    {
        TrainerNav.Match(Full(), "admin/branding").Section.Should().BeNull();
        TrainerNav.Match(Full(), "approve").Section.Should().BeNull(); // „/app” tylko dokładnie
    }

    [Fact]
    public void Settings_go_from_most_used_to_set_once()
    {
        AdminMenu.Groups.Select(g => g.Tier).Should().BeInAscendingOrder();
        var often = AdminMenu.Groups.Where(g => g.Tier == SettingTier.Often).SelectMany(g => g.Items).Select(i => i.Title);
        often.Should().Equal("Godziny pracy", "Oferta i ceny");
        var once = AdminMenu.Groups.Where(g => g.Tier == SettingTier.Once).SelectMany(g => g.Items).Select(i => i.Href).ToList();
        once.Should().Contain(["admin/sms", "admin/automations", "admin/payments", "admin/branding"]);
    }

    [Fact]
    public void Every_setting_has_a_description_and_an_explanation()
    {
        foreach (var item in AdminMenu.Groups.SelectMany(g => g.Items))
        {
            item.Description.Should().NotBeNullOrWhiteSpace(item.Title);
            item.Info.Should().NotBeNullOrWhiteSpace(item.Title);
        }
    }

    [Fact]
    public void Offer_card_joins_session_types_and_packages()
    {
        var offer = AdminMenu.Groups.SelectMany(g => g.Items).Single(i => i.Title == "Oferta i ceny");
        offer.Tabs!.Select(t => t.Href).Should().Equal("admin/session-types", "admin/package-offers");
        AdminMenu.Find("admin/package-offers")!.Value.Item.Should().Be(offer);
        AdminMenu.Find("admin/session-types/5")!.Value.Item.Should().Be(offer);
        AdminMenu.Groups.SelectMany(g => g.Items).Should().NotContain(i => i.Title == "Rodzaje treningów" || i.Title == "Pakiety treningów");
    }

    [Fact]
    public void Offer_card_opens_the_first_page_the_person_may_use()
    {
        var offer = AdminMenu.Groups.SelectMany(g => g.Items).Single(i => i.Title == "Oferta i ceny");
        var admin = new AdminAccess { IsAdmin = true };
        admin.Sees(offer).Should().BeTrue();
        admin.Link(offer).Should().Be("/admin/session-types");

        // Asystent z prawem do pakietów (rodzaje treningów są tylko dla administratora).
        var assistant = new AdminAccess { Granted = [Permissions.ManagePackages] };
        assistant.Sees(offer).Should().BeTrue();
        assistant.Link(offer).Should().Be("/admin/package-offers");

        new AdminAccess().Sees(offer).Should().BeFalse();
    }
}
