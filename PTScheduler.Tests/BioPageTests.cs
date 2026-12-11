using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PTScheduler.Portal.Data;
using PTScheduler.Portal.Entities;
using PTScheduler.Portal.Services;
using PTScheduler.Portal.Services.Social;
using Xunit;

namespace PTScheduler.Tests;

/// <summary>Strona „link w bio” (/linki): przyciski bez powtórzeń i siatka ostatnich postów z grafikami.</summary>
public class BioPageTests
{
    private static ServiceProvider Build()
    {
        var services = new ServiceCollection();
        var name = Guid.NewGuid().ToString();
        services.AddDbContextFactory<PortalDbContext>(o => o.UseInMemoryDatabase(name));
        services.AddLogging();
        services.AddMemoryCache();
        services.AddHttpClient();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Portal:PublicUrl"] = "https://hantly.pl" }).Build());
        services.AddScoped<SiteSettingsService>();
        services.AddScoped<LinkService>();
        services.AddScoped<BioService>();
        return services.BuildServiceProvider();
    }

    private static async Task<PortalDbContext> Db(IServiceProvider sp) =>
        await sp.GetRequiredService<IDbContextFactory<PortalDbContext>>().CreateDbContextAsync();

    [Fact]
    public async Task Defaults_AddedOnce_EvenWithParallelVisits()
    {
        using var sp = Build();
        await Task.WhenAll(Enumerable.Range(0, 6).Select(async _ =>
        {
            using var scope = sp.CreateScope();
            await scope.ServiceProvider.GetRequiredService<BioService>().PageAsync();
        }));
        await using var db = await Db(sp);
        (await db.BioItems.CountAsync()).Should().Be(4);
    }

    [Fact]
    public async Task OldDuplicates_RemovedOnce_AndHiddenOnPage()
    {
        using var sp = Build();
        await using (var db = await Db(sp))
        {
            for (var round = 0; round < 2; round++)
            {
                db.BioItems.Add(new BioItem { Title = "Cennik", Target = "/#cennik", Order = round * 2 });
                db.BioItems.Add(new BioItem { Title = "Zbuduj aplikację", Target = "/register", Order = round * 2 + 1 });
            }
            await db.SaveChangesAsync();
        }
        using var scope = sp.CreateScope();
        var bio = scope.ServiceProvider.GetRequiredService<BioService>();
        var page = await bio.PageAsync();
        page.Items.Select(i => i.Row.Title).Should().Equal("Cennik", "Zbuduj aplikację");
        await using (var db = await Db(sp))
        {
            (await db.BioItems.CountAsync()).Should().Be(2);
            (await db.BioItems.OrderBy(i => i.Order).Select(i => i.Order).ToListAsync()).Should().Equal(0, 1);
        }

        // Usunięcie wszystkich przycisków nie przywraca gotowych.
        foreach (var i in page.Items) await bio.DeleteItemAsync(i.Row.Id);
        (await bio.PageAsync()).Items.Should().BeEmpty();
    }

    [Fact]
    public async Task Posts_FromInstagramAndPanel_WithImages_NoDuplicates()
    {
        using var sp = Build();
        var now = DateTime.UtcNow;
        await using (var db = await Db(sp))
        {
            // Post z panelu, opublikowany i zsynchronizowany z Instagrama (ma własną grafikę).
            db.InstagramPosts.Add(new InstagramPost { Id = 1, Title = "5 błędów trenera", Status = InstagramPostStatus.Published, PublishedAt = now.AddDays(-3), Permalink = "https://www.instagram.com/p/AAA/", IgMediaId = "101" });
            db.InstagramAssets.Add(new InstagramAsset { PostId = 1, Kind = "image", Data = [0xFF, 0xD8, 0xFF], Token = new string('a', 32) });
            db.InstagramMedia.Add(new InstagramMedia { Id = "101", Platform = "instagram", MediaType = "IMAGE", Permalink = "https://www.instagram.com/p/AAA/", ThumbnailUrl = "https://scontent.cdninstagram.com/a.jpg", PostedAt = now.AddDays(-3), PostId = 1 });
            // Rolka dodana w telefonie: tylko miniatura z Instagrama.
            db.InstagramMedia.Add(new InstagramMedia { Id = "102", Platform = "instagram", MediaType = "VIDEO", Caption = "Jak zapisać klienta w 10 sekund 💪\n#trener #hantly", Permalink = "https://www.instagram.com/reel/BBB/", ThumbnailUrl = "https://scontent-waw2-1.cdninstagram.com/b.jpg", PostedAt = now.AddDays(-1) });
            // Film ze Studia opublikowany z panelu tylko na Facebooku: bez grafiki → kafelek z tytułem.
            db.InstagramPosts.Add(new InstagramPost { Id = 2, Title = "Poradnik #1", Kind = InstagramPostKind.Reel, Status = InstagramPostStatus.Published, PublishedAt = now, Permalink = "https://www.facebook.com/reel/CCC" });
            // Relacja i obcy adres miniatury — pomijane / bez pobierania.
            db.InstagramMedia.Add(new InstagramMedia { Id = "103", Platform = "instagram", MediaType = "STORY", Permalink = "https://www.instagram.com/stories/x/", PostedAt = now });
            db.InstagramMedia.Add(new InstagramMedia { Id = "104", Platform = "instagram", MediaType = "IMAGE", Caption = "#tylko #tagi", Permalink = "https://www.instagram.com/p/DDD/", ThumbnailUrl = "https://evil.example.com/x.jpg", PostedAt = now.AddDays(-5) });
            await db.SaveChangesAsync();
        }
        using var scope = sp.CreateScope();
        var posts = await scope.ServiceProvider.GetRequiredService<BioService>().PostsAsync();

        posts.Select(p => p.Href).Should().Equal("https://www.facebook.com/reel/CCC", "https://www.instagram.com/reel/BBB/", "https://www.instagram.com/p/AAA/", "https://www.instagram.com/p/DDD/");
        posts[0].Should().BeEquivalentTo(new { Image = (string?)null, Title = "Poradnik #1", Video = true });
        posts[1].Should().BeEquivalentTo(new { Image = "/media/bio/102.jpg", Title = "Jak zapisać klienta w 10 sekund 💪", Video = true });
        posts[2].Should().BeEquivalentTo(new { Image = $"/media/ig/{new string('a', 32)}.jpg?w={BioService.ThumbSide}", Title = "5 błędów trenera", Video = false });
        posts[3].Should().BeEquivalentTo(new { Image = (string?)null, Title = "Post na Instagramie" });
    }

    [Theory]
    [InlineData("https://scontent.cdninstagram.com/v/x.jpg", true)]
    [InlineData("https://scontent-waw2-2.xx.fbcdn.net/v/x.jpg", true)]
    [InlineData("http://scontent.cdninstagram.com/x.jpg", false)]
    [InlineData("https://cdninstagram.com.evil.pl/x.jpg", false)]
    [InlineData("https://localhost/x.jpg", false)]
    [InlineData(null, false)]
    public void ThumbUrl_OnlyMetaCdn(string? url, bool ok) => (BioService.SafeThumbUrl(url) is not null).Should().Be(ok);

    [Fact]
    public async Task Thumb_RejectsOddIds_WithoutNetwork()
    {
        using var sp = Build();
        using var scope = sp.CreateScope();
        var bio = scope.ServiceProvider.GetRequiredService<BioService>();
        (await bio.PostThumbAsync("../etc")).Should().BeNull();
        (await bio.PostThumbAsync("999")).Should().BeNull(); // nie ma takiego posta
    }

    [Theory]
    [InlineData("Pierwsza linia\nDruga", "Pierwsza linia")]
    [InlineData("#tag #tag2\n\nTekst #hantly po", "Tekst po")]
    [InlineData("", "Post na Instagramie")]
    public void CaptionTitle_FirstLineWithoutTags(string caption, string expected) => BioService.CaptionTitle(caption).Should().Be(expected);
}
