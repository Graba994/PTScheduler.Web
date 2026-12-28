using System.Security.Cryptography;
using System.Text;
using PTScheduler.Application.DTOs;

namespace PTScheduler.Application.Site;

/// <summary>To, co widać po wysłaniu linku na WhatsAppie, Messengerze czy Facebooku: tytuł, opis i dane do obrazka.</summary>
public sealed record LinkPreview(string Title, string Description, LinkPreviewArt Art)
{
    /// <summary>Zmienia się razem z treścią — komunikatory trzymają obrazek po adresie, więc nowa treść = nowy adres.</summary>
    /// <param name="files">Znaczniki czasu plików (logo, zdjęcie).</param>
    public string Version(string files = "") => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Art + "|" + files)))[..10].ToLowerInvariant();

    public static LinkPreview Build(SiteContentDto c, string company, string? logoPath, string? brandAccent)
    {
        var hero = c.LayoutVersion >= 2 ? c.Blocks.FirstOrDefault(b => b.Type == "hero" && b.Visible) : null;
        var eyebrow = c.LayoutVersion >= 2 ? hero?.Eyebrow : c.HeroEyebrow;
        var headline = (c.LayoutVersion >= 2 ? hero?.Title : c.HeroTitle)?.Trim();
        var sub = (c.LayoutVersion >= 2 ? hero?.Subtitle : c.HeroSubtitle)?.Trim();
        var photo = c.LayoutVersion >= 2
            ? hero?.ImageUrl ?? hero?.PosterUrl ?? c.Blocks.FirstOrDefault(b => b.Type == "about" && b.Visible)?.ImageUrl
            : c.HeroImageUrl ?? c.AboutImageUrl;

        var title = !string.IsNullOrWhiteSpace(c.SeoTitle) ? c.SeoTitle.Trim()
            : $"{company} — {(string.IsNullOrWhiteSpace(eyebrow) ? "treningi i zapisy online" : eyebrow.Trim())}";
        var description = !string.IsNullOrWhiteSpace(c.SeoDescription) ? c.SeoDescription.Trim()
            : !string.IsNullOrWhiteSpace(sub) ? sub : $"{company} — treningi, wolne terminy i zapisy online.";

        var theme = SiteWidgets.ThemeOf(c.Theme);
        var accent = !string.IsNullOrWhiteSpace(c.AccentOverride) ? c.AccentOverride!
            : !string.IsNullOrEmpty(theme.Accent) ? theme.Accent : string.IsNullOrWhiteSpace(brandAccent) ? "#0284c7" : brandAccent;
        return new(Shorten(title, 90), Shorten(description, 200), new(company,
            Shorten(string.IsNullOrWhiteSpace(headline) ? company : headline, 90),
            string.IsNullOrWhiteSpace(eyebrow) ? null : Shorten(eyebrow.Trim(), 44),
            string.IsNullOrWhiteSpace(c.StickyCtaLabel) ? "Umów pierwszy trening" : Shorten(c.StickyCtaLabel.Trim(), 34),
            theme.Bg, theme.Surface, theme.Ink, accent, logoPath, photo));
    }

    private static string Shorten(string s, int max)
    {
        s = string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (s.Length <= max) return s;
        var cut = s.LastIndexOf(' ', max - 1);
        return s[..(cut > max / 2 ? cut : max - 1)].TrimEnd(' ', ',', '.', '—', '-') + "…";
    }
}

/// <summary>Treść i kolory obrazka 1200×630 (ścieżki obrazów — względem katalogu strony).</summary>
public sealed record LinkPreviewArt(string Company, string Headline, string? Eyebrow, string Button,
    string Bg, string Surface, string Ink, string Accent, string? LogoPath, string? PhotoPath);
