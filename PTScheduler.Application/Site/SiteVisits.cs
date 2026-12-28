using System.Text.RegularExpressions;

namespace PTScheduler.Application.Site;

/// <summary>Co liczymy na stronie trenera — zawsze jako dzienne sumy.</summary>
public static class SiteStatKinds
{
    /// <summary>Wejście z zewnątrz (klucz: skąd).</summary>
    public const string Visit = "wejscie";
    /// <summary>Wejście z telefonu.</summary>
    public const string Phone = "telefon";
    /// <summary>Otwarta rezerwacja albo zapis na zajęcia (klucz: skąd).</summary>
    public const string Start = "start";
    /// <summary>Umówione pierwsze spotkanie (klucz: skąd).</summary>
    public const string Booking = "zapis";
    /// <summary>Nowa osoba zapisana na zajęcia grupowe (klucz: skąd).</summary>
    public const string ClassBooking = "zajecia";
    /// <summary>Wysłany formularz „Zostaw kontakt” (klucz: skąd).</summary>
    public const string Contact = "kontakt";
    /// <summary>Cel wybrany w „Jaki masz cel?” przy przejściu do rezerwacji (klucz: nazwa celu).</summary>
    public const string Goal = "cel";
}

/// <summary>
/// Licznik wejść bez ciasteczek: patrzymy tylko na nagłówki, które przeglądarka i tak wysyła przy otwarciu strony,
/// i dopisujemy jedynkę do dziennej sumy. Nie da się więc policzyć „osób”, tylko wejścia.
/// </summary>
public static partial class SiteVisits
{
    public sealed record SourceInfo(string Key, string Name, string Icon);

    public const string Direct = "bezposrednio", Other = "inne";
    /// <summary>Parametr w adresie, którym strona przekazuje źródło do rezerwacji (np. ?z=instagram).</summary>
    public const string Tag = "z";

    public static readonly IReadOnlyList<SourceInfo> Sources =
    [
        new("instagram", "Instagram", "bi-instagram"),
        new("facebook", "Facebook i Messenger", "bi-facebook"),
        new("google", "Google i wyszukiwarki", "bi-google"),
        new("tiktok", "TikTok", "bi-tiktok"),
        new("youtube", "YouTube", "bi-youtube"),
        new("whatsapp", "WhatsApp", "bi-whatsapp"),
        new("polecenie", "Link polecający", "bi-gift"),
        new(Other, "Inne strony", "bi-globe2"),
        new(Direct, "Wpisany adres lub nieznane", "bi-cursor"),
    ];

    public static SourceInfo Info(string key) => Sources.FirstOrDefault(s => s.Key == key) ?? Sources.First(s => s.Key == Other);

    /// <summary>Oznaczenie z adresu (?z=, utm_source) na znane źródło; null, gdy go nie znamy.</summary>
    public static string? FromTag(string? tag)
    {
        var t = tag?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(t)) return null;
        if (Sources.Any(s => s.Key == t)) return t;
        return t switch
        {
            "ig" or "instagram.com" or "instagram_bio" => "instagram",
            "fb" or "meta" or "facebook.com" or "messenger" => "facebook",
            "tt" or "tiktok.com" => "tiktok",
            "yt" or "youtube.com" => "youtube",
            "wa" => "whatsapp",
            "adwords" or "gmb" or "google_maps" => "google",
            _ => null
        };
    }

    /// <param name="tag">Wartość ?z= albo utm_source.</param>
    /// <param name="referrer">Adres strony, z której ktoś przyszedł.</param>
    /// <param name="ownHost">Adres strony trenera — przejście wewnątrz strony to nie źródło.</param>
    public static string Source(string? tag, string? referrer, string? userAgent, string? ownHost, bool googleAd = false)
    {
        if (FromTag(tag) is { } known) return known;
        // Przeglądarki wbudowane w aplikacje często nie mówią, skąd ktoś przyszedł, ale przedstawiają się same.
        var ua = userAgent ?? "";
        if (ua.Contains("Instagram", StringComparison.OrdinalIgnoreCase)) return "instagram";
        if (ua.Contains("FBAN/", StringComparison.Ordinal) || ua.Contains("FBAV/", StringComparison.Ordinal)) return "facebook";
        if (ua.Contains("musical_ly", StringComparison.OrdinalIgnoreCase) || ua.Contains("BytedanceWebview", StringComparison.OrdinalIgnoreCase)) return "tiktok";
        if (googleAd) return "google";

        if (!Uri.TryCreate(referrer, UriKind.Absolute, out var from) || SameHost(from.Host, ownHost)) return Direct;
        var h = from.Host.ToLowerInvariant();
        return h switch
        {
            _ when IsSite(h, "instagram.com") || h.Contains("com.instagram") => "instagram",
            _ when IsSite(h, "facebook.com") || IsSite(h, "fb.com") || IsSite(h, "fb.me") || IsSite(h, "messenger.com") || h.Contains("com.facebook") => "facebook",
            _ when IsSite(h, "tiktok.com") || h.Contains("com.zhiliaoapp") => "tiktok",
            _ when IsSite(h, "youtube.com") || IsSite(h, "youtu.be") => "youtube",
            _ when IsSite(h, "whatsapp.com") || IsSite(h, "wa.me") || h.Contains("com.whatsapp") => "whatsapp",
            _ when h.StartsWith("google.") || h.Contains(".google.") || h.Contains("com.google") || IsSite(h, "bing.com") || IsSite(h, "duckduckgo.com") => "google",
            _ => Other
        };
    }

    /// <summary>Prawdziwe otwarcie strony z zewnątrz — nie przejście po stronie, odświeżenie, podgląd linku ani robot.</summary>
    public static bool IsVisit(string? accept, string? userAgent, string? referrer, string? ownHost,
        string? cacheControl = null, string? purpose = null, string? destination = null)
    {
        if (accept is null || !accept.Contains("text/html", StringComparison.OrdinalIgnoreCase)
            || accept.Contains("blazor-enhanced-nav", StringComparison.OrdinalIgnoreCase)) return false;
        if (IsBot(userAgent)) return false;
        if (purpose?.Contains("prefetch", StringComparison.OrdinalIgnoreCase) == true) return false;
        if (destination is "iframe" or "frame" or "embed" or "object") return false;
        if (cacheControl is not null && (cacheControl.Contains("max-age=0") || cacheControl.Contains("no-cache"))) return false;
        return !Uri.TryCreate(referrer, UriKind.Absolute, out var from) || !SameHost(from.Host, ownHost);
    }

    public static bool IsBot(string? userAgent) =>
        string.IsNullOrWhiteSpace(userAgent) || !userAgent.Contains("Mozilla/", StringComparison.Ordinal) || Bots().IsMatch(userAgent);

    public static bool IsPhone(string? userAgent) =>
        userAgent is not null && (userAgent.Contains("Mobi", StringComparison.OrdinalIgnoreCase) || userAgent.Contains("iPhone", StringComparison.Ordinal));

    private static bool SameHost(string host, string? own) =>
        own is not null && string.Equals(host, own.Split(':')[0], StringComparison.OrdinalIgnoreCase);

    private static bool IsSite(string host, string site) => host == site || host.EndsWith("." + site, StringComparison.Ordinal);

    [GeneratedRegex(@"bot\b|bot/|crawl|spider|slurp|preview|facebookexternalhit|whatsapp/|headless|lighthouse|pingdom|uptime|monitor|curl|wget|python|scrapy", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Bots();
}
