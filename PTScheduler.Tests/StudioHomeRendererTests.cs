using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PTScheduler.Portal.Data;
using PTScheduler.Portal.Entities;
using PTScheduler.Portal.Services;
using PTScheduler.Portal.Services.Studio;
using Xunit;

namespace PTScheduler.Tests;

/// <summary>
/// Renderer w domu: zadania idą do domu, gdy odpowiada, inaczej do serwera (zapas); dane wejściowe wędrują do domu
/// (tylko zmienione), głos i zrzuty wracają do Portalu, gotowe filmy zostają w domu albo tam trafiają z serwera.
/// </summary>
public class StudioHomeRendererTests : IDisposable
{
    private const string Local = "http://hantly-renderer:3000";
    private readonly string _home = $"http://home-{Guid.NewGuid():N}:3000";
    private readonly string _dataDir = Path.Combine(Path.GetTempPath(), "hantly-home-test-" + Guid.NewGuid().ToString("N"));
    private readonly FakeRenderers _fake = new();

    public void Dispose()
    {
        if (Directory.Exists(_dataDir)) Directory.Delete(_dataDir, recursive: true);
    }

    // ── Wybór ────────────────────────────────────────────────────────

    [Theory]
    [InlineData(false, false, true, false)]   // dom nieustawiony → serwer
    [InlineData(true, true, true, true)]      // dom działa → dom
    [InlineData(true, true, false, true)]
    [InlineData(true, false, true, false)]    // dom nie odpowiada → zapas na serwerze
    [InlineData(true, false, false, null)]    // … bez zapasu → czekamy
    public void Choose_PrefersHome_FallsBackToServer(bool configured, bool up, bool fallback, bool? expected) =>
        RendererClient.Choose(configured, up, fallback).Should().Be(expected);

    [Theory]
    [InlineData(null, RendererClient.RequiredApi, true, false)]   // dom w tyle, serwer aktualny → serwer
    [InlineData(null, RendererClient.RequiredApi, false, true)]   // … ale zapas wyłączony → dom, tak jak chce właściciel
    [InlineData(null, null, true, true)] // oba stare → bez zmian
    [InlineData(RendererClient.RequiredApi, RendererClient.RequiredApi, true, true)]       // oba aktualne → dom
    [InlineData(RendererClient.RequiredApi, null, true, true)]
    public void Current_server_takes_over_from_an_outdated_home(int? home, int? server, bool fallback, bool expected)
    {
        static RendererClient.Health H(int? api) => new(true, null, 0, null, 0, 0, "abc1234", api);
        RendererClient.Choose(true, true, fallback, RendererClient.ServerAhead(H(home), H(server))).Should().Be(expected);
        RendererClient.ServerAhead(H(home), null).Should().BeFalse("serwer, który nie odpowiada, niczego nie przejmie");
    }

    [Theory]
    [InlineData("100.64.1.2:3000", "http://100.64.1.2:3000")]
    [InlineData(" http://100.64.1.2:3000/ ", "http://100.64.1.2:3000")]
    [InlineData("https://render.example.com", "https://render.example.com")]
    [InlineData("", "")]
    public void NormalizeUrl_AddsSchemeAndTrims(string input, string expected) =>
        RendererClient.NormalizeUrl(input).Should().Be(expected);

    [Fact]
    public void Inputs_SkipVideosAndWorkFiles()
    {
        RendererClient.IsEpisodeInput("episode.json").Should().BeTrue();
        RendererClient.IsEpisodeInput("scene-0.mp3").Should().BeTrue();
        RendererClient.IsEpisodeInput("video.mp4").Should().BeFalse();
        RendererClient.IsEpisodeInput("video.tmp.mp4").Should().BeFalse();
        RendererClient.IsEpisodeInput("_still.jpg").Should().BeFalse();
        RendererClient.IsEpisodeInput("episode.json.upload-1-2").Should().BeFalse();
        RendererClient.IsVoiceOutput("timeline.json").Should().BeTrue();
        RendererClient.IsVoiceOutput("scene-3.mp3").Should().BeTrue();
        RendererClient.IsVoiceOutput("episode.json").Should().BeFalse();
    }

    // ── Zadania ──────────────────────────────────────────────────────

    [Fact]
    public async Task Render_GoesHome_WithChangedInputsOnly_AndToken()
    {
        using var sp = Build();
        await SetHomeAsync(sp, fallback: true, token: "tok-1234567890abcdef");
        WriteLocal("episodes/reklama-1/episode.json", "{\"scenes\":[]}");
        WriteLocal("episodes/reklama-1/video.mp4", "stary film z serwera");
        WriteLocal("episodes/reklama-1/_still.jpg", "roboczy");
        WriteLocal("library/music-1.mp3", "muzyka");
        WriteLocal($"sources/{StudioScreens.Dir}/screens/trainer-app.png", "zrzut");
        _fake.Token = "tok-1234567890abcdef";

        var renderer = sp.CreateScope().ServiceProvider.GetRequiredService<RendererClient>();
        var r = await renderer.RenderAsync("reklama-1", CancellationToken.None);

        r.Home.Should().BeTrue();
        _fake.Calls.Should().Contain($"{_home} POST /render");
        _fake.Calls.Should().NotContain(c => c.StartsWith(Local));
        _fake.Files(_home).Keys.Should().BeEquivalentTo(
            "episodes/reklama-1/episode.json", "library/music-1.mp3", $"sources/{StudioScreens.Dir}/screens/trainer-app.png",
            "episodes/reklama-1/video.mp4"); // ten ostatni zrobił „render” w domu

        // Drugi render: nic się nie zmieniło — nic nie leci; zmieniony scenariusz — tylko on.
        _fake.Calls.Clear();
        await renderer.RenderAsync("reklama-1", CancellationToken.None);
        _fake.Calls.Should().NotContain(c => c.Contains(" PUT "));
        WriteLocal("episodes/reklama-1/episode.json", "{\"scenes\":[1]}");
        _fake.Calls.Clear();
        await renderer.RenderAsync("reklama-1", CancellationToken.None);
        _fake.Calls.Where(c => c.Contains(" PUT ")).Should().Equal($"{_home} PUT /files/episodes/reklama-1/episode.json");
    }

    [Fact]
    public async Task HomeDown_UsesServer_OrWaitsWithoutFallback()
    {
        using var sp = Build();
        _fake.Down.Add(_home);
        await SetHomeAsync(sp, fallback: true);
        var renderer = sp.CreateScope().ServiceProvider.GetRequiredService<RendererClient>();

        var r = await renderer.RenderAsync("reklama-2", CancellationToken.None);
        r.Home.Should().BeFalse();
        _fake.Calls.Should().Contain($"{Local} POST /render");
        _fake.Calls.Should().NotContain(c => c.Contains(" PUT "), "renderer na serwerze widzi katalog Studia bezpośrednio");

        await SetHomeAsync(sp, fallback: false);
        var act = () => sp.CreateScope().ServiceProvider.GetRequiredService<RendererClient>().RenderAsync("reklama-2", CancellationToken.None);
        (await act.Should().ThrowAsync<RendererException>()).WithMessage("*zapas na serwerze jest wyłączony*");
    }

    [Fact]
    public async Task WrongToken_ClearMessage()
    {
        using var sp = Build();
        await SetHomeAsync(sp, fallback: true, token: "zly-token-1234567890");
        _fake.Token = "dobry-token-1234567890";
        WriteLocal("episodes/reklama-3/episode.json", "{}");
        var act = () => sp.CreateScope().ServiceProvider.GetRequiredService<RendererClient>().RenderAsync("reklama-3", CancellationToken.None);
        (await act.Should().ThrowAsync<RendererException>()).WithMessage("*token*");
    }

    [Fact]
    public async Task Voice_FromHome_ComesBackToPortal()
    {
        using var sp = Build();
        await SetHomeAsync(sp, fallback: true);
        WriteLocal("episodes/reklama-4/episode.json", "{}");
        var renderer = sp.CreateScope().ServiceProvider.GetRequiredService<RendererClient>();

        await renderer.TtsAsync("reklama-4", new { }, new StudioMedia.Credentials(null, "", "sk"), [new RendererClient.TtsScene(0, "Cześć", true)], CancellationToken.None);

        File.ReadAllText(LocalPath("episodes/reklama-4/timeline.json")).Should().Contain("audio");
        File.Exists(LocalPath("episodes/reklama-4/scene-0.mp3")).Should().BeTrue();
    }

    [Fact]
    public async Task Screens_FromHome_ReplaceLocalScreens()
    {
        using var sp = Build();
        await SetHomeAsync(sp, fallback: true);
        var dir = $"sources/{StudioScreens.Dir}/screens";
        WriteLocal($"{dir}/trainer-old.png", "stary");
        var renderer = sp.CreateScope().ServiceProvider.GetRequiredService<RendererClient>();

        await renderer.ScreensAsync(StudioScreens.Dir, "trainer", "https://demo/sso", [], [], CancellationToken.None);

        Directory.GetFiles(LocalPath(dir)).Select(Path.GetFileName).Should().Equal("trainer-new.png");
    }

    // ── Filmy ────────────────────────────────────────────────────────

    [Fact]
    public async Task Mover_MovesServerVideosHome_AndFreesServer()
    {
        using var sp = Build();
        await SetHomeAsync(sp, fallback: true);
        var db = sp.GetRequiredService<IDbContextFactory<PortalDbContext>>();
        int movable, busy;
        await using (var ctx = await db.CreateDbContextAsync())
        {
            var a = new StudioVideo { Slug = "reklama-10", Status = StudioVideoStatus.ReadyToPublish, RenderedAt = DateTime.UtcNow };
            var b = new StudioVideo { Slug = "reklama-11", Status = StudioVideoStatus.Rendering, RenderedAt = DateTime.UtcNow };
            ctx.StudioVideos.AddRange(a, b);
            await ctx.SaveChangesAsync();
            (movable, busy) = (a.Id, b.Id);
            ctx.StudioJobs.Add(new StudioJob { Type = "qa", VideoId = b.Id });
            await ctx.SaveChangesAsync();
        }
        WriteLocal("episodes/reklama-10/video.mp4", new string('x', 5000));
        WriteLocal("episodes/reklama-11/video.mp4", new string('y', 5000));

        using var scope = sp.CreateScope();
        var moved = await scope.ServiceProvider.GetRequiredService<HomeVideoMover>().MoveAsync(CancellationToken.None);

        moved.Should().Be(1);
        _fake.Files(_home).Should().ContainKey("episodes/reklama-10/video.mp4").WhoseValue.Length.Should().Be(5000);
        File.Exists(LocalPath("episodes/reklama-10/video.mp4")).Should().BeFalse();
        File.Exists(LocalPath("episodes/reklama-11/video.mp4")).Should().BeTrue("film w trakcie kontroli poczeka");
        await using (var ctx = await db.CreateDbContextAsync())
        {
            (await ctx.StudioVideos.FindAsync(movable))!.VideoHost.Should().Be(StudioVideo.HostHome);
            (await ctx.StudioVideos.FindAsync(busy))!.VideoHost.Should().BeEmpty();
        }
        var videos = scope.ServiceProvider.GetRequiredService<StudioVideos>();
        var v = await videos.GetAsync(movable);
        videos.HasVideo(v!).Should().BeTrue();
        videos.AtHome(v!).Should().BeTrue();
    }

    [Fact]
    public async Task Mover_DoesNothing_WhenHomeDownOrDisabled()
    {
        using var sp = Build();
        await SetHomeAsync(sp, fallback: true, keep: false);
        var db = sp.GetRequiredService<IDbContextFactory<PortalDbContext>>();
        await using (var ctx = await db.CreateDbContextAsync())
        {
            ctx.StudioVideos.Add(new StudioVideo { Slug = "reklama-12", Status = StudioVideoStatus.ReadyToPublish, RenderedAt = DateTime.UtcNow });
            await ctx.SaveChangesAsync();
        }
        WriteLocal("episodes/reklama-12/video.mp4", "film");
        var mover = sp.CreateScope().ServiceProvider.GetRequiredService<HomeVideoMover>();

        (await mover.MoveAsync(CancellationToken.None)).Should().Be(0);
        await SetHomeAsync(sp, fallback: true, keep: true);
        _fake.Down.Add(_home);
        (await mover.MoveAsync(CancellationToken.None)).Should().Be(0);
        File.Exists(LocalPath("episodes/reklama-12/video.mp4")).Should().BeTrue();
    }

    // ── Pomocnicze ───────────────────────────────────────────────────

    private ServiceProvider Build()
    {
        var services = new ServiceCollection();
        var name = Guid.NewGuid().ToString();
        services.AddDbContextFactory<PortalDbContext>(o => o.UseInMemoryDatabase(name));
        services.AddLogging();
        services.AddSingleton<Microsoft.AspNetCore.DataProtection.IDataProtectionProvider>(new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider());
        services.AddHttpClient();
        services.ConfigureHttpClientDefaults(b => b.ConfigurePrimaryHttpMessageHandler(() => _fake));
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Studio:DataDir"] = _dataDir,
            ["Studio:RendererUrl"] = Local,
        }).Build());
        services.AddScoped<SiteSettingsService>();
        services.AddScoped<EmailService>();
        services.AddScoped<AiService>();
        services.AddScoped(_ => (InstagramService)null!);
        services.AddScoped(_ => (TenantService)null!);
        services.AddScoped(_ => (TenantDemoService)null!);
        services.AddScoped(_ => (PublicDemoService)null!);
        services.AddStudioReklam(backgroundServices: false);
        return services.BuildServiceProvider();
    }

    private async Task SetHomeAsync(ServiceProvider sp, bool fallback, string token = "tok-domowy-1234567890", bool keep = true)
    {
        _fake.Token ??= token;
        using var scope = sp.CreateScope();
        await scope.ServiceProvider.GetRequiredService<RendererClient>().SaveHomeAsync(_home, token, fallback, keep);
    }

    private string LocalPath(string rel) => Path.Combine(_dataDir, rel);

    private void WriteLocal(string rel, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(LocalPath(rel))!);
        File.WriteAllText(LocalPath(rel), content);
        File.SetLastWriteTimeUtc(LocalPath(rel), DateTime.UtcNow.AddSeconds(Random.Shared.Next(1, 100000)));
    }

    /// <summary>Dwa renderery w pamięci (dom i serwer) z API jak w studio/server/server.mjs.</summary>
    private sealed class FakeRenderers : HttpMessageHandler
    {
        private readonly Dictionary<string, Dictionary<string, byte[]>> _files = [];
        public List<string> Calls { get; } = [];
        public HashSet<string> Down { get; } = [];
        public string? Token { get; set; }

        public Dictionary<string, byte[]> Files(string host) =>
            _files.TryGetValue(host, out var f) ? f : _files[host] = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            var host = $"{req.RequestUri!.Scheme}://{req.RequestUri.Authority}";
            var path = Uri.UnescapeDataString(req.RequestUri.AbsolutePath);
            if (Down.Contains(host)) throw new HttpRequestException("Connection refused");
            if (path == "/health") return Json(new { ok = true, queued = 0, voicing = 0, progress = 0 });
            Calls.Add($"{host} {req.Method} {req.RequestUri.AbsolutePath}");
            var isHome = host != Local;
            if (isHome && (!req.Headers.TryGetValues(RendererClient.TokenHeader, out var t) || t.Single() != Token))
                return new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = JsonContent.Create(new { error = "Zły token" }) };

            var files = Files(host);
            var body = req.Content is null ? [] : await req.Content.ReadAsByteArrayAsync(ct);
            JsonNode? json = body.Length > 0 && req.Method == HttpMethod.Post ? JsonNode.Parse(body) : null;
            if (path.StartsWith("/files/"))
            {
                var rel = path["/files/".Length..];
                if (req.Method == HttpMethod.Put) { files[rel] = body; return Json(new { size = body.Length }); }
                if (req.Method == HttpMethod.Get)
                    return files.TryGetValue(rel, out var data) ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(data) } : new HttpResponseMessage(HttpStatusCode.NotFound);
                foreach (var k in files.Keys.Where(k => k == rel || k.StartsWith(rel + "/")).ToList()) files.Remove(k);
                return Json(new { ok = true });
            }
            switch (path)
            {
                case "/list":
                    var dir = json!["dir"]!.GetValue<string>() + "/";
                    return Json(new
                    {
                        files = files.Where(f => f.Key.StartsWith(dir) && !f.Key[dir.Length..].Contains('/'))
                            .Select(f => new { name = f.Key[dir.Length..], size = f.Value.Length, sha256 = Convert.ToHexStringLower(SHA256.HashData(f.Value)) }),
                    });
                case "/render":
                    files[$"episodes/{json!["slug"]}/video.mp4"] = Encoding.UTF8.GetBytes("film");
                    return Json(new { durationSeconds = 20.0, renderSeconds = 60.0 });
                case "/tts":
                    var slug = json!["slug"]!.GetValue<string>();
                    files[$"episodes/{slug}/scene-0.mp3"] = [1, 2, 3];
                    files[$"episodes/{slug}/timeline.json"] = Encoding.UTF8.GetBytes("{\"audio\":[]}");
                    return Json(new { scenes = new[] { new { durationMs = 1000, words = 1 } } });
                case "/screens":
                    var d = $"sources/{json!["dir"]}/screens/";
                    foreach (var k in files.Keys.Where(k => k.StartsWith(d)).ToList()) files.Remove(k);
                    files[d + "trainer-new.png"] = [9];
                    return Json(new { shots = Array.Empty<object>(), skipped = Array.Empty<object>() });
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        private static HttpResponseMessage Json(object o) => new(HttpStatusCode.OK) { Content = JsonContent.Create(o, options: new JsonSerializerOptions(JsonSerializerDefaults.Web)) };
    }
}
