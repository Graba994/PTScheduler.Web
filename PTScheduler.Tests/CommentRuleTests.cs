using System.Net;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PTScheduler.Portal.Data;
using PTScheduler.Portal.Entities;
using PTScheduler.Portal.Services;
using PTScheduler.Portal.Services.Marketing;
using PTScheduler.Portal.Services.Social;
using Xunit;

namespace PTScheduler.Tests;

/// <summary>„Napisz DEMO”: link dochodzi szybko, nieudane wysyłki wracają do kolejki, a nikt nie przepada po cichu.</summary>
public class CommentRuleTests
{
    /// <summary>Atrapa Meta: jedno konto na Instagramie z rolkami, komentarzami i skrzynką wiadomości.</summary>
    private sealed class Meta : HttpMessageHandler, IHttpClientFactory
    {
        public sealed record C(string Id, string User, string Text, DateTime At);

        public Dictionary<string, List<C>> Reels { get; } = [];
        public List<string> Calls { get; } = [];
        public List<string> Messages { get; } = [];
        public List<string> Replies { get; } = [];
        /// <summary>Kod błędu Meta dla wiadomości do danego komentarza (null = dochodzi; 0 = serwer nie odpowiada).</summary>
        public Func<string, int?> Refuse { get; set; } = _ => null;

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            var body = request.Content is null ? "" : WebUtility.UrlDecode(await request.Content.ReadAsStringAsync(ct));
            Calls.Add($"{request.Method} {path}");
            var last = path.Split('/')[^1];
            var owner = path.Split('/')[^2];
            object json;
            switch (last)
            {
                case "media":
                    json = new { data = Reels.Select(r => new { id = r.Key, media_type = "VIDEO", media_product_type = "REELS", caption = "Film", timestamp = Iso(DateTime.UtcNow.AddHours(-1)), comments_count = r.Value.Count }) };
                    break;
                case "comments":
                    var all = Reels[owner].OrderByDescending(c => c.At).ToList();
                    var skip = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query)["after"] is { } a ? int.Parse(a) : 0;
                    var items = all.Skip(skip).Take(50).Select(c => new { id = c.Id, username = c.User, text = c.Text, timestamp = Iso(c.At), hidden = false });
                    json = skip + 50 < all.Count ? new { data = items, paging = new { cursors = new { after = (skip + 50).ToString() }, next = "https://x" } } : new { data = items };
                    break;
                case "messages":
                    var id = JsonDocument.Parse(body.Split("recipient=")[1].Split('&')[0]).RootElement.GetProperty("comment_id").GetString()!;
                    if (Refuse(id) is { } code)
                    {
                        if (code == 0) throw new HttpRequestException("sieć");
                        json = new { error = new { message = "Meta says no", code } };
                        break;
                    }
                    Messages.Add(body);
                    json = new { message_id = "m" + Messages.Count };
                    break;
                case "replies":
                    Replies.Add(owner);
                    json = new { id = "r" + Replies.Count };
                    break;
                default:
                    json = new { };
                    break;
            }
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(json), Encoding.UTF8, "application/json") };
        }

        private static string Iso(DateTime utc) => utc.ToString("yyyy-MM-dd'T'HH:mm:ss'+0000'");
    }

    private sealed class Env(ServiceProvider sp, Meta meta) : IAsyncDisposable
    {
        public Meta Meta => meta;
        public DmService Dm { get; } = sp.GetRequiredService<DmService>();
        public InstagramService Ig { get; } = sp.GetRequiredService<InstagramService>();
        public Dictionary<string, int> Counts { get; } = [];

        public async Task<int> RunAsync()
        {
            (await Ig.SyncFreshCommentsAsync(Counts)).Should().BeTrue();
            return await Dm.ApplyRulesAsync();
        }

        public async Task<T> DbAsync<T>(Func<PortalDbContext, Task<T>> f)
        {
            await using var db = await sp.GetRequiredService<IDbContextFactory<PortalDbContext>>().CreateDbContextAsync();
            var r = await f(db);
            await db.SaveChangesAsync();
            return r;
        }

        public Task<InstagramComment> CommentAsync(string id) => DbAsync(db => db.InstagramComments.AsNoTracking().FirstAsync(c => c.Id == id));

        /// <summary>„Mija czas” do następnej próby.</summary>
        public Task DueAsync() => DbAsync(async db =>
        {
            foreach (var c in await db.InstagramComments.Where(c => c.ReplyNextAt != null).ToListAsync()) c.ReplyNextAt = DateTime.UtcNow.AddSeconds(-1);
            return 0;
        });

        public ValueTask DisposeAsync() => sp.DisposeAsync();
    }

    private static async Task<Env> BuildAsync()
    {
        var services = new ServiceCollection();
        var name = Guid.NewGuid().ToString();
        var meta = new Meta();
        services.AddDbContextFactory<PortalDbContext>(o => o.UseInMemoryDatabase(name));
        services.AddLogging();
        services.AddMemoryCache();
        services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
        services.AddSingleton<IHttpClientFactory>(meta);
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Portal:PublicUrl"] = "https://hantly.pl" }).Build());
        services.AddSingleton<SiteSettingsService>();
        services.AddSingleton<EmailService>();
        services.AddSingleton<AiService>();
        services.AddSingleton<InstagramAi>();
        services.AddSingleton<LinkService>();
        services.AddSingleton<MessagesClient>();
        services.AddSingleton<InstagramClient>();
        services.AddSingleton<FacebookClient>();
        services.AddSingleton<ThreadsClient>();
        services.AddSingleton(p => new SocialService(p.GetRequiredService<IDbContextFactory<PortalDbContext>>(), p.GetRequiredService<SiteSettingsService>(), p.GetRequiredService<FacebookClient>(),
            p.GetRequiredService<ThreadsClient>(), p.GetRequiredService<InstagramAi>(), p.GetRequiredService<EmailService>(), p.GetRequiredService<IDataProtectionProvider>(),
            p.GetRequiredService<IConfiguration>(), p.GetRequiredService<LinkService>(), null!, p.GetRequiredService<ILogger<SocialService>>()));
        services.AddSingleton<InstagramService>();
        services.AddSingleton<DmService>();
        var sp = services.BuildServiceProvider();
        var env = new Env(sp, meta);
        await env.DbAsync(async db =>
        {
            db.InstagramAccounts.Add(new InstagramAccount
            {
                IgUserId = "1784", Username = "hantly.pl", TokenExpiresAt = DateTime.UtcNow.AddDays(50),
                Token = sp.GetRequiredService<IDataProtectionProvider>().CreateProtector("instagram").Protect("T")
            });
            await db.SaveChangesAsync();
            return 0;
        });
        (await env.Dm.EnsureDemoRuleAsync()).Should().BeTrue();
        return env;
    }

    private static Meta.C Comment(string id, string text, int minutes = 1, string? user = null) => new(id, user ?? "trener_" + id, text, DateTime.UtcNow.AddMinutes(minutes));

    [Fact]
    public async Task Link_goes_out_from_a_reel_added_by_phone_and_only_once()
    {
        await using var e = await BuildAsync();
        e.Meta.Reels["rolka"] = [Comment("a", "demo 🙌"), Comment("b", "Fajne!"), Comment("own", "Napisz DEMO", user: "hantly.pl")];

        (await e.RunAsync()).Should().Be(1, "tylko komentarz ze słowem DEMO i nie nasz własny");
        e.Meta.Messages.Single().Should().Contain("https://hantly.pl/go/").And.NotContain("{link}");
        e.Meta.Replies.Should().Equal("a");
        var a = await e.CommentAsync("a");
        (a.Done, a.Undelivered, a.PrivateReplyAt is not null).Should().Be((true, false, true));

        e.Meta.Calls.Clear();
        (await e.RunAsync()).Should().Be(0);
        e.Meta.Calls.Should().ContainSingle("bez nowych komentarzy wystarcza jedno zapytanie").Which.Should().EndWith("/media");

        e.Meta.Reels["rolka"].Add(Comment("c", "Poproszę DEMO", 2));
        (await e.RunAsync()).Should().Be(1);
        (await e.Dm.DemoRuleAsync())!.Uses.Should().Be(2);
    }

    [Fact]
    public async Task Popular_reel_loses_nobody()
    {
        await using var e = await BuildAsync();
        // 230 zwykłych komentarzy, a wśród najnowszych i najstarszych — DEMO.
        e.Meta.Reels["hit"] = [.. Enumerable.Range(0, 230).Select(i => Comment($"n{i}", "Super film", 10 + i)), .. Enumerable.Range(0, 25).Select(i => Comment($"d{i}", "DEMO", i < 12 ? 1 : 900 + i))];
        (await e.RunAsync()).Should().Be(20, "jedna partia");
        (await e.DbAsync(db => db.InstagramComments.CountAsync(c => c.RuleId != null))).Should().Be(25, "reszta już czeka w kolejce reguły, więc asystent AI jej nie rusza");
        (await e.RunAsync()).Should().Be(5);
        e.Meta.Messages.Should().HaveCount(25);
    }

    [Fact]
    public async Task Broken_connection_is_retried_and_stays_quiet_at_first()
    {
        await using var e = await BuildAsync();
        e.Meta.Reels["rolka"] = [Comment("a", "DEMO"), Comment("b", "DEMO", 2)];
        e.Meta.Refuse = _ => 0;
        (await e.RunAsync()).Should().Be(0);
        e.Meta.Calls.Count(c => c.EndsWith("/messages")).Should().Be(1, "brak sieci dotyczy wszystkich, więc nie pytamy o każdą osobę");
        (await e.Dm.UndeliveredAsync()).Should().BeEmpty("chwilowa przerwa zwykle mija sama");
        (await e.Dm.ApplyRulesAsync()).Should().Be(0);
        e.Meta.Calls.Count(c => c.EndsWith("/messages")).Should().Be(1, "przed czasem nie ponawiamy");

        e.Meta.Refuse = _ => null;
        await e.DueAsync();
        (await e.Dm.ApplyRulesAsync()).Should().Be(2);
        (await e.CommentAsync("b")).ReplyError.Should().BeNull();

        // Poprzednia próba jednak doszła: Meta mówi „już odpowiedziano” — to sukces, nie powód do trzeciej wiadomości.
        e.Meta.Reels["rolka"].Add(Comment("c", "demo", 3));
        e.Meta.Refuse = _ => 0;
        await e.RunAsync();
        e.Meta.Refuse = _ => 10900;
        await e.DueAsync();
        await e.Dm.ApplyRulesAsync();
        (await e.CommentAsync("c")).PrivateReplyAt.Should().NotBeNull();
        (await e.Dm.UndeliveredAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task Missing_permission_shows_at_once_and_heals_after_the_fix()
    {
        await using var e = await BuildAsync();
        e.Meta.Reels["rolka"] = [Comment("a", "DEMO"), Comment("b", "DEMO", 2), Comment("tester", "DEMO", 3)];
        e.Meta.Refuse = id => id == "tester" ? null : 200;
        (await e.RunAsync()).Should().Be(1, "odmowa dla jednej osoby nie zatrzymuje pozostałych");

        var lost = await e.Dm.UndeliveredAsync();
        lost.Select(c => c.Id).Should().BeEquivalentTo("a", "b");
        lost.Should().OnlyContain(c => c.ReplyNeedsYou && c.ReplyNextAt != null && c.Suggestion!.Contains("bio"));
        MarketingHub.UndeliveredTitle(lost.Count).Should().Be("Wiadomość z linkiem nie dotarła do 2 osób");
        MarketingHub.UndeliveredLine(lost).Should().Contain("@trener_a").And.Contain("@trener_b").And.Contain("Połącz konto ponownie");

        var (sent, left) = await e.Dm.RetryAsync();
        (sent, left.Count).Should().Be((0, 2));

        e.Meta.Refuse = _ => null;
        (sent, left) = await e.Dm.RetryAsync();
        (sent, left.Count).Should().Be((2, 0));
        (await e.CommentAsync("a")).Suggestion.Should().BeNull();
    }

    [Fact]
    public async Task Skipped_person_gets_nothing_more_and_old_failures_come_back()
    {
        await using var e = await BuildAsync();
        e.Meta.Reels["rolka"] = [Comment("a", "DEMO")];
        e.Meta.Refuse = _ => 551;
        await e.RunAsync();
        await e.DbAsync(async db => (await db.InstagramComments.FirstAsync(c => c.Id == "a")).Done = true); // „Pomiń”
        e.Meta.Refuse = _ => null;
        await e.DueAsync();
        (await e.Dm.ApplyRulesAsync()).Should().Be(0);

        // Przed tą zmianą nieudana wysyłka zostawiała tylko numer reguły — taka osoba dostaje link po aktualizacji.
        var rule = (await e.Dm.DemoRuleAsync())!.Id;
        await e.DbAsync(async db => { await db.InstagramComments.AddAsync(new InstagramComment { Id = "stary", Username = "ola", Text = "demo", At = DateTime.UtcNow.AddDays(-2), RuleId = rule }); return 0; });
        (await e.Dm.ApplyRulesAsync()).Should().Be(1);
    }

    [Fact]
    public void Next_try_depends_on_the_reason()
    {
        var now = DateTime.UtcNow;
        DmService.Failure F(int? code, int tries, int? sub = null, int daysOld = 0) => DmService.AfterError(new InstagramApiException("x", code, sub), tries, now.AddDays(-daysOld), now);

        F(4, 1).Should().Be(new DmService.Failure("x", now.AddMinutes(2), false, true));
        F(null, 3).NextAt.Should().Be(now.AddMinutes(15));
        F(null, 30).NextAt.Should().Be(now.AddHours(6));
        (F(190, 1).NeedsYou, F(190, 1).StopsBox).Should().Be((true, true));
        (F(230, 1).NeedsYou, F(230, 1).StopsBox, F(230, 9).NextAt).Should().Be((true, false, now.AddHours(1)));
        F(551, 1).NextAt.Should().Be(now.AddMinutes(30));
        F(551, 4).NextAt.Should().BeNull("trzy ponowienia wystarczą");
        F(10, 1, 2534022).Should().Match<DmService.Failure>(f => f.NextAt == null && !f.NeedsYou);
        F(4, 1, daysOld: 7).NextAt.Should().BeNull("po 7 dniach Meta nie przyjmie wiadomości");
    }

    [Fact]
    public void Many_people_fit_in_one_line()
    {
        var lost = Enumerable.Range(1, 5).Select(i => new InstagramComment { Username = "t" + i, ReplyError = i < 3 ? "Rzadki powód." : "Częsty powód." }).ToList();
        MarketingHub.UndeliveredLine(lost).Should().Be("@t1, @t2, @t3 i 2 inne osoby. Częsty powód.");
        MarketingHub.UndeliveredTitle(1).Should().Be("Wiadomość z linkiem nie dotarła do 1 osoby");
        DmService.PublicFallback("facebook", "https://hantly.pl/go/x").Should().Contain("https://hantly.pl/go/x");
        DmService.PublicFallback("instagram", "https://hantly.pl/go/x").Should().NotContain("http", "w komentarzach na Instagramie linki nie działają");
    }
}
