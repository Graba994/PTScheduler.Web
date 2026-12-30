using FluentAssertions;
using PTScheduler.Portal.Services.Studio;
using Xunit;

namespace PTScheduler.Tests;

/// <summary>Głos w Studiu: słownik wymowy (AI = ej-aj) i tagi emocji ElevenLabs v3/v4.</summary>
public class StudioVoiceTests
{
    [Fact]
    public void Default_dictionary_reads_AI_as_ej_aj_but_keeps_captions()
    {
        var rules = Pronunciation.Parse(null);
        Pronunciation.Apply("Asystent AI podpowie, a ty decydujesz.", rules).Should().Be("Asystent ej-aj podpowie, a ty decydujesz.");
        Pronunciation.Display(rules).Should().ContainKey("ej-aj").WhoseValue.Should().Be("AI");
    }

    [Fact]
    public void Only_whole_words_with_matching_case_are_replaced()
    {
        var rules = Pronunciation.Parse("AI = ej-aj\nSMS → es-em-es\n# komentarz\nzłe linie bez znaku");
        rules.Should().HaveCount(2);
        Pronunciation.Apply("RAIL, ai, AI. SMS-y i SMS!", rules).Should().Be("RAIL, ai, ej-aj. es-em-es-y i es-em-es!");
        Pronunciation.Apply("[excited] AI", rules).Should().Be("[excited] ej-aj");
    }

    [Fact]
    public void Multi_word_pronunciation_stays_spoken_in_captions()
    {
        var rules = Pronunciation.Parse("KSeF = ka sef");
        Pronunciation.Display(rules).Should().BeEmpty();
    }

    [Fact]
    public void Audio_tags_are_filtered_and_limited()
    {
        AudioTags.Clean("[Excited] Mam to! [dramatic roar] [whispers] Serio. [laughs] Hej.", expressive: true)
            .Should().Be("[excited] Mam to! [whispers] Serio. Hej.");
        AudioTags.Clean("[excited] Mam to!", expressive: false).Should().Be("Mam to!");
    }

    /// <summary>Znacznik jest dla syntezatora: widz nie może przeczytać „confident”, a lektor nie może go powiedzieć.</summary>
    [Theory]
    [InlineData("[confident] Masz pusty termin?", "Masz pusty termin?")]
    [InlineData("Confident: masz pusty termin?", "Masz pusty termin?")]
    [InlineData("(Confident, warmly) – Masz pusty termin?", "Masz pusty termin?")]
    [InlineData("Masz pusty termin, *playful* w środę?", "Masz pusty termin, w środę?")]
    [InlineData("Masz [short pause] pusty termin confident.", "Masz pusty termin.")]
    [InlineData("Spokojnie, *Hantly* pilnuje [grafiku].", "Spokojnie, *Hantly* pilnuje [grafiku].")]
    [InlineData("Zobacz #happy i calm-studio.pl", "Zobacz #happy i calm-studio.pl")]
    public void Written_text_has_no_tags(string raw, string clean) => AudioTags.Strip(raw).Should().Be(clean);

    [Fact]
    public void Post_description_keeps_its_lines() =>
        AudioTags.Strip("Pierwsza linia.\n\n[warmly] Druga linia.\n#shorts").Should().Be("Pierwsza linia.\n\nDruga linia.\n#shorts");

    [Theory]
    [InlineData("(confident) Masz termin?", "[confident] Masz termin?")]
    [InlineData("Confident: Masz termin?", "[confident] Masz termin?")]
    [InlineData("[confident, playful] Masz termin?", "[confident] [playful] Masz termin?")]
    [InlineData("(z uśmiechem) Masz termin?", "Masz termin?")]
    [InlineData("[excited] Masz termin?", "[excited] Masz termin?")]
    public void Badly_written_tag_is_repaired_before_recording(string speech, string expected) =>
        AudioTags.Repair(speech, true, "Masz termin?").Should().Be(expected);

    [Fact]
    public void Old_scene_with_a_tag_read_aloud_gets_a_new_recording()
    {
        StudioVideos.ReadsTagAloud(new() { Text = "Masz termin?", SpeechText = "(confident) Masz termin?" }).Should().BeTrue();
        StudioVideos.ReadsTagAloud(new() { Text = "Masz termin?", SpeechText = "[confident] Masz termin?" }).Should().BeFalse();
        StudioVideos.ReadsTagAloud(new() { Text = "Masz 2 terminy?", SpeechText = "Masz dwa terminy?" }).Should().BeFalse();
    }

    [Fact]
    public void Panel_names_emotions_in_Polish()
    {
        AudioTags.Tones("[confident] Masz termin? [laughs softly] No to hop.").Should().Equal("pewnie", "z cichym śmiechem");
        AudioTags.InPolish("Start [excited], koniec warmly.").Should().Be("Start z ekscytacją, koniec ciepło.");
        AudioTags.Allowed.Should().OnlyContain(t => AudioTags.InPolish(t) != t, "każdy znacznik ma polską nazwę");
        PolishText.ForeignWords(string.Join(" ", AudioTags.Allowed)).Should().HaveCount(AudioTags.Allowed.Count);
    }

    [Fact]
    public void Foreign_words_are_found_in_everything_the_viewer_sees()
    {
        var d = new AdRules.Draft
        {
            Title = "Grafik bez telefonu", Description = "Zobacz demo online. hantly.pl/start #free",
            Scenes =
            [
                new() { Kind = "hook", Headline = "Start", Text = "Klient pisze o 23:07.", Story = AdRules.StoryOf(System.Text.Json.Nodes.JsonNode.Parse("""{"template":"ad-scene","art":"A confident trainer in the gym","headline":"Manage *swój* grafik"}""")) },
                new() { Kind = "fact", Headline = "Grafik", Text = "Your klienci rezerwują.", Story = AdRules.StoryOf(System.Text.Json.Nodes.JsonNode.Parse("""{"template":"ad-benefits","mood":"happy","items":["Booking w telefonie"]}""")) },
            ],
        };
        AdRules.ForeignWords(d).Should().Equal("scena 0: manage", "scena 1: your, booking");
        PolishText.ForeignWords("Trener ma coaching online, push i demo. Klienci to widzą, a my nie.").Should().BeEmpty();
    }

    [Fact]
    public void Expressive_models_are_v3_and_v4()
    {
        StudioMedia.Expressive(new StudioMedia.Voice { Provider = "ElevenLabs", Model = "eleven_v4_turbo" }).Should().BeTrue();
        StudioMedia.Expressive(new StudioMedia.Voice { Provider = "ElevenLabs", Model = "eleven_multilingual_v2" }).Should().BeFalse();
        StudioMedia.Expressive(new StudioMedia.Voice { Provider = "Azure", Model = "eleven_v4" }).Should().BeFalse();
        StudioMedia.ElevenModels[0].Id.Should().Be("eleven_v4");
    }
}
