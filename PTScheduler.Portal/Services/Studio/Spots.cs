using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PTScheduler.Portal.Data;
using PTScheduler.Portal.Entities;

namespace PTScheduler.Portal.Services.Studio;

/// <summary>Zakończenie gotowej reklamy. Montaż i muzyka są te same — zmienia się tylko wezwanie.</summary>
public enum SpotEnding
{
    /// <summary>„Zobacz demo” — reklama prowadzi do demo.</summary>
    Demo,
    /// <summary>„Zacznij za darmo” — gdy zapisy są otwarte.</summary>
    Signup,
    /// <summary>„Napisz DEMO” — zwykła rolka: komentarz, na który reguła DEMO odsyła link (<see cref="Marketing.DemoCta"/>).</summary>
    Comment,
}

/// <summary>
/// Gotowe reklamy (spoty): krótkie filmy z muzyką (na życzenie także z lektorem), zmontowane w rytm muzyki, z prawdziwymi ekranami konta demo.
/// Treść i dźwięk są w paczce renderera (studio/src/spot/spots/*.json, studio/public/spots) — tutaj jest tylko opis:
/// dla kogo film jest, jaki tekst dać obok i których odbiorców Meta wybrać. Bez AI; koszt to tylko render, a z lektorem także ok. 300 znaków głosu.
/// Zgodność kluczy i długości z plikami renderera pilnuje SpotsTests.
/// </summary>
public static class SpotCatalog
{
    /// <param name="Key">Nazwa pliku w studio/src/spot/spots.</param>
    /// <param name="Who">Do kogo mówi film.</param>
    /// <param name="Audience">Grupa odbiorców Meta (<see cref="Social.TrainerAudience"/>).</param>
    /// <param name="Tags">Najwyżej 5 — tyle przyjmuje Instagram w jednym poście.</param>
    /// <param name="Voice">Tekst lektora (używany tylko w wersji „z lektorem”).</param>
    public sealed record Spot(string Key, string Title, string Who, string Text, double Seconds, bool Main, string Audience, string Caption, string[] Tags, Line[] Voice);

    /// <summary>
    /// Linia lektora i sekunda, w której ma się zacząć. Montaż ma stałą długość, więc zdania są krótkie: ok. 15 znaków na sekundę
    /// do następnej linii (renderer może lekko przyspieszyć albo przesunąć, a gdy się nie zmieści — mówi, którą skrócić).
    /// </summary>
    /// <param name="Shows">Co wtedy widać i co wolno obiecać — dla ekipy AI, gdy pisze własną wersję.</param>
    /// <param name="Signup">Inne zdanie dla zakończenia „Zacznij za darmo”.</param>
    /// <param name="Comment">Inne zdanie dla zakończenia „Napisz DEMO”.</param>
    public sealed record Line(double At, string Shows, string Text, string? Signup = null, string? Comment = null)
    {
        public int Frame => (int)Math.Round(At * 30);
        public string For(SpotEnding ending) => (ending switch { SpotEnding.Signup => Signup, SpotEnding.Comment => Comment, _ => null }) ?? Text;
    }

    private const string EndDemo = "Zobacz demo. Bez zakładania konta.", EndSignup = "Zacznij za darmo. Załóż konto i sprawdź.", EndComment = "Napisz demo w komentarzu, a wyślę ci link.";

    public const string Wide = "9x16", Feed = "4x5";
    private const string DemoLine = "Zobacz demo bez zakładania konta: hantly.pl";

    public static readonly Spot[] All =
    [
        new("glowny", "Najwięcej dźwigasz po treningu", "Trenerzy personalni", "Główny film sprzedażowy: wiadomości lądują Hantelkowi na głowie, a Hantly bierze je na siebie.", 24, true, "personalni",
            "Trening to najlżejsza część tej pracy. Najcięższe przychodzi po nim: „masz coś w środę?”, „ile mi zostało?”, „zapłacę później”.\n\nW Hantly klienci zapisują się sami, pakiet liczy się sam, a plan czeka w telefonie klienta.\n\n" + DemoLine,
            ["trenerpersonalny", "treningpersonalny", "trener", "instruktorfitness", "hantly"],
            [
                new(0.15, "wieczór po pracy: wiadomości od klientów spadają Hantelkowi na głowę jak talerze na sztangę, napis „Najwięcej dźwigasz po treningu”", "Prowadzisz treningi? Najwięcej dźwigasz po nich."),
                new(4, "Hantly przejmuje ciężar: telefon z grafikiem trenera i słowa Grafik, Zapisy, Pakiety, Płatności, Plany", "Hantly, aplikacja dla trenerów, bierze to na siebie."),
                new(7.4, "klient wybiera w telefonie wolną godzinę — sam, bez pisania do trenera", "Klienci zapisują się sami."),
                new(9.3, "pakiet klienta odlicza się po każdym treningu: z sześciu zostaje pięć, potem cztery", "Pakiet liczy się sam."),
                new(11.6, "ktoś odwołał; klienci, którzy zaznaczyli, że czekają na termin, dostają powiadomienie z przyciskiem Zarezerwuj (nic nie rezerwuje się samo)", "Ktoś odwołał? Kto czekał, dostaje znać."),
                new(14.3, "klient odhacza serie z planu w swoim telefonie", "Plan jest w telefonie klienta."),
                new(16.4, "trener widzi, kto i ile zalega", "A Ty widzisz, kto zalega."),
                new(18.2, "ta sama aplikacja w kolorach i z logo czterech różnych studiów (plany płatne)", "Twoje logo, Twoje kolory."),
                new(20.2, "zaproszenie, przycisk i adres hantly.pl, Hantelek się cieszy", EndDemo, EndSignup, EndComment)
            ]),
        new("strona", "Twoja strona może wyglądać tak", "Trenerzy personalni i studia", "Jedno stuknięcie zmienia cały wygląd strony. Potem oferta i klient, który sam rezerwuje pierwszą wizytę.", 18, true, "personalni",
            "Siła, pilates, boks czy trening personalny: wybierasz jeden z 18 gotowych szablonów, a strona od razu zmienia wygląd.\n\nDodajesz ofertę, a nowa osoba sama wybiera termin pierwszej wizyty.\n\n" + DemoLine,
            ["trenerpersonalny", "treningpersonalny", "studiotreningowe", "trener", "hantly"],
            [
                new(0.15, "strona trenera siłowego na komputerze i telefonie, obok ląduje kettlebell w chmurze magnezji, napis „Twoja strona może wyglądać tak”", "Twoja strona może wyglądać tak."),
                new(2.1, "stuknięcia w kolejne kolory zmieniają całą stronę: pilates, boks, trening personalny (gotowe szablony stron)", "W Hantly stukasz w styl i zmienia się wszystko."),
                new(7.2, "trener dodaje pakiety: cztery, osiem i dwanaście treningów z cenami", "Dodajesz ofertę i ceny."),
                new(10.2, "nowy klient w telefonie wybiera wolny termin, wpisuje dane i widzi „Sesja zarezerwowana”", "A klient sam rezerwuje pierwszą wizytę."),
                new(14.7, "zaproszenie, przycisk i adres hantly.pl, Hantelek się cieszy", EndDemo, EndSignup, EndComment)
            ]),
        new("grupowe", "Najwięcej dźwigasz po zajęciach", "Instruktorzy zajęć grupowych (pilates, joga, cross)", "Zapisy na zajęcia, lista rezerwowa, która sama oddaje miejsce, i pakiety.", 22, true, "grupowi",
            "Ktoś się wypisuje, a miejsce od razu dostaje kolejna osoba z listy rezerwowej. Bez telefonów i bez kartki.\n\nZapisy na zajęcia, obecność i pakiety w jednej aplikacji.\n\n" + DemoLine,
            ["instruktorfitness", "zajeciagrupowe", "pilates", "trener", "hantly"],
            [
                new(0.15, "wieczór po pracy: wiadomości od uczestników spadają Hantelkowi na głowę, napis „Najwięcej dźwigasz po zajęciach”", "Prowadzisz zajęcia? Najwięcej dźwigasz po nich."),
                new(4, "Hantly przejmuje ciężar: telefon z grafikiem i słowa Zapisy, Obecność, Karnety, Płatności, Grafik", "Hantly, aplikacja do zajęć, bierze to na siebie."),
                new(7.3, "uczestniczka sama zapisuje się na zajęcia w telefonie", "Grupa zapisuje się sama."),
                new(9.2, "ktoś się wypisał, a pierwsza osoba z listy rezerwowej od razu dostaje miejsce", "Ktoś się wypisał? Miejsce dostaje kolejna osoba."),
                new(12.4, "pakiet uczestnika odlicza się po każdych zajęciach", "Pakiet liczy się sam."),
                new(14.2, "prowadzący widzi, kto i ile zalega", "A Ty widzisz, kto zalega."),
                new(16.2, "ta sama aplikacja w kolorach i z logo czterech różnych studiów (plany płatne)", "Twoje logo, Twoje kolory."),
                new(18.2, "zaproszenie, przycisk i adres hantly.pl, Hantelek się cieszy", EndDemo, EndSignup, EndComment)
            ]),
        new("online", "Najwięcej dźwigasz między treningami", "Trenerzy online", "Plan w telefonie klienta, wykonane serie i pakiety bez plików PDF.", 22, true, "online",
            "Klient otwiera plan w telefonie i odhacza serie. Ty widzisz, co jest zrobione — bez PDF-ów i zgadywania z wiadomości.\n\n" + DemoLine,
            ["treneronline", "trenerpersonalny", "plantreningowy", "treningonline", "hantly"],
            [
                new(0.15, "wieczór: wiadomości od podopiecznych spadają Hantelkowi na głowę, napis „Najwięcej dźwigasz między treningami”", "Trenujesz online? Najwięcej dźwigasz między treningami."),
                new(4, "Hantly przejmuje ciężar: telefon z grafikiem i słowa Plany, Wyniki, Pakiety, Płatności, Czat", "Hantly, aplikacja dla trenerów, bierze to na siebie."),
                new(7.4, "podopieczny odhacza serie z planu w swoim telefonie, bez pliku PDF", "Plan jest w telefonie klienta."),
                new(9.5, "trener widzi, kto ile razy trenował i z jakim ciężarem", "Widzisz, co jest zrobione."),
                new(11.7, "pakiet podopiecznego odlicza się po każdym treningu", "Pakiet liczy się sam."),
                new(14.2, "trener widzi, kto i ile zalega", "Od razu widać, kto zalega."),
                new(16.2, "ta sama aplikacja w kolorach i z logo czterech różnych studiów (plany płatne)", "Twoje logo, Twoje kolory."),
                new(18.2, "zaproszenie, przycisk i adres hantly.pl, Hantelek się cieszy", EndDemo, EndSignup, EndComment)
            ]),
        new("odwolanie", "6:55. Klient odwołuje trening", "Trenerzy personalni", "Kto czekał na ten termin, dostaje powiadomienie z przyciskiem „Zarezerwuj”.", 8, false, "personalni",
            "Odwołany trening nie musi być pustą godziną. Klienci, którzy czekali na taki termin, dostają powiadomienie i rezerwują sami.\n\n" + DemoLine,
            ["trenerpersonalny", "treningpersonalny", "trener", "grafik", "hantly"],
            [
                new(0.1, "wielka godzina 6:55 i wiadomość klientki, że nie da rady przyjść wieczorem", "Klient odwołuje trening?"),
                new(2.6, "klient, który czekał na taki termin, dostaje powiadomienie i klika Zarezerwuj (nic nie rezerwuje się samo)", "Kto czekał na ten termin, dostaje znać."),
                new(5.6, "zaproszenie, przycisk i adres hantly.pl", "Hantly. Zobacz, jak to działa.", "Hantly. Zacznij za darmo.", "Hantly. Napisz demo poniżej.")
            ]),
        new("pakiet", "To samo pytanie. Czwarty raz", "Trenerzy personalni", "„Ile mi zostało treningów?” — klient widzi stan pakietu w telefonie.", 8, false, "personalni",
            "„Ile mi zostało treningów?” — w Hantly pakiet liczy się sam, a klient widzi go w telefonie.\n\n" + DemoLine,
            ["trenerpersonalny", "treningpersonalny", "trener", "pakiettreningow", "hantly"],
            [
                new(0.1, "to samo pytanie o liczbę pozostałych treningów od czterech klientów, dzień po dniu", "Ile mi zostało treningów?"),
                new(2.6, "pakiet w telefonie klienta odlicza się po każdym treningu", "W Hantly klient widzi to w telefonie."),
                new(5.6, "zaproszenie, przycisk i adres hantly.pl", "Zobacz, jak to działa.", "Zacznij za darmo.", "Napisz demo w komentarzu.")
            ]),
        new("grafik", "22:40. Nadal układasz grafik?", "Trenerzy personalni", "Klienci sami wybierają wolny termin.", 8, false, "personalni",
            "Ty ustawiasz godziny pracy, klienci wybierają wolny termin. Wieczór zostaje dla Ciebie.\n\n" + DemoLine,
            ["trenerpersonalny", "treningpersonalny", "trener", "instruktorfitness", "hantly"],
            [
                new(0.1, "wielka godzina 22:40, klienci wciąż przekładają terminy w wiadomościach, Hantelek przysypia", "Nadal układasz grafik?"),
                new(2.6, "klient sam wybiera wolną godzinę w kalendarzu", "W Hantly klienci zapisują się sami."),
                new(5.6, "zaproszenie, przycisk i adres hantly.pl", "Zobacz, jak to działa.", "Zacznij za darmo.", "Napisz demo w komentarzu.")
            ]),
    ];

    /// <summary>Tekst posta z wezwaniem takim samym jak w filmie.</summary>
    public static string CaptionOf(Spot spot, SpotEnding ending) => ending switch
    {
        SpotEnding.Signup => spot.Caption.Replace(DemoLine, "Zacznij za darmo: hantly.pl"),
        SpotEnding.Comment => spot.Caption.Replace(DemoLine, Marketing.DemoCta.CaptionLine),
        _ => spot.Caption,
    };

    public static Spot? Find(string? key) => All.FirstOrDefault(s => s.Key == key);

    // Pochodzenie filmu (StudioVideo.Origin) mówi, który spot, w jakim formacie i z którym zakończeniem — renderer nie potrzebuje nic więcej.
    private const string Prefix = "spot:";
    /// <param name="Voice">Wersja z lektorem (tekst w scenach filmu, głos z ustawień Studia).</param>
    /// <param name="Crew">Tekst lektora napisała ekipa AI (zamiast gotowego z katalogu).</param>
    public sealed record Ref(Spot Spot, string Aspect, SpotEnding Ending, bool Voice, bool Crew = false)
    {
        /// <summary>Nazwa filmu w rendererze (spots.ts): zakończenie jest dopiskiem do klucza.</summary>
        public string RendererKey => Ending == SpotEnding.Demo ? Spot.Key : $"{Spot.Key}-{EndingKey(Ending)}";
    }

    private static string EndingKey(SpotEnding e) => e switch { SpotEnding.Signup => "start", SpotEnding.Comment => "dm", _ => "demo" };
    public static string EndingLabel(SpotEnding e) => e switch { SpotEnding.Signup => "Zacznij za darmo", SpotEnding.Comment => "Napisz DEMO", _ => "Zobacz demo" };

    public static string OriginOf(string key, string aspect, SpotEnding ending, bool voice = false, bool crew = false) =>
        $"{Prefix}{key}:{(aspect == Feed ? Feed : Wide)}:{EndingKey(ending)}{(crew ? ":ekipa" : voice ? ":lektor" : "")}";

    public static Ref? FromOrigin(string? origin)
    {
        if (origin is null || !origin.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        var p = origin[Prefix.Length..].Split(':');
        return p.Length is 3 or 4 && Find(p[0]) is { } s ? new Ref(s, p[1] == Feed ? Feed : Wide, p[2] switch { "start" => SpotEnding.Signup, "dm" => SpotEnding.Comment, _ => SpotEnding.Demo }, p.Length == 4 && (p[3] is "lektor" or "ekipa"), p.Length == 4 && p[3] == "ekipa") : null;
    }

    public static bool IsSpot(StudioVideo v) => FromOrigin(v.Origin) is not null;

    /// <summary>Ujęcie „spot-voice” w scenie filmu: tylko klatka startu i tempo — obraz jest w paczce renderera.</summary>
    public const string VoiceTemplate = "spot-voice";
    /// <param name="plain">Lektor czyta tekst tak, jak jest; false — reżyser głosu doda przed nagraniem emocje (głosy v3/v4).</param>
    public static List<StudioScene> VoiceScenes(Spot spot, SpotEnding ending, bool plain = true) => spot.Voice.Select((l, i) =>
    {
        var text = l.For(ending);
        return new StudioScene
        {
            Order = i, Kind = i == 0 ? "hook" : i == spot.Voice.Length - 1 ? "outro" : "fact", Headline = "Lektor", Icon = "🎙️", Text = text,
            // gotowy tekst jest już napisany „pod ucho” (bez cyfr i skrótów), więc AI nie musi go przygotowywać
            SpeechText = plain ? text : "", NeedsVoice = true,
            StoryJson = new JsonObject { ["template"] = VoiceTemplate, ["at"] = l.Frame, ["pace"] = "brisk" }.ToJsonString(StudioRules.Json),
        };
    }).ToList();

    public static int At(StudioScene s) => JsonNode.Parse(s.StoryJson) is JsonObject o && o["at"] is JsonValue v && v.TryGetValue<int>(out var at) ? at : 0;

    /// <summary>episode.json dla renderera (format „spot”); linie lektora w kolejności scen — tak samo jak nagrania.</summary>
    public static string EpisodeJson(StudioVideo v, Ref r) =>
        JsonSerializer.Serialize(new
        {
            id = v.Slug, format = "spot", spot = r.RendererKey, aspect = r.Aspect,
            voice = r.Voice ? v.Scenes.OrderBy(s => s.Order).Select(s => new { at = At(s), text = s.Text }).ToArray() : null,
        }, StudioRules.Json);

    public static string AspectLabel(string aspect) => aspect == Feed ? "4:5" : "9:16";
}

/// <summary>Zamawianie gotowych reklam: powstaje film w Studiu, który od razu idzie do renderu i wraca do akceptacji.</summary>
public class SpotVideos(IDbContextFactory<PortalDbContext> dbFactory, StudioJobs jobs, StudioMedia media, AiService ai)
{
    /// <summary>Dlaczego ekipa AI nie może teraz pisać (AI wyłączone, brak klucza, budżet); null — może.</summary>
    public Task<string?> CrewUnavailableAsync() => ai.UnavailableReasonAsync();

    /// <summary>Dlaczego lektor jest teraz niedostępny (brak klucza albo głosu); null — można nagrywać.</summary>
    public Task<string?> VoiceUnavailableAsync() => media.VoiceUnavailableAsync();

    /// <param name="voice">Z lektorem: najpierw nagranie głosu, potem render. Bez — od razu render.</param>
    /// <param name="crew">Tekst lektora pisze ekipa AI: najpierw narada i Twoja akceptacja tekstu, dopiero potem głos i render.</param>
    public async Task<(int VideoId, string? Error)> CreateAsync(string key, string aspect, SpotEnding ending, bool voice = false, bool crew = false)
    {
        voice |= crew;
        if (SpotCatalog.Find(key) is not { } spot) return (0, "Nie ma takiej reklamy w katalogu.");
        if (voice && await media.VoiceUnavailableAsync() is { } reason) return (0, reason);
        if (crew && await ai.UnavailableReasonAsync() is { } off) return (0, $"Ekipa AI nie może pracować: {off}");
        var origin = SpotCatalog.OriginOf(key, aspect, ending, voice, crew);
        var plain = !voice || !StudioMedia.Expressive(await media.VoiceAsync()) || await ai.UnavailableReasonAsync() is not null;
        await using var db = await dbFactory.CreateDbContextAsync();
        // Ta sama wersja już jest w produkcji albo gotowa — nie renderujemy drugi raz tego samego.
        var same = await db.StudioVideos.AsNoTracking().Where(v => v.Origin == origin && v.Status != StudioVideoStatus.Rejected && v.Status != StudioVideoStatus.Failed)
            .OrderByDescending(v => v.Id).FirstOrDefaultAsync();
        if (same is not null) return (same.Id, null);
        var video = new StudioVideo
        {
            Slug = AdRules.NewSlug(DateTime.UtcNow), Manual = true, AllowSimilar = true, Origin = origin,
            Status = crew ? StudioVideoStatus.Writing : voice ? StudioVideoStatus.Voicing : StudioVideoStatus.Rendering,
            Scenes = voice ? SpotCatalog.VoiceScenes(spot, ending, plain) : [],
            Title = spot.Title, Description = SpotCatalog.CaptionOf(spot, ending),
            TagsJson = JsonSerializer.Serialize(spot.Tags), Brief = $"Gotowa reklama: {spot.Who}",
        };
        db.StudioVideos.Add(video);
        await db.SaveChangesAsync();
        await jobs.EnqueueAsync(crew ? CrewJobHandler.JobType : voice ? "voice" : "render", video.Id);
        return (video.Id, null);
    }

    /// <summary>Najnowszy film każdego spotu (niezależnie od formatu) — do etykiety na karcie.</summary>
    public async Task<Dictionary<string, List<StudioVideo>>> MadeAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var list = await db.StudioVideos.AsNoTracking().Where(v => v.Origin != null && v.Origin.StartsWith("spot:") && v.Status != StudioVideoStatus.Rejected)
            .OrderByDescending(v => v.Id).ToListAsync();
        return list.Where(SpotCatalog.IsSpot).GroupBy(v => SpotCatalog.FromOrigin(v.Origin)!.Spot.Key).ToDictionary(g => g.Key, g => g.ToList());
    }
}
