using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using PTScheduler.Portal.Data;
using PTScheduler.Portal.Entities;
using K = PTScheduler.Portal.Services.SiteSettingsService.Keys;

namespace PTScheduler.Portal.Services.Social;

/// <summary>
/// Strona „link w bio” (hantly.pl/linki): nagłówek, przyciski i ostatnie posty. Przyciski prowadzące na stronę Hantly
/// idą przez linki śledzące (kanał „bio”), więc w „Linki i wyniki” widać, który przycisk przynosi rejestracje.
/// Wejścia na samą stronę liczy stały link „Strona link w bio — wejścia”.
/// </summary>
public class BioService(IDbContextFactory<PortalDbContext> dbFactory, SiteSettingsService settings, LinkService links,
    IHttpClientFactory http, IMemoryCache cache, ILogger<BioService> log)
{
    /// <summary>Ile postów pokazuje siatka (3 kolumny × 3 rzędy).</summary>
    public const int PostCount = 9;
    /// <summary>Miniatura w siatce (najdłuższy bok w px): wystarczy na ekran telefonu 3× gęstszy.</summary>
    public const int ThumbSide = 480;
    private static readonly SemaphoreSlim SeedLock = new(1, 1);

    public const string Path = LinkService.BioViewsTarget;
    public const string DefaultTitle = "Hantly";
    public const string DefaultText = "Aplikacja dla trenerów personalnych: zapisy, plany treningowe i płatności w jednym miejscu — pod Twoją marką.";

    public static readonly (string Icon, string Label)[] Icons =
    [
        ("bi-rocket-takeoff", "Start"), ("bi-arrow-right", "Strzałka"), ("bi-phone", "Telefon"), ("bi-stars", "AI"),
        ("bi-tag", "Cennik"), ("bi-play-circle", "Film"), ("bi-chat-dots", "Kontakt"), ("bi-gift", "Prezent"),
        ("bi-instagram", "Instagram"), ("bi-facebook", "Facebook"), ("bi-youtube", "YouTube"), ("bi-tiktok", "TikTok"), ("bi-link-45deg", "Link")
    ];

    public sealed record Settings(string Title, string Text, bool ShowPosts);
    public sealed record Item(BioItem Row, string Href, bool External, int Clicks);
    /// <summary>Kafelek posta. Image null — brak grafiki (strona pokazuje kafelek z tytułem).</summary>
    public sealed record Post(string? Image, string Href, string Title, bool Video, DateTime At);
    public sealed record Page(Settings Settings, List<Item> Items, List<Post> Posts);

    public string Url => links.Base + Path;

    public async Task<Settings> SettingsAsync()
    {
        var title = await settings.GetAsync(K.BioTitle);
        var text = await settings.GetAsync(K.BioText);
        var posts = await settings.GetAsync(K.BioShowPosts);
        return new Settings(string.IsNullOrWhiteSpace(title) ? DefaultTitle : title, string.IsNullOrWhiteSpace(text) ? DefaultText : text, posts != "0");
    }

    public async Task SaveSettingsAsync(string title, string text, bool showPosts)
    {
        await settings.SetAsync(K.BioTitle, Clip(title.Trim(), 60));
        await settings.SetAsync(K.BioText, Clip(text.Trim(), 300));
        await settings.SetAsync(K.BioShowPosts, showPosts ? "1" : "0");
    }

    /// <summary>Pełny adres https:// albo ścieżka na stronie Hantly; inne odrzucamy.</summary>
    public static string? NormalizeTarget(string? target)
    {
        var t = (target ?? "").Trim();
        if (t.StartsWith('/')) return LinkService.SafeTarget(t) == t ? t : null;
        return Uri.TryCreate(t, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && t.Length <= 500 ? u.ToString() : null;
    }

    public async Task<List<Item>> ItemsAsync(bool enabledOnly)
    {
        await EnsureDefaultsAsync();
        await using var db = await dbFactory.CreateDbContextAsync();
        var q = db.BioItems.AsNoTracking();
        if (enabledOnly) q = q.Where(i => i.Enabled);
        var rows = await q.OrderBy(i => i.Order).ThenBy(i => i.Id).ToListAsync();
        // Publiczna strona: ten sam przycisk tylko raz (np. gdy coś dodało go dwa razy).
        if (enabledOnly) rows = rows.DistinctBy(SameKey).ToList();
        var ids = rows.Where(r => r.LinkId != null).Select(r => r.LinkId!.Value).ToList();
        var linkRows = await db.TrackedLinks.AsNoTracking().Where(l => ids.Contains(l.Id)).ToDictionaryAsync(l => l.Id);
        return rows.Select(r =>
        {
            var external = !r.Target.StartsWith('/');
            var link = r.LinkId is int id ? linkRows.GetValueOrDefault(id) : null;
            var href = external ? r.Target : link is not null ? $"/go/{link.Code}" : r.Target;
            return new Item(r, href, external, link?.Clicks ?? 0);
        }).ToList();
    }

    private static string SameKey(BioItem r) => r.Title.Trim().ToLowerInvariant() + "\n" + r.Target.Trim().TrimEnd('/').ToLowerInvariant();

    /// <summary>
    /// Pierwsze wejście: gotowe przyciski, żeby strona od razu miała sens. Tylko raz (znacznik w ustawieniach) i pod blokadą —
    /// kilka jednoczesnych wejść (np. podgląd linku przez Instagrama i Facebooka) dodawało je wcześniej podwójnie.
    /// Usunięcie wszystkich przycisków w panelu ich nie przywraca. Przy pierwszym uruchomieniu po tej zmianie usuwa powtórzenia.
    /// </summary>
    private async Task EnsureDefaultsAsync()
    {
        if (await settings.GetAsync(K.BioSeeded) == "1") return;
        await SeedLock.WaitAsync();
        try
        {
            if (await settings.GetAsync(K.BioSeeded) == "1") return;
            await using var db = await dbFactory.CreateDbContextAsync();
            if (!await db.BioItems.AnyAsync())
            {
                var defaults = new (string Title, string? Sub, string Target, string Icon, bool Highlight)[]
                {
                    ("Zbuduj swoją aplikację za darmo", "Gotowa w kilka minut", "/register", "bi-rocket-takeoff", true),
                    ("Zobacz, co potrafi", "Zapisy, plany, płatności, asystent AI", "/#funkcje", "bi-phone", false),
                    ("Cennik", null, "/#cennik", "bi-tag", false),
                    ("Dla trenera personalnego", null, "/aplikacja-dla-trenera-personalnego", "bi-arrow-right", false)
                };
                var order = 0;
                foreach (var d in defaults)
                {
                    var link = await links.CreateAsync($"Bio: {d.Title}", "bio", d.Target);
                    db.BioItems.Add(new BioItem { Title = d.Title, Subtitle = d.Sub, Target = d.Target, Icon = d.Icon, Highlight = d.Highlight, Order = order++, LinkId = link.Link?.Id });
                }
                await db.SaveChangesAsync();
            }
            // Jednorazowo: sprzątanie po dawnym podwójnym dodaniu gotowych przycisków.
            else await RemoveDuplicatesAsync();
            await settings.SetAsync(K.BioSeeded, "1");
        }
        finally { SeedLock.Release(); }
    }

    /// <summary>Usuwa powtórzone przyciski (ten sam tekst i adres) — zostaje najstarszy. Zwraca, ile usunięto.</summary>
    public async Task<int> RemoveDuplicatesAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var rows = await db.BioItems.OrderBy(i => i.Order).ThenBy(i => i.Id).ToListAsync();
        var extra = rows.GroupBy(SameKey).SelectMany(g => g.OrderBy(r => r.Id).Skip(1)).ToList();
        if (extra.Count == 0) return 0;
        db.BioItems.RemoveRange(extra);
        var left = rows.Except(extra).ToList();
        for (var k = 0; k < left.Count; k++) left[k].Order = k;
        await db.SaveChangesAsync();
        foreach (var r in extra)
            if (r.LinkId is int lid && !left.Any(l => l.LinkId == lid)) await links.ArchiveAsync(lid, true);
        return extra.Count;
    }

    public async Task<(bool Ok, string Message)> SaveItemAsync(int? id, string title, string? subtitle, string target, string icon, bool highlight, bool enabled)
    {
        title = Clip((title ?? "").Trim(), 80);
        if (title.Length == 0) return (false, "Wpisz tekst przycisku.");
        if (NormalizeTarget(target) is not { } normalized) return (false, "Adres: ścieżka na stronie Hantly (np. /register) albo pełny adres zaczynający się od https://.");
        if (!Icons.Any(i => i.Icon == icon)) icon = "bi-arrow-right";
        subtitle = string.IsNullOrWhiteSpace(subtitle) ? null : Clip(subtitle.Trim(), 120);
        await using var db = await dbFactory.CreateDbContextAsync();
        var row = id is int x ? await db.BioItems.FirstOrDefaultAsync(i => i.Id == x) : null;
        if (row is null)
        {
            row = new BioItem { Order = (await db.BioItems.MaxAsync(i => (int?)i.Order) ?? -1) + 1 };
            db.BioItems.Add(row);
        }
        row.Title = title; row.Subtitle = subtitle; row.Icon = icon; row.Highlight = highlight; row.Enabled = enabled;
        if (row.Target != normalized || (row.LinkId is null && normalized.StartsWith('/')))
        {
            row.Target = normalized;
            if (normalized.StartsWith('/'))
            {
                // Nowy cel — nowy link, żeby stare wyniki zostały przy starym celu.
                var (link, _) = await links.CreateAsync($"Bio: {title}", "bio", normalized);
                row.LinkId = link?.Id;
            }
            else row.LinkId = null;
        }
        else if (row.LinkId is int lid) await links.UpdateAsync(lid, $"Bio: {title}", row.Target);
        await db.SaveChangesAsync();
        return (true, "Zapisano przycisk.");
    }

    public async Task DeleteItemAsync(int id)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var row = await db.BioItems.FirstOrDefaultAsync(i => i.Id == id);
        if (row is null) return;
        db.BioItems.Remove(row);
        await db.SaveChangesAsync();
        if (row.LinkId is int lid) await links.ArchiveAsync(lid, true);
    }

    public async Task MoveAsync(int id, int delta)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var rows = await db.BioItems.OrderBy(i => i.Order).ThenBy(i => i.Id).ToListAsync();
        var i = rows.FindIndex(r => r.Id == id);
        var j = i + delta;
        if (i < 0 || j < 0 || j >= rows.Count) return;
        (rows[i], rows[j]) = (rows[j], rows[i]);
        for (var k = 0; k < rows.Count; k++) rows[k].Order = k;
        await db.SaveChangesAsync();
    }

    /// <summary>
    /// Publiczna strona: ustawienia, włączone przyciski i ostatnie posty. Posty: z Instagrama (także dodane w telefonie i rolki,
    /// z miniaturą przez nasz serwer) oraz opublikowane z panelu; grafika z panelu ma pierwszeństwo, ten sam post tylko raz.
    /// </summary>
    public async Task<Page> PageAsync()
    {
        var s = await SettingsAsync();
        var items = await ItemsAsync(enabledOnly: true);
        var posts = s.ShowPosts ? await PostsAsync() : [];
        return new Page(s, items, posts);
    }

    public async Task<List<Post>> PostsAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var media = await db.InstagramMedia.AsNoTracking()
            .Where(m => m.Platform == "instagram" && m.Permalink != null && m.MediaType != "STORY")
            .OrderByDescending(m => m.PostedAt).Take(PostCount * 2)
            .Select(m => new { m.Id, m.MediaType, m.Caption, m.Permalink, m.ThumbnailUrl, m.PostedAt, m.PostId }).ToListAsync();
        var ours = await db.InstagramPosts.AsNoTracking()
            .Where(p => p.Status == InstagramPostStatus.Published && p.Permalink != null && p.Kind != InstagramPostKind.Story)
            .OrderByDescending(p => p.PublishedAt).Take(PostCount * 2)
            .Select(p => new { p.Id, p.Title, p.Permalink, p.PublishedAt, p.Kind }).ToListAsync();
        var postIds = ours.Select(p => p.Id).Concat(media.Where(m => m.PostId != null).Select(m => m.PostId!.Value)).Distinct().ToList();
        var titles = await db.InstagramPosts.AsNoTracking().Where(p => postIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Title);
        var images = (await db.InstagramAssets.AsNoTracking().Where(a => postIds.Contains(a.PostId) && a.Kind == "image" && a.Data != null)
                .Select(a => new { a.PostId, a.Order, a.Token }).ToListAsync())
            .GroupBy(a => a.PostId).ToDictionary(g => g.Key, g => g.OrderBy(a => a.Order).First().Token);
        string? Own(int? postId) => postId is int id && images.TryGetValue(id, out var t) ? $"/media/ig/{t}.jpg?w={ThumbSide}" : null;

        var list = new List<Post>();
        foreach (var m in media)
        {
            var title = m.PostId is int pid && titles.TryGetValue(pid, out var t) && !string.IsNullOrWhiteSpace(t) ? t : CaptionTitle(m.Caption);
            var image = Own(m.PostId) ?? (SafeThumbUrl(m.ThumbnailUrl) is not null ? $"/media/bio/{m.Id}.jpg" : null);
            list.Add(new Post(image, m.Permalink!, title, m.MediaType == "VIDEO", m.PostedAt));
        }
        var linked = media.Where(m => m.PostId != null).Select(m => m.PostId!.Value).ToHashSet();
        foreach (var p in ours.Where(p => !linked.Contains(p.Id)))
            list.Add(new Post(Own(p.Id), p.Permalink!, p.Title, p.Kind == InstagramPostKind.Reel, p.PublishedAt ?? DateTime.MinValue));

        return list.OrderByDescending(p => p.At).DistinctBy(p => p.Href.TrimEnd('/').ToLowerInvariant()).Take(PostCount).ToList();
    }

    /// <summary>Tytuł z opisu posta: pierwsza niepusta linia bez hasztagów, do 80 znaków.</summary>
    public static string CaptionTitle(string? caption)
    {
        var line = (caption ?? "").Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(l => string.Join(' ', l.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => !w.StartsWith('#'))))
            .FirstOrDefault(l => l.Length > 0) ?? "";
        return line.Length == 0 ? "Post na Instagramie" : line.Length > 80 ? line[..79].TrimEnd() + "…" : line;
    }

    /// <summary>Adres miniatury z Instagrama, o ile to https na serwerach Meta (nic innego nie pobieramy).</summary>
    public static Uri? SafeThumbUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps
        && (u.Host.EndsWith(".cdninstagram.com", StringComparison.OrdinalIgnoreCase) || u.Host.EndsWith(".fbcdn.net", StringComparison.OrdinalIgnoreCase))
            ? u : null;

    /// <summary>
    /// Miniatura posta z Instagrama przez nasz serwer: adresy Meta wygasają, a odwiedzający nie łączy się z serwerami Meta.
    /// Pamiętana 6 godzin; tylko posty z naszego konta.
    /// </summary>
    public async Task<byte[]?> PostThumbAsync(string mediaId, CancellationToken ct = default)
    {
        if (mediaId.Length is 0 or > 40 || !mediaId.All(char.IsAsciiDigit)) return null;
        var key = "bio-thumb:" + mediaId;
        if (cache.TryGetValue(key, out byte[]? hit)) return hit;
        await using var db = await dbFactory.CreateDbContextAsync();
        var url = await db.InstagramMedia.AsNoTracking().Where(m => m.Id == mediaId && m.Platform == "instagram").Select(m => m.ThumbnailUrl).FirstOrDefaultAsync(ct);
        if (SafeThumbUrl(url) is not { } uri) return null;
        byte[]? result = null;
        try
        {
            var client = http.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(15);
            using var res = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct);
            var type = res.Content.Headers.ContentType?.MediaType ?? "";
            if (res.IsSuccessStatusCode && type.StartsWith("image/") && (res.Content.Headers.ContentLength ?? 0) <= 8_000_000)
            {
                var bytes = await res.Content.ReadAsByteArrayAsync(ct);
                if (bytes.Length is > 0 and <= 8_000_000 && InstagramRules.ImageSize(bytes).W > 0)
                    result = BrandArt.Thumbnail(bytes, ThumbSide);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { log.LogInformation("Miniatura posta {Id}: {Error}", mediaId, ex.Message); }
        // Nieudane pobranie też pamiętamy (krócej), żeby nie pytać Meta przy każdym wejściu.
        cache.Set(key, result, result is null ? TimeSpan.FromMinutes(10) : TimeSpan.FromHours(6));
        return result;
    }

    /// <summary>Wejście na stronę (bez botów) — licznik stałego linku „bio”.</summary>
    public async Task CountViewAsync(string? userAgent)
    {
        if (LinkService.IsBot(userAgent)) return;
        var link = await links.FixedAsync("bio", "Strona link w bio — wejścia", Path);
        await links.CountAsync(link.Id);
    }

    private static string Clip(string s, int max) => s.Length > max ? s[..max] : s;
}
