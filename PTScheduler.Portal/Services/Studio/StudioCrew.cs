using System.Globalization;
using System.Text.Json;
using K = PTScheduler.Portal.Services.SiteSettingsService.Keys;
using C = PTScheduler.Portal.Services.Studio.CrewRules;
using R = PTScheduler.Portal.Services.Studio.StudioRules;

namespace PTScheduler.Portal.Services.Studio;

/// <summary>
/// Przebieg narad ekipy filmowej AI (role i zasady: <see cref="CrewRules"/>). Każda rola to osobne zapytanie do własnego modelu;
/// opinie powstają równolegle i niezależnie, żeby nikt nie powtarzał po poprzedniku. Każda wypowiedź od razu trafia do zapisu narady,
/// więc na stronie filmu widać rozmowę na żywo. Narada ma limit kosztu — po jego przekroczeniu film powstaje dalej, tylko bez dyskusji.
/// </summary>
public class StudioCrew(AiService ai, StudioService studio, SiteSettingsService settings, ILogger<StudioCrew> logger)
{
    public const decimal DefaultMaxUsd = 1.5m;
    /// <param name="Paint">Grafik maluje obrazki przed akceptacją scenariusza.</param>
    public sealed record Options(bool Enabled, decimal MaxUsd, Dictionary<string, string> Models, bool Paint = true);

    public async Task<Options> OptionsAsync()
    {
        var s = await settings.GetAllAsync(K.StudioCrew, K.StudioCrewModels, K.StudioCrewMaxUsd, K.StudioCrewArt);
        Dictionary<string, string> models = [];
        try { models = JsonSerializer.Deserialize<Dictionary<string, string>>(s[K.StudioCrewModels] is { Length: > 0 } j ? j : "{}") ?? []; }
        catch (JsonException) { /* uszkodzony zapis = modele domyślne */ }
        return new(s[K.StudioCrew] != "false",
            decimal.TryParse(s[K.StudioCrewMaxUsd], NumberStyles.Float, CultureInfo.InvariantCulture, out var m) ? Math.Clamp(m, 0.1m, 20m) : DefaultMaxUsd, models, s[K.StudioCrewArt] != "false");
    }

    public Task SaveOptionsAsync(Options o) => settings.SetManyAsync(new Dictionary<string, string>
    {
        [K.StudioCrew] = o.Enabled ? "true" : "false",
        [K.StudioCrewArt] = o.Paint ? "true" : "false",
        [K.StudioCrewMaxUsd] = Math.Clamp(o.MaxUsd, 0.1m, 20m).ToString("0.##", CultureInfo.InvariantCulture),
        [K.StudioCrewModels] = JsonSerializer.Serialize(o.Models.Where(m => m.Value.Trim().Length > 0 && C.Roles.Any(r => r.Key == m.Key)).ToDictionary(m => m.Key, m => m.Value.Trim())),
    });

    /// <summary>Trwająca narada: zapis, limit i miejsce, do którego trafia każda nowa wypowiedź.</summary>
    public sealed class Meeting(Options options, StudioService.Options studio, Func<C.Minutes, Task>? save, C.Minutes? minutes = null)
    {
        public C.Minutes Minutes { get; } = minutes ?? new();
        public decimal Spent { get; private set; } = minutes?.CostUsd ?? 0;
        public void Pay(decimal usd) { lock (this) Minutes.SpentUsd = Spent += usd; }
        public bool OverBudget => Spent >= options.MaxUsd;
        public decimal MaxUsd => options.MaxUsd;
        public Task SaveAsync() => save?.Invoke(Minutes) ?? Task.CompletedTask;

        /// <summary>Model roli; bez własnego — dotychczasowy model Studia (scenarzysta: pisanie, reszta: korekta).</summary>
        public string ModelOf(string role) =>
            options.Models.GetValueOrDefault(role) is { Length: > 0 } m ? m
            : (role == C.Writer ? studio.Writer : studio.Editor) is { Length: > 0 } old ? old : studio.Model;
    }

    /// <summary>Otwiera naradę; null — ekipa wyłączona w ustawieniach.</summary>
    public async Task<Meeting?> OpenAsync(Func<C.Minutes, Task>? save = null, bool force = false)
    {
        var o = await OptionsAsync();
        return o.Enabled || force ? new Meeting(o, await studio.OptionsAsync(), save) : null;
    }

    /// <summary>Dalszy ciąg narady (np. Grafik po gotowym scenariuszu): ten sam zapis i ten sam limit kosztu.</summary>
    public async Task<Meeting> ResumeAsync(C.Minutes minutes, Func<C.Minutes, Task>? save) => new(await OptionsAsync(), await studio.OptionsAsync(), save, minutes);

    public sealed record Answer(string? Text, string Model, decimal CostUsd, string? Error);

    /// <summary>Jedno pytanie do roli. Bez odpowiedzi (błąd, limit) narada idzie dalej — nikt nie jest niezbędny.</summary>
    public async Task<Answer> AskAsync(Meeting m, string role, string system, string user, int maxTokens, CancellationToken ct, string effort = "low", IReadOnlyList<string>? imagesJpegBase64 = null)
    {
        var model = m.ModelOf(role);
        if (m.OverBudget)
        {
            m.Minutes.Note = FormattableString.Invariant($"Narada doszła do limitu {m.MaxUsd:0.00} $ — dalej film powstał bez dyskusji.");
            return new(null, model, 0, "limit narady");
        }
        var r = await ai.CompleteAsync(StudioService.Feature, null, system, user, maxTokens: maxTokens, ct: ct, modelOverride: model, timeoutSeconds: 280, imagesJpegBase64: imagesJpegBase64, reasoningEffort: effort);
        // Model, który nie przyjmuje poziomu namysłu, dostaje to samo pytanie bez niego.
        if (r.Text is null && r.Error?.StartsWith("HTTP 400", StringComparison.Ordinal) == true)
            r = await ai.CompleteAsync(StudioService.Feature, null, system, user, maxTokens: maxTokens, ct: ct, modelOverride: model, timeoutSeconds: 280, imagesJpegBase64: imagesJpegBase64);
        m.Pay(r.CostUsd);
        if (r.Text is null) logger.LogWarning("Studio, ekipa: {Role} ({Model}) milczy — {Error}", role, r.Model, r.Error);
        return new(r.Text, r.Model, r.CostUsd, r.Error);
    }

    public static async Task ThinkAsync(Meeting m, string phase, params string[] roles)
    {
        (m.Minutes.Phase, m.Minutes.Thinking) = (phase, [.. roles]);
        await m.SaveAsync();
    }

    public static async Task SayAsync(Meeting m, string role, string say, Answer a, int? score = null, List<string>? fixes = null, string? image = null)
    {
        m.Minutes.Thinking.Remove(role);
        m.Minutes.Remarks.Add(new(role, m.Minutes.Phase ?? "", say, score, fixes ?? [], a.Model, a.CostUsd, image));
        await m.SaveAsync();
    }

    public static async Task CloseAsync(Meeting m)
    {
        m.Minutes.Thinking = [];
        m.Minutes.Phase = null;
        await m.SaveAsync();
    }

    public static string System(string role, string extra = "") => $"{C.Find(role).Persona}\n{C.Table}\n{extra}";

    /// <summary>Opinie kilku ról naraz, zapisane w stałej kolejności (reżyser na końcu, bo podsumowuje).</summary>
    private async Task<List<(string Role, C.Opinion Opinion)>> OpinionsAsync(Meeting m, string phase, IReadOnlyList<string> roles, Func<string, string> system, string user, int options, CancellationToken ct)
    {
        await ThinkAsync(m, phase, [.. roles]);
        var answers = await Task.WhenAll(roles.Select(async r => (Role: r, Answer: await AskAsync(m, r, system(r), user, 4000, ct))));
        var list = new List<(string, C.Opinion)>();
        foreach (var (role, a) in answers)
        {
            if (C.ParseOpinion(a.Text, options) is not { } o) { m.Minutes.Thinking.Remove(role); continue; }
            list.Add((role, o));
            await SayAsync(m, role, o.Say.Length > 0 ? o.Say : string.Join(" ", o.Fixes.Take(2)), a, o.Score, o.Fixes);
        }
        return list;
    }

    private static string Fixes(IEnumerable<(string Role, C.Opinion Opinion)> opinions) => string.Join("\n", opinions
        .Where(x => x.Opinion.Fixes.Count > 0 || x.Opinion.Say.Length > 0)
        .Select(x => $"{C.Find(x.Role).Name}{(x.Opinion.Score is { } s ? $" ({s}/10)" : "")}: {x.Opinion.Say}{string.Concat(x.Opinion.Fixes.Select(f => "\n  - " + f))}"));

    // ── Zwykły film: koncepcja ───────────────────────────────────────

    /// <summary>Scenarzysta kładzie na stół 4 koncepcje, trener i krytyk mówią, co o nich myślą, reżyser wybiera. Zwraca wskazówkę do promptu albo pustkę.</summary>
    public async Task<string> ConceptAsync(Meeting m, string writerSystem, string ask, R.Knowledge k, CancellationToken ct)
    {
        await ThinkAsync(m, "Pomysły", C.Writer);
        var a = await AskAsync(m, C.Writer, writerSystem, ask, 9000, ct, "medium");
        var concepts = AdStory.ParseConcepts(a.Text);
        if (concepts.Count == 0) { await CloseAsync(m); return ""; }
        await SayAsync(m, C.Writer, "Mam takie pomysły: " + string.Join(" ", concepts.Select((c, i) => $"{i + 1}) „{c.Hook}”")), a);

        var list = string.Join("\n", concepts.Select((c, i) => $"[{i}] {c.Format} | hak: {c.Hook} | {c.Story} | funkcja: {c.Feature} | emocja: {c.Emotion}"));
        var facts = "Funkcje produktu: " + string.Join("; ", k.Features.Take(16).Select(f => f.Name));
        var opinions = await OpinionsAsync(m, "Pomysły", [C.Trainer, C.Critic],
            r => System(r, $"{facts}\nOceń koncepcje. best = numer tej, którą byś zrobił; score = jak mocna jest (0–10); fixes = co w niej poprawić. Odpowiedź: {C.OpinionSchema}"),
            "Koncepcje:\n" + list, concepts.Count, ct);

        await ThinkAsync(m, "Pomysły", C.Director);
        var d = await AskAsync(m, C.Director, System(C.Director, $"{facts}\nWybierz jedną koncepcję i powiedz scenarzyście, co ma z niej wydobyć. Weź pod uwagę głosy ekipy, ale decydujesz Ty. Odpowiedź: {C.OpinionSchema}"),
            $"Koncepcje:\n{list}\n\nGłosy ekipy:\n{Fixes(opinions)}", 4000, ct);
        var decision = C.ParseOpinion(d.Text, concepts.Count);
        if (decision is not null) { opinions.Add((C.Director, decision)); await SayAsync(m, C.Director, decision.Say, d, decision.Score, decision.Fixes); }
        var pick = decision?.Best ?? C.Winner(opinions);
        var chosen = opinions.Where(o => o.Opinion.Best == pick || o.Role == C.Director).SelectMany(o => o.Opinion.Fixes).Take(6);
        await CloseAsync(m);
        return AdStory.ForPrompt(concepts[pick], string.Join(" ", new[] { decision?.Say ?? "" }.Concat(chosen).Where(x => x.Length > 0)));
    }

    // ── Gotowy scenariusz: analiza i projekt ─────────────────────────

    /// <summary>
    /// Scenariusz wstępny już jest: trener, krytyk i grafik czytają go każdy ze swojej strony, reżyser ustala, co zostaje, a co zmieniamy.
    /// Zwraca ustalenia dla scenarzysty (gdy ekipa milczy — samą zasadę „nie zmieniaj pomysłu”).
    /// </summary>
    public async Task<string> ScenarioAsync(Meeting m, string scenario, R.Knowledge k, CancellationToken ct)
    {
        const string phase = "Analiza scenariusza";
        var facts = "WIEDZA O PRODUKCIE (jedyne źródło faktów):\n" + JsonSerializer.Serialize(k, R.Json);
        var opinions = await OpinionsAsync(m, phase, [C.Trainer, C.Critic, C.Artist], r => System(r, $"""
            Czytacie scenariusz wstępny od właściciela, zanim powstaną ujęcia. {AdStory.ScriptRule}
            {(r switch
            {
                C.Trainer => "Powiedz, czy to prawdziwa sytuacja z Twojej pracy, czy tak się mówi na sali i gdzie by Cię to zatrzymało albo znudziło.",
                C.Critic => "Oceń hak, logikę od sceny do sceny, czytelność bez dźwięku i puentę; sprawdź każdą obietnicę z wiedzą o produkcie.\n" + facts,
                _ => "Zaprojektuj obraz: co ma być największe w każdej scenie, czego widz nie zdąży przeczytać i który obraz powinien wrócić na końcu.",
            })}
            score = jak mocny jest pomysł (0–10), fixes = najwyżej 4 konkretne zmiany: która scena i na co. Odpowiedź: {C.OpinionSchema}
            """), scenario, 0, ct);

        await ThinkAsync(m, phase, C.Director);
        var d = await AskAsync(m, C.Director, System(C.Director, $"""
            {AdStory.ScriptRule}
            Zdecyduj, które uwagi ekipy bierzemy, i powiedz scenarzyście, jak to zaprojektować. score = pomysł po Waszych zmianach (0–10),
            fixes = ustalenia dla scenarzysty: scena po scenie, najwyżej 6. Odpowiedź: {C.OpinionSchema}
            """), $"{scenario}\n\nGłosy ekipy:\n{Fixes(opinions)}", 4000, ct);
        var decision = C.ParseOpinion(d.Text);
        if (decision is not null) await SayAsync(m, C.Director, decision.Say.Length > 0 ? decision.Say : "Robimy to.", d, decision.Score, decision.Fixes);
        await CloseAsync(m);

        var agreed = decision is not null ? Fixes([(C.Director, decision)]) : Fixes(opinions);
        return AdStory.ScriptRule + (agreed.Length == 0 ? "" : $"\nEkipa przeanalizowała scenariusz. Ustalenia, które masz wprowadzić:\n{agreed}");
    }

    // ── Zwykły film: kolaudacja scenariusza ──────────────────────────

    public const int MaxRounds = 2;

    /// <summary>
    /// Ekipa czyta scenariusz; gdy ktoś daje mniej niż 8 i mówi, co zmienić, scenarzysta poprawia — najwyżej dwa razy.
    /// <paramref name="revise"/> dostaje uwagi i zwraca nowy scenariusz (null — zostaje poprzedni); <paramref name="rule"/> — czego nie wolno zmienić.
    /// </summary>
    public async Task<AdRules.Draft> ReviewAsync(Meeting m, AdRules.Draft draft, Func<AdRules.Draft, string> json, R.Knowledge k, bool intro,
        Func<AdRules.Draft, string, Task<(AdRules.Draft? Draft, string Say, Answer Answer)>> revise, CancellationToken ct, string? rule = null)
    {
        var knowledge = JsonSerializer.Serialize(k, R.Json);
        for (var round = 1; round <= MaxRounds && !m.OverBudget; round++)
        {
            var phase = round == 1 ? "Czytamy scenariusz" : "Czytamy poprawki";
            var opinions = await OpinionsAsync(m, phase, [C.Trainer, C.Critic, C.Director], r => System(r, $"""
                Czytacie gotowy scenariusz. score = całość 0–10 (8 = do emisji, 10 = wybitne), fixes = najwyżej 5 zmian, każda: która scena i co dokładnie.
                {(r == C.Critic ? AdStory.Rubric + "\nWIEDZA O PRODUKCIE (jedyne źródło faktów):\n" + knowledge : "Patrz tylko ze swojej strony, fakty sprawdza krytyk.")}
                {(intro ? "To PRZEDSTAWIENIE MARKI: powitanie „Cześć! Jestem Hantly — aplikacja dla trenerów personalnych” zostaje na początku." : "")}
                {rule}
                Odpowiedź: {C.OpinionSchema}
                """), "Scenariusz:\n" + json(draft), 0, ct);
            if (!opinions.Any(o => o.Opinion.WantsChange)) break;
            await ThinkAsync(m, "Poprawki", C.Writer);
            var (next, say, answer) = await revise(draft, Fixes(opinions));
            if (next is null) { m.Minutes.Thinking.Remove(C.Writer); break; }
            await SayAsync(m, C.Writer, say.Length > 0 ? say : "Poprawione wg uwag.", answer);
            draft = next;
        }
        await CloseAsync(m);
        return draft;
    }

    // ── Gotowa reklama: tekst lektora ────────────────────────────────

    /// <param name="Lines">Tekst lektora, linia na okno czasowe.</param>
    /// <param name="Speech">To samo z tagami emocji (dla głosów, które je rozumieją).</param>
    public sealed record Narration(List<string> Lines, List<string> Speech);

    /// <summary>
    /// Ekipa pisze lektora do zmontowanego filmu: trzy wersje → głosy → wersja końcowa → kolaudacja → reżyser głosu.
    /// Czas, znaki i zakończenie sprawdza kod; linia, której nie da się uratować, wraca do sprawdzonego tekstu z katalogu.
    /// </summary>
    public async Task<Narration> NarrationAsync(Meeting m, SpotCatalog.Spot spot, SpotEnding ending, R.Knowledge? k, string? note, IReadOnlyList<string>? current, bool expressive, CancellationToken ct)
    {
        var slots = C.Slots(spot, ending);
        var facts = k is null ? "" : $"\nWIEDZA O PRODUKCIE (jedyne źródło faktów):\n{k.OneLiner}\n{string.Join("\n", k.Features.Take(24).Select(f => $"- {f.Name}: {f.Benefit}"))}";
        var film = $"""
            Film „{spot.Title}” ({spot.Seconds:0} s) jest już zmontowany, obrazu i czasów nie zmieniamy. Do kogo: {spot.Who}.
            Piszecie lektora — jedna linia na okno czasowe. Limit znaków jest twardy (inaczej głosy się nałożą):
            {C.SlotsForPrompt(slots)}

            Zasady:
            - Mówimy do trenera na „Ty”, ciepło i z błyskiem w oku; formy pasujące do każdej płci (nie „zrobiłeś/aś”).
            - W pierwszych dwóch liniach ma być jasne, dla kogo to jest i czym jest Hantly.
            - Lektor dopowiada obraz, nie czyta napisów słowo w słowo. Całość ma się układać w jedną wypowiedź.
            - Obiecujcie tylko to, co stoi w „widać”. Samych słów, bez cyfr, nawiasów i cudzysłowów.
            - Tylko po polsku, bez angielskich słów i bez uwag dla lektora w tekście (ton ustawi później reżyser głosu).
            - Zakończenie: {ending switch
            {
                SpotEnding.Signup => "zaproszenie do założenia darmowego konta",
                SpotEnding.Comment => "prośba o słowo „demo” w komentarzu — w odpowiedzi przyjdzie link do demo (nie zapraszajcie do rejestracji)",
                _ => "zaproszenie do demo; demo działa bez zakładania konta, więc nie zapraszajcie do rejestracji",
            }}.
            {(string.IsNullOrWhiteSpace(note) ? "" : "Uwaga właściciela (najważniejsza): " + note)}
            {(current is { Count: > 0 } ? "Obecna wersja:\n" + string.Join("\n", current.Select((l, i) => $"[{i}] {l}")) : "")}
            """;

        await ThinkAsync(m, "Trzy wersje", C.Writer);
        var a = await AskAsync(m, C.Writer, System(C.Writer, "Zaproponuj trzy wyraźnie różne wersje lektora (np. z humorem, spokojna i pewna, szybka jak z siłowni). Odpowiedź: {\"say\":\"co kładę na stół\",\"versions\":[{\"name\":\"krótka nazwa\",\"lines\":[\"…\"]}]}"), film, 8000, ct, "medium");
        var versions = C.ParseVersions(a.Text, slots.Count);
        if (versions.Count == 0) { m.Minutes.Note ??= "Scenarzysta nie oddał wersji — został sprawdzony tekst z katalogu."; await CloseAsync(m); return Fallback(slots); }
        await SayAsync(m, C.Writer, C.Say(a.Text) is { Length: > 0 } s ? s : "Trzy wersje: " + string.Join(", ", versions.Select(v => v.Name)) + ".", a);

        var table = string.Join("\n\n", versions.Select((v, i) => $"WERSJA {i} — {v.Name}\n" + string.Join("\n", v.Lines.Select((l, n) => $"[{n}] {l}{(l.Length > slots[n].MaxChars ? $" (ZA DŁUGA o {l.Length - slots[n].MaxChars})" : "")}"))));
        var votes = await OpinionsAsync(m, "Wybieramy", [C.Trainer, C.Critic, C.Director],
            r => System(r, $"best = numer wersji, którą bierzesz; score = jak mocna jest (0–10); fixes = co zmienić albo co dołożyć z innych wersji (podaj linię i nowe brzmienie). Odpowiedź: {C.OpinionSchema}{(r == C.Critic ? facts : "")}"),
            $"{film}\n\n{table}", versions.Count, ct);
        var lines = versions[C.Winner(votes)].Lines;

        for (var round = 1; round <= MaxRounds; round++)
        {
            var broken = C.Problems(lines, slots, ending);
            if (round > 1 && broken.Count == 0 && !votes.Any(v => v.Opinion.WantsChange)) break;
            if (m.OverBudget) break;
            await ThinkAsync(m, round == 1 ? "Wersja końcowa" : "Ostatni szlif", C.Writer);
            var f = await AskAsync(m, C.Writer, System(C.Writer, "Napisz wersję końcową. W „say” powiedz, co bierzesz z uwag, a czego nie i dlaczego. Odpowiedź: {\"say\":\"…\",\"lines\":[\"…\"]}"),
                $"{film}\n\nBazowa wersja:\n{string.Join("\n", lines.Select((l, i) => $"[{i}] {l}"))}\n\nGłosy ekipy:\n{Fixes(votes)}{(broken.Count > 0 ? "\n\nTo MUSI być poprawione: " + string.Join("; ", broken) : "")}", 6000, ct, "medium");
            var next = C.ParseLines(f.Text);
            if (next.Count == slots.Count) lines = next;
            else { m.Minutes.Thinking.Remove(C.Writer); break; }
            await SayAsync(m, C.Writer, C.Say(f.Text) is { Length: > 0 } t ? t : "Wersja końcowa na stole.", f);
            if (round == MaxRounds) break;
            votes = await OpinionsAsync(m, "Kolaudacja", [C.Critic, C.Director],
                r => System(r, $"To wersja końcowa. score 8+ = nagrywamy. fixes tylko, gdy naprawdę trzeba. Odpowiedź: {C.OpinionSchema}{(r == C.Critic ? facts : "")}"),
                $"{film}\n\nWersja końcowa:\n{string.Join("\n", lines.Select((l, i) => $"[{i}] {l}"))}", 0, ct);
        }

        lines = await ProofreadAsync(m, film, lines, slots, ending, ct);

        // Ostatnie słowo ma kod: linia za długa, niepełna albo z obcym słowem wraca do sprawdzonego tekstu.
        for (var i = 0; i < lines.Count; i++)
            if (lines[i].Length > slots[i].MaxChars || lines[i].Length == 0 || lines[i].Any(char.IsDigit) || PolishText.ForeignWords(lines[i]).Count > 0 || lines[i].IndexOfAny(['[', ']', '#', '*', '(', '"', '„']) >= 0) lines[i] = slots[i].Draft;
        if (C.Problems(lines, slots, ending).Count > 0) { lines[^1] = slots[^1].Draft; if (C.Problems(lines, slots, ending).Count > 0) lines = [.. slots.Select(x => x.Draft)]; }

        var speech = lines.ToList();
        if (expressive && !m.OverBudget)
        {
            await ThinkAsync(m, "Głos", C.VoiceDirector);
            var v = await AskAsync(m, C.VoiceDirector, System(C.VoiceDirector, $$"""
                Ustaw lektora. Dodaj na początku zdań tagi emocji w nawiasach kwadratowych — 0–2 na linię, tylko z listy: {{string.Join(", ", AudioTags.Allowed)}}.
                Tagi są tylko dla syntezatora: zawsze w nawiasach kwadratowych, nigdy jako zwykłe słowo w tekście.
                Słów, kolejności i interpunkcji nie zmieniaj. W „say” opisz po polsku, jednym–dwoma zdaniami, jak ma to zabrzmieć — bez nazw tagów.
                Odpowiedź: {"say":"…","speech":["[tag] linia 0","…"]}
                """), string.Join("\n", lines.Select((l, i) => FormattableString.Invariant($"[{i}] ({slots[i].At:0.0} s) {l}"))), 3000, ct);
            speech = C.ParseSpeech(v.Text, lines);
            if (C.Say(v.Text) is { Length: > 0 } how) await SayAsync(m, C.VoiceDirector, how, v);
        }
        await CloseAsync(m);
        return new(lines, speech);
    }

    /// <summary>
    /// Końcowa korekta: krytyk czyta gotowy tekst jak korektor (literówki, odmiana, przecinki, obce słowa, brzmienie) i poprawia tylko błędy.
    /// Poprawkę linii przyjmujemy, gdy mieści się w oknie i spełnia zasady — inaczej zostaje poprzednia.
    /// </summary>
    private async Task<List<string>> ProofreadAsync(Meeting m, string film, List<string> lines, List<C.Slot> slots, SpotEnding ending, CancellationToken ct)
    {
        if (m.OverBudget) return lines;
        await ThinkAsync(m, "Korekta", C.Critic);
        var a = await AskAsync(m, C.Critic, System(C.Critic, $$"""
            Teraz jesteś korektorem. Przeczytaj tekst powoli, na głos, linia po linii, i popraw WYŁĄCZNIE błędy:
            literówki, odmianę, zgodność rodzaju i liczby, przecinki, polskie znaki, kalki, angielskie słowa i zdania, których Polak by tak nie powiedział.
            Pomysłu, żartów i kolejności nie zmieniaj; linia bez błędu wraca identyczna.
            {{PolishText.Rule}}
            W „say” powiedz krótko, co poprawiasz (albo że tekst jest czysty). Odpowiedź: {"say":"…","lines":["…"]}
            """), $"{film}\n\nTekst do korekty:\n{string.Join("\n", lines.Select((l, i) => $"[{i}] {l}"))}", 4000, ct);
        var next = C.ParseLines(a.Text);
        if (next.Count != lines.Count) { m.Minutes.Thinking.Remove(C.Critic); return lines; }
        var accepted = lines.Select((old, i) => next[i].Length > 0 && next[i].Length <= slots[i].MaxChars && PolishText.ForeignWords(next[i]).Count == 0 ? next[i] : old).ToList();
        if (C.Problems(accepted, slots, ending).Count > C.Problems(lines, slots, ending).Count) accepted = lines;
        await SayAsync(m, C.Critic, C.Say(a.Text) is { Length: > 0 } s ? s : "Korekta zrobiona.", a);
        return accepted;
    }

    private static Narration Fallback(List<C.Slot> slots) => new([.. slots.Select(s => s.Draft)], [.. slots.Select(s => s.Draft)]);
}
