namespace PTScheduler.Portal.Services;

/// <summary>
/// „Kto to robi” na stronie głównej: imię, kilka zdań i zdjęcie właściciela. Domyślny tekst jest od właściciela i przez niego
/// zatwierdzony; to, co zapisze w Panelu (także wyłączenie sekcji), ma pierwszeństwo.
/// </summary>
public sealed record SiteAuthor(bool Enabled, string Name, string Text, string PhotoVersion)
{
    public const int MaxName = 80, MaxText = 900;
    public const string PhotoPath = "/media/autor.jpg";

    public const string DefaultName = "Patryk";
    public const string DefaultText = """
        Cześć! Sport uprawiam od zawsze. Wspinałem się przez wiele lat, potem była kalistenika, teraz gimnastyka. Kocham góry, trekking, spanie w hamaku i podróże po świecie.
        Poza tym jestem programistą i sam robię Hantly. Umawianie treningów i pakiety znam od strony klienta. A potem zobaczyłem, jak znajomy trener gubi się w wiadomościach, zeszycie i Excelu. Pomyślałem, że da się to zrobić prościej.
        Masz pytanie albo pomysł? Napisz, odpisuję osobiście. Pomogę Ci też przenieść listę klientów z Excela albo zeszytu.
        No chyba że akurat wiszę w hamaku. Wtedy odpiszę trochę później 🙂
        """;

    public bool Visible => Enabled && !string.IsNullOrWhiteSpace(Name) && !string.IsNullOrWhiteSpace(Text);
    public bool HasPhoto => PhotoVersion.Length > 0;
    public string PhotoUrl => $"{PhotoPath}?v={PhotoVersion}";
    public IEnumerable<string> Paragraphs => Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public static async Task<SiteAuthor> LoadAsync(SiteSettingsService settings)
    {
        var s = await settings.GetAllAsync(SiteSettingsService.Keys.AuthorOn, SiteSettingsService.Keys.AuthorName,
            SiteSettingsService.Keys.AuthorText, SiteSettingsService.Keys.AuthorPhotoVersion);
        return new(s[SiteSettingsService.Keys.AuthorOn] == "true", s[SiteSettingsService.Keys.AuthorName],
            s[SiteSettingsService.Keys.AuthorText], s[SiteSettingsService.Keys.AuthorPhotoVersion]);
    }

    public static Task SaveAsync(SiteSettingsService settings, bool enabled, string? name, string? text) =>
        settings.SetManyAsync(new Dictionary<string, string>
        {
            [SiteSettingsService.Keys.AuthorOn] = enabled ? "true" : "false",
            [SiteSettingsService.Keys.AuthorName] = Clip(name, MaxName),
            [SiteSettingsService.Keys.AuthorText] = Clip(text, MaxText)
        });

    /// <summary>Zdjęcie trzymamy w ustawieniach (przeżywa podmianę kontenera). Null usuwa zdjęcie; zwraca nową wersję adresu.</summary>
    public static async Task<string> SetPhotoAsync(SiteSettingsService settings, byte[]? jpeg)
    {
        var version = jpeg is null ? "" : DateTime.UtcNow.Ticks.ToString("x");
        await settings.SetManyAsync(new Dictionary<string, string>
        {
            [SiteSettingsService.Keys.AuthorPhoto] = jpeg is null ? "" : Convert.ToBase64String(jpeg),
            [SiteSettingsService.Keys.AuthorPhotoVersion] = version
        });
        return version;
    }

    /// <summary>Zdjęcie do pokazania na stronie — tylko przy widocznej sekcji (w Panelu <paramref name="admin"/> widzi je zawsze).</summary>
    public static async Task<byte[]?> PhotoAsync(SiteSettingsService settings, bool admin)
    {
        if (!admin && !(await LoadAsync(settings)).Visible) return null;
        var b64 = await settings.GetAsync(SiteSettingsService.Keys.AuthorPhoto);
        if (string.IsNullOrEmpty(b64)) return null;
        try { return Convert.FromBase64String(b64); }
        catch (FormatException) { return null; }
    }

    private static string Clip(string? value, int max)
    {
        var v = (value ?? "").Replace("\r", "").Trim();
        return v.Length <= max ? v : v[..max].TrimEnd();
    }
}
