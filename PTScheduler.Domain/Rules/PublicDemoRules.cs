namespace PTScheduler.Domain.Rules;

/// <summary>
/// Publiczne demo (instancja pokazowa dla odwiedzających hantly.pl): czego goście nie mogą otworzyć.
/// Blokujemy wszystko, co zmienia konto (hasło, e-mail, 2FA, usunięcie), wydaje pieniądze albo łączy się
/// z prawdziwym światem (sklep, płatności, poczta, SMS, Google, wideo, kopie, eksport) i zakładanie nowych kont.
/// </summary>
public static class PublicDemoRules
{
    private static readonly string[] Blocked =
    [
        "/Account/Manage", "/Account/Register", "/Account/ForgotPassword", "/Account/ResetPassword", "/Account/ExternalLogin",
        "/admin/sklep", "/admin/upgrade", "/admin/payments", "/admin/email", "/admin/sms", "/admin/push", "/admin/users",
        "/admin/permissions", "/admin/backup", "/admin/export", "/admin/google-calendar", "/admin/google-meet", "/admin/video",
        "/admin/settings", "/admin/modules", "/admin/audit-logs",
    ];

    /// <summary>Czy gość demo może otworzyć tę ścieżkę (bez adresu serwera, np. „/Account/Manage/Email?x=1”).</summary>
    public static bool IsBlockedPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        var p = path.Split('?', '#')[0].TrimEnd('/');
        if (!p.StartsWith('/')) p = "/" + p;
        return Blocked.Any(b => p.Equals(b, StringComparison.OrdinalIgnoreCase) || p.StartsWith(b + "/", StringComparison.OrdinalIgnoreCase));
    }

    public const string BlockedMessage = "W wersji demo ta część jest wyłączona — w Twojej aplikacji działa normalnie.";
    public const string PaymentMessage = "W wersji demo płatności są wyłączone — nic nie zostanie pobrane.";

    /// <summary>
    /// Kod reklamy albo posta, z którego gość trafił do demo (hantly.pl/go/kod): 4–12 małych liter i cyfr, inaczej null.
    /// Żyje tylko w adresie i w pamięci otwartej strony — bez cookie i bez danych osoby.
    /// </summary>
    public static string? SourceCode(string? raw) =>
        raw?.Trim().ToLowerInvariant() is { Length: >= 4 and <= 12 } c && c.All(ch => ch is >= 'a' and <= 'z' or >= '0' and <= '9') ? c : null;

    /// <summary>Adres na hantly.pl z kodem źródła (bez kodu — bez zmian). Kod idzie przed „#miejsce”, bo tego, co po nim, serwer nie widzi.</summary>
    public static string WithSource(string url, string? code)
    {
        if (SourceCode(code) is not { } c) return url;
        var at = url.IndexOf('#');
        var (path, place) = at < 0 ? (url, "") : (url[..at], url[at..]);
        return $"{path}{(path.Contains('?') ? '&' : '?')}src={c}{place}";
    }
}
