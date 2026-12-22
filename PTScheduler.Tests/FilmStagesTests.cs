using FluentAssertions;
using PTScheduler.Portal.Entities;
using PTScheduler.Portal.Services.Studio;
using Xunit;

namespace PTScheduler.Tests;

/// <summary>Pasek etapów na stronie filmu: scenariusz → głos → obraz → akceptacja → publikacja.</summary>
public class FilmStagesTests
{
    [Theory]
    [InlineData(StudioVideoStatus.Writing, "script")]
    [InlineData(StudioVideoStatus.ScriptReview, "script")]
    [InlineData(StudioVideoStatus.Voicing, "voice")]
    [InlineData(StudioVideoStatus.Rendering, "render")]
    [InlineData(StudioVideoStatus.VideoReview, "video")]
    [InlineData(StudioVideoStatus.ReadyToPublish, "ready")]
    public void EachStatusHasItsStage(StudioVideoStatus status, string stage) =>
        FilmStages.Current(status).Should().Be(stage);

    [Fact]
    public void EarlierStagesAreDoneLaterAreToDo()
    {
        FilmStages.Order.Select(k => FilmStages.State(StudioVideoStatus.VideoReview, k))
            .Should().Equal("done", "done", "done", "current", "todo");
    }

    [Fact]
    public void PublishedFilmHasEveryStageDone() =>
        FilmStages.Order.Select(k => FilmStages.State(StudioVideoStatus.Published, k)).Should().OnlyContain(s => s == "done");

    [Theory]
    [InlineData(StudioVideoStatus.Failed)]
    [InlineData(StudioVideoStatus.Rejected)]
    public void StuckFilmShowsNoProgress(StudioVideoStatus status) =>
        FilmStages.Order.Select(k => FilmStages.State(status, k)).Should().OnlyContain(s => s == "todo");

    [Theory]
    [InlineData("tip-3.png", true)]
    [InlineData("art-2-0123456789.png", true)]
    [InlineData("video.mp4", false)]
    [InlineData("../art-1.png", false)]
    public void PreviewServesOnlyStepShotsAndIllustrations(string file, bool allowed) =>
        (RendererClient.IsTipShot(file) || StudioArt.IsArtFile(file)).Should().Be(allowed);
}
