using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PTScheduler.Portal.Entities;

namespace PTScheduler.Portal.Services.Studio;

/// <summary>
/// Reklama wideo 9:16 — reguły bez sieci i bazy: katalog ujęć (studio/src/ad/AdShort.tsx), poprawianie szkicu od AI
/// (znane ujęcia, istniejące zrzuty, CTA na końcu), bezpieczne wklejanie poprawek językowych, episode.json i opis.txt.
/// </summary>
public static class AdRules
{
    public static readonly string[] Templates = ["ad-hook", "ad-story", "ad-mascot", "ad-screen", "ad-assistant", "ad-compare", "ad-benefits", "ad-rebrand",
        "ad-scene", "ad-kinetic", "ad-notify", "ad-cta"];

    /// <summary>Najwięcej ilustracji AI (ad-scene) w jednym filmie — koszt i spójność.</summary>
    public const int MaxArtScenes = 3;

    /// <summary>Ujęcia poradników (Tips.json) — tylko z katalogu, nie dla scenarzysty AI.</summary>
    public static readonly string[] TipTemplates = ["tip-intro", "tip-step", "tip-done"];

    /// <summary>Wszystko, co wolno zapisać ręcznie w scenie.</summary>
    public static IEnumerable<string> EditableTemplates => Templates.Concat(TipTemplates);

    public const string Accent = "#06D6A0";
    public static readonly string[] Background = ["#110E1B", "#5B21B6"];

    /// <summary>Ujęcia z limitami tekstów. *gwiazdki* = wyróżnione słowa (mogą objąć kilka słów i stać przed interpunkcją).</summary>
    public const string Catalog = """
        - "ad-hook" – otwarcie jak ekran blokady: „big” widać od pierwszej klatki (miniatura filmu!), wiadomości od klientów wpadają z wibracją, potem puenta.
          {"template":"ad-hook","messages":["0–4 wiadomości od klientów, każda ≤ 38 znaków"],"big":"≤ 8 znaków, np. 23:07 albo 3 h","line":"≤ 48 znaków, z *wyróżnieniem*","mood":"think|remind|sleep"}
        - "ad-story" – animowana historia z Hantelkiem, jedna z sześciu sytuacji. snooze: Hantelek ucisza budzik, gdy klienci sami się zapisują. lift: Hantelek podnosi sztangę i bije rekord 55 kg. send: zaproszenie na wolny termin leci papierowym samolotem. calendar: Ola rezerwuje czwartek 18:00. pass: Marcie po szóstym treningu z ośmiu zostają dwa wejścia. strength: rekord w przysiadzie z 50 na 55 kg. Dopasuj słowa lektora do obrazu. cue to jedno słowo z tekstu lektora, przy którym animacja pokaże efekt.
          {"template":"ad-story","mode":"snooze|lift|send|calendar|pass|strength","cue":"rezerwuje"}
        - "ad-mascot" – Hantelek duży na środku, mówi do widza dymkiem.
          {"template":"ad-mascot","bubble":"≤ 70 znaków","mood":"hello|happy","name":"podpis ≤ 30 znaków, np. Twój asystent AI w Hantly"}
        - "ad-screen" – PRAWDZIWY ekran aplikacji w telefonie (wjazd 3D, powolne przewijanie); kamera po kolei przybliża punkty (callouts) i pokazuje opis przy każdym.
          {"template":"ad-screen","screen":"dokładna nazwa pliku z listy zrzutów","caption":"nagłówek ≤ 40 znaków z *wyróżnieniem*","callouts":[{"text":"≤ 26 znaków","y":0.0–1.0}],"scroll":0.0–1.0,"side":"right|left","mood":"happy|think|celebrate"}
          callouts: 0–3, "y" weź z dymków w opisie zrzutu (pozycja przy scroll=0). "scroll" > 0 tylko, gdy ekran jest wyższy niż 2,2× szerokości i ciekawe rzeczy są niżej.
        - "ad-assistant" – czat z asystentem AI: AI pisze (kropki), podpowiada, trener odpowiada krótko.
          {"template":"ad-assistant","title":"≤ 40 znaków z *wyróżnieniem*","agent":"nazwa asystenta ≤ 24 znaki","messages":[{"from":"ai|me","text":"≤ 110 znaków"}],"mood":"hello|happy"}
          2–4 wiadomości, pierwsza od AI – konkretna podpowiedź z wiedzy o produkcie (fikcyjne imiona klientów).
        - "ad-compare" – przed/po: stary sposób przekreślany na czerwono, potem nowy z ptaszkami.
          {"template":"ad-compare","before":["3× ≤ 30 znaków"],"after":["3× ≤ 30 znaków"],"beforeLabel":"≤ 16 znaków","afterLabel":"≤ 16 znaków"}
        - "ad-benefits" – lista korzyści wjeżdżająca z ptaszkami.
          {"template":"ad-benefits","title":"≤ 40 znaków z *wyróżnieniem*","items":["3–4× ≤ 34 znaki"],"mood":"happy"}
        - "ad-rebrand" – zmiana brandingu na żywo: telefon z aplikacją studia, obok paleta; palec stuka w kolor i nowa marka rozlewa się po ekranie (kolor przycisków, logo z inicjałem, nazwa studia). Do filmów o własnym wyglądzie aplikacji, kolorach i logo trenera.
          {"template":"ad-rebrand","title":"≤ 40 znaków z *wyróżnieniem*","themes":[{"name":"fikcyjna nazwa studia ≤ 18 znaków","color":"#RRGGBB"}],"mood":"happy|celebrate"}
          themes: 2–4, wyraźnie różne, nasycone kolory (np. fiolet → morski → pomarańcz); pierwszy = punkt wyjścia, ostatni zostaje do końca. Lektor mówi o zmianie, nie wylicza kolorów.
        - "ad-scene" – PEŁNOEKRANOWA ILUSTRACJA AI (kinowa scena z życia trenera albo Hantelek w akcji), powolny najazd kamery, głębia, nagłówek. Najmocniejszy obraz filmu — do haka, emocji i puenty. Najwyżej 3 w filmie.
          {"template":"ad-scene","art":"PO ANGIELSKU, 1–2 zdania: co dokładnie widać (miejsce, osoba, czynność, pora dnia, nastrój), bez napisów i logo","headline":"≤ 40 znaków z *wyróżnieniem*","hantelek":true|false,"mood":"happy|think|celebrate|remind|sleep","align":"top|bottom"}
          Przykład art: "A tired female personal trainer sits alone in an empty gym at 11 pm, phone glowing with dozens of client messages". hantelek: true = maskotka jest bohaterem obrazu.
        - "ad-kinetic" – sama typografia na pełen ekran: 2–4 krótkie linijki wbijają się jedna po drugiej, rytm jak w zwiastunie. Do mocnych stwierdzeń i zwrotów akcji.
          {"template":"ad-kinetic","lines":["2–4 linijki po ≤ 18 znaków, z *wyróżnieniem*"],"mood":"think|happy"}
        - "ad-notify" – ekran blokady telefonu, na który wpadają powiadomienia z Hantly (nowa rezerwacja, płatność, przypomnienie). Pokazuje, że aplikacja pracuje za trenera.
          {"template":"ad-notify","title":"≤ 40 znaków z *wyróżnieniem*","time":"np. 21:47","notes":[{"title":"≤ 24 znaki","text":"≤ 60 znaków","ago":"teraz|1 min|5 min"}]}
          notes: 2–3 (pierwsze = najnowsze), fikcyjne imiona, tylko funkcje z wiedzy o produkcie.
        - "ad-cta" – finał: Hantelek salto, logo, cena, pulsujący przycisk, adres.
          {"template":"ad-cta","headline":"≤ 40 znaków z *wyróżnieniem*","price":"≤ 10 znaków, np. 0 zł","button":"≤ 24 znaki","note":"≤ 50 znaków"}
        """;

    // ── Szkic od AI ──────────────────────────────────────────────────

    public sealed class Draft
    {
        public string Title { get; set; } = "";
        public string Description { get; set; } = "";
        public List<string> Tags { get; set; } = [];
        public List<string> Hooks { get; set; } = [];
        public string PinnedComment { get; set; } = "";
        /// <summary>Muzyka wybrana przez scenarzystę (klucz z biblioteki) — gdy film nie ma własnego wyboru.</summary>
        public string? Music { get; set; }
        public List<DraftScene> Scenes { get; set; } = [];
        /// <summary>Narada ekipy, z której powstał scenariusz (null — bez narady).</summary>
        public CrewRules.Minutes? Crew { get; set; }
    }

    public sealed class DraftScene
    {
        public string Kind { get; set; } = "fact";
        public int? Number { get; set; }
        public string Headline { get; set; } = "";
        public string Icon { get; set; } = "";
        public string Text { get; set; } = "";
        public JsonObject Story { get; set; } = [];
    }

    /// <summary>Odczyt szkicu: "story" może przyjść jako obiekt albo jako JSON w stringu.</summary>
    public static Draft? ParseDraft(string? text)
    {
        var json = InstagramRules.JsonPart(text);
        if (json is null) return null;
        JsonObject? root;
        try { root = JsonNode.Parse(json) as JsonObject; } catch (JsonException) { return null; }
        if (root?["scenes"] is not JsonArray scenes || scenes.Count == 0) return null;
        return new Draft
        {
            Title = Str(root["title"]), Description = Str(root["description"]), PinnedComment = Str(root["pinnedComment"]),
            Tags = Strings(root["tags"]), Hooks = Strings(root["hooks"]), Music = Str(root["music"]) is { Length: > 0 } m ? m : null,
            Scenes = scenes.OfType<JsonObject>().Select(s => new DraftScene
            {
                Kind = Str(s["kind"]), Number = s["number"] is JsonValue nv && nv.TryGetValue<int>(out var n) ? n : null,
                Headline = Str(s["headline"]), Icon = Str(s["icon"]), Text = Str(s["text"]), Story = StoryOf(s["story"]),
            }).ToList(),
        };
    }

    public static JsonObject StoryOf(JsonNode? node)
    {
        try
        {
            return node switch
            {
                JsonObject o => (JsonObject)o.DeepClone(),
                JsonValue v when v.TryGetValue<string>(out var s) && s.TrimStart().StartsWith('{') => JsonNode.Parse(s) as JsonObject ?? [],
                _ => [],
            };
        }
        catch (JsonException) { return []; }
    }

    /// <summary>
    /// Pilnuje, żeby reklama dała się wyrenderować i była uczciwa: znane ujęcia, tylko istniejące (i dozwolone) zrzuty,
    /// ostatnia scena = CTA, rodzaje scen hook/fact/outro, rozsądne długości. Brak zrzutów → telefon zamienia się w listę korzyści.
    /// </summary>
    public static Draft Sanitize(Draft d, IReadOnlyList<string> usableScreens, string ctaNote, IReadOnlySet<string>? sounds = null)
    {
        SanitizeSound(d, sounds ?? new HashSet<string>());
        StripTags(d);
        d.Scenes = d.Scenes.Where(s => !string.IsNullOrWhiteSpace(s.Text) || s.Story.Count > 0).Take(10).ToList();
        var used = new HashSet<string>();
        foreach (var s in d.Scenes)
        {
            if (!Templates.Contains(Template(s.Story)))
                s.Story = new JsonObject { ["template"] = "ad-mascot", ["bubble"] = Cut(s.Headline.Length > 0 ? s.Headline : s.Text, 70), ["mood"] = "happy" };
            if (Str(s.Story["screen"]) is { Length: > 0 } f && usableScreens.Contains(f)) used.Add(f);
        }
        foreach (var s in d.Scenes.Where(s => Template(s.Story) == "ad-rebrand")) SanitizeRebrand(s.Story);
        SanitizeNewShots(d);
        foreach (var s in d.Scenes.Where(s => Template(s.Story) == "ad-screen"))
        {
            if (usableScreens.Contains(Str(s.Story["screen"]))) continue;
            var spare = usableScreens.FirstOrDefault(x => !used.Contains(x));
            if (spare is not null)
            {
                s.Story["screen"] = spare;
                s.Story["callouts"] = new JsonArray(); // dymki opisywały inny ekran
                used.Add(spare);
                continue;
            }
            var items = new JsonArray();
            foreach (var co in s.Story["callouts"] as JsonArray ?? []) if (Str(co?["text"]) is { Length: > 0 } t) items.Add(t);
            s.Story = new JsonObject { ["template"] = "ad-benefits", ["title"] = Str(s.Story["caption"]), ["items"] = items, ["mood"] = "happy" };
        }
        if (d.Scenes.Count > 0 && Template(d.Scenes[^1].Story) != "ad-cta")
            d.Scenes[^1].Story = new JsonObject
            {
                ["template"] = "ad-cta", ["headline"] = "Zacznij *za darmo*", ["price"] = "0 zł", ["button"] = "Zacznij za darmo", ["note"] = Cut(ctaNote, 50),
            };
        var number = 0;
        for (var i = 0; i < d.Scenes.Count; i++)
        {
            var s = d.Scenes[i];
            s.Kind = i == 0 ? "hook" : i == d.Scenes.Count - 1 ? "outro" : "fact";
            s.Number = s.Kind == "fact" ? ++number : null;
            s.Headline = Cut(s.Headline.Trim(), 22);
            s.Icon = s.Icon.Trim() is { Length: > 0 and <= 8 } icon ? icon : "✨";
            s.Text = s.Text.Trim();
        }
        d.Title = Cut(d.Title.Trim(), 100);
        d.Tags = d.Tags.Select(t => t.Trim()).Where(t => t.Length > 0).Distinct().Take(15).ToList();
        d.Hooks = d.Hooks.Select(t => t.Trim()).Where(t => t.Length > 0).Take(3).ToList();
        return d;
    }

    /// <summary>Znaczniki emocji dla lektora („[confident]”) wpisane w tekst sceny, napisy albo opis — widz nie może ich zobaczyć.</summary>
    private static void StripTags(Draft d)
    {
        (d.Title, d.Description, d.PinnedComment) = (AudioTags.Strip(d.Title), AudioTags.Strip(d.Description), AudioTags.Strip(d.PinnedComment));
        d.Hooks = [.. d.Hooks.Select(AudioTags.Strip)];
        foreach (var s in d.Scenes)
        {
            (s.Headline, s.Text) = (AudioTags.Strip(s.Headline), AudioTags.Strip(s.Text));
            s.Story = (JsonObject)Texts(s.Story, AudioTags.Strip)!;
        }
    }

    /// <summary>Pola ujęcia, które sterują obrazem albo są opisem po angielsku dla modelu grafiki — nie są tekstem dla widza.</summary>
    private static readonly HashSet<string> NotText = ["template", "screen", "mood", "side", "from", "y", "scroll", "shot", "box", "sfx", "art", "hantelek", "align", "image", "time", "mode", "color", "cue", "pace", .. StudioArt.Technical];

    private static JsonNode? Texts(JsonNode? node, Func<string, string> map) => node switch
    {
        JsonObject o => new JsonObject(o.Select(p => KeyValuePair.Create(p.Key, NotText.Contains(p.Key) ? p.Value?.DeepClone() : Texts(p.Value, map)))),
        JsonArray a => new JsonArray([.. a.Select(x => Texts(x, map))]),
        JsonValue v when v.TryGetValue<string>(out var s) => map(s),
        _ => node?.DeepClone(),
    };

    /// <summary>Angielskie słowa w tekstach, które zobaczy widz: „scena 2: confident”. Puste = w porządku.</summary>
    public static List<string> ForeignWords(Draft d)
    {
        var found = new List<string>();
        void Check(string where, IEnumerable<string> texts) { if (texts.SelectMany(PolishText.ForeignWords).Distinct().ToList() is { Count: > 0 } w) found.Add($"{where}: {string.Join(", ", w)}"); }
        Check("tytuł", [d.Title]);
        Check("opis", [d.Description]);
        for (var i = 0; i < d.Scenes.Count; i++)
        {
            var texts = new List<string> { d.Scenes[i].Headline, d.Scenes[i].Text };
            Texts(d.Scenes[i].Story, s => { texts.Add(s); return s; });
            Check($"scena {i}", texts);
        }
        return found;
    }

    /// <summary>
    /// ad-scene: opis obrazu (8–400 znaków), najwyżej <see cref="MaxArtScenes"/> na film — nadmiarowe stają się ad-kinetic.
    /// ad-kinetic: 1–4 linijki; ad-notify: 1–3 powiadomienia. Puste ujęcia zamieniają się w Hantelka z dymkiem.
    /// </summary>
    public static void SanitizeNewShots(Draft d)
    {
        var arts = 0;
        foreach (var s in d.Scenes)
        {
            var st = s.Story;
            switch (Template(st))
            {
                case "ad-scene":
                    var art = Str(st["art"]).Trim();
                    st["headline"] = Cut(Str(st["headline"]).Trim(), 44);
                    st["align"] = Str(st["align"]) == "top" ? "top" : "bottom";
                    if (art.Length >= 8 && arts < MaxArtScenes) { st["art"] = Cut(art, 400); arts++; break; }
                    s.Story = new JsonObject { ["template"] = "ad-kinetic", ["lines"] = new JsonArray(Cut(Str(st["headline"]).Length > 0 ? Str(st["headline"]) : s.Headline, 40)), ["mood"] = "happy" };
                    break;
                case "ad-kinetic":
                    var lines = new JsonArray();
                    foreach (var l in st["lines"] as JsonArray ?? []) if (Str(l).Trim() is { Length: > 0 } t && lines.Count < 4) lines.Add(Cut(t, 24));
                    if (lines.Count == 0 && (s.Headline.Length > 0 || s.Text.Length > 0)) lines.Add(Cut(s.Headline.Length > 0 ? s.Headline : s.Text, 24));
                    st["lines"] = lines;
                    break;
                case "ad-notify":
                    var notes = new JsonArray();
                    foreach (var n in (st["notes"] as JsonArray ?? []).OfType<JsonObject>())
                        if (Str(n["text"]).Trim() is { Length: > 0 } text && notes.Count < 3)
                            notes.Add(new JsonObject { ["title"] = Cut(Str(n["title"]).Trim() is { Length: > 0 } nt ? nt : "Hantly", 26), ["text"] = Cut(text, 64), ["ago"] = Cut(Str(n["ago"]).Trim() is { Length: > 0 } a ? a : "teraz", 8) });
                    if (notes.Count == 0)
                    {
                        s.Story = new JsonObject { ["template"] = "ad-mascot", ["bubble"] = Cut(s.Headline.Length > 0 ? s.Headline : s.Text, 70), ["mood"] = "happy" };
                        break;
                    }
                    st["notes"] = notes;
                    st["title"] = Cut(Str(st["title"]).Trim(), 44);
                    st["time"] = System.Text.RegularExpressions.Regex.IsMatch(Str(st["time"]), "^[0-2]?[0-9]:[0-5][0-9]$") ? Str(st["time"]) : "21:47";
                    break;
            }
        }
    }

    /// <summary>Kolory i nazwy motywów w ad-rebrand: tylko #RRGGBB, 2–4 różne; złe wpisy wypadają, za mało → gotowa paleta.</summary>
    public static void SanitizeRebrand(JsonObject story)
    {
        var themes = new JsonArray();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in (story["themes"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var name = Cut(Str(t["name"]).Trim(), 18);
            var color = Str(t["color"]).Trim();
            if (name.Length == 0 || !System.Text.RegularExpressions.Regex.IsMatch(color, "^#[0-9A-Fa-f]{6}$") || !seen.Add(color)) continue;
            themes.Add(new JsonObject { ["name"] = name, ["color"] = color.ToUpperInvariant() });
            if (themes.Count == 4) break;
        }
        if (themes.Count < 2)
            themes = new JsonArray(
                new JsonObject { ["name"] = "Twoje studio", ["color"] = "#7C3AED" },
                new JsonObject { ["name"] = "Studio Forma", ["color"] = "#0EA5E9" },
                new JsonObject { ["name"] = "Moc Ruchu", ["color"] = "#F97316" });
        story["themes"] = themes;
        story["title"] = Cut(Str(story["title"]).Trim(), 44);
    }

    /// <summary>Akcentów dźwiękowych od scenarzysty na ujęcie (resztę dźwięków dobiera kompozycja).</summary>
    public const int MaxSceneSfx = 2;

    /// <summary>
    /// Dźwięk od scenarzysty: muzyka i akcenty tylko z istniejącej biblioteki (nic nie jest generowane na nowo),
    /// akcent = {"key","at" 0–1}, najwyżej <see cref="MaxSceneSfx"/> na ujęcie; resztę usuwamy.
    /// </summary>
    public static void SanitizeSound(Draft d, IReadOnlySet<string> sounds)
    {
        var music = StudioMedia.Library.Where(x => x.Kind == StudioMedia.SoundKind.Music && sounds.Contains(x.Key)).Select(x => x.Key).ToHashSet();
        var effects = StudioMedia.Library.Where(x => x.Kind == StudioMedia.SoundKind.Effect && sounds.Contains(x.Key)).Select(x => x.Key).ToHashSet();
        d.Music = d.Music is { } m && music.Contains(m.Trim()) ? m.Trim() : null;
        foreach (var s in d.Scenes)
        {
            var clean = new JsonArray();
            foreach (var cue in (s.Story["sfx"] as JsonArray ?? []).OfType<JsonObject>())
            {
                var key = Str(cue["key"]).Trim();
                if (!effects.Contains(key) || clean.Count >= MaxSceneSfx) continue;
                var at = cue["at"] is JsonValue av && double.TryParse(av.ToJsonString().Trim('"'), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var a) ? Math.Clamp(a, 0, 0.95) : 0.5;
                clean.Add(new JsonObject { ["key"] = key, ["at"] = Math.Round(at, 2) });
            }
            if (clean.Count > 0) s.Story["sfx"] = clean; else s.Story.Remove("sfx");
        }
    }

    // ── Bez powtórek ─────────────────────────────────────────────────

    /// <summary>Zrobiony już film: tytuł, hak (lektor sceny 0), układ ujęć i cały tekst lektora — scenarzysta ma się od nich odróżnić.</summary>
    public sealed record FilmSummary(int Id, string Title, string Hook, string Shape, string Brief = "", string Body = "");

    /// <summary>Od tego podobieństwa (0–1) nowy scenariusz uznajemy za powtórkę: jedno ponowienie, potem ostrzeżenie.</summary>
    public const double SimilarThreshold = 0.5;

    /// <summary>Zwięzła lista do promptu (ok. 20 tokenów na film) — najnowsze pierwsze.</summary>
    public static string ExistingForPrompt(IReadOnlyList<FilmSummary> films) =>
        films.Count == 0 ? "" : "Już zrobione filmy — wybierz INNĄ bolączkę i funkcję, inny hak i inny układ ujęć:\n" +
            string.Join("\n", films.Select(f => $"- „{Cut(f.Title, 60)}” | hak: {Cut(f.Hook, 70)} | ujęcia: {f.Shape}"));

    public static FilmSummary Summary(int id, string title, string brief, IEnumerable<(string Text, string StoryJson)> scenes)
    {
        var list = scenes.ToList();
        var shape = string.Join(">", list.Select(s => Template(StoryOf(TryParse(s.StoryJson))).Replace("ad-", "")).Where(t => t.Length > 0));
        return new FilmSummary(id, title, list.Count > 0 ? list[0].Text : "", shape, brief, string.Join(" ", list.Select(s => s.Text)));
    }

    public static FilmSummary Summary(Draft d) =>
        new(0, d.Title, d.Scenes.Count > 0 ? d.Scenes[0].Text : "", string.Join(">", d.Scenes.Select(s => Template(s.Story).Replace("ad-", ""))),
            Body: string.Join(" ", d.Scenes.Select(s => s.Text)));

    /// <summary>
    /// Podobieństwo dwóch filmów 0–1, liczone lokalnie, bez AI. Wspólne rdzenie słów tytułu, haka i briefu oraz układ ujęć;
    /// gdy oba filmy mają tekst lektora — także wspólne słowa całego tekstu (40%), bo dwa filmy o tym samym mówią podobnie
    /// nawet przy innym tytule. Układ ujęć: ten sam = 1, częściowo wspólny = udział wspólnej kolejności.
    /// </summary>
    public static double Similarity(FilmSummary a, FilmSummary b)
    {
        var head = Jaccard(Stems($"{a.Title} {a.Hook} {a.Brief}"), Stems($"{b.Title} {b.Hook} {b.Brief}"));
        var shape = ShapeSimilarity(a.Shape, b.Shape);
        if (a.Body.Length == 0 || b.Body.Length == 0) return Math.Round(0.7 * head + 0.3 * (shape == 1 ? 1 : 0), 2);
        // Teksty lektora o różnych tematach i tak dzielą trochę słów (grafik, termin…) — skala 1,6 rozciąga zakres „naprawdę podobnych”.
        var body = Math.Min(1, 1.6 * Jaccard(Stems(a.Body), Stems(b.Body)));
        return Math.Round(0.4 * head + 0.4 * body + 0.2 * shape, 2);
    }

    private static double Jaccard(HashSet<string> a, HashSet<string> b) =>
        a.Count == 0 || b.Count == 0 ? 0 : (double)a.Intersect(b).Count() / a.Union(b).Count();

    /// <summary>Układ ujęć: 1 — identyczny, inaczej długość najdłuższego wspólnego podciągu / dłuższy układ.</summary>
    public static double ShapeSimilarity(string a, string b)
    {
        if (a.Length == 0 || b.Length == 0) return 0;
        if (a == b) return 1;
        var x = a.Split('>');
        var y = b.Split('>');
        var dp = new int[x.Length + 1, y.Length + 1];
        for (var i = 1; i <= x.Length; i++)
            for (var j = 1; j <= y.Length; j++)
                dp[i, j] = x[i - 1] == y[j - 1] ? dp[i - 1, j - 1] + 1 : Math.Max(dp[i - 1, j], dp[i, j - 1]);
        return Math.Round((double)dp[x.Length, y.Length] / Math.Max(x.Length, y.Length), 2);
    }

    public static (FilmSummary Film, double Score)? MostSimilar(FilmSummary draft, IEnumerable<FilmSummary> existing) =>
        existing.Select(f => (Film: f, Score: Similarity(draft, f))).OrderByDescending(x => x.Score).FirstOrDefault() is { Film: not null } best
            ? best : null;

    private static HashSet<string> Stems(string text) =>
        System.Text.RegularExpressions.Regex.Matches(text.ToLowerInvariant(), @"\p{L}{4,}").Select(m => m.Value.Length > 6 ? m.Value[..6] : m.Value)
            .Where(w => !StopWords.Contains(w)).ToHashSet();

    private static readonly HashSet<string> StopWords = ["hantl", "hantly", "hantel", "trener", "trenera", "klient", "klienc", "aplika", "który", "która", "które", "twoje", "twoja", "twoich", "jeszcz", "teraz", "tylko", "wszyst"];

    private static JsonNode? TryParse(string json) { try { return JsonNode.Parse(json); } catch (JsonException) { return null; } }

    public static string Pace(JsonObject? story) =>
        Str(story?["pace"]) is "calm" or "normal" or "brisk" ? Str(story?["pace"]) : "";

    public static string Template(JsonObject story) => Str(story["template"]);

    /// <summary>Zrzuty użyte w scenach (do sekcji „screens” w episode.json i do pilnowania RODO).</summary>
    public static IEnumerable<string> ScreensUsed(IEnumerable<JsonObject> stories) =>
        stories.Where(s => Template(s) == "ad-screen").Select(s => Str(s["screen"])).Where(f => f.Length > 0).Distinct();

    // ── Poprawki językowe ────────────────────────────────────────────

    /// <summary>
    /// Wkleja do ujęcia tylko polskie teksty z wersji po redakcji: napisy, dymki, wiadomości. Szablon, liczby (y, scroll),
    /// nazwy plików, nastroje i strony zostają z oryginału — redaktor nie może zepsuć animacji.
    /// </summary>
    public static JsonObject MergeTexts(JsonObject original, JsonObject? edited)
    {
        var result = (JsonObject)original.DeepClone();
        if (edited is null) return result;
        foreach (var (key, value) in original)
        {
            if (key is "template" or "screen" or "mood" or "side" or "from" or "y" or "scroll" or "shot" or "box" or "sfx" or "art" or "hantelek" or "align" or "image" or "time" || StudioArt.Technical.Contains(key)) continue;
            var e = edited[key];
            switch (value)
            {
                case JsonValue v when v.TryGetValue<string>(out _) && e is JsonValue ev && ev.TryGetValue<string>(out var text) && text.Trim().Length > 0:
                    result[key] = text.Trim();
                    break;
                case JsonArray arr when e is JsonArray earr && earr.Count == arr.Count:
                    var merged = new JsonArray();
                    for (var i = 0; i < arr.Count; i++)
                        merged.Add(arr[i] switch
                        {
                            JsonObject o => MergeTexts(o, earr[i] as JsonObject),
                            JsonValue sv when sv.TryGetValue<string>(out _) && earr[i] is JsonValue esv && esv.TryGetValue<string>(out var s) && s.Trim().Length > 0 => s.Trim(),
                            var other => other?.DeepClone(),
                        });
                    result[key] = merged;
                    break;
            }
        }
        return result;
    }

    // ── Pliki dla renderera ──────────────────────────────────────────

    /// <summary>episode.json reklamy (format „ad”) — to, co czyta studio/src/ad/AdShort.tsx.</summary>
    public static string EpisodeJson(StudioVideo v, IReadOnlyList<StudioScene> scenes, string website, string screensDir,
        IReadOnlyDictionary<string, (int W, int H)> screenSizes, object sound, IReadOnlyDictionary<string, (int W, int H)>? tipShots = null,
        IReadOnlySet<string>? arts = null)
    {
        // Strip: starsze scenariusze mogły mieć znacznik emocji w tekście — napisy w filmie powstają właśnie z „text”.
        var stories = scenes.Select(s => (JsonObject)Texts(StoryOf(JsonNode.Parse(string.IsNullOrWhiteSpace(s.StoryJson) ? "{}" : s.StoryJson)), AudioTags.Strip)!).ToList();
        // Ilustracja AI sceny ad-scene: tylko gdy plik już leży w katalogu filmu (inaczej renderer pokaże tło).
        var artUsed = new List<string>();
        for (var i = 0; i < stories.Count; i++)
            if (StudioArt.FileFor(scenes[i].Order, stories[i]) is { } file && arts?.Contains(file) == true)
            {
                stories[i]["image"] = file;
                artUsed.Add(file);
            }
        var used = ScreensUsed(stories).Where(screenSizes.ContainsKey).ToDictionary(f => f, f => new { w = screenSizes[f].W, h = screenSizes[f].H });
        // kroki poradnika: tylko pliki, które leżą w katalogu odcinka (brakujący zrzut = plansza zamiast wywróconego renderu)
        var tips = stories.Where(s => Template(s) == "tip-step").Select(s => Str(s["shot"])).Distinct()
            .Where(f => tipShots?.ContainsKey(f) == true).ToDictionary(f => f, f => new { w = tipShots![f].W, h = tipShots[f].H });
        var root = new
        {
            id = v.Slug,
            title = v.Title,
            format = "ad",
            website,
            screensDir,
            theme = new { accent = Accent, background = Background },
            channel = new { name = "Hantly", tagline = "" },
            sound,
            screens = used,
            tipShots = tips,
            art = artUsed,
            scenes = scenes.Select((s, i) => new
            {
                kind = s.Kind, number = s.Number, headline = AudioTags.Strip(s.Headline), keyline = "", icon = s.Icon,
                expression = "happy", gesture = "point", text = AudioTags.Strip(s.Text), story = stories[i],
            }),
        };
        return JsonSerializer.Serialize(root, StudioRules.Json);
    }

    /// <summary>opis.txt do ręcznej publikacji: tytuł, opis, hashtagi, komentarz do przypięcia, warianty haka.</summary>
    public static string DescriptionTxt(StudioVideo v, IReadOnlyList<string> tags, IReadOnlyList<string> hooks, string website, bool garmin)
    {
        var sb = new StringBuilder();
        sb.AppendLine("TYTUŁ").AppendLine(v.Title).AppendLine();
        sb.AppendLine("OPIS").AppendLine(v.Description.Trim());
        var hashtags = tags.Select(t => "#" + t.TrimStart('#').Replace(" ", "")).Where(t => t.Length > 1).Distinct().ToList();
        if (hashtags.Count > 0 && !v.Description.Contains('#')) sb.AppendLine().AppendLine(string.Join(" ", hashtags));
        if (garmin && (v.Title + v.Description).Contains("Garmin", StringComparison.OrdinalIgnoreCase))
            sb.AppendLine().AppendLine(StudioService.GarminAttribution);
        sb.AppendLine().AppendLine("KOMENTARZ DO PRZYPIĘCIA").AppendLine(v.PinnedComment.Trim());
        if (hooks.Count > 0)
        {
            sb.AppendLine().AppendLine("INNE OTWARCIA (do testów)");
            foreach (var h in hooks) sb.AppendLine("- " + h);
        }
        sb.AppendLine().AppendLine("STRONA").AppendLine(website);
        return sb.ToString();
    }

    /// <summary>Słowa lektora i szacunkowy czas (ok. 2,6 słowa na sekundę).</summary>
    public static (int Words, double Seconds) Length(IEnumerable<string> texts)
    {
        var words = texts.Sum(t => t.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length);
        return (words, Math.Round(words / 2.6, 0));
    }

    /// <summary>Nazwa katalogu filmu dla renderera — tylko [a-z0-9-].</summary>
    public static string NewSlug(DateTime utcNow) =>
        $"reklama-{utcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}-{Random.Shared.Next(0x1000, 0xFFFF):x4}";

    // ── Pomocnicze ───────────────────────────────────────────────────

    public static string Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";

    public static List<string> Strings(JsonNode? n) =>
        n is JsonArray a ? a.Select(Str).Where(s => s.Length > 0).ToList() : [];

    public static string Cut(string s, int max) => s.Length <= max ? s : s[..max].TrimEnd();
}
