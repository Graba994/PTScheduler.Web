using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using K = PTScheduler.Portal.Services.SiteSettingsService.Keys;
using R = PTScheduler.Portal.Services.Studio.StudioRules;

namespace PTScheduler.Portal.Services.Studio;

/// <summary>
/// Scenarzysta reklam wideo 9:16 (AI przez OpenRouter): pisze spot z Hantelkiem jako lektorem, sprawdza fakty względem
/// wiedzy o produkcie, redaguje polszczyznę, przygotowuje tekst dla lektora i ogląda klatki gotowego filmu.
/// Schemat odpowiedzi jest w promptcie, a pilnuje go kod (AdRules) — bez structured outputs.
/// </summary>
public class AdWriter(AiService ai, StudioService studio, StudioScreens screens, StudioMedia media, SiteSettingsService settings, StudioCrew crew, ILogger<AdWriter> logger)
{
    private const int Timeout = 240;

    private async Task<string> AskAsync(string system, string user, int maxTokens, CancellationToken ct, IReadOnlyList<string>? images = null, bool edit = false)
    {
        var options = await studio.OptionsAsync();
        var choice = images is not null ? options.Model : edit ? options.Editor : options.Writer;
        var r = await ai.CompleteAsync(StudioService.Feature, null, system, user, maxTokens: maxTokens, ct: ct,
            modelOverride: string.IsNullOrWhiteSpace(choice) ? options.Model : choice, timeoutSeconds: Timeout, imagesJpegBase64: images);
        return r.Text ?? throw new InvalidOperationException(r.Error ?? "AI nie odpowiedziało.");
    }

    public async Task<string> WebsiteAsync() => "https://" + (await settings.GetAsync(K.MainDomain)).Trim().TrimEnd('/');

    // ── Scenariusz ───────────────────────────────────────────────────

    /// <summary>Pisze (albo poprawia z uwagą) reklamę. Zwraca szkic po walidacji, sprawdzeniu faktów i redakcji.</summary>
    public async Task<AdRules.Draft> WriteAsync(string brief, bool garmin, AdRules.Draft? previous, string? comment, CancellationToken ct,
        IReadOnlyList<AdRules.FilmSummary>? existing = null, Func<CrewRules.Minutes, Task>? onMinutes = null)
    {
        var knowledge = await studio.KnowledgeAsync()
            ?? throw new StudioJobFatalException("Najpierw zbuduj wiedzę o Hantly (Studio reklam → Wiedza o Hantly).");
        var k = StudioService.ForPrompt(knowledge, garmin);
        var state = await screens.StateAsync();
        var usable = StudioScreens.Usable(state, garmin);
        var website = await WebsiteAsync();
        var shortUrl = website.Replace("https://", "");
        var sounds = media.AvailableSounds();
        var system = SystemPrompt(k, garmin, usable, shortUrl, (await settings.GetAsync(K.InstagramVoice)).Trim(), sounds);

        var briefText = string.IsNullOrWhiteSpace(brief) ? "wybierz najmocniejszą bolączkę trenera i funkcję, która ją rozwiązuje" : brief;
        // Nowy film: najpierw reżyser wybiera najmocniejszą z kilku koncepcji (różne formaty opowieści).
        var intro = AdStory.IsIntro(brief);
        // Gotowy scenariusz (Kampania Start): w filmie zapisany jest skrót z kluczem, tu wchodzi pełna treść z katalogu.
        var script = AdStory.IsScript(brief);
        if (script) briefText = Marketing.StartCampaign.Expand(brief);
        // Przedstawienie marki ma stały format — reżyser nie wybiera innego.
        // Nowy film robi ekipa: narada nad pomysłami i kolaudacja scenariusza. Poprawka z uwagą właściciela — bez narady, tylko to, o co prosi.
        var meeting = previous is null ? await crew.OpenAsync(onMinutes) : null;
        var concept = previous is not null || intro ? ""
            : script ? meeting is not null ? await crew.ScenarioAsync(meeting, briefText, k, ct) : AdStory.ScriptRule
            : meeting is not null ? await crew.ConceptAsync(meeting, system, ConceptAsk(briefText, comment, existing), k, ct)
            : await DirectAsync(system, briefText, comment, existing, k, ct);
        var user = previous is null
            ? $"Zrób reklamę.\nBrief: {briefText}"
              + (string.IsNullOrWhiteSpace(comment) ? "" : $"\n\nUwagi właściciela: {comment}")
              + (concept.Length > 0 ? "\n\n" + concept : "")
            : $"""
              Popraw tę reklamę zgodnie z uwagami właściciela. Zachowaj to, co dobre; zmień tylko to, czego dotyczą uwagi.
              Uwagi: {comment}

              Obecna wersja:
              {DraftJson(previous)}
              """;
        // Nowy film: lista zrobionych, żeby nie powtarzać tematu, haka i układu (przy poprawce — niepotrzebna).
        if (previous is null && !intro && !script && existing is { Count: > 0 }) user += "\n\n" + AdRules.ExistingForPrompt(existing);
        var demoCta = await settings.GetAsync(K.MarketingDemoCta) != "false";
        // Scenariusz kampanii ma własne zakończenie (reklama prowadzi przyciskiem, nie komentarzem).
        if (previous is null && demoCta && !script) user += "\n\n" + Marketing.DemoCta.PromptRule;
        user += $"\n\nOdpowiedz JSON-em wg schematu:\n{Schema}";

        string text;
        if (meeting is null) text = await AskAsync(system, user, 7000, ct);
        else
        {
            await StudioCrew.ThinkAsync(meeting, "Scenariusz", CrewRules.Writer);
            var a = await crew.AskAsync(meeting, CrewRules.Writer, system, user, 14000, ct, "medium");
            text = a.Text ?? await AskAsync(system, user, 7000, ct); // limit narady albo milczący model — pisze dotychczasowy
            if (a.Text is not null) await StudioCrew.SayAsync(meeting, CrewRules.Writer, "Scenariusz gotowy, czytajcie.", a);
        }
        var draft = AdRules.ParseDraft(text) ?? throw new InvalidOperationException("AI zwróciło scenariusz w złym formacie.");
        var cta = k.Cta.Length is > 0 and <= 50 ? k.Cta : shortUrl;
        draft = AdRules.Sanitize(draft, usable.Select(s => s.File).ToList(), cta, sounds);

        // Krytyk ocenia wg kryteriów; gdy coś wypada poniżej progu — jedna poprawka scenarzysty.
        if (meeting is not null)
            draft = AdRules.Sanitize(await crew.ReviewAsync(meeting, draft, DraftJson, k, intro, (d, fixes) => ReviseAsync(meeting, system, d, fixes, ct), ct, script ? AdStory.ScriptRule : null),
                usable.Select(s => s.File).ToList(), cta, sounds);
        else if (previous is null) draft = AdRules.Sanitize(await CritiqueAsync(system, draft, k, ct, intro), usable.Select(s => s.File).ToList(), cta, sounds);

        draft = await CheckAndEditAsync(draft, k, garmin, ct, meeting);
        draft = AdRules.Sanitize(draft, usable.Select(s => s.File).ToList(), cta, sounds);
        // Korekta przepuściła angielskie słowo — jeszcze jedno podejście ze wskazaniem, gdzie ono jest.
        if (AdRules.ForeignWords(draft) is { Count: > 0 } foreign)
        {
            logger.LogInformation("Studio: obce słowa po korekcie — {Words}", string.Join("; ", foreign));
            draft = AdRules.Sanitize(await CheckAndEditAsync(draft, k, garmin, ct), usable.Select(s => s.File).ToList(), cta, sounds);
        }
        if (demoCta) draft.PinnedComment = Marketing.DemoCta.AddToPinned(draft.PinnedComment);
        draft.Crew = meeting?.Minutes;
        return draft;
    }

    /// <summary>Scenarzysta poprawia scenariusz wg głosów ekipy i mówi, co z nich bierze.</summary>
    private async Task<(AdRules.Draft? Draft, string Say, StudioCrew.Answer Answer)> ReviseAsync(StudioCrew.Meeting meeting, string system, AdRules.Draft draft, string fixes, CancellationToken ct)
    {
        var a = await crew.AskAsync(meeting, CrewRules.Writer, system, $"""
            Ekipa przeczytała reklamę. Popraw ją wg tych głosów; zachowaj to, co dobre (koncepcję, długość, układ ujęć, o ile uwaga go nie dotyczy).
            Gdy uwagi się wykluczają, słuchaj reżysera; faktów nie naciągaj.
            {fixes}

            Obecna wersja:
            {DraftJson(draft)}

            Odpowiedz JSON-em wg schematu i dołóż pole "say": 1–2 zdania do ekipy, co bierzesz z uwag, a czego nie i dlaczego:
            {Schema}
            """, 14000, ct, "medium");
        var revised = AdRules.ParseDraft(a.Text);
        if (revised is { Scenes.Count: > 0 }) revised.Music ??= draft.Music;
        return (revised is { Scenes.Count: > 0 } ? revised : null, CrewRules.Say(a.Text), a);
    }

    // ── Reżyser i krytyk ─────────────────────────────────────────────

    private static string ConceptAsk(string brief, string? comment, IReadOnlyList<AdRules.FilmSummary>? existing) => $"""
        Zanim napiszesz scenariusz, zaproponuj 4 WYRAŹNIE RÓŻNE koncepcje tej reklamy — każdą w innym formacie z listy:
        {AdStory.Formats}
        Brief: {brief}
        {(string.IsNullOrWhiteSpace(comment) ? "" : "Uwagi właściciela: " + comment)}
        {(existing is { Count: > 0 } ? AdRules.ExistingForPrompt(existing) : "")}
        Hak ma być konkretną sytuacją z życia trenera, nie hasłem. Odpowiedz JSON-em:
        {AdStory.ConceptSchema}
        """;

    /// <summary>Bez ekipy: 4 koncepcje w różnych formatach → dyrektor kreatywny wybiera jedną. Błąd = pusto (scenarzysta pisze sam).</summary>
    private async Task<string> DirectAsync(string system, string brief, string? comment, IReadOnlyList<AdRules.FilmSummary>? existing,
        R.Knowledge k, CancellationToken ct)
    {
        try
        {
            var ask = ConceptAsk(brief, comment, existing);
            var concepts = AdStory.ParseConcepts(await AskAsync(system, ask, 2500, ct));
            if (concepts.Count == 0) return "";
            var judgeSystem = $"""
                Jesteś dyrektorem kreatywnym agencji, która robi krótkie reklamy wideo dla polskich firm. Klient: Hantly — aplikacja dla trenerów personalnych.
                Odbiorca: trener personalny w Polsce, przewija Reels/TikToka między klientami. Wybierz koncepcję, która:
                1) najmocniej zatrzyma kciuk w pierwszej sekundzie, 2) opowie jedną zrozumiałą historię, 3) najjaśniej pokaże prawdziwą funkcję
                i jej skutek, 4) nie jest powtórką zrobionych filmów. Odrzuć banały i obietnice spoza wiedzy o produkcie.
                Funkcje produktu: {string.Join("; ", k.Features.Take(14).Select(f => f.Name))}
                Odpowiadasz wyłącznie poprawnym JSON-em: {AdStory.PickSchema}
                """;
            var list = string.Join("\n", concepts.Select((c, i) => $"[{i}] {c.Format} | hak: {c.Hook} | {c.Story} | funkcja: {c.Feature} | emocja: {c.Emotion}"));
            var (pick, notes) = AdStory.ParsePick(await AskAsync(judgeSystem, "Koncepcje:\n" + list, 800, ct, edit: true), concepts.Count);
            logger.LogInformation("Studio: reżyser wybrał koncepcję {Pick}/{Count}: {Format} — {Hook}", pick + 1, concepts.Count, concepts[pick].Format, concepts[pick].Hook);
            return AdStory.ForPrompt(concepts[pick], notes);
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or JsonException && !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Studio: koncepcje nie wyszły — scenarzysta pisze bez nich.");
            return "";
        }
    }

    /// <summary>Bez ekipy: krytyk ocenia scenariusz (hak, historia, produkt, obraz, polszczyzna, wezwanie); poniżej progu — jedna poprawka.</summary>
    private async Task<AdRules.Draft> CritiqueAsync(string writerSystem, AdRules.Draft draft, R.Knowledge k, CancellationToken ct, bool intro = false)
    {
        try
        {
            var criticSystem = $"""
                Jesteś surowym, ale konstruktywnym krytykiem krótkich reklam wideo (pion 9:16) i polskim redaktorem.
                Oceń scenariusz w skali 0–10 wg kryteriów:
                {AdStory.Rubric}
                Bądź wymagający: 8 = gotowe do emisji, 10 = wybitne. Wskaż najwyżej 5 konkretnych poprawek (scena i co zmienić),
                tylko tam, gdzie ocena < {AdStory.PassScore}. Fakty sprawdzaj względem wiedzy o produkcie.
                {(intro ? "To PRZEDSTAWIENIE MARKI: powitanie „Cześć! Jestem Hantly — aplikacja dla trenerów personalnych” zostaje na początku; nie proponuj zamiany na scenkę z problemem ani SMS-y." : "")}
                Odpowiadasz wyłącznie poprawnym JSON-em: {AdStory.CritiqueSchema}

                WIEDZA O PRODUKCIE (JSON):
                {JsonSerializer.Serialize(k, R.Json)}
                """;
            var critique = AdStory.ParseCritique(await AskAsync(criticSystem, "Scenariusz:\n" + DraftJson(draft), 1500, ct, edit: true));
            logger.LogInformation("Studio: ocena krytyka {Scores}", string.Join(", ", critique.Scores.Select(x => $"{x.Key} {x.Value}")));
            if (!AdStory.NeedsRevision(critique)) return draft;

            var user = $"""
                Krytyk ocenił reklamę: {string.Join(", ", critique.Scores.Select(x => $"{x.Key} {x.Value}/10"))}.
                Popraw ją wg tych uwag, zachowaj to, co dobre (koncepcję, długość, układ ujęć, o ile uwaga go nie dotyczy):
                {string.Join("\n", critique.Fixes.Select(f => "- " + f))}

                Obecna wersja:
                {DraftJson(draft)}

                Odpowiedz JSON-em wg schematu:
                {Schema}
                """;
            if (AdRules.ParseDraft(await AskAsync(writerSystem, user, 7000, ct)) is { Scenes.Count: > 0 } revised)
            {
                revised.Music ??= draft.Music;
                return revised;
            }
            return draft;
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or JsonException && !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Studio: ocena krytyka nie wyszła — zostaje wersja scenarzysty.");
            return draft;
        }
    }

    private const string Schema = """
        {"title":"≤ 60 znaków, 1 emoji","description":"2 zdania korzyści, adres strony, potem 4–6 hashtagów w jednej linii (pierwszy #shorts)",
         "tags":["5–10 tagów bez #"],"hooks":["3 alternatywne otwarcia (inne pomysły na scenę 0)"],
         "pinnedComment":"pytanie do trenerów o ich największą bolączkę + jak zacząć",
         "music":"klucz muzyki z biblioteki dźwięków (pasujący do nastroju filmu) albo pomiń",
         "scenes":[{"kind":"hook|fact|outro","headline":"etykieta ≤ 22 znaki","icon":"1 emoji","text":"lektor: 1–3 zdania, zwykle 10–18 słów","story":{"template":"…","…":"parametry ujęcia","sfx":[{"key":"efekt z biblioteki","at":0.5}]}}]}
        """;

    private static string SystemPrompt(R.Knowledge k, bool garmin, List<StudioScreens.Screen> usable, string shortUrl, string brandVoice, IReadOnlySet<string> sounds) => $"""
        Jesteś reżyserem i copywriterem krótkich reklam aplikacji (Reels/TikTok/Shorts 9:16) dla Hantly — polskiej aplikacji dla trenerów personalnych, strona: {shortUrl}.
        To ma być PROFESJONALNA REKLAMA, a nie film edukacyjny: szybki montaż, emocja, konkretne ekrany produktu, mocne wezwanie do działania.

        ## Kto mówi
        Lektorem i bohaterem spotu jest Hantelek — asystent AI z aplikacji Hantly (fioletowa hantelka z miną, maskotka z aplikacji).
        Mówi do trenera na „ty”, energicznie i ciepło, z lekkim humorem, krótkimi zdaniami. Jak dobry spot, nie jak wykład.

        ## Polska reklama mówiona. Domyślnie 7–9 scen, 95–120 słów lektora, ok. 37–46 s. Uszanuj długość podaną w briefie.
        1. Zacznij w środku sytuacji z sali. W ad-hook pokaż SMS od klienta. Głos odpowiada na SMS albo ujawnia stawkę, maksymalnie 9 słów.
           WYJĄTEK: brief z „{AdStory.IntroMarker}” — zacznij od powitania Hantelka w imieniu marki, dokładnie jak w briefie (bez SMS-ów).
           WYJĄTEK: brief z „{AdStory.ScriptMarker}” — trzymaj się jego scen i długości: 6–7 scen, jedna funkcja zamiast dwóch, hak i puenta z briefu.
        2. Prowadź jedną historię do końca. Ta sama osoba, godzina i liczby. Widz ma chcieć się dowiedzieć, co było dalej.
        3. Pokaż dwie różne czynności w Hantly. Przy każdej daj ekranowi czas na przeczytanie, wybierz najwyżej dwa trafne zbliżenia z listy.
           Użyj dwóch ad-screen, jeśli są pasujące zrzuty. Jeśli brak trafnego ekranu, wybierz ad-story, ad-compare lub ad-benefits.
           Gdy brief dotyczy wyglądu aplikacji, kolorów, logo albo własnej marki trenera — pokaż to ujęciem ad-rebrand (zmiana kolorów na żywo).
           Do ad-story wpisz jako cue dokładnie jedno słowo z narracji, przy którym ma nastąpić ruch. Dopasuj imię i wynik do animacji.
           Jeśli pokazujesz AI, użyj ad-assistant z konkretną propozycją i decyzją trenera. Nie sugeruj samodzielnej wysyłki.
        4. Wróć do pierwszej kwestii. Niech puenta pokaże, co zyskał trener. Na końcu ad-cta z jednym zadaniem do wykonania na {shortUrl}.
        5. Pisz na ucho. Raz krótko, raz pełnym zdaniem. Zostaw miejsce na pauzę. Użyj słów z szatni, sali i rozmów z klientami.
           Zamiast „zoptymalizuj zarządzanie grafikiem” powiedz np. „Zwolniła ci się czwarta. Kto chciał wpaść po pracy?”.
           Unikaj „poznaj moc”, „zapomnij o chaosie”, „w jednym miejscu”, „na wyciągnięcie ręki”, „wskocz na wyższy poziom”.
           Humor ma wynikać z sytuacji. Nie wyśmiewaj klientów. Za każdym razem wymyśl własny dialog, nie kopiuj przykładów.
        - Tekst lektora sceny MUSI pasować do tego, co widać w tej scenie.
        - Napisy na ekranie nie powtarzają lektora słowo w słowo — dopowiadają (lektor mówi emocję, ekran pokazuje konkret).
        - W scenariuszu liczby cyframi (lektor dostanie osobno wersję słowną).

        ## Formaty opowieści (wybierz jeden na film, chyba że brief albo koncepcja mówią inaczej)
        {AdStory.Formats}
        Rytm: zmiana obrazu co 3–5 s, jedna obietnica na film, konkret (godzina, kwota, imię) zamiast ogólników.
        Pierwsza scena działa bez dźwięku: napis na ekranie sam zatrzymuje kciuk.

        ## Ujęcia (pole "story" każdej sceny = obiekt JSON z polem "template" i parametrami; trzymaj się limitów znaków)
        {AdRules.Catalog}

        ## Zrzuty aplikacji (plik: co widać [funkcja; widok; wysokość] dymki)
        {(usable.Count == 0 ? "Brak zrzutów — nie używaj ujęcia ad-screen." : StudioScreens.ForPrompt(usable))}

        ## Dźwięk (tylko z gotowej biblioteki — nic nie generujemy)
        Kompozycja sama dodaje dźwięki pod animacje (przejścia, kliknięcia w ekranach, dymki, konfetti). Ty możesz:
        - wybrać muzykę całego filmu (pole "music") pasującą do nastroju,
        - w ujęciu dodać najwyżej 2 akcenty "sfx" (key i at: „at” = moment ujęcia 0–1) tam, gdzie lektor mówi o czymś, co ma swój dźwięk
          (płatność → cash, „gotowe” → success, mocna liczba → impact), oszczędnie: lepiej cisza niż hałas.
        {StudioMedia.ForPrompt(sounds)}

        ## Twarde zasady
        - Tylko prawdziwe funkcje, liczby i ceny z WIEDZY poniżej. Nie wymyślaj opinii, statystyk, liczby klientów ani funkcji.
        - Tylko fikcyjne imiona klientów (Ania, Marek…). Bez korpomowy i bez „rewolucyjny/innowacyjny/kompleksowe rozwiązanie”.
        - Ekran w scenie "ad-screen" musi pokazywać to, o czym mówi lektor (sprawdź opis zrzutu).
        - Czego nie mówić: {string.Join(" ", k.DoNotSay.Concat(R.AlwaysDoNotSay).Distinct())}
        {(garmin ? StudioService.GarminOn : StudioService.GarminOff)}

        {StudioService.PolishRules}
        {(brandVoice.Length > 0 ? "Styl marki od właściciela: " + brandVoice : "")}

        Odpowiadasz wyłącznie poprawnym JSON-em, bez komentarzy i bez ```.

        WIEDZA O PRODUKCIE (JSON):
        {JsonSerializer.Serialize(k, R.Json)}
        """;

    /// <summary>Pola Grafika (styl, podejścia) zostają w kodzie — scenarzysta i korekta ich nie widzą i nie ruszają.</summary>
    private static JsonObject WithoutTechnical(JsonObject story)
    {
        var o = (JsonObject)story.DeepClone();
        foreach (var key in StudioArt.Technical) o.Remove(key);
        return o;
    }

    public static string DraftJson(AdRules.Draft d) => new JsonObject
    {
        ["title"] = d.Title, ["description"] = d.Description, ["tags"] = new JsonArray([.. d.Tags.Select(t => (JsonNode)t)]),
        ["hooks"] = new JsonArray([.. d.Hooks.Select(t => (JsonNode)t)]), ["pinnedComment"] = d.PinnedComment,
        ["scenes"] = new JsonArray([.. d.Scenes.Select((s, i) => (JsonNode)new JsonObject
        {
            ["index"] = i, ["kind"] = s.Kind, ["headline"] = s.Headline, ["icon"] = s.Icon, ["text"] = s.Text, ["story"] = WithoutTechnical(s.Story),
        })]),
    }.ToJsonString(R.Json);

    // ── Fakty i polszczyzna (jedno wywołanie) ─────────────────────────

    /// <summary>Ostatnia korekta: fakty i polszczyzna. Z naradą robi ją krytyk (mocny model) i mówi ekipie, co poprawił; bez niej — model korekty.</summary>
    private async Task<AdRules.Draft> CheckAndEditAsync(AdRules.Draft d, R.Knowledge k, bool garmin, CancellationToken ct, StudioCrew.Meeting? meeting = null)
    {
        var foreign = AdRules.ForeignWords(d);
        var system = $"""
            Jesteś jednocześnie weryfikatorem faktów i doświadczonym polskim redaktorem tekstów reklamowych (radio, social media).
            1. FAKTY — tylko względem WIEDZY O PRODUKCIE (bez internetu): każda funkcja, liczba, cena i obietnica w lektorze i napisach
               musi z niej wynikać; zmyślone albo przesadzone popraw.
            2. POLSZCZYZNA — tekst ma brzmieć jak napisany od razu po polsku przez świetnego copywritera, nie jak tłumaczenie.
            Przeczytaj spot jak do mikrofonu. Usuń kalki, sztuczne pytania, rymy na siłę i zbędne powtórzenia nazwy marki.
            Potem przeczytaj wszystko drugi raz jak korektor: literówki, odmiana, zgodność rodzaju i liczby, przecinki, polskie znaki —
            także w etykietach, dymkach, napisach na ekranie, tytule i opisie.
            {PolishText.Rule}
            Sprawdź odmianę godzin i liczebników, zgodność imion oraz ciągłość historii. Zachowaj słowo cue w lektorze sceny ad-story.
            Nie zmieniaj kolejności scen ani sensu; długość każdej sceny podobna (±15%).
            Zmieniaj wyłącznie polskie teksty: lektor, etykiety, napisy i dymki w ujęciach. Nigdy szablonu, nazw plików, liczb sterujących
            (y, scroll), nastroju, strony ani dźwięków (sfx).
            {(garmin ? StudioService.GarminOn : StudioService.GarminOff)}
            {StudioService.PolishRules}
            Odpowiadasz wyłącznie poprawnym JSON-em, bez komentarzy i bez ```.

            WIEDZA O PRODUKCIE (JSON):
            {JsonSerializer.Serialize(k, R.Json)}
            """;
        var user = $$$"""
            Sprawdź fakty i zredaguj tę reklamę. Zwróć WSZYSTKIE sceny (także bez zmian) z tymi samymi indeksami oraz tytuł i opis:
            {{{(foreign.Count > 0 ? "NA PEWNO do poprawy, bo zostały angielskie słowa — " + string.Join("; ", foreign) + ". Zastąp je polskimi albo usuń." : "")}}}
            {"summary":"krótko, po polsku, co poprawiono","title":"…","description":"…","scenes":[{"index":0,"headline":"…","text":"…","story":{…}}]}

            {{{DraftJson(d)}}}
            """;
        JsonObject? root = null;
        if (meeting is { OverBudget: false })
        {
            await StudioCrew.ThinkAsync(meeting, "Korekta", CrewRules.Critic);
            var a = await crew.AskAsync(meeting, CrewRules.Critic, system, user, 12000, ct);
            root = Reviewed(a.Text, d.Scenes.Count);
            if (root is not null) await StudioCrew.SayAsync(meeting, CrewRules.Critic, AdRules.Str(root["summary"]) is { Length: > 0 } s ? s : "Korekta zrobiona.", a);
            await StudioCrew.CloseAsync(meeting);
        }
        if (root is null)
        {
            var json = InstagramRules.JsonPart(await AskAsync(system, user, 7000, ct, edit: true)) ?? throw new InvalidOperationException("Fakty i redakcja: zły format.");
            root = JsonNode.Parse(json) as JsonObject;
            ValidateReview(root, d.Scenes.Count);
        }
        if (AdRules.Str(root?["title"]) is { Length: > 0 } title) d.Title = title;
        if (AdRules.Str(root?["description"]) is { Length: > 0 } desc) d.Description = desc;
        foreach (var s in root?["scenes"] as JsonArray ?? [])
        {
            if (s?["index"] is not JsonValue iv || !iv.TryGetValue<int>(out var i) || i < 0 || i >= d.Scenes.Count) continue;
            if (AdRules.Str(s["headline"]) is { Length: > 0 } h) d.Scenes[i].Headline = h;
            if (AdRules.Str(s["text"]) is { Length: > 0 } t) d.Scenes[i].Text = t.Trim();
            if (s["story"] is JsonObject st) d.Scenes[i].Story = AdRules.MergeTexts(d.Scenes[i].Story, st);
        }
        logger.LogInformation("Studio: fakty i redakcja — {Summary}", AdRules.Str(root?["summary"]));
        return d;
    }

    /// <summary>Korekta krytyka, o ile jest kompletna; niepełną powtórzy model korekty.</summary>
    private static JsonObject? Reviewed(string? text, int count)
    {
        try
        {
            var root = InstagramRules.JsonPart(text) is { } json ? JsonNode.Parse(json) as JsonObject : null;
            ValidateReview(root, count);
            return root;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { return null; }
    }

    public static void ValidateReview(JsonObject? review, int count)
    {
        const string message = "Korekta jest niepełna. Ponów przygotowanie scenariusza.";
        if (count < 1 || review?["scenes"] is not JsonArray scenes || scenes.Count != count ||
            string.IsNullOrWhiteSpace(AdRules.Str(review["title"])) || string.IsNullOrWhiteSpace(AdRules.Str(review["description"])))
            throw new InvalidOperationException(message);
        var seen = new HashSet<int>();
        foreach (var scene in scenes)
            if (scene is not JsonObject row || row["index"] is not JsonValue id || !id.TryGetValue<int>(out var i) ||
                i < 0 || i >= count || !seen.Add(i) || string.IsNullOrWhiteSpace(AdRules.Str(row["text"])) ||
                string.IsNullOrWhiteSpace(AdRules.Str(row["headline"])) || row["story"] is not JsonObject)
                throw new InvalidOperationException(message);
    }

    // ── Tekst dla lektora ────────────────────────────────────────────

    /// <summary>Liczby, daty, procenty i skróty słownie w poprawnym przypadku — reszta słów i szyk bez zmian.</summary>
    public async Task<Dictionary<int, string>> SpeechAsync(IReadOnlyList<(int Index, string Text)> scenes, CancellationToken ct, bool expressive = false)
    {
        if (await ai.UnavailableReasonAsync() is { } reason && scenes.All(s => !s.Text.Any(char.IsDigit)))
        {
            logger.LogWarning("Studio: lektor przeczyta oryginał. {Reason}", reason);
            return scenes.ToDictionary(s => s.Index, s => s.Text);
        }
        var system = """
            Przygotowujesz tekst dla polskiego lektora syntezatora mowy (TTS). Syntezator źle czyta cyfry, skróty i symbole,
            więc zapisujesz je słownie, dokładnie tak, jak wymawia je Polak — w poprawnym przypadku i rodzaju.
            - Liczby słownie i odmienione: „po 3 tygodniach” → „po trzech tygodniach”; „8 osób” → „ośmiu osób” albo „osiem osób” zależnie od zdania.
            - Kwoty: „7 250 zł” → „siedem tysięcy dwieście pięćdziesiąt złotych”; „0 zł” → „zero złotych”; „49 zł/mies.” → „czterdzieści dziewięć złotych miesięcznie”.
            - Procenty i zakresy: „70–80%” → „od siedemdziesięciu do osiemdziesięciu procent”.
            - Ułamki: „1,5 kg” → „półtora kilograma”. Godziny: „23:07” → „dwudziesta trzecia zero siedem”. „24/7” → „dwadzieścia cztery na siedem”.
            - Skróty: „np.” → „na przykład”, „ok.” → „około”, „zł” → odmienione „złotych/złote”. Skrótowce literowane po polsku (KSeF → „ksef”, PDF → „pe-de-ef”), BLIK zostaw.
            - „AI”, „SMS”, nazwy marek i inne skrótowce ze słownika wymowy zostaw dokładnie tak, jak są (wymowę ustawia słownik).
            - Adresy stron: „hantly.pl” → „hantly kropka pe el”.
            - NIE zmieniaj żadnych innych słów, kolejności ani interpunkcji. Nie dodawaj i nie usuwaj treści.
            Odpowiadasz wyłącznie poprawnym JSON-em: {"scenes":[{"index":0,"speech":"…"}]}
            """ + (expressive ? """

            Lektor gra emocje tagami w nawiasach kwadratowych (po angielsku, nie są wypowiadane ani nie trafiają do napisów).
            Dodaj w każdej scenie 0–2 tagi tam, gdzie zmienia się emocja, np. na początku zdania: [excited], [warmly], [confident],
            [playful], [curious], [surprised], [calm], [whispers], [laughs softly], [sighs], [short pause].
            Tag zawsze w nawiasach kwadratowych i tylko z tej listy — zapisany inaczej lektor przeczyta na głos.
            Oszczędnie: ton ma brzmieć jak naturalny, energiczny spot radiowy, nie teatr. Poza tagami zasady jak wyżej.
            """ : "");
        var user = "Tekst dla lektora każdej sceny (te same indeksy):\n" + string.Join("\n", scenes.Select(s => $"[{s.Index}] {s.Text}"));
        // Reżyser głosu z ekipy (własny model) — a bez ekipy dotychczasowy model korekty.
        var spoken = expressive && await crew.OpenAsync() is { } m ? (await crew.AskAsync(m, CrewRules.VoiceDirector, system, user, 5000, ct)).Text : null;
        var json = InstagramRules.JsonPart(spoken ?? await AskAsync(system, user, 3000, ct, edit: true)) ?? throw new InvalidOperationException("Tekst dla lektora: zły format.");
        var result = new Dictionary<int, string>();
        foreach (var n in (JsonNode.Parse(json) as JsonObject)?["scenes"] as JsonArray ?? [])
            if (n?["index"] is JsonValue iv && iv.TryGetValue<int>(out var i) && AudioTags.Repair(AdRules.Str(n["speech"]), expressive, scenes.FirstOrDefault(s => s.Index == i).Text) is { Length: > 0 } sp)
                if (!result.TryAdd(i, sp)) throw new InvalidOperationException("Powtórzony numer sceny lektora.");
        if (result.Count != scenes.Count || scenes.Any(s => !result.ContainsKey(s.Index)))
            throw new InvalidOperationException("Brakuje tekstu dla lektora. Ponów przygotowanie głosu.");
        return result;
    }

    // ── Kontrola klatek ──────────────────────────────────────────────

    /// <summary>AI ogląda po 2 klatki z każdej sceny i zgłasza usterki obrazu. Zwraca JSON {ok, summary, issues[]}.</summary>
    public async Task<string> ReviewFramesAsync(string episodeJson, IReadOnlyList<RendererClient.Still> stills, CancellationToken ct)
    {
        const string system = """
            Jesteś redaktorem wideo krótkich reklam (pion 9:16). Oceniasz klatki z gotowego filmu.
            Zgłaszaj tylko realne problemy widoczne na klatkach: elementy nachodzące na siebie, ucięte albo nieczytelne napisy,
            tekst wychodzący poza dymek lub kadr, napisy zasłonięte przez telefon albo maskotkę, pusty telefon, scena niepasująca do treści,
            literówki, błędy językowe i angielskie słowa w napisach (np. „confident” — wszystko ma być po polsku; pole „art” w scenariuszu to
            opis dla grafika, nie napis). Nie zgłaszaj kwestii gustu. Pisz po polsku, krótko.
            Odpowiadasz wyłącznie poprawnym JSON-em:
            {"ok":true,"summary":"1–2 zdania","issues":[{"scene":0,"severity":"wysoka|średnia|niska","problem":"co jest nie tak","fix":"jak poprawić (np. krótszy tekst w dymku, inne ujęcie)"}]}
            """;
        var sb = new StringBuilder("Scenariusz (do porównania z obrazem):\n").AppendLine(episodeJson).AppendLine().AppendLine("Klatki w kolejności obrazów:");
        foreach (var (s, i) in stills.Select((s, i) => (s, i))) sb.AppendLine($"{i + 1}. scena {s.Scene}, {s.Ratio * 100:0}% sceny");
        var json = InstagramRules.JsonPart(await AskAsync(system, sb.ToString(), 2500, ct, stills.Select(s => s.Jpeg).ToList()))
            ?? throw new InvalidOperationException("Kontrola klatek: zły format.");
        return (JsonNode.Parse(json) as JsonObject ?? throw new InvalidOperationException("Kontrola klatek: zły format.")).ToJsonString(R.Json);
    }
}
