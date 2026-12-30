using System.Text.RegularExpressions;

namespace PTScheduler.Portal.Services.Studio;

/// <summary>
/// Kontrola tekstów, które zobaczy widz: angielskie słowa, które modele wplatają w polski tekst. Lista jest krótka i ostrożna —
/// tylko słowa, których w polszczyźnie nie ma (bez „demo”, „online”, „push”, „coach”). Resztę wyłapuje korekta AI.
/// </summary>
public static partial class PolishText
{
    [GeneratedRegex(@"(?<![\p{L}\p{N}\-@#./])(?:the|and|your|you|with|this|that|from|now|free|easy|easily|ready|client|clients|workout|workouts|booking|bookings|schedule|scheduled|trainer|trainers|payment|payments|appointment|appointments|reminder|reminders|customer|customers|business|simple|simply|seamless|effortless|boost|manage|save|today|every|never|always|more|less|better|best|new|laughs softly|short pause|excited|warmly|confident|playful|curious|surprised|calm|whispers|laughs|chuckles|sighs|cheerful|proud|relieved|thoughtful|serious|happy)(?![\p{L}\p{N}\-@./]*[\p{L}\p{N}])", RegexOptions.IgnoreCase)]
    private static partial Regex Foreign();

    /// <summary>Angielskie słowa w tekście (małymi literami, bez powtórzeń); pusto = w porządku. Adresy, hashtagi i nazwy z myślnikiem pomijamy.</summary>
    public static List<string> ForeignWords(string? text) =>
        Foreign().Matches(text ?? "").Select(m => m.Value.ToLowerInvariant()).Distinct().ToList();

    /// <summary>Zasady języka dla wszystkich, którzy piszą teksty do filmu.</summary>
    public const string Rule = """
        JĘZYK: wszystko, co zobaczy albo usłyszy widz, jest po polsku. Żadnych angielskich słów (wyjątki: demo, online, SMS, e-mail, nazwy własne).
        W tekście sceny, napisach i opisie nie wpisuj uwag dla lektora ani nazw emocji — ani w nawiasach, ani bez nich.
        """;
}
