namespace PTScheduler.Application.Site;

/// <summary>
/// Opis „O mnie” z trzech krótkich odpowiedzi trenera. Składamy tylko to, co trener napisał — bez dopisywania
/// doświadczenia, certyfikatów czy liczb. Zdania są bezosobowe płciowo („Pomagam…”, „Stawiam na…”).
/// </summary>
public static class AboutComposer
{
    public const string Closing = "Na pierwszym spotkaniu poznamy Twój cel i sprawdzimy, od czego zacząć.";

    /// <returns>Gotowy tekst albo null, gdy nie ma z czego go ułożyć.</returns>
    public static string? Compose(string? who, string? how, int? sinceYear, int currentYear)
    {
        var lines = new List<string>();
        if (Part(who, "pomagam", "trenuję z", "pracuję z") is { } w) lines.Add($"Pomagam {w}.");
        if (Part(how, "na treningach stawiam na", "na treningu stawiam na", "stawiam na") is { } h) lines.Add($"Na treningach stawiam na {h}.");
        if (lines.Count == 0) return null;
        if (sinceYear is int y && y >= 1960 && y <= currentYear) lines.Add($"Prowadzę treningi od {y} roku.");
        return string.Join(" ", lines) + "\n\n" + Closing;
    }

    public static string Title(string? firstName) => Clean(firstName) is { } n ? $"Cześć, tu {n}" : "Kilka słów o mnie";

    /// <summary>Odpowiedź bez powtórzonego początku zdania, kropki na końcu i wielkiej litery w środku zdania.</summary>
    private static string? Part(string? answer, params string[] starts)
    {
        var v = Clean(answer);
        if (v is null) return null;
        foreach (var s in starts)
            if (v.StartsWith(s + " ", StringComparison.OrdinalIgnoreCase)) { v = v[(s.Length + 1)..].TrimStart(); break; }
        v = v.TrimEnd('.', ' ', ',', ';');
        if (v.Length < 3) return null;
        // „Osobom po 40.” → „osobom po 40”; skróty (MMA, HIIT) zostają.
        return v.Length > 1 && char.IsUpper(v[0]) && char.IsLower(v[1]) ? char.ToLower(v[0]) + v[1..] : v;
    }

    private static string? Clean(string? v)
    {
        v = string.Join(' ', (v ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return v.Length == 0 ? null : v.Length > 220 ? v[..220] : v;
    }
}
