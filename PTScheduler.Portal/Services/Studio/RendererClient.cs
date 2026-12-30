using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.DataProtection;
using K = PTScheduler.Portal.Services.SiteSettingsService.Keys;

namespace PTScheduler.Portal.Services.Studio;

/// <summary>
/// Klient renderera Studia reklam. API opisane w studio/server/server.mjs.
/// Dwa renderery: w domu (Tailscale, ustawiony w Studiu → Renderer filmów) i na serwerze (kontener hantly-renderer).
/// Każde zadanie idzie do domu, gdy odpowiada; inaczej — do serwera (zapas, można wyłączyć).
/// Dane wejściowe (episode.json, głos, biblioteka, zrzuty) są zawsze w katalogu Studia Portalu i przed zadaniem trafiają
/// do domu (tylko zmienione pliki). Gotowy film zostaje tam, gdzie powstał — z domu Portal go tylko przekazuje (podgląd, Meta).
/// Klucze głosu idą w każdym żądaniu — renderer ich nie przechowuje. Render trwa minuty, więc długie limity czasu.
/// </summary>
public class RendererClient(
    IHttpClientFactory httpFactory,
    IConfiguration config,
    SiteSettingsService settings,
    IDataProtectionProvider dataProtection,
    ILogger<RendererClient> logger)
{
    public const string HttpClientName = "studio-renderer";
    public const string TokenHeader = "x-renderer-token";

    /// <summary>Renderer na serwerze (sieć Dockera).</summary>
    public string LocalUrl => (config["Studio:RendererUrl"] is { Length: > 0 } u ? u : "http://hantly-renderer:3000").TrimEnd('/');
    public string BaseUrl => LocalUrl;
    private string DataDir => config["Studio:DataDir"] is { Length: > 0 } d ? d : "/opt/ptscheduler/studio";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private IDataProtector Secrets => dataProtection.CreateProtector("studio-renderer-token");

    /// <param name="Api">Umiejętności renderera (numer z server.mjs); null — wersja sprzed numerów.</param>
    public sealed record Health(bool Ok, string? Rendering, int Progress, string? Busy, int Queued, int Voicing, string? Commit, int? Api = null);

    /// <summary>Czego Portal potrzebuje od renderera — to samo co API w studio/server/server.mjs.</summary>
    public const int RequiredApi = 5;

    /// <summary>Karta „Renderer filmów” w panelu (stan obu rendererów i polecenie dla domu).</summary>
    public const string CardUrl = "/panel/marketing?t=studio#renderer";

    /// <summary>Renderer odpowiada, ale jest starszy niż Portal (aktualizuje się go osobno).</summary>
    public static bool Outdated(Health? h) => h is not null && (h.Api ?? 0) < RequiredApi;

    // ── Który renderer ───────────────────────────────────────────────

    /// <summary>Renderer, do którego idzie zadanie.</summary>
    public sealed record Target(string Url, string? Token, bool Home)
    {
        public string Label => Home ? "w domu" : "na serwerze";
    }

    /// <summary>Ustawienia renderera w domu; Url pusty = nieustawiony.</summary>
    public sealed record HomeConfig(string Url, string? Token, bool Fallback, bool KeepVideosHome)
    {
        public bool Configured => Url.Length > 0;
    }

    public async Task<HomeConfig> HomeAsync()
    {
        var s = await settings.GetAllAsync(K.StudioHomeRendererUrl, K.StudioHomeRendererToken, K.StudioRendererFallback, K.StudioKeepVideosHome);
        string? token = null;
        if (!string.IsNullOrEmpty(s[K.StudioHomeRendererToken]))
        {
            try { token = Secrets.Unprotect(s[K.StudioHomeRendererToken]); }
            catch (CryptographicException) { logger.LogWarning("Studio: nie da się odszyfrować tokenu renderera w domu — wygeneruj nowy."); }
        }
        return new(NormalizeUrl(s[K.StudioHomeRendererUrl]), token, s[K.StudioRendererFallback] != "false", s[K.StudioKeepVideosHome] != "false");
    }

    /// <summary>Zapis: token null = bez zmian, pusty = usuń.</summary>
    public async Task SaveHomeAsync(string url, string? token, bool fallback, bool keepVideosHome)
    {
        var values = new Dictionary<string, string>
        {
            [K.StudioHomeRendererUrl] = NormalizeUrl(url),
            [K.StudioRendererFallback] = fallback ? "true" : "false",
            [K.StudioKeepVideosHome] = keepVideosHome ? "true" : "false",
        };
        if (token is not null) values[K.StudioHomeRendererToken] = string.IsNullOrWhiteSpace(token) ? "" : Secrets.Protect(token.Trim());
        await settings.SetManyAsync(values);
        HomeState.Clear();
    }

    public static string NewToken() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24));

    /// <summary>„100.64.1.2:3000” → „http://100.64.1.2:3000”; bez ukośnika na końcu.</summary>
    public static string NormalizeUrl(string? url)
    {
        var u = (url ?? "").Trim().TrimEnd('/');
        if (u.Length == 0) return "";
        return u.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || u.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? u : "http://" + u;
    }

    /// <summary>
    /// Wybór: dom, gdy ustawiony i odpowiada; inaczej serwer, o ile zapas włączony. Null = nie ma gdzie.
    /// Dom aktualizuje się ręcznie i zostaje w tyle — wtedy filmy przejmuje aktualny serwer (<paramref name="serverAhead"/>), aż ktoś go zaktualizuje.
    /// </summary>
    public static bool? Choose(bool homeConfigured, bool homeUp, bool fallback, bool serverAhead = false) =>
        !homeConfigured ? false : homeUp ? !(serverAhead && fallback) : fallback ? false : null;

    /// <summary>Dom jest starszy niż Portal, a serwer nie.</summary>
    public static bool ServerAhead(Health? home, Health? server) => Outdated(home) && server is not null && !Outdated(server);

    // Stan domu zapamiętany na chwilę — żeby nie pytać przed każdym żądaniem (wspólny dla wszystkich zakresów DI).
    private static readonly ConcurrentDictionary<string, (DateTime At, Health? Health)> HomeState = new();
    private static readonly TimeSpan HomeStateTtl = TimeSpan.FromSeconds(30);

    private static void MarkHomeDown(string url) => HomeState[url] = (DateTime.UtcNow, null);

    /// <summary>Stan renderera w domu (z pamięci, najwyżej 30 s); null = nie odpowiada albo nieustawiony.</summary>
    public async Task<Health?> HomeHealthAsync(HomeConfig home, bool fresh = false, CancellationToken ct = default)
    {
        if (!home.Configured) return null;
        if (!fresh && HomeState.TryGetValue(home.Url, out var s) && DateTime.UtcNow - s.At < HomeStateTtl) return s.Health;
        var h = await HealthOfAsync(new Target(home.Url, home.Token, true), ct);
        HomeState[home.Url] = (DateTime.UtcNow, h);
        return h;
    }

    public async Task<Target> PickAsync(CancellationToken ct = default)
    {
        var home = await HomeAsync();
        var health = home.Configured ? await HomeHealthAsync(home, ct: ct) : null;
        var ahead = Outdated(health) && home.Fallback && ServerAhead(health, await LocalHealthAsync(ct));
        return Choose(home.Configured, health is not null, home.Fallback, ahead) switch
        {
            true => new Target(home.Url, home.Token, true),
            false => new Target(LocalUrl, null, false),
            null => throw new RendererException("Renderer w domu nie odpowiada, a zapas na serwerze jest wyłączony (Studio → Renderer filmów). Film poczeka na kolejną próbę."),
        };
    }

    /// <summary>Stan renderera, który teraz dostałby zadanie; null = żaden nie odpowiada.</summary>
    public async Task<Health?> HealthAsync(CancellationToken ct = default)
    {
        try { return await HealthOfAsync(await PickAsync(ct), ct); }
        catch (RendererException) { return null; }
    }

    public async Task<Health?> LocalHealthAsync(CancellationToken ct = default) => await HealthOfAsync(new Target(LocalUrl, null, false), ct);

    private async Task<Health?> HealthOfAsync(Target t, CancellationToken ct)
    {
        try
        {
            using var req = Request(HttpMethod.Get, t, "/health");
            using var resp = await Http(TimeSpan.FromSeconds(5)).SendAsync(req, ct);
            return resp.IsSuccessStatusCode ? await resp.Content.ReadFromJsonAsync<Health>(Json, ct) : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException) { return null; }
    }

    // ── Zadania ──────────────────────────────────────────────────────

    public sealed record TtsScene(int Index, string Text, bool Regenerate, string Pace = "");
    public sealed record TtsResult(List<TtsSceneResult> Scenes);
    public sealed record TtsSceneResult(int DurationMs, int Words);

    /// <summary>Głos scen → scene-N.mp3 + timeline.json w katalogu filmu (z domu wracają do Portalu).</summary>
    /// <param name="display">Napisy: słowo wypowiedziane (małe litery) → zapis, np. „ej-aj” → „AI” (słownik wymowy).</param>
    public async Task<TtsResult> TtsAsync(string slug, object voice, StudioMedia.Credentials credentials, IEnumerable<TtsScene> scenes, CancellationToken ct,
        IReadOnlyDictionary<string, string>? display = null)
    {
        var t = await PickAsync(ct);
        if (t.Home) await PushAsync(t, $"episodes/{slug}", IsEpisodeInput, ct);
        var r = await PostAsync<TtsResult>(t, "/tts", new { slug, voice, credentials, scenes, display = display ?? new Dictionary<string, string>() }, TimeSpan.FromMinutes(10), ct);
        if (t.Home) await PullAsync(t, $"episodes/{slug}", IsVoiceOutput, mirror: false, ct);
        return r;
    }

    /// <summary>Próbka głosu (MP3) do odsłuchu w panelu.</summary>
    public async Task<byte[]> PreviewVoiceAsync(object voice, StudioMedia.Credentials credentials, string text, CancellationToken ct = default)
    {
        var t = await PickAsync(ct);
        using var req = Request(HttpMethod.Post, t, "/preview-voice");
        req.Content = JsonContent.Create(new { voice, credentials, text }, options: Json);
        using var resp = await Send(t, req, TimeSpan.FromSeconds(60), ct);
        if (!resp.IsSuccessStatusCode) throw new RendererException(await ErrorOf(resp, ct));
        return await resp.Content.ReadAsByteArrayAsync(ct);
    }

    public sealed record RenderResult(double DurationSeconds, double RenderSeconds)
    {
        /// <summary>Film ma lektora (starszy renderer tego nie zwraca — po tym poznajemy, że pominąłby głos w gotowej reklamie).</summary>
        public bool Voice { get; init; }
        /// <summary>Film powstał w domu i tam zostaje.</summary>
        [JsonIgnore] public bool Home { get; init; }
    }

    /// <summary>episode.json + timeline.json → video.mp4 (h264, 1080×1920). Czeka w kolejce renderera.</summary>
    public async Task<RenderResult> RenderAsync(string slug, CancellationToken ct)
    {
        var t = await PickAsync(ct);
        await PushInputsAsync(t, slug, ct);
        var r = await PostAsync<RenderResult>(t, "/render", new { slug }, TimeSpan.FromMinutes(45), ct);
        return r with { Home = t.Home };
    }

    public sealed record Still(int Scene, double Ratio, int Frame, string Jpeg);
    public sealed record StillsResult(List<Still> Stills);

    /// <summary>Po 2 klatki z każdej sceny (35% i 80%, JPEG pół rozdzielczości) — do kontroli przez AI.</summary>
    public async Task<StillsResult> StillsAsync(string slug, CancellationToken ct)
    {
        var t = await PickAsync(ct);
        await PushInputsAsync(t, slug, ct);
        return await PostAsync<StillsResult>(t, "/stills", new { slug }, TimeSpan.FromMinutes(20), ct);
    }

    private sealed record PngResult(string Png);

    /// <summary>Grafika posta 4:5 (PNG). props.screenImage = "sources/hantly/screens/x.png" dla prawdziwego zrzutu.</summary>
    public async Task<byte[]> PostImageAsync(object props, CancellationToken ct)
    {
        var t = await PickAsync(ct);
        await PushInputsAsync(t, null, ct);
        return Convert.FromBase64String((await PostAsync<PngResult>(t, "/post", new { props }, TimeSpan.FromMinutes(5), ct)).Png);
    }

    public sealed record ScreenPage(string Path, string? As);
    public sealed record Shot(string File, string Path, string Pattern, string As, int W, int H, string Title, string Text, string Thumb);
    public sealed record Skipped(string Path, string Reason);
    public sealed record ScreensResult(List<Shot> Shots, List<Skipped> Skipped);

    /// <summary>
    /// Zrzuty jednego widoku aplikacji (role: trainer | client) przez jednorazowy link wejścia na konto demo.
    /// Renderer podmienia tylko pliki tego widoku — drugi zostaje. Z domu zrzuty wracają do Portalu.
    /// </summary>
    public async Task<ScreensResult> ScreensAsync(string dir, string role, string entryUrl, IEnumerable<string> hideEmails,
        IEnumerable<ScreenPage> pages, CancellationToken ct)
    {
        var t = await PickAsync(ct);
        var screens = $"sources/{dir}/screens";
        if (t.Home) await PushAsync(t, screens, IsPng, ct);
        var r = await PostAsync<ScreensResult>(t, "/screens", new
        {
            dir, mode = "sso", role,
            entries = role == "client" ? (object)new { client = entryUrl } : new { trainer = entryUrl },
            hideEmails, pages,
        }, TimeSpan.FromMinutes(20), ct);
        if (t.Home) await PullAsync(t, screens, IsPng, mirror: true, ct);
        return r;
    }

    public sealed record TipShot(string File, int W, int H, TipBox? Box);
    public sealed record TipBox(double X, double Y, double W, double H);
    public sealed record TipResult(List<TipShot> Shots);

    /// <summary>
    /// Kroki poradnika: robot wchodzi na konto demo (jednorazowy link) i robi zrzut przed każdym stuknięciem, z położeniem
    /// przycisku. Pliki tip-N.png lądują w katalogu odcinka; z domu wracają do Portalu.
    /// </summary>
    public async Task<TipResult> TipAsync(string slug, string role, string entryUrl, IEnumerable<string> hideEmails, IEnumerable<object> steps, CancellationToken ct)
    {
        var t = await PickAsync(ct);
        var r = await PostAsync<TipResult>(t, "/tip", new { slug, role, entry = entryUrl, hideEmails, steps }, TimeSpan.FromMinutes(10), ct);
        if (t.Home) await PullAsync(t, $"episodes/{slug}", IsTipShot, mirror: false, ct);
        return r;
    }

    /// <summary>Zrzut kroku poradnika (tip-1.png …).</summary>
    public static bool IsTipShot(string name) =>
        name.StartsWith("tip-", StringComparison.Ordinal) && name.EndsWith(".png", StringComparison.Ordinal) && int.TryParse(name[4..^4], out _);

    // ── Pliki w domu ─────────────────────────────────────────────────

    /// <summary>Pliki odcinka potrzebne do renderu (bez filmów i plików roboczych).</summary>
    public static bool IsEpisodeInput(string name) =>
        !IsWorkFile(name) && !name.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase);

    /// <summary>Wynik nagrania głosu: timeline.json i scene-N.mp3.</summary>
    public static bool IsVoiceOutput(string name) =>
        name == "timeline.json" || (name.StartsWith("scene-", StringComparison.Ordinal) && name.EndsWith(".mp3", StringComparison.Ordinal));

    private static bool IsPng(string name) => !IsWorkFile(name) && name.EndsWith(".png", StringComparison.OrdinalIgnoreCase);
    private static bool Any(string name) => !IsWorkFile(name);

    /// <summary>Tak samo jak w server.mjs: pliki w trakcie zapisu i klatki kontrolne nie są danymi.</summary>
    public static bool IsWorkFile(string name) =>
        name.StartsWith('_') || name.StartsWith('.') || name.Contains(".tmp", StringComparison.Ordinal) || name.Contains(".upload-", StringComparison.Ordinal);

    /// <summary>Przed renderem w domu: odcinek, biblioteka dźwięków i zrzuty aplikacji (tylko zmienione pliki).</summary>
    private async Task PushInputsAsync(Target t, string? slug, CancellationToken ct)
    {
        if (!t.Home) return;
        if (slug is not null) await PushAsync(t, $"episodes/{slug}", IsEpisodeInput, ct);
        await PushAsync(t, "library", Any, ct);
        await PushAsync(t, $"sources/{StudioScreens.Dir}/screens", IsPng, ct);
    }

    public sealed record RemoteFile(string Name, long Size, string? Sha256);
    private sealed record ListResult(List<RemoteFile> Files);

    public async Task<List<RemoteFile>> ListAsync(Target t, string dir, CancellationToken ct) =>
        (await PostAsync<ListResult>(t, "/list", new { dir }, TimeSpan.FromMinutes(2), ct)).Files;

    /// <summary>Wysyła do renderera pliki z katalogu Studia, których tam nie ma albo są inne.</summary>
    public async Task<int> PushAsync(Target t, string dir, Func<string, bool> include, CancellationToken ct)
    {
        var local = Path.Combine(DataDir, dir);
        if (!Directory.Exists(local)) return 0;
        var remote = (await ListAsync(t, dir, ct)).ToDictionary(f => f.Name, StringComparer.Ordinal);
        var sent = 0;
        foreach (var path in Directory.EnumerateFiles(local))
        {
            var name = Path.GetFileName(path);
            if (!include(name)) continue;
            if (remote.TryGetValue(name, out var r) && r.Size == new FileInfo(path).Length && (r.Sha256 is null || r.Sha256 == await Sha256Async(path, ct)))
                continue;
            await PutFileAsync(t, $"{dir}/{name}", path, ct);
            sent++;
        }
        if (sent > 0) logger.LogInformation("Studio: do renderera {Where} wysłano {Count} plików ({Dir}).", t.Label, sent, dir);
        return sent;
    }

    /// <summary>Pobiera od renderera pliki, których Portal nie ma albo ma inne; mirror = usuwa lokalne, których tam już nie ma.</summary>
    public async Task<int> PullAsync(Target t, string dir, Func<string, bool> include, bool mirror, CancellationToken ct)
    {
        var local = Path.Combine(DataDir, dir);
        Directory.CreateDirectory(local);
        var remote = (await ListAsync(t, dir, ct)).Where(f => include(f.Name)).ToList();
        var got = 0;
        foreach (var f in remote)
        {
            var path = Path.Combine(local, f.Name);
            if (File.Exists(path) && new FileInfo(path).Length == f.Size && (f.Sha256 is null || f.Sha256 == await Sha256Async(path, ct))) continue;
            using var req = Request(HttpMethod.Get, t, $"/files/{dir}/{Uri.EscapeDataString(f.Name)}");
            using var resp = await Send(t, req, TimeSpan.FromMinutes(10), ct, HttpCompletionOption.ResponseHeadersRead);
            if (!resp.IsSuccessStatusCode) throw new RendererException($"Nie udało się pobrać {f.Name} od renderera {t.Label}: {await ErrorOf(resp, ct)}");
            var tmp = path + ".download";
            await using (var file = File.Create(tmp)) await (await resp.Content.ReadAsStreamAsync(ct)).CopyToAsync(file, ct);
            File.Move(tmp, path, overwrite: true);
            got++;
        }
        if (mirror)
        {
            var names = remote.Select(f => f.Name).ToHashSet(StringComparer.Ordinal);
            foreach (var path in Directory.EnumerateFiles(local).Where(p => include(Path.GetFileName(p)) && !names.Contains(Path.GetFileName(p))))
                File.Delete(path);
        }
        return got;
    }

    public async Task PutFileAsync(Target t, string rel, string path, CancellationToken ct)
    {
        await using var stream = File.OpenRead(path);
        using var req = Request(HttpMethod.Put, t, "/files/" + EscapePath(rel));
        req.Content = new StreamContent(stream);
        req.Content.Headers.ContentLength = stream.Length;
        using var resp = await Send(t, req, TimeSpan.FromMinutes(30), ct);
        if (!resp.IsSuccessStatusCode) throw new RendererException($"Renderer {t.Label} nie przyjął pliku {rel}: {await ErrorOf(resp, ct)}");
    }

    /// <summary>Usuwa film (albo plik) w domu; błąd tylko w logu — w domu miejsca nie brakuje.</summary>
    public async Task DeleteHomeAsync(string rel)
    {
        var home = await HomeAsync();
        if (!home.Configured) return;
        try
        {
            var t = new Target(home.Url, home.Token, true);
            using var req = Request(HttpMethod.Delete, t, "/files/" + EscapePath(rel));
            using var resp = await Send(t, req, TimeSpan.FromSeconds(30), CancellationToken.None);
        }
        catch (RendererException ex) { logger.LogInformation("Studio: nie usunięto {Rel} w domu: {Message}", rel, ex.Message); }
    }

    /// <summary>Plik z domu jako strumień dla przeglądarki albo Meta (z Range). Null = dom nieustawiony.</summary>
    public async Task<IResult?> ProxyHomeAsync(HttpContext ctx, string rel, string contentType, string? downloadName)
    {
        var home = await HomeAsync();
        if (!home.Configured) return null;
        var t = new Target(home.Url, home.Token, true);
        var req = Request(HttpMethod.Get, t, "/files/" + EscapePath(rel));
        if (ctx.Request.Headers.Range.ToString() is { Length: > 0 } range) req.Headers.TryAddWithoutValidation("Range", range);
        HttpResponseMessage resp;
        try { resp = await Send(t, req, Timeout.InfiniteTimeSpan, ctx.RequestAborted, HttpCompletionOption.ResponseHeadersRead); }
        catch (RendererException)
        {
            req.Dispose();
            return Results.Problem(statusCode: 503, title: "Film jest na serwerze w domu, który teraz nie odpowiada. Spróbuj, gdy wróci internet w domu.");
        }
        return new HomeFileResult(req, resp, contentType, downloadName);
    }

    private sealed class HomeFileResult(HttpRequestMessage req, HttpResponseMessage resp, string contentType, string? downloadName) : IResult
    {
        public async Task ExecuteAsync(HttpContext ctx)
        {
            using (req)
            using (resp)
            {
                var res = ctx.Response;
                res.StatusCode = (int)resp.StatusCode;
                if (!resp.IsSuccessStatusCode && resp.StatusCode != HttpStatusCode.RequestedRangeNotSatisfiable)
                {
                    res.StatusCode = resp.StatusCode == HttpStatusCode.NotFound ? 404 : 502;
                    return;
                }
                res.ContentType = contentType;
                res.Headers.AcceptRanges = "bytes";
                if (resp.Content.Headers.ContentLength is { } len) res.ContentLength = len;
                if (resp.Content.Headers.ContentRange is { } cr) res.Headers.ContentRange = cr.ToString();
                if (downloadName is not null) res.Headers.ContentDisposition = $"attachment; filename=\"{downloadName}\"";
                await (await resp.Content.ReadAsStreamAsync(ctx.RequestAborted)).CopyToAsync(res.Body, ctx.RequestAborted);
            }
        }
    }

    // Skróty plików lokalnych (biblioteka i odcinki porównywane przed każdym renderem).
    private static readonly ConcurrentDictionary<string, (long Size, DateTime Modified, string Sha)> Hashes = new();

    private static async Task<string> Sha256Async(string path, CancellationToken ct)
    {
        var fi = new FileInfo(path);
        if (Hashes.TryGetValue(path, out var c) && c.Size == fi.Length && c.Modified == fi.LastWriteTimeUtc) return c.Sha;
        await using var s = File.OpenRead(path);
        var sha = Convert.ToHexStringLower(await SHA256.HashDataAsync(s, ct));
        Hashes[path] = (fi.Length, fi.LastWriteTimeUtc, sha);
        return sha;
    }

    private static string EscapePath(string rel) => string.Join('/', rel.Split('/').Select(Uri.EscapeDataString));

    // ── HTTP ──────────────────────────────────────────────────────────

    private HttpClient Http(TimeSpan timeout)
    {
        var h = httpFactory.CreateClient(HttpClientName);
        h.Timeout = timeout;
        return h;
    }

    private static HttpRequestMessage Request(HttpMethod method, Target t, string path)
    {
        var req = new HttpRequestMessage(method, t.Url + path);
        if (t.Token is { Length: > 0 } token) req.Headers.TryAddWithoutValidation(TokenHeader, token);
        return req;
    }

    private async Task<HttpResponseMessage> Send(Target t, HttpRequestMessage req, TimeSpan timeout, CancellationToken ct,
        HttpCompletionOption completion = HttpCompletionOption.ResponseContentRead)
    {
        try
        {
            var resp = await Http(timeout).SendAsync(req, completion, ct);
            if (t.Home && resp.StatusCode == HttpStatusCode.Unauthorized)
            {
                resp.Dispose();
                throw new RendererException("Renderer w domu odrzucił token — wpisz ten sam token w Studiu i u niego (RENDERER_TOKEN).");
            }
            return resp;
        }
        catch (HttpRequestException ex)
        {
            if (t.Home) MarkHomeDown(t.Url);
            throw new RendererException(t.Home
                ? $"Renderer w domu nie odpowiada ({t.Url}): {ex.Message}. Następna próba pójdzie do renderera na serwerze, jeśli zapas jest włączony."
                : $"Renderer nie odpowiada ({t.Url}): {ex.Message}. Sprawdź Panel → Aktualizacje → Renderer filmów.");
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new RendererException($"Renderer {t.Label} nie skończył w {timeout.TotalMinutes:0} min.");
        }
    }

    private async Task<T> PostAsync<T>(Target t, string path, object body, TimeSpan timeout, CancellationToken ct)
    {
        using var req = Request(HttpMethod.Post, t, path);
        req.Content = JsonContent.Create(body, options: Json);
        using var resp = await Send(t, req, timeout, ct);
        if (!resp.IsSuccessStatusCode) throw new RendererException(await ErrorOf(resp, ct));
        return await resp.Content.ReadFromJsonAsync<T>(Json, ct) ?? throw new RendererException("Renderer zwrócił pustą odpowiedź.");
    }

    private sealed record ErrorBody([property: JsonPropertyName("error")] string? Error);

    private static async Task<string> ErrorOf(HttpResponseMessage resp, CancellationToken ct)
    {
        var text = await resp.Content.ReadAsStringAsync(ct);
        try { if (JsonSerializer.Deserialize<ErrorBody>(text)?.Error is { Length: > 0 } e) return e; }
        catch (JsonException) { /* nie-JSON */ }
        return $"Renderer odpowiedział HTTP {(int)resp.StatusCode}.";
    }
}

/// <summary>Błąd renderera z czytelnym komunikatem dla właściciela.</summary>
public class RendererException(string message) : Exception(message);
