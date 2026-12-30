using System.Text.RegularExpressions;

namespace PTScheduler.Portal.Services.Studio;

/// <summary>
/// Słownik wymowy lektora: „jak piszemy = jak mówi lektor” (np. „AI = ej-aj”). Lektor dostaje wersję mówioną,
/// a napisy w filmie wracają do pisanej — renderer podmienia słowo po czasach słów.
/// </summary>
public static class Pronunciation
{
    public sealed record Rule(string Written, string Spoken);

    /// <summary>Domyślny słownik (gdy właściciel nic nie wpisał).</summary>
    public const string Default = """
        AI = ej-aj
        """;

    /// <summary>Linie „słowo = wymowa” (albo „→”). Puste i z # pomijamy; najwyżej 100 reguł.</summary>
    public static List<Rule> Parse(string? text)
    {
        var rules = new List<Rule>();
        foreach (var raw in (string.IsNullOrWhiteSpace(text) ? Default : text).Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var parts = line.Split(['=', '→'], 2);
            if (parts.Length != 2) continue;
            var written = parts[0].Trim();
            var spoken = parts[1].Trim();
            if (written.Length is 0 or > 40 || spoken.Length is 0 or > 60 || written == spoken) continue;
            if (rules.Any(r => r.Written == written)) continue;
            rules.Add(new Rule(written, spoken));
            if (rules.Count >= 100) break;
        }
        return rules;
    }

    /// <summary>Podmiana całych słów (z rozróżnieniem wielkości liter: „AI” tak, „ai” w „rai” nie). Tagi [excited] zostają.</summary>
    public static string Apply(string text, IReadOnlyList<Rule> rules)
    {
        if (string.IsNullOrEmpty(text)) return text;
        foreach (var r in rules.OrderByDescending(r => r.Written.Length))
            text = Regex.Replace(text, $@"(?<![\p{{L}}\p{{N}}\[]){Regex.Escape(r.Written)}(?![\p{{L}}\p{{N}}\]])", r.Spoken.Replace("$", "$$"));
        return text;
    }

    /// <summary>
    /// Mapa dla napisów: wymowa (jedno słowo, np. „ej-aj”, małe litery) → zapis („AI”).
    /// Wymowa z kilku słów zostaje w napisach tak, jak ją słychać.
    /// </summary>
    public static Dictionary<string, string> Display(IReadOnlyList<Rule> rules) =>
        rules.Where(r => !r.Spoken.Any(char.IsWhiteSpace))
            .GroupBy(r => r.Spoken.ToLowerInvariant())
            .ToDictionary(g => g.Key, g => g.First().Written);
}
