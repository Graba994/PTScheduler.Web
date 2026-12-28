namespace PTScheduler.Portal.Services;

/// <summary>
/// „Kto to robi” na stronie głównej: imię, kilka zdań i zdjęcie właściciela, wpisane w Panelu. Widoczne dopiero, gdy właściciel
/// włączy sekcję i poda imię oraz tekst — niczego nie dopisujemy za niego.
/// </summary>
public sealed record SiteAuthor(bool Enabled, string Name, string Text, string PhotoVersion)
{
    public const int MaxName = 80, MaxText = 900;
    public const string PhotoPath = "/media/autor.jpg";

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
