using FluentAssertions;
using PTScheduler.Portal.Entities;
using PTScheduler.Portal.Services.Studio;
using Xunit;

namespace PTScheduler.Tests;

/// <summary>Podobne scenariusze: porównanie całego tekstu lektora, propozycja usunięcia i „Zostaw oba”.</summary>
public class StudioSimilarTests
{
    private static AdRules.FilmSummary S(int id, string title, string body, string shape = "hook>screen>cta") =>
        new(id, title, body.Split('.')[0], shape, "", body);

    private static StudioSimilar.Film F(int id, StudioVideoStatus status, int day = 1) =>
        new(id, $"Film {id}", status, new DateTime(2026, 12, day, 10, 0, 0, DateTimeKind.Utc));

    private const string Payments = "Znowu ktoś nie zapłacił za trening. Gonisz przelewy w wiadomościach. W Hantly klient płaci od razu kartą albo BLIK-iem, a pakiet sam odlicza wejścia.";
    private const string PaymentsAgain = "Ktoś znowu nie zapłacił za trening? Zamiast gonić przelewy w wiadomościach, w Hantly klient płaci kartą albo BLIK-iem, a pakiet sam odlicza wejścia.";
    private const string Plans = "Twoje plany treningowe giną w PDF-ach. Klient widzi ćwiczenia w telefonie, z filmikami i ciężarami, a Ty zmieniasz plan jednym ruchem.";

    [Fact]
    public void SameStoryInOtherWordsIsSimilar_DifferentTopicIsNot()
    {
        var a = S(1, "Koniec gonienia za przelewami", Payments);
        var b = S(2, "Płatności bez gonienia", PaymentsAgain);
        var c = S(3, "Plany w telefonie klienta", Plans, "hook>benefits>screen>cta");
        AdRules.Similarity(a, b).Should().BeGreaterThanOrEqualTo(AdRules.SimilarThreshold);
        AdRules.Similarity(a, c).Should().BeLessThan(AdRules.SimilarThreshold);
    }

    [Fact]
    public void ShapeSimilarityCountsCommonOrder()
    {
        AdRules.ShapeSimilarity("hook>screen>cta", "hook>screen>cta").Should().Be(1);
        AdRules.ShapeSimilarity("hook>screen>cta", "hook>mascot>screen>cta").Should().Be(0.75);
        AdRules.ShapeSimilarity("", "hook").Should().Be(0);
    }

    [Theory]
    [InlineData(StudioVideoStatus.Published, StudioVideoStatus.ScriptReview, 2)]
    [InlineData(StudioVideoStatus.ScriptReview, StudioVideoStatus.ReadyToPublish, 1)]
    [InlineData(StudioVideoStatus.VideoReview, StudioVideoStatus.Failed, 2)]
    public void SuggestsDeletingTheLessAdvancedFilm(StudioVideoStatus a, StudioVideoStatus b, int expected) =>
        StudioSimilar.Suggest(F(1, a), F(2, b)).Should().Be(expected);

    [Fact]
    public void OnTieSuggestsTheNewerOne() =>
        StudioSimilar.Suggest(F(1, StudioVideoStatus.ScriptReview, day: 5), F(2, StudioVideoStatus.ScriptReview, day: 3)).Should().Be(1);

    [Theory]
    [InlineData(StudioVideoStatus.Published, StudioVideoStatus.Published)]
    [InlineData(StudioVideoStatus.ReadyToPublish, StudioVideoStatus.Rendering)]
    public void NeverSuggestsPublishedOrWorkingFilm(StudioVideoStatus a, StudioVideoStatus b) =>
        StudioSimilar.Suggest(F(1, a), F(2, b)).Should().BeNull();

    [Fact]
    public void FindListsSimilarPairsAndSkipsKeptOnes()
    {
        var films = new List<(StudioSimilar.Film, AdRules.FilmSummary)>
        {
            (F(1, StudioVideoStatus.Published), S(1, "Koniec gonienia za przelewami", Payments)),
            (F(2, StudioVideoStatus.ScriptReview), S(2, "Płatności bez gonienia", PaymentsAgain)),
            (F(3, StudioVideoStatus.ScriptReview), S(3, "Plany w telefonie klienta", Plans, "hook>benefits>screen>cta")),
        };
        var pairs = StudioSimilar.Find(films, new HashSet<string>());
        pairs.Should().ContainSingle();
        pairs[0].Key.Should().Be("1-2");
        pairs[0].ToDelete!.Id.Should().Be(2);
        pairs[0].ToKeep!.Id.Should().Be(1);

        StudioSimilar.Find(films, new HashSet<string> { StudioSimilar.PairKey(2, 1) }).Should().BeEmpty();
    }
}
