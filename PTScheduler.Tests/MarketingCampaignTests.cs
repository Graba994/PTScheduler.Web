using FluentAssertions;
using PTScheduler.Portal.Entities;
using PTScheduler.Portal.Services.Social;
using Xunit;

namespace PTScheduler.Tests;

/// <summary>Kampanie z kreatora (walidacja, limity znaków, paczki) i grupy (zasady, dni autopromocji).</summary>
public class MarketingCampaignTests
{
    private static AdCampaign Valid() => new()
    {
        Name = "Odliczanie", Goal = "lista", Platforms = "meta,google", DailyBudget = 30, Days = 21,
        Headline = "Startujemy już niedługo", Body = "Grafik, płatności i przypomnienia w jednej aplikacji.", Visual = "grafika", ImageId = 1
    };

    [Fact]
    public void Templates_start_as_drafts_with_their_platforms_and_budget()
    {
        foreach (var t in CampaignService.Templates)
        {
            var c = CampaignService.FromTemplate(t.Key);
            c.Status.Should().Be(AdCampaignStatus.Draft);
            CampaignService.PlatformKeys(c).Should().NotBeEmpty();
            c.Headline.Length.Should().BeLessThanOrEqualTo(40, t.Name);
            CampaignService.GoalOf(c.Goal).Key.Should().Be(t.Goal);
            t.Variants.Should().HaveCount(3);
        }
    }

    [Fact]
    public void Template_copy_is_gender_neutral()
    {
        var all = string.Join(" ", CampaignService.Templates.SelectMany(t => t.Variants.SelectMany(v => new[] { v.Headline, v.Body })));
        all.Should().NotContainAny("(a)", "obaj", "łeś", "łaś", "Pan ", "Pani ");
    }

    [Fact]
    public void Valid_campaign_passes()
    {
        CampaignService.Validate(Valid()).Should().BeNull();
    }

    [Theory]
    [InlineData(2, 10)]
    [InlineData(600, 10)]
    [InlineData(30, 0)]
    [InlineData(30, 31)]
    public void Budget_and_days_have_limits(int daily, int days)
    {
        var c = Valid();
        (c.DailyBudget, c.Days) = (daily, days);
        CampaignService.Validate(c).Should().NotBeNull();
    }

    [Fact]
    public void Campaign_over_monthly_room_is_refused()
    {
        CampaignService.Validate(Valid(), room: 300).Should().Contain("limit miesięczny");
        CampaignService.Validate(Valid(), room: 630).Should().BeNull();
    }

    [Fact]
    public void Needs_a_visual_platform_and_text()
    {
        var c = Valid(); c.ImageId = null;
        CampaignService.Validate(c).Should().NotBeNull();
        c = Valid(); c.Platforms = "nieznana";
        CampaignService.Validate(c).Should().NotBeNull();
        c = Valid(); c.Body = " ";
        CampaignService.Validate(c).Should().NotBeNull();
    }

    [Fact]
    public void Clip_does_not_cut_words()
    {
        CampaignService.Clip("Grafik, płatności i przypomnienia trenera", 30).Should().Be("Grafik, płatności i");
        CampaignService.Clip("Krótko", 30).Should().Be("Krótko");
    }

    [Theory]
    [InlineData("google", "do 30 znaków")]
    [InlineData("tiktok", "do 100 znaków")]
    [InlineData("linkedin", "do 70 znaków")]
    [InlineData("pinterest", "do 500 znaków")]
    public void Package_texts_respect_platform_limits(string platform, string marker)
    {
        var text = CampaignService.Texts(Valid(), platform, "https://hantly.pl/go/abc123");
        text.Should().Contain(marker).And.Contain("https://hantly.pl/go/abc123");
        if (platform == "google")
            foreach (var line in text.Split('\n').SkipWhile(l => !l.StartsWith("Nagłówki")).Skip(1).TakeWhile(l => l.Trim().Length > 0))
                line.Trim().Length.Should().BeLessThanOrEqualTo(30);
    }

    [Fact]
    public void Ai_variants_are_parsed_and_clipped()
    {
        var v = CampaignService.ParseVariants("1. Nagłówek pierwszy | Tekst pierwszej reklamy dla trenera\n- Drugi | Drugi tekst reklamy\nbez separatora");
        v.Should().HaveCount(2);
        v[0].Headline.Should().Be("Nagłówek pierwszy");
        CampaignService.ParseVariants(new string('a', 60) + " | " + new string('b', 200))[0].Headline.Length.Should().BeLessThanOrEqualTo(40);
    }

    [Fact]
    public void Display_state_shows_package_when_nothing_went_through_api()
    {
        var c = Valid(); c.Status = AdCampaignStatus.Paused;
        CampaignService.Display(c, null).Label.Should().Be("Paczka do wgrania");
        CampaignService.Display(c, new AdPromotion()).Label.Should().Be("Wstrzymana");
    }

    [Fact]
    public void Group_promo_days_follow_polish_week()
    {
        var g = new CommunityGroup { Name = "Trenerzy", Rule = GroupRule.Days, PromoDays = "4" };
        GroupService.CanPostOn(g, new DateTime(2026, 12, 10)).Should().BeTrue();   // czwartek
        GroupService.CanPostOn(g, new DateTime(2026, 12, 11)).Should().BeFalse();
        GroupService.When(g).Should().Be("czwartki");
        g.PromoDays = "7";
        GroupService.CanPostOn(g, new DateTime(2026, 12, 13)).Should().BeTrue();   // niedziela
        GroupService.CanPostOn(new CommunityGroup { Rule = GroupRule.Banned }, DateTime.Now).Should().BeFalse();
    }

    [Fact]
    public void Group_validation_needs_https_link_and_days()
    {
        GroupService.Validate(new CommunityGroup { Name = "X", Url = "http://facebook.com/groups/x" }).Should().NotBeNull();
        GroupService.Validate(new CommunityGroup { Name = "X", Rule = GroupRule.Days }).Should().NotBeNull();
        GroupService.Validate(new CommunityGroup { Name = "X", Url = "https://www.facebook.com/groups/x", Rule = GroupRule.Allowed }).Should().BeNull();
    }

    [Fact]
    public void Group_fallback_posts_mention_the_app_without_gendered_forms()
    {
        foreach (var t in GroupService.Tones)
        {
            var text = GroupService.Fallback(t.Key, "");
            text.Should().Contain("Hantly");
            text.Should().NotContainAny("łeś", "łaś", "(a)");
        }
    }
}

/// <summary>Monitor AI: awaria nie może być cicha.</summary>
public class AiHealthTests
{
    private static readonly DateTime Now = new(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);
    private static PTScheduler.Portal.Services.AiHealthService.Call Ok() => new(true, null, Now);
    private static PTScheduler.Portal.Services.AiHealthService.Call Fail(string e = "HTTP 401: Invalid key") => new(false, e, Now);

    [Fact]
    public void Switched_off_is_not_an_outage()
    {
        var h = PTScheduler.Portal.Services.AiHealthService.Evaluate(true, null, [], null);
        h.State.Should().Be(PTScheduler.Portal.Services.AiHealthState.Off);
        h.IsOutage.Should().BeFalse();
    }

    [Fact]
    public void Missing_key_or_budget_is_an_outage_with_reason()
    {
        var h = PTScheduler.Portal.Services.AiHealthService.Evaluate(false, "Brak klucza OpenRouter.", [], null);
        h.IsOutage.Should().BeTrue();
        h.Reason.Should().Be("Brak klucza OpenRouter.");
    }

    [Fact]
    public void Last_calls_failing_is_an_outage_with_provider_error()
    {
        var h = PTScheduler.Portal.Services.AiHealthService.Evaluate(false, null, [Fail(), Fail(), Ok()], Now.AddHours(-2));
        h.State.Should().Be(PTScheduler.Portal.Services.AiHealthState.Failing);
        h.Reason.Should().Contain("401");
    }

    [Fact]
    public void Single_error_after_success_is_fine_and_many_errors_degrade()
    {
        PTScheduler.Portal.Services.AiHealthService.Evaluate(false, null, [Fail(), Ok(), Ok()], Now).State
            .Should().Be(PTScheduler.Portal.Services.AiHealthState.Ok);
        PTScheduler.Portal.Services.AiHealthService.Evaluate(false, null, [Ok(), Fail(), Fail(), Ok()], Now).State
            .Should().Be(PTScheduler.Portal.Services.AiHealthState.Degraded);
        PTScheduler.Portal.Services.AiHealthService.Evaluate(false, null, [], null).State
            .Should().Be(PTScheduler.Portal.Services.AiHealthState.Ok);
    }
}
