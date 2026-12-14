namespace PTScheduler.Portal.Services;

/// <summary>
/// Publiczny adres Portalu do linków w e-mailach, SMS-ach i odpowiedziach dla aplikacji trenerów.
/// docker-compose przekazuje pusty <c>Portal__PublicUrl</c>, gdy zmienna nie jest ustawiona — wtedy hantly.pl,
/// a nie adres względny (taki link otwierał się w aplikacji trenera i kończył na „Tej strony nie ma”).
/// </summary>
public static class PortalUrls
{
    public const string Default = "https://hantly.pl";

    public static string Public(IConfiguration config) =>
        (config.GetValue<string>("Portal:PublicUrl") is { Length: > 0 } pub ? pub : Default).TrimEnd('/');

    /// <summary>
    /// Adres strony do linków w treści (mapa strony, adresy kanoniczne, robots.txt): Portal:PublicUrl, a bez niego adres zapytania —
    /// zawsze https poza localhost. Portal stoi za serwerem pośredniczącym, więc zapytanie widzi jako http; adresy http w mapie
    /// strony i kanonicznych kończyły się w Search Console jako „Strona zawiera przekierowanie”.
    /// </summary>
    public static string ForRequest(IConfiguration config, string requestBase)
    {
        var raw = config.GetValue<string>("Portal:PublicUrl") is { Length: > 0 } pub ? pub : requestBase;
        if (!Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var u)) return Default;
        var local = u.IsLoopback || u.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || System.Net.IPAddress.TryParse(u.Host, out _);
        var b = new UriBuilder(u) { Path = "", Query = "", Fragment = "" };
        if (!local && b.Scheme == Uri.UriSchemeHttp) { b.Scheme = Uri.UriSchemeHttps; b.Port = -1; }
        return b.Uri.GetLeftPart(UriPartial.Authority);
    }
}
