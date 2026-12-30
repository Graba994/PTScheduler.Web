using System.Text.Json;
using System.Text.Json.Nodes;

namespace PTScheduler.Portal.Services.Studio;

/// <summary>
/// Reżyseria opowieści reklamy: formaty narracji, koncepcje do wyboru, ocena gotowego scenariusza wg kryteriów.
/// Same reguły i parsowanie — wywołania AI są w AdWriter.
/// </summary>
public static class AdStory
{
    /// <summary>Formaty opowieści sprawdzone w krótkich reklamach (Reels/TikTok) — scenarzysta wybiera jeden na film.</summary>
    public const string Formats = """
        - „Problem → ulga” (PAS): konkretny ból z sali, pogłębienie jednym obrazem, ulga w Hantly, puenta.
        - „Dzień trenera”: ten sam dzień dwa razy — rano chaos, wieczorem spokój; godziny jako rytm (6:40, 13:15, 21:30).
        - „Mit kontra fakt”: popularne przekonanie trenerów („Klienci i tak wolą pisać na WhatsAppie”) i rozbrojenie go jednym ekranem.
        - „Trzy błędy”: trzy krótkie wpadki w prowadzeniu klientów, trzecia z twistem, rozwiązanie na końcu.
        - „POV”: „POV: …” — widz jest w sytuacji (klient odwołuje o 6:55), Hantelek ratuje sytuację.
        - „Rozmowa z Hantelkiem”: szybki dialog trenera z maskotką, humor z sytuacji, konkretna funkcja w odpowiedzi.
        - „Zrób to w minutę”: wyzwanie na czas — od zera do działającej rzeczy (np. zapisy online) z odliczaniem.
        - „Zanim / po”: tydzień trenera przed i po — porównanie jednym rytmem, bez przesady.
        - „Przedstawienie”: Hantelek wita się w imieniu marki („Cześć! Jestem Hantly — aplikacja dla trenerów personalnych”), potem 3 najważniejsze korzyści, każda jednym konkretnym obrazem, i zaproszenie.
        """;

    // ── Seria „Cześć, jestem Hantly” ─────────────────────────────────

    /// <summary>Znacznik w briefie: film przedstawiający markę (bez koncepcji do wyboru i bez haka-scenki z SMS-em).</summary>
    public const string IntroMarker = "FORMAT: Przedstawienie Hantly";

    public sealed record IntroVariant(string Key, string Label, string Focus, int Seconds);

    /// <summary>Warianty serii — każdy z innym zestawem korzyści (do testów A/B w reklamach). Korzyści tylko z wiedzy o produkcie.</summary>
    public static readonly IntroVariant[] IntroSeries =
    [
        new("grafik", "Zapisy i grafik", "klienci sami rezerwują wolne godziny o każdej porze, przypomnienia przed treningiem, wolne okienka i lista rezerwowa", 25),
        new("pieniadze", "Pakiety i płatności", "pakiety treningów, które same się odliczają, płatności online albo na miejscu, widać, kto zalega — bez zeszytu", 25),
        new("klienci", "Plany i postępy klientów", "plany treningowe w telefonie klienta, zapis treningów i postępów, wiadomości z klientem w jednej aplikacji", 25),
        new("krotka", "Krótka — trzy w jednym", "trzy najmocniejsze korzyści naraz: zapisy online, pakiety i płatności, plany treningowe — szybko, po jednym zdaniu", 15),
    ];

    public static string IntroBrief(IntroVariant v) => $"""
        {IntroMarker} — wariant „{v.Label}”.
        Otwarcie (pierwsze słowa lektora, Hantelek mówi w imieniu marki): „Cześć! Jestem Hantly — aplikacja dla trenerów personalnych.” Możesz minimalnie dopasować szyk, sens zostaje.
        Pierwsza scena: ad-mascot (Hantelek macha) albo ad-scene z Hantelkiem jako bohaterem — bez SMS-ów i bez scenki z problemem.
        Potem 3 najważniejsze korzyści: {v.Focus}. Każda korzyść = jedna scena z konkretem (prawdziwy ekran, powiadomienia, typografia albo ilustracja), jedno krótkie zdanie lektora.
        Długość ok. {v.Seconds} s. Na końcu ad-cta z zaproszeniem do sprawdzenia za darmo.
        """;

    public static bool IsIntro(string? brief) => brief?.Contains(IntroMarker, StringComparison.Ordinal) == true;

    // ── Gotowy scenariusz wstępny ────────────────────────────────────

    /// <summary>Znacznik w briefie: pomysł jest gotowy (np. Kampania Start) — ekipa go analizuje i projektuje, zamiast wymyślać nowe koncepcje.</summary>
    public const string ScriptMarker = "SCENARIUSZ WSTĘPNY";

    public static bool IsScript(string? brief) => brief?.StartsWith(ScriptMarker, StringComparison.Ordinal) == true;

    /// <summary>Czego przy gotowym scenariuszu nikt nie zmienia — dla scenarzysty i dla ekipy.</summary>
    public const string ScriptRule =
        "To gotowy scenariusz właściciela: zostaje pomysł, jedyna korzyść, kolejność wydarzeń, puenta i rodzaj zakończenia. " +
        "Słowa, tempo i sposób pokazania scen dopracowujemy; drugiej korzyści nie dokładamy, faktów nie naciągamy.";

    public sealed record Concept(string Format, string Hook, string Story, string Feature, string Emotion);

    public sealed record Critique(Dictionary<string, int> Scores, List<string> Fixes)
    {
        public int Min => Scores.Count == 0 ? 10 : Scores.Values.Min();
    }

    /// <summary>Kryteria oceny scenariusza (0–10). Poniżej progu w którymkolwiek — jedna poprawka.</summary>
    public static readonly string[] Criteria = ["hak", "historia", "produkt", "obraz", "polszczyzna", "wezwanie"];
    public const int PassScore = 8;

    public const string ConceptSchema = """
        {"concepts":[{"format":"nazwa formatu z listy","hook":"pierwsze słowa lektora, ≤ 9 słów","story":"2–3 zdania: co się dzieje od haka do puenty",
          "feature":"funkcja Hantly z wiedzy, która rozwiązuje problem","emotion":"jaka emocja zostaje u widza"}]}
        """;

    public const string PickSchema = """{"pick":0,"why":"1 zdanie","notes":"2–3 konkretne wskazówki dla scenarzysty"}""";

    public const string CritiqueSchema = """
        {"scores":{"hak":0,"historia":0,"produkt":0,"obraz":0,"polszczyzna":0,"wezwanie":0},"fixes":["konkretna poprawka: scena i co zmienić"]}
        """;

    public const string Rubric = """
        - hak (0–10): czy pierwsze 1,5 s zatrzymuje kciuk — konkretna sytuacja, napięcie albo zaskoczenie, bez wstępów
          (w przedstawieniu marki: ciepłe, pewne powitanie i jasne „czym jest Hantly” od pierwszego zdania).
        - historia (0–10): jedna osoba, jeden wątek, przyczyna → skutek; widz chce wiedzieć, co dalej; puenta wraca do haka.
        - produkt (0–10): widać prawdziwą funkcję Hantly i jej skutek dla trenera; zgodne z wiedzą o produkcie.
        - obraz (0–10): każde ujęcie pokazuje to, o czym mówi lektor; zmiana obrazu co 3–5 s; napisy dopowiadają, nie powtarzają.
        - polszczyzna (0–10): brzmi jak napisane od razu po polsku do mikrofonu; poprawna odmiana, bez kalk i korpomowy.
        - wezwanie (0–10): jedno jasne zadanie na końcu, niski próg (np. 0 zł, bez karty), adres strony.
        """;

    public static List<Concept> ParseConcepts(string? text)
    {
        var root = Parse(text);
        return (root?["concepts"] as JsonArray ?? [])
            .OfType<JsonObject>()
            .Select(c => new Concept(AdRules.Str(c["format"]), AdRules.Str(c["hook"]), AdRules.Str(c["story"]), AdRules.Str(c["feature"]), AdRules.Str(c["emotion"])))
            .Where(c => c.Hook.Length > 0 && c.Story.Length > 0)
            .Take(6)
            .ToList();
    }

    /// <summary>Wybór reżysera: numer koncepcji (0..count-1) i wskazówki. Zły numer — pierwsza koncepcja.</summary>
    public static (int Index, string Notes) ParsePick(string? text, int count)
    {
        var root = Parse(text);
        var i = root?["pick"] is JsonValue v && v.TryGetValue<int>(out var n) && n >= 0 && n < count ? n : 0;
        var notes = string.Join(" ", new[] { AdRules.Str(root?["why"]), AdRules.Str(root?["notes"]) }.Where(s => s.Length > 0));
        return (i, notes);
    }

    public static Critique ParseCritique(string? text)
    {
        var root = Parse(text);
        var scores = new Dictionary<string, int>();
        if (root?["scores"] is JsonObject s)
            foreach (var c in Criteria)
                if (s[c] is JsonValue v && v.TryGetValue<double>(out var d))
                    scores[c] = (int)Math.Clamp(Math.Round(d), 0, 10);
        var fixes = (root?["fixes"] as JsonArray ?? []).Select(f => AdRules.Str(f).Trim()).Where(f => f.Length > 0).Take(8).ToList();
        return new Critique(scores, fixes);
    }

    /// <summary>Poprawka tylko wtedy, gdy któreś kryterium wypadło poniżej progu i krytyk wskazał, co zmienić.</summary>
    public static bool NeedsRevision(Critique c) => c.Fixes.Count > 0 && c.Scores.Count > 0 && c.Min < PassScore;

    public static string ForPrompt(Concept c, string notes) => $"""
        Koncepcja wybrana przez reżysera — trzymaj się jej:
        - format: {c.Format}
        - hak (pierwsze słowa lektora): {c.Hook}
        - przebieg: {c.Story}
        - funkcja Hantly: {c.Feature}
        - emocja na koniec: {c.Emotion}
        {(notes.Length > 0 ? "- wskazówki reżysera: " + notes : "")}
        """;

    private static JsonObject? Parse(string? text)
    {
        var json = InstagramRules.JsonPart(text);
        if (json is null) return null;
        try { return JsonNode.Parse(json) as JsonObject; } catch (JsonException) { return null; }
    }
}
