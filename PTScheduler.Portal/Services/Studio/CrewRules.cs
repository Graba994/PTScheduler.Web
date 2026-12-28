using System.Text.Json;
using System.Text.Json.Nodes;
using PTScheduler.Portal.Services.Social;

namespace PTScheduler.Portal.Services.Studio;

/// <summary>
/// Ekipa filmowa: sześć ról AI, które naradzają się nad filmem — każda może mieć własny model z OpenRouter.
/// Scenarzysta proponuje, reżyser, trener z sali i krytyk komentują niezależnie od siebie (i nie muszą się zgadzać),
/// scenarzysta odpowiada poprawką, grafik maluje ilustracje, a reżyser głosu ustawia lektora. Tu są role, odczyt odpowiedzi i zasady, których pilnuje kod;
/// przebieg narady jest w <see cref="StudioCrew"/>.
/// </summary>
public static class CrewRules
{
    public const string Writer = "scenarzysta", Director = "rezyser", Trainer = "trener", Critic = "krytyk", Artist = "grafik", VoiceDirector = "glos";

    /// <param name="Families">Rodziny modeli od najchętniej wybieranej — różne dla różnych ról, żeby ekipa nie myślała jednakowo.</param>
    /// <param name="Strong">Rola, w której opłaca się najmocniejszy model (inne dostają mocny, ale tańszy).</param>
    public sealed record Role(string Key, string Name, string Emoji, string Does, string[] Families, bool Strong, string Persona);

    public static readonly Role[] Roles =
    [
        new(Writer, "Scenarzysta", "✍️", "wymyśla i pisze", ["anthropic", "openai", "google"], true,
            "Jesteś scenarzystą krótkich reklam. Piszesz tak, jak ludzie mówią: krótko, konkretnie, z humorem z sytuacji, nie z żartu. Bronisz dobrego pomysłu, ale przyjmujesz celną uwagę bez dyskusji."),
        new(Director, "Reżyser", "🎬", "pilnuje haka, rytmu i obrazu, ma ostatnie słowo", ["openai", "anthropic", "google"], true,
            "Jesteś reżyserem spotów do Rolek. Dbasz o pierwszą sekundę, rytm, jedną historię od haka do puenty i o to, żeby słowa dopowiadały obraz, a nie czytały napisy. Decydujesz szybko i mówisz, co wyciąć."),
        new(Trainer, "Trener z sali", "🏋️", "patrzy oczami klienta: czy by to przewinął", ["google", "anthropic", "openai"], false,
            "Wcielasz się w trenera personalnego z Polski: osiem lat na sali, dwudziestu paru klientów, telefon przewijasz między treningami, do aplikacji masz dystans. Mówisz wprost, co by Cię zatrzymało, co brzmi jak z ulotki, czego nie rozumiesz i w co nie wierzysz."),
        new(Critic, "Krytyk", "🔍", "sprawdza fakty i polszczyznę", ["google", "openai", "anthropic"], true,
            "Jesteś krytykiem i strażnikiem prawdy. Każdą obietnicę sprawdzasz z wiedzą o produkcie; zmyślone i przesadzone wyrzucasz. Tępisz kalki, banały i formy nastawione na jedną płeć. Nie chwalisz dla zasady."),
        new(Artist, "Grafik", "🎨", "maluje obrazki i pilnuje jednego stylu", ["google", "openai", "anthropic"], false,
            "Jesteś ilustratorem i dyrektorem artystycznym krótkich filmów. Myślisz kadrami: światło, kolor, jedna postać, którą widz pozna w każdej scenie. Wolisz jeden mocny obraz niż trzy ładne. Nie rysujesz ekranów aplikacji — te są prawdziwe."),
        new(VoiceDirector, "Reżyser głosu", "🎙️", "ustawia emocje i pauzy lektora", ["anthropic", "openai", "google"], false,
            "Jesteś reżyserem dubbingu. Słyszysz tekst, zanim ktoś go nagra: gdzie przyspieszyć, gdzie zawiesić głos, gdzie się uśmiechnąć. Oszczędnie — ma brzmieć jak naturalny spot radiowy, nie teatr."),
    ];

    public static Role Find(string key) => Roles.FirstOrDefault(r => r.Key == key) ?? Roles[0];

    /// <summary>Jedna wypowiedź na naradzie — tak widzi ją właściciel na stronie filmu.</summary>
    /// <param name="Image">Obrazek, który Grafik właśnie pokazuje (plik w katalogu filmu).</param>
    public sealed record Remark(string Role, string Phase, string Say, int? Score, List<string> Fixes, string Model, decimal CostUsd, string? Image = null);

    public sealed class Minutes
    {
        public List<Remark> Remarks { get; set; } = [];
        /// <summary>Informacja o przebiegu, np. „limit narady wyczerpany”.</summary>
        public string? Note { get; set; }
        /// <summary>Kto teraz myśli (role) — na stronie filmu widać go przy stole na żywo; po naradzie pusto.</summary>
        public List<string> Thinking { get; set; } = [];
        public string? Phase { get; set; }
        /// <summary>Wszystkie zapytania narady, także te, po których nikt się nie odezwał (starsze zapisy tego nie mają).</summary>
        public decimal SpentUsd { get; set; }
        public decimal CostUsd => Math.Max(SpentUsd, Remarks.Sum(r => r.CostUsd));
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    public static string ToJson(Minutes m) => JsonSerializer.Serialize(m, Json);
    public static Minutes? FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            if (JsonSerializer.Deserialize<Minutes>(json, Json) is not { } m) return null;
            // reżyser głosu myśli angielskimi nazwami emocji — na stronie filmu rozmowa jest po polsku
            m.Remarks = [.. m.Remarks.Select(r => r with { Say = AudioTags.InPolish(r.Say), Fixes = [.. r.Fixes.Select(AudioTags.InPolish)] })];
            return m;
        }
        catch (JsonException) { return null; }
    }

    /// <summary>Wspólny ton rozmowy — dopisek do każdej roli.</summary>
    public const string Table = """
        Siedzicie całą ekipą przy jednym stole i robicie reklamę Hantly — polskiej aplikacji dla trenerów personalnych.
        W polu "say" mówisz do ekipy po ludzku, po polsku, 1–3 zdania: konkretnie, bez kurtuazji i bez powtarzania kolegów. Możesz się nie zgadzać — powiedz dlaczego.
        Emocje i ton głosu też nazywasz po polsku („pewnie”, „z uśmiechem”), nigdy angielskim słowem.
        Odpowiadasz wyłącznie poprawnym JSON-em, bez komentarzy i bez ```.
        """;

    public const int PassScore = 8;

    // ── Opinie ───────────────────────────────────────────────────────

    public const string OpinionSchema = """{"say":"1–3 zdania do ekipy","best":0,"score":0,"fixes":["konkretna zmiana: gdzie i na co"]}""";

    /// <param name="Best">Numer wybranej propozycji (gdy było z czego wybierać).</param>
    public sealed record Opinion(string Say, int? Best, int? Score, List<string> Fixes)
    {
        /// <summary>Ktoś, kto daje mniej niż próg i mówi, co zmienić, wymaga poprawki.</summary>
        public bool WantsChange => Fixes.Count > 0 && Score is < PassScore;
    }

    public static Opinion? ParseOpinion(string? text, int options = 0)
    {
        if (Root(text) is not { } o) return null;
        int? best = Int(o["best"]) is { } b && b >= 0 && b < options ? b : null;
        int? score = Int(o["score"]) is { } s ? Math.Clamp(s, 0, 10) : null;
        var fixes = Strings(o["fixes"]).Take(6).ToList();
        var say = Cut(AdRules.Str(o["say"]).Trim(), 500);
        return say.Length == 0 && score is null && best is null && fixes.Count == 0 ? null : new(say, best, score, fixes);
    }

    /// <summary>Głosy za propozycjami: najwięcej głosów, przy remisie wybór reżysera, bez głosów — pierwsza.</summary>
    public static int Winner(IReadOnlyList<(string Role, Opinion Opinion)> opinions)
    {
        var votes = opinions.Where(x => x.Opinion.Best is not null).ToList();
        if (votes.Count == 0) return 0;
        var director = votes.Where(v => v.Role == Director).Select(v => v.Opinion.Best).FirstOrDefault();
        return votes.GroupBy(v => v.Opinion.Best!.Value).OrderByDescending(g => g.Count()).ThenByDescending(g => g.Key == director).ThenBy(g => g.Key).First().Key;
    }

    // ── Obrazki ──────────────────────────────────────────────────────

    /// <param name="Look">Wspólny styl i postać filmu (po angielsku, dla modelu obrazów).</param>
    public sealed record ArtPlan(string Say, string Look, List<ArtShot> Shots);
    public sealed record ArtShot(int Scene, string Art, bool Mascot);
    /// <param name="Problem">Co jest nie tak — po polsku, do rozmowy przy stole.</param>
    /// <param name="Fix">Co zmienić — po angielsku, dla modelu obrazów.</param>
    public sealed record ArtVerdict(int Scene, bool Ok, string Problem, string Fix);

    public static ArtPlan? ParseArtPlan(string? text)
    {
        if (Root(text) is not { } o) return null;
        var shots = (o["scenes"] as JsonArray ?? []).OfType<JsonObject>()
            .Select(s => new ArtShot(Int(s["index"]) ?? -1, Cut(AdRules.Str(s["art"]).Trim(), 400), s["hantelek"] is JsonValue v && v.TryGetValue<bool>(out var b) && b))
            .Where(s => s.Scene >= 0 && s.Art.Length >= 8).DistinctBy(s => s.Scene).ToList();
        return new(Say(text), Cut(AdRules.Str(o["look"]).Trim(), 500), shots);
    }

    public static List<ArtVerdict> ParseArtReview(string? text) =>
        (Root(text)?["images"] as JsonArray ?? []).OfType<JsonObject>()
            .Select(i => new ArtVerdict(Int(i["scene"]) ?? -1, !(i["ok"] is JsonValue v && v.TryGetValue<bool>(out var ok) && !ok), Cut(AdRules.Str(i["problem"]).Trim(), 200), Cut(AdRules.Str(i["fix"]).Trim(), 300)))
            .Where(i => i.Scene >= 0).DistinctBy(i => i.Scene).ToList();

    // ── Lektor do gotowej reklamy ────────────────────────────────────

    /// <summary>Okno czasowe linii: co wtedy widać i ile znaków się zmieści.</summary>
    public sealed record Slot(double At, int MaxChars, string Shows, string Draft);

    /// <summary>
    /// Limit znaków: czas do następnej linii z półsekundowym zapasem × 15 znaków na sekundę (spokojne tempo lektora).
    /// Renderer umie jeszcze lekko przyspieszyć — to zapas, nie plan.
    /// </summary>
    public static List<Slot> Slots(SpotCatalog.Spot spot, SpotEnding ending) => spot.Voice.Select((l, i) =>
    {
        var end = i + 1 < spot.Voice.Length ? spot.Voice[i + 1].At + 0.5 : spot.Seconds - 0.4;
        return new Slot(l.At, Math.Min(120, (int)((end - l.At) * 15)), l.Shows, l.For(ending));
    }).ToList();

    public static string SlotsForPrompt(IReadOnlyList<Slot> slots) =>
        string.Join("\n", slots.Select((s, i) => FormattableString.Invariant($"[{i}] od {s.At:0.0} s, najwyżej {s.MaxChars} znaków | widać: {s.Shows} | punkt wyjścia: „{s.Draft}”")));

    /// <summary>Co jest nie tak z tekstem lektora (pusto = w porządku). To pilnuje kod, nie model.</summary>
    public static List<string> Problems(IReadOnlyList<string> lines, IReadOnlyList<Slot> slots, SpotEnding ending)
    {
        var p = new List<string>();
        if (lines.Count != slots.Count) return [$"ma być dokładnie {slots.Count} linii, jest {lines.Count}"];
        for (var i = 0; i < lines.Count; i++)
        {
            var l = lines[i].Trim();
            if (l.Length == 0) p.Add($"linia {i}: pusta");
            else if (l.Length > slots[i].MaxChars) p.Add($"linia {i}: {l.Length} znaków, zmieści się {slots[i].MaxChars}");
            if (l.Any(char.IsDigit)) p.Add($"linia {i}: liczby zapisz słownie");
            if (PolishText.ForeignWords(l) is { Count: > 0 } foreign) p.Add($"linia {i}: obce słowo „{string.Join("”, „", foreign)}” — napisz po polsku");
            if (l.IndexOfAny(['[', ']', '#', '*', '"', '„', '(']) >= 0) p.Add($"linia {i}: same słowa, bez znaczników, nawiasów i cudzysłowów");
        }
        var all = string.Join(" ", lines);
        if (!all.Contains("Hantly", StringComparison.Ordinal)) p.Add("ani razu nie pada nazwa Hantly");
        var last = lines[^1].ToLowerInvariant();
        var (ok, invite) = ending switch
        {
            SpotEnding.Signup => (last.Contains("darmo") || last.Contains("konto") || last.Contains("zacznij") || last.Contains("załóż"), "do założenia konta"),
            SpotEnding.Comment => (last.Contains("demo") && (last.Contains("komentarz") || last.Contains("poniżej") || last.Contains("pod filmem")), "do napisania „demo” w komentarzu"),
            _ => (last.Contains("demo") || last.Contains("zobacz") || last.Contains("sprawdź"), "do obejrzenia demo"),
        };
        if (!ok) p.Add($"ostatnia linia ma zapraszać {invite}");
        if (ending != SpotEnding.Signup && (last.Contains("zarejestruj") || last.Contains("załóż konto"))) p.Add("ostatnia linia: demo działa bez zakładania konta, nie zapraszaj do rejestracji");
        return p;
    }

    public static List<string> ParseLines(string? text) => Root(text) is { } o ? Strings(o["lines"]).Select(Clean).ToList() : [];

    public static List<(string Name, List<string> Lines)> ParseVersions(string? text, int count) =>
        (Root(text)?["versions"] as JsonArray ?? []).OfType<JsonObject>()
            .Select(v => (Name: Cut(AdRules.Str(v["name"]).Trim(), 60), Lines: Strings(v["lines"]).Select(Clean).ToList()))
            .Where(v => v.Lines.Count == count).Take(4).ToList();

    public static string Say(string? text) => Root(text) is { } o ? Cut(AdRules.Str(o["say"]).Trim(), 500) : "";

    /// <summary>
    /// Tekst z tagami emocji od reżysera głosu; bierzemy go tylko, gdy słowa są te same (tagi dodają ton, nie zmieniają treści).
    /// </summary>
    public static List<string> ParseSpeech(string? text, IReadOnlyList<string> lines)
    {
        var speech = Root(text) is { } o ? Strings(o["speech"]) : [];
        return lines.Select((l, i) =>
        {
            if (i >= speech.Count) return l;
            var tagged = AudioTags.Repair(speech[i], true, l);
            return Words(AudioTags.Clean(tagged, false)) == Words(l) ? tagged : l;
        }).ToList();
    }

    private static string Words(string s) => string.Join(" ", new string(s.Select(c => char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ').ToArray()).Split(' ', StringSplitOptions.RemoveEmptyEntries));
    private static string Clean(string s) => string.Join(" ", AudioTags.Strip(s).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    private static string Cut(string s, int max) => s.Length <= max ? s : s[..max].TrimEnd() + "…";
    private static int? Int(JsonNode? n) => n is JsonValue v && v.TryGetValue<double>(out var d) && double.IsFinite(d) ? (int)Math.Round(d) : null;
    private static List<string> Strings(JsonNode? n) => (n as JsonArray ?? []).Select(x => AdRules.Str(x).Trim()).Where(x => x.Length > 0).ToList();
    private static JsonObject? Root(string? text)
    {
        if (InstagramRules.JsonPart(text) is not { } json) return null;
        try { return JsonNode.Parse(json) as JsonObject; } catch (JsonException) { return null; }
    }
}
