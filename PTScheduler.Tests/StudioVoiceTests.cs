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

    [Fact]
    public void Expressive_models_are_v3_and_v4()
    {
        StudioMedia.Expressive(new StudioMedia.Voice { Provider = "ElevenLabs", Model = "eleven_v4_turbo" }).Should().BeTrue();
        StudioMedia.Expressive(new StudioMedia.Voice { Provider = "ElevenLabs", Model = "eleven_multilingual_v2" }).Should().BeFalse();
        StudioMedia.Expressive(new StudioMedia.Voice { Provider = "Azure", Model = "eleven_v4" }).Should().BeFalse();
        StudioMedia.ElevenModels[0].Id.Should().Be("eleven_v4");
    }
}
