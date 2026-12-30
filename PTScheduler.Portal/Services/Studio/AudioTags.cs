using System.Text.RegularExpressions;

namespace PTScheduler.Portal.Services.Studio;

/// <summary>
/// Tagi emocji lektora (ElevenLabs v3/v4): tylko znane, najwyżej 2 na scenę; dla innych modeli — usuwane.
/// Tagi są po angielsku, bo takie rozumie model głosu — widz ani właściciel nie mogą ich zobaczyć: <see cref="Strip"/> czyści teksty,
/// <see cref="Repair"/> pilnuje, żeby lektor nie przeczytał tagu na głos, a <see cref="InPolish"/> nazywa emocje po polsku w panelu.
/// </summary>
public static partial class AudioTags
{
    private static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["excited"] = "z ekscytacją", ["warmly"] = "ciepło", ["confident"] = "pewnie", ["playful"] = "żartobliwie", ["curious"] = "z ciekawością",
        ["surprised"] = "ze zdziwieniem", ["calm"] = "spokojnie", ["whispers"] = "szeptem", ["laughs"] = "ze śmiechem", ["laughs softly"] = "z cichym śmiechem",
        ["chuckles"] = "z chichotem", ["sighs"] = "z westchnieniem", ["short pause"] = "krótka pauza", ["cheerful"] = "wesoło", ["proud"] = "z dumą",
        ["relieved"] = "z ulgą", ["thoughtful"] = "w zamyśleniu", ["serious"] = "poważnie", ["happy"] = "radośnie",
    };

    public static readonly HashSet<string> Allowed = new(Names.Keys, StringComparer.OrdinalIgnoreCase);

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

    private const string Any = "laughs softly|short pause|excited|warmly|confident|playful|curious|surprised|calm|whispers|laughs|chuckles|sighs|cheerful|proud|relieved|thoughtful|serious|happy";

    // tag w dowolnym nawiasie albo gwiazdkach: [confident], (Confident), *confident*, <confident>, także kilka naraz: [confident, warmly]
    private const string InMarks = @"[\[\(<{\*]+\s*(?:" + Any + @")(?:\s*[,/+&]\s*(?:" + Any + @"))*\s*[\]\)>}\*]+";

    [GeneratedRegex(InMarks, RegexOptions.IgnoreCase)]
    private static partial Regex Marked();

    [GeneratedRegex(InMarks + @"[ \t]*[:\-–—]?", RegexOptions.IgnoreCase)]
    private static partial Regex Wrapped();

    // goły tag; słowa z listy nie istnieją w polszczyźnie, więc nic polskiego nie zginie
    [GeneratedRegex(@"(?<![\p{L}\p{N}\-@#./])(?:" + Any + @")(?![\p{L}\p{N}\-@./]*[\p{L}\p{N}])[ \t]*[:,–—]?", RegexOptions.IgnoreCase)]
    private static partial Regex Bare();

    [GeneratedRegex(@"[ \t]{2,}")]
    private static partial Regex Blanks();

    [GeneratedRegex(@"^[ \t]+", RegexOptions.Multiline)]
    private static partial Regex LineStart();

    [GeneratedRegex(@"[ \t]+([,.;!?…])")]
    private static partial Regex LooseMark();

    /// <summary>Tekst dla ludzi (scenariusz, napisy, opis posta): bez tagów w żadnej postaci, układ linii zostaje.</summary>
    public static string Strip(string? text)
    {
        if (string.IsNullOrEmpty(text) || !Bare().IsMatch(text) && !Wrapped().IsMatch(text)) return text ?? "";
        var clean = Bare().Replace(Wrapped().Replace(text, " "), " ");
        clean = LineStart().Replace(LooseMark().Replace(Blanks().Replace(clean, " "), "$1"), "").Trim().TrimStart(',', ':', ';', '.', ' ');
        return clean.Length > 0 && char.IsUpper(text.FirstOrDefault(char.IsLetter)) ? char.ToUpperInvariant(clean[0]) + clean[1..] : clean;
    }

    /// <summary>
    /// Tekst dla lektora: tagi zapisane inaczej niż w nawiasach kwadratowych („(confident)”, „Confident:”) i didaskalia („(z uśmiechem)”)
    /// lektor przeczytałby na głos. Tagi zamieniamy na poprawne, resztę usuwamy.
    /// </summary>
    /// <param name="written">Zatwierdzony tekst sceny — jeśli sam ma nawias, nawiasy w wersji mówionej zostają.</param>
    public static string Repair(string? speech, bool expressive, string? written = null)
    {
        if (string.IsNullOrWhiteSpace(speech)) return "";
        static string Tags(string s) => " " + string.Join(" ", Name().Matches(s).Select(x => $"[{x.Value.ToLowerInvariant()}]")) + " ";
        var marked = Wrapped().Replace(speech, m => Tags(m.Value));
        if (written is not null && !written.Contains('(')) marked = Aside().Replace(marked, " ");
        // gołe tagi — tylko poza nawiasami kwadratowymi (Split oddaje zawartość nawiasów na nieparzystych miejscach)
        marked = string.Concat(Tag().Split(marked).Select((part, i) => i % 2 == 1 ? $"[{part}]" : Bare().Replace(part, m => Tags(m.Value))));
        return LooseMark().Replace(Clean(marked, expressive), "$1");
    }

    [GeneratedRegex(@"\([^()]{1,60}\)")]
    private static partial Regex Aside();

    [GeneratedRegex(Any, RegexOptions.IgnoreCase)]
    private static partial Regex Name();

    /// <summary>Emocje ustawione dla lektora, po polsku — do pokazania w panelu.</summary>
    public static List<string> Tones(string? speech) =>
        Tag().Matches(speech ?? "").Select(m => Names.GetValueOrDefault(m.Groups[1].Value.Trim())).OfType<string>().Distinct().ToList();

    /// <summary>Wypowiedź na naradzie: angielskie nazwy tagów zamienione na polskie („zaczynam [playful]” → „zaczynam żartobliwie”).</summary>
    public static string InPolish(string? say) => string.IsNullOrEmpty(say) ? ""
        : BareName().Replace(Marked().Replace(say, m => string.Join(", ", Name().Matches(m.Value).Select(x => Names[x.Value]))), m => Names[m.Value]);

    [GeneratedRegex(@"(?<![\p{L}\p{N}])(?:" + Any + @")(?![\p{L}\p{N}])", RegexOptions.IgnoreCase)]
    private static partial Regex BareName();
}
