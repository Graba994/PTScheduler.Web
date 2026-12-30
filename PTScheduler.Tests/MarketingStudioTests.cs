using System.Text.Json;
using System.Text.Json.Nodes;
using PTScheduler.Portal.Entities;
using PTScheduler.Portal.Services;
using PTScheduler.Portal.Services.Studio;
using Xunit;

namespace PTScheduler.Tests;

public class MarketingStudioTests
{
    [Fact]
    public void ReviewMustCoverEverySceneExactlyOnce()
    {
        var review = JsonNode.Parse("""
            {"title":"Plan","description":"Dzień trenera","scenes":[
            {"index":0,"headline":"Grafik","text":"Sprawdź grafik.","story":{}},
            {"index":1,"headline":"Plan","text":"Dodaj plan.","story":{}}]}
            """)!.AsObject();
        AdWriter.ValidateReview(review, 2);
        Assert.Throws<InvalidOperationException>(() => AdWriter.ValidateReview(review, 3));
        review["scenes"]![1]!["index"] = 0;
        Assert.Throws<InvalidOperationException>(() => AdWriter.ValidateReview(review, 2));
    }

    [Fact]
    public void SaveOnlyCompleteUnscheduledDrafts()
    {
        var items = Enumerable.Range(1,14).Select(day => new { day, title = "Grafik", caption = $"Opis {day}", direction = "Pokaż ekran" });
        var pack = CampaignPack.Parse(JsonSerializer.Serialize(new { items }));
        var drafts = CampaignPack.Drafts(pack, new DateOnly(2026,12,31));
        Assert.StartsWith("01.01.2027", drafts[1].Title);
        Assert.Equal(5, drafts.Count(p => p.Kind == InstagramPostKind.Reel));
        Assert.Equal(5, drafts.Count(p => p.Kind == InstagramPostKind.Story));
        Assert.Equal(3, drafts.Count(p => p.Kind == InstagramPostKind.Image));
        Assert.Single(drafts.Where(p => p.Kind == InstagramPostKind.Carousel));
        Assert.All(drafts, p => {
            Assert.Null(p.ScheduledAt);
            Assert.Equal(InstagramPostStatus.Draft, p.Status);
        });
        pack[0].Caption = pack[1].Caption;
        Assert.Throws<InvalidOperationException>(() => CampaignPack.Drafts(pack, new DateOnly(2026,12,31)));
        Assert.Throws<InvalidOperationException>(() => CampaignPack.Parse("""{"items":[]}"""));
    }

    [Fact]
    public void SuggestionIgnoresStoriesMissingReachAndSingleOutlier()
    {
        var pillars = Enumerable.Range(1,8).ToDictionary(i => i, i => i <= 3 ? "porada" : "funkcja");
        var media = new[] { 1, 2, 98, 4, 5, 6, 8, 8 }.Select((likes, i) =>
            new InstagramMedia { PostId = i+1, Reach = 100, Likes = likes }).ToList();
        media[6].Reach = 0;
        media[7].ProductType = "STORY";
        Assert.Contains("Funkcja Hantly", CampaignPack.Suggest(media, pillars));
        media.RemoveAt(5);
        Assert.Null(CampaignPack.Suggest(media, pillars));
    }
}
