using FluentAssertions;
using PTScheduler.Portal.Services.Studio;
using Xunit;

namespace PTScheduler.Tests;

/// <summary>Reżyseria reklam: koncepcje, wybór reżysera i ocena krytyka.</summary>
public class AdStoryTests
{
    [Fact]
    public void Concepts_are_parsed_and_empty_ones_dropped()
    {
        var c = AdStory.ParseConcepts("""
            ```json
            {"concepts":[{"format":"POV","hook":"Klient odwołuje o 6:55","story":"Trener stoi pod siłownią. Hantelek proponuje wolny termin innemu.","feature":"lista rezerwowa","emotion":"ulga"},
                         {"format":"Mit","hook":"","story":"bez haka"}]}
            ```
            """);
        c.Should().ContainSingle();
        c[0].Hook.Should().Be("Klient odwołuje o 6:55");
    }

    [Theory]
    [InlineData("""{"pick":2,"why":"najmocniejszy hak","notes":"skróć scenę 3"}""", 4, 2)]
    [InlineData("""{"pick":9}""", 4, 0)]
    [InlineData("nie JSON", 3, 0)]
    public void Pick_falls_back_to_first_concept(string json, int count, int expected) =>
        AdStory.ParsePick(json, count).Index.Should().Be(expected);

    [Fact]
    public void Critique_triggers_revision_only_below_threshold_with_fixes()
    {
        var weak = AdStory.ParseCritique("""{"scores":{"hak":6,"historia":8,"produkt":9,"obraz":8,"polszczyzna":7.6,"wezwanie":9},"fixes":["Scena 0: zacznij od SMS-a"]}""");
        weak.Min.Should().Be(6);
        weak.Scores["polszczyzna"].Should().Be(8);
        AdStory.NeedsRevision(weak).Should().BeTrue();

        var good = AdStory.ParseCritique("""{"scores":{"hak":9,"historia":8,"produkt":9,"obraz":8,"polszczyzna":9,"wezwanie":8},"fixes":["drobiazg"]}""");
        AdStory.NeedsRevision(good).Should().BeFalse();
        AdStory.NeedsRevision(AdStory.ParseCritique("""{"scores":{"hak":3},"fixes":[]}""")).Should().BeFalse();
    }

    [Fact]
    public void Concept_goes_into_writer_prompt()
    {
        var p = AdStory.ForPrompt(new AdStory.Concept("POV", "Klient odwołuje o 6:55", "…", "lista rezerwowa", "ulga"), "skróć scenę 3");
        p.Should().Contain("hak (pierwsze słowa lektora): Klient odwołuje o 6:55").And.Contain("wskazówki reżysera: skróć scenę 3");
        AdStory.Formats.Should().Contain("POV").And.Contain("Dzień trenera");
    }

    [Fact]
    public void Intro_series_has_distinct_variants_with_the_greeting()
    {
        AdStory.IntroSeries.Select(v => v.Key).Should().OnlyHaveUniqueItems();
        AdStory.IntroSeries.Should().HaveCountGreaterThanOrEqualTo(3);
        foreach (var v in AdStory.IntroSeries)
        {
            var brief = AdStory.IntroBrief(v);
            AdStory.IsIntro(brief).Should().BeTrue();
            brief.Should().Contain("Cześć! Jestem Hantly — aplikacja dla trenerów personalnych").And.Contain(v.Focus);
            ("intro:" + v.Key).Length.Should().BeLessThanOrEqualTo(40);
        }
        AdStory.IsIntro("Pokaż zapisy online").Should().BeFalse();
        AdStory.Formats.Should().Contain("Przedstawienie");
    }
}
