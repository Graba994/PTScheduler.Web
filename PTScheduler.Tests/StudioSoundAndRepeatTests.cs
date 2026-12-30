using System.Text.Json.Nodes;
using FluentAssertions;
using PTScheduler.Portal.Services.Studio;
using Xunit;

namespace PTScheduler.Tests;

/// <summary>Scenarzysta: dźwięki tylko z gotowej biblioteki (z tagami) i bez powtarzania zrobionych filmów.</summary>
public class StudioSoundAndRepeatTests
{
    private static AdRules.Draft Draft(string title, string hook, string? music = null, JsonArray? sfx = null, params string[] templates)
    {
        var tpls = templates.Length > 0 ? templates : ["ad-hook", "ad-screen", "ad-cta"];
        return new AdRules.Draft
        {
            Title = title, Music = music,
            Scenes = tpls.Select((t, i) => new AdRules.DraftScene
            {
                Text = i == 0 ? hook : "tekst", Story = i == 1 && sfx is not null ? new JsonObject { ["template"] = t, ["sfx"] = sfx } : new JsonObject { ["template"] = t },
            }).ToList(),
        };
    }

    [Fact]
    public void Library_EverySoundHasTags_AndPromptListsOnlyAvailable()
    {
        StudioMedia.Library.Should().OnlyContain(s => s.Tags.Length >= 2);
        var prompt = StudioMedia.ForPrompt(new HashSet<string> { "tap", "music-lofi" });
        prompt.Should().Contain("tap:").And.Contain("music-lofi").And.NotContain("cash").And.NotContain("music-hype");
        StudioMedia.ForPrompt(new HashSet<string>()).Should().Contain("pusta");
    }

    [Fact]
    public void Sanitize_KeepsOnlyLibrarySounds_MaxTwoPerScene()
    {
        var sfx = new JsonArray(
            new JsonObject { ["key"] = "cash", ["at"] = 0.6 },
            new JsonObject { ["key"] = "laser-z-kosmosu", ["at"] = 0.2 },  // nie ma w bibliotece
            new JsonObject { ["key"] = "success", ["at"] = 5 },            // poza zakresem → 0.95
            new JsonObject { ["key"] = "tap", ["at"] = 0.1 });             // trzeci — ponad limit
        var d = Draft("Płatności", "Gonisz przelewy?", "music-hype", sfx);
        var available = new HashSet<string> { "cash", "success", "tap", "music-hype" };

        AdRules.SanitizeSound(d, available);

        d.Music.Should().Be("music-hype");
        var kept = (JsonArray)d.Scenes[1].Story["sfx"]!;
        kept.Select(x => x!["key"]!.GetValue<string>()).Should().Equal("cash", "success");
        kept[1]!["at"]!.GetValue<double>().Should().Be(0.95);

        var d2 = Draft("X", "Y", "music-nie-ma", new JsonArray(new JsonObject { ["key"] = "cash" }));
        AdRules.SanitizeSound(d2, new HashSet<string> { "tap" });
        d2.Music.Should().BeNull("muzyki spoza biblioteki nie generujemy");
        d2.Scenes[1].Story.ContainsKey("sfx").Should().BeFalse();
    }

    [Fact]
    public void MergeTexts_EditorCannotChangeSounds()
    {
        var original = new JsonObject { ["template"] = "ad-screen", ["caption"] = "Stary", ["sfx"] = new JsonArray(new JsonObject { ["key"] = "cash", ["at"] = 0.5 }) };
        var edited = new JsonObject { ["template"] = "ad-screen", ["caption"] = "Nowy", ["sfx"] = new JsonArray(new JsonObject { ["key"] = "impact", ["at"] = 0.1 }) };
        var merged = AdRules.MergeTexts(original, edited);
        merged["caption"]!.GetValue<string>().Should().Be("Nowy");
        merged["sfx"]![0]!["key"]!.GetValue<string>().Should().Be("cash");
    }

    [Fact]
    public void Similarity_FlagsRepeats_ButNotDifferentTopics()
    {
        var existing = new List<AdRules.FilmSummary>
        {
            new(7, "Koniec gonienia za przelewami 💸", "Znowu ktoś nie zapłacił za trening?", "hook>mascot>screen>screen>assistant>cta", "płatności"),
            new(8, "Grafik, który układa się sam 📅", "Przekładasz treningi w 20 wiadomościach?", "hook>screen>compare>cta", "grafik"),
        };
        var repeat = AdRules.Summary(Draft("Koniec z gonieniem przelewów 💸", "Klient znowu nie zapłacił za trening?", null, null,
            "ad-hook", "ad-mascot", "ad-screen", "ad-screen", "ad-assistant", "ad-cta"));
        var fresh = AdRules.Summary(Draft("Plany treningowe w telefonie klienta 📱", "Twoje plany giną w PDF-ach?", null, null,
            "ad-hook", "ad-benefits", "ad-screen", "ad-cta"));

        AdRules.MostSimilar(repeat, existing)!.Value.Film.Id.Should().Be(7);
        AdRules.MostSimilar(repeat, existing)!.Value.Score.Should().BeGreaterThanOrEqualTo(AdRules.SimilarThreshold);
        AdRules.MostSimilar(fresh, existing)!.Value.Score.Should().BeLessThan(AdRules.SimilarThreshold);
        AdRules.MostSimilar(fresh, []).Should().BeNull();
    }

    [Fact]
    public void ExistingForPrompt_IsCompact()
    {
        var films = Enumerable.Range(1, 30).Select(i => new AdRules.FilmSummary(i, $"Film numer {i} o czymś bardzo ważnym dla trenerów", new string('h', 200), "hook>screen>cta")).ToList();
        var text = AdRules.ExistingForPrompt(films);
        text.Split('\n').Should().HaveCount(31);
        text.Length.Should().BeLessThan(5500, "lista ma być tania w tokenach");
        AdRules.ExistingForPrompt([]).Should().BeEmpty();
    }
}
