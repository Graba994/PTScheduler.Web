using System.Text.Json.Nodes;
using FluentAssertions;
using PTScheduler.Portal.Services.Studio;
using Xunit;

namespace PTScheduler.Tests;

/// <summary>Nowe ujęcia reklam: ilustracja AI (ad-scene), typografia (ad-kinetic), powiadomienia (ad-notify).</summary>
public class StudioShotsTests
{
    private static AdRules.Draft Draft(params JsonObject[] stories) => new()
    {
        Scenes = stories.Select(s => new AdRules.DraftScene { Text = "Lektor mówi coś konkretnego.", Headline = "Nagłówek", Story = s }).ToList(),
    };

    private static JsonObject Scene(string art, bool mascot = false) =>
        new() { ["template"] = "ad-scene", ["art"] = art, ["headline"] = "Pusta sala", ["hantelek"] = mascot };

    [Fact]
    public void Art_file_name_depends_on_description_and_mascot()
    {
        var a = StudioArt.FileFor(1, Scene("A tired trainer in an empty gym at night"))!;
        a.Should().MatchRegex("^art-1-[a-f0-9]{10}\\.png$");
        StudioArt.IsArtFile(a).Should().BeTrue();
        StudioArt.FileFor(1, Scene("A tired trainer in an empty gym at night")).Should().Be(a);
        StudioArt.FileFor(1, Scene("A tired trainer in an empty gym at night", mascot: true)).Should().NotBe(a);
        StudioArt.FileFor(1, Scene("short")).Should().BeNull();
        StudioArt.FileFor(1, new JsonObject { ["template"] = "ad-mascot", ["art"] = "A tired trainer in an empty gym" }).Should().BeNull();
        StudioArt.IsArtFile("../secret.png").Should().BeFalse();
    }

    [Fact]
    public void Art_prompt_forbids_text_and_uses_mascot_reference_only_when_asked()
    {
        StudioArt.Prompt("trainer at night", mascot: false).Should().Contain("Do not add any text").And.NotContain("attached image");
        StudioArt.Prompt("Hantelek lifts a barbell", mascot: true).Should().Contain("attached image is Hantelek");
    }

    [Fact]
    public void Too_many_art_scenes_become_typography()
    {
        var d = Draft(Scene("Trainer one in a gym at dawn"), Scene("Trainer two in a park"), Scene("Trainer three at home desk"), Scene("Trainer four in a car"));
        AdRules.SanitizeNewShots(d);
        d.Scenes.Count(s => AdRules.Template(s.Story) == "ad-scene").Should().Be(AdRules.MaxArtScenes);
        AdRules.Template(d.Scenes[3].Story).Should().Be("ad-kinetic");
    }

    [Fact]
    public void Kinetic_and_notify_are_cleaned()
    {
        var d = Draft(
            new JsonObject { ["template"] = "ad-kinetic", ["lines"] = new JsonArray("Klient *odwołuje*", "", "o 6:55.", "Znowu.", "piąta za dużo") },
            new JsonObject { ["template"] = "ad-notify", ["time"] = "25:99", ["notes"] = new JsonArray(
                new JsonObject { ["title"] = "Nowa rezerwacja", ["text"] = "Ola: czwartek 18:00" },
                new JsonObject { ["text"] = "Marek opłacił pakiet" }, new JsonObject { ["text"] = "trzecie" }, new JsonObject { ["text"] = "czwarte" }) },
            new JsonObject { ["template"] = "ad-notify", ["notes"] = new JsonArray() });
        AdRules.SanitizeNewShots(d);
        (d.Scenes[0].Story["lines"] as JsonArray)!.Should().HaveCount(4);
        var notes = (d.Scenes[1].Story["notes"] as JsonArray)!;
        notes.Should().HaveCount(3);
        AdRules.Str(notes[1]!["title"]).Should().Be("Hantly");
        AdRules.Str(notes[0]!["ago"]).Should().Be("teraz");
        AdRules.Str(d.Scenes[1].Story["time"]).Should().Be("21:47");
        AdRules.Template(d.Scenes[2].Story).Should().Be("ad-mascot");
    }

    [Fact]
    public void New_shots_survive_sanitize_and_editor_cannot_touch_art()
    {
        var d = AdRules.Sanitize(Draft(Scene("A tired trainer in an empty gym at night"), new JsonObject { ["template"] = "ad-cta" }), [], "hantly.pl");
        AdRules.Template(d.Scenes[0].Story).Should().Be("ad-scene");
        var merged = AdRules.MergeTexts(d.Scenes[0].Story, new JsonObject { ["art"] = "Zmieniony opis", ["headline"] = "Pusta *sala*" });
        AdRules.Str(merged["art"]).Should().Be("A tired trainer in an empty gym at night");
        AdRules.Str(merged["headline"]).Should().Be("Pusta *sala*");
    }

    [Fact]
    public void Renderer_knows_every_template_from_the_catalog()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "studio", "src", "ad", "AdShort.tsx"))) dir = dir.Parent;
        var tsx = File.ReadAllText(Path.Combine(dir!.FullName, "studio", "src", "ad", "AdShort.tsx"));
        foreach (var t in AdRules.Templates) tsx.Should().Contain($"\"{t}\":", t);
        AdRules.Catalog.Should().Contain("\"ad-scene\"").And.Contain("\"ad-kinetic\"").And.Contain("\"ad-notify\"");
    }
}
