using System.Text.Json.Nodes;
using FluentAssertions;
using PTScheduler.Portal.Services.Studio;

namespace PTScheduler.Tests;

/// <summary>Ujęcie ad-rebrand (zmiana brandingu): tylko poprawne kolory, 2–4 motywy, gotowa paleta, gdy AI nic sensownego nie poda.</summary>
public class StudioRebrandTests
{
    [Fact]
    public void Rebrand_is_a_known_template()
    {
        AdRules.Templates.Should().Contain("ad-rebrand");
        AdRules.Catalog.Should().Contain("\"ad-rebrand\"");
    }

    [Fact]
    public void Bad_colors_and_duplicates_drop_out_and_names_are_cut()
    {
        var story = (JsonObject)JsonNode.Parse("""
            {"template":"ad-rebrand","title":"Twoja marka","themes":[
              {"name":"Studio Forma","color":"#7c3aed"},
              {"name":"Zły kolor","color":"red"},
              {"name":"Duplikat","color":"#7C3AED"},
              {"name":"Bardzo długa nazwa studia treningowego","color":"#0EA5E9"},
              {"name":"","color":"#F97316"}]}
            """)!;
        AdRules.SanitizeRebrand(story);
        var themes = story["themes"]!.AsArray();
        themes.Should().HaveCount(2);
        themes[0]!["color"]!.GetValue<string>().Should().Be("#7C3AED");
        themes[1]!["name"]!.GetValue<string>().Length.Should().BeLessThanOrEqualTo(18);
    }

    [Fact]
    public void Too_few_themes_get_the_default_palette()
    {
        var story = (JsonObject)JsonNode.Parse("""{"template":"ad-rebrand","themes":[{"name":"Jedno","color":"#123456"}]}""")!;
        AdRules.SanitizeRebrand(story);
        story["themes"]!.AsArray().Should().HaveCount(3);
    }

    [Fact]
    public void Sanitize_keeps_rebrand_scene_and_cleans_it()
    {
        var d = new AdRules.Draft
        {
            Scenes =
            [
                new() { Text = "Twoje kolory.", Story = (JsonObject)JsonNode.Parse("""{"template":"ad-rebrand","themes":[{"name":"A","color":"#111111"},{"name":"B","color":"zielony"}]}""")! },
                new() { Text = "Zacznij.", Story = (JsonObject)JsonNode.Parse("""{"template":"ad-cta","headline":"Start"}""")! },
            ],
        };
        AdRules.Sanitize(d, [], "hantly.pl");
        AdRules.Template(d.Scenes[0].Story).Should().Be("ad-rebrand");
        d.Scenes[0].Story["themes"]!.AsArray().Should().HaveCount(3);
    }
}
