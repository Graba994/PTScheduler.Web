using System.Text.RegularExpressions;

namespace PTScheduler.Portal.Services.Studio;

/// <summary>Tagi emocji lektora (ElevenLabs v3/v4): tylko znane, najwyżej 2 na scenę; dla innych modeli — usuwane.</summary>
public static partial class AudioTags
{
    public static readonly HashSet<string> Allowed = new(StringComparer.OrdinalIgnoreCase)
    {
        "excited", "warmly", "confident", "playful", "curious", "surprised", "calm", "whispers", "laughs", "laughs softly",
        "chuckles", "sighs", "short pause", "cheerful", "proud", "relieved", "thoughtful", "serious", "happy",
    };

    public const int MaxPerScene = 2;

    [GeneratedRegex(@"\[([^\]\[]{1,40})\]")]
    private static partial Regex Tag();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex Spaces();

    public static string Clean(string text, bool expressive)
    {
        var kept = 0;
        var cleaned = Tag().Replace(text ?? "", m =>
        {
            var name = m.Groups[1].Value.Trim().ToLowerInvariant();
            if (!expressive || !Allowed.Contains(name) || kept >= MaxPerScene) return " ";
            kept++;
            return $"[{name}]";
        });
        return Spaces().Replace(cleaned, " ").Trim();
    }
}
