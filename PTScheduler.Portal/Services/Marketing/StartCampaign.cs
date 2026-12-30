using PTScheduler.Portal.Entities;
using PTScheduler.Portal.Services.Social;
using PTScheduler.Portal.Services.Studio;

namespace PTScheduler.Portal.Services.Marketing;

/// <summary>
/// Kampania Start 2027 — jednorazowy plan: osiem etapów w ustalonej kolejności, scenariusze wstępne dla ekipy AI i zasady prowadzenia krok po kroku.
/// Tu jest sam katalog i czyste reguły (co jest następnym krokiem, kiedy plan się zamyka); stan i działania są w <see cref="StartCampaignService"/>.
/// Każda obietnica w scenariuszu ma w <see cref="Script.Facts"/> to, co ją potwierdza w aplikacji — zmieniasz funkcję, zmień scenariusz.
/// </summary>
public static class StartCampaign
{
    public const string Name = "Kampania Start 2027";
    public const string Path = "/panel/marketing/start";
    /// <summary>Kampanie zrobione wcześniej do planu nie należą (główna ruszyła pod koniec grudnia).</summary>
    public static readonly DateTime SinceUtc = new(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc);
    /// <summary>28 lutego 2027, koniec dnia w Polsce.</summary>
    public static readonly DateTime EndsUtc = new(2027, 2, 28, 22, 59, 0, DateTimeKind.Utc);

    /// <summary>Ile dni przed startem etapu zaczynamy przygotowania (film potrzebuje narady, akceptacji i renderu).</summary>
    public const int PrepDays = 7;
    /// <summary>Tyle dni po uruchomieniu niczego nie zmieniamy — Meta się uczy, a danych jest za mało.</summary>
    public const int WatchDays = 3;
    /// <summary>Najwyżej tyle kampanii do nowych osób naraz (inaczej podbijają sobie ceny).</summary>
    public const int MaxCold = 2;
    /// <summary>Tyle zł na zestaw, zanim wolno go oceniać.</summary>
    public const decimal EnoughSpend = 40m;
    /// <summary>Liczby z Cennika, które padają w scenariuszu „My się chyba znamy” (strona ostrzega, gdy Cennik mówi co innego).</summary>
    public const int FreeClients = 3, TrialDays = 14;
    /// <summary>Plan zamyka się sam tyle dni po końcu ostatniej kampanii (spływają jeszcze zapisy).</summary>
    public const int CloseAfterDays = 3;

    // ── Scenariusze wstępne ──────────────────────────────────────────

    /// <param name="At">Sekunda, w której zaczyna się scena.</param>
    public sealed record Beat(double At, string See, string Say);

    /// <param name="Benefit">Jedna korzyść, o której jest film.</param>
    /// <param name="Works">Dlaczego powinien zadziałać (analiza scenariusza).</param>
    /// <param name="Watch">Na co ekipa ma uważać.</param>
    /// <param name="Facts">Co w aplikacji potwierdza obietnice.</param>
    public sealed record Script(string Key, string Title, string Who, string Pain, string Benefit, double Seconds, Beat[] Beats, string Works, string Watch, string[] Facts)
    {
        public string Hook => Beats[0].Say;
        public int Words => Beats.Sum(b => b.Say.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length);
    }

    public static readonly Script[] Scripts =
    [
        new("styczen", "Pierwszy poniedziałek stycznia", "Trenerzy personalni",
            "Po Nowym Roku nowe osoby piszą naraz, akurat w trakcie treningów.", "Nowa osoba sama wybiera termin pierwszej wizyty, z jednego linku.", 27,
            [
                new(0, "Telefon na ławce, wiadomości wskakują jedna na drugą: „Masz coś wolnego po 17?”, „Ile kosztuje 10 treningów?”, „Od kiedy mogę zacząć?”", "Pierwszy poniedziałek stycznia. Wszyscy zaczynają od dziś."),
                new(4, "Trening trwa: ktoś robi przysiady, a telefon obok wciąż wibruje", "A Ty właśnie liczysz komuś powtórzenia."),
                new(8, "Na każdą wiadomość idzie ten sam link; otwiera się strona z ofertą, cenami i wolnymi godzinami", "Wysyłasz jeden link: oferta, ceny i wolne godziny są w środku."),
                new(13, "Ola wybiera pierwszą wizytę: środa, 17:00, wpisuje imię i e-mail; termin wpada do grafiku trenera", "Ola wybiera środę, siedemnastą. Bez pisania tam i z powrotem."),
                new(18, "Dzień przed treningiem Ola dostaje przypomnienie na telefon", "Dzień wcześniej aplikacja sama jej o tym przypomni."),
                new(22, "Powrót na salę: „dziesięć!”, ostatnie powtórzenie, telefon leży spokojnie; przycisk i adres hantly.pl", "W styczniu licz powtórzenia, nie wiadomości. Hantly, zobacz demo.")
            ],
            "Zaczyna się sytuacją, którą każdy trener ma w tym tygodniu, a puenta wraca do liczenia z drugiej sceny.",
            "Trzy wiadomości naraz muszą dać się przeczytać. Mówimy o pierwszej wizycie nowej osoby, nie o wszystkich treningach. Bez płatności i planów, to film o jednej rzeczy.",
            ["Pierwszą wizytę nowa osoba rezerwuje sama na stronie trenera, bez zakładania konta (trener włącza ofertę pierwszej wizyty).", "Strona trenera pokazuje ofertę, ceny i najbliższe wolne godziny.", "Przypomnienie wychodzi dobę przed treningiem."]),

        new("pieniadze", "Najcięższe w tej pracy", "Trenerzy personalni",
            "Upominanie się o pieniądze jest niezręczne, a liczenie pakietów siedzi w zeszycie.", "Pakiety liczą się same i od razu widać, kto zalega.", 27,
            [
                new(0, "Hantelek szarpie sztangę, która ani drgnie; zamiast talerzy napis „przypomnieć o przelewie”", "Najcięższe w tej pracy? Upomnieć się o pieniądze."),
                new(4, "Wiadomość pisana i kasowana: „Hej, głupio mi pytać, ale…”", "Piszesz. Kasujesz. Piszesz jeszcze raz."),
                new(8, "Klient kupuje pakiet w telefonie i płaci BLIK-iem; mały dopisek „płatności online w planach płatnych”", "W Hantly klient płaci za pakiet od razu, w telefonie."),
                new(13, "Pakiet w telefonie klienta po treningach: z dziesięciu zostaje dziewięć, potem osiem", "Po każdym treningu pakiet odlicza się sam."),
                new(17, "Lista „Zaległości”: trzy osoby, kwoty i od ilu dni", "A kto zalega, widzisz na jednej liście, z kwotą."),
                new(22, "Hantelek podnosi tę samą sztangę jednym palcem; przycisk i adres hantly.pl", "Ciężary zostaw na sali. Hantly, zobacz demo.")
            ],
            "Mówi na głos to, o czym trenerzy zwykle milczą, a sztanga daje obraz zrozumiały bez dźwięku.",
            "Nie wyśmiewać klientów. Dopisek o planach płatnych zostaje, bo darmowy plan nie ma płatności online.",
            ["Płatności online (BLIK, karta) są od planu Solo i wymagają własnej bramki trenera.", "Pakiet zmniejsza się po odbytym treningu, klient widzi stan u siebie.", "Strona Zaległości pokazuje osobę, kwotę i od ilu dni."]),

        new("ciepli", "My się chyba znamy", "Osoby, które widziały już nasze filmy albo były na profilu",
            "Pomysł się podoba, ale „kiedyś się tym zajmę”.", "Start jest prosty i nic nie kosztuje.", 26,
            [
                new(0, "Hantelek wychyla się zza krawędzi ekranu, mruży oczy i macha", "My się chyba znamy. Z Twojego telefonu."),
                new(4, "Trzy kroki odhaczane po kolei: nazwa, oferta, godziny pracy", "To teraz konkret. Podajesz nazwę, ofertę i godziny pracy."),
                new(9, "Gotowa aplikacja z nazwą studia; link leci do klientki, przy jej nazwisku włącza się „Samodzielna rezerwacja” i wpada pierwszy termin", "Wysyłasz klientom link i pozwalasz im samym wybierać terminy."),
                new(13, "Karta „14 dni planu Pro” i napis „bez karty”", "Przez czternaście dni masz plan Pro. Bez podawania karty."),
                new(18, "Dwie drogi: „darmowy do 3 klientów” i „większy plan”", "Potem zostajesz na darmowym albo bierzesz większy."),
                new(22, "Hantelek wyciąga rękę do przybicia piątki; przycisk i adres hantly.pl", "To jak, zaczynamy? Hantly, zacznij za darmo.")
            ],
            "Te osoby wiedzą już, czym jest Hantly, więc film nie tłumaczy problemu, tylko zdejmuje obawy: czas, koszt i kartę.",
            "Mówić ciepło, nie „śledzimy Cię”. Limit darmowego planu zostaje na ekranie, bo ukryty kosztuje zaufanie. Nie mówić, że klienci od razu zapisują się sami: trener na to pozwala.",
            ["Samodzielną rezerwację trener włącza przy kliencie (domyślnie jest wyłączona).", "Nowe konto na darmowym planie dostaje na start plan Pro na okres próbny.", "Darmowy plan nie wymaga karty, wystarczy potwierdzić e-mail.", "Liczba dni i limit klientów pochodzą z Cennika — strona ostrzeże, jeśli je zmienisz."]),

        new("grupy", "Dziesięć mat, dwanaście osób", "Instruktorzy zajęć grupowych (pilates, joga, cross)",
            "Ktoś się wypisuje i trzeba dzwonić po kolei, żeby nie było pustego miejsca.", "Lista rezerwowa sama zapełnia wolne miejsce.", 26,
            [
                new(0, "Dziesięć mat na podłodze, przy drzwiach dwanaście osób", "Dziesięć mat. Dwanaście chętnych osób."),
                new(4, "Dzień przed zajęciami ktoś się wypisuje; prowadząca przewija kontakty w telefonie", "Dzień przed zajęciami ktoś się wypisuje. I do kogo teraz dzwonić?"),
                new(9, "Lista rezerwowa: pierwsza osoba przeskakuje na wolne miejsce", "W Hantly wskakuje pierwsza osoba z listy rezerwowej."),
                new(14, "Na jej telefonie powiadomienie „Wskakujesz na Pilates!”", "Od razu dostaje wiadomość. Nikt nie musi dzwonić."),
                new(18, "Pełna sala; prowadząca odznacza obecność w telefonie", "Ty tylko odznaczasz, kto przyszedł."),
                new(22, "Dziesięć mat, dziesięć osób; przycisk „Zobacz demo” i adres hantly.pl", "Dziesięć mat, dziesięć osób. Hantly, zobacz demo.")
            ],
            "Liczby widać od razu, bez dźwięku, a koniec domyka początek: dziesięć mat, dziesięć osób.",
            "Wypisanie musi być dzień wcześniej, nie w ostatniej chwili — tuż przed zajęciami aplikacja tylko powiadamia czekających.",
            ["Miejsce przechodzi na pierwszą osobę z listy samo do 2 godzin przed zajęciami (tę granicę ustawia trener).", "Później wszyscy czekający dostają wiadomość „kto pierwszy, ten wchodzi”.", "Obecność odznacza się przy zajęciach."]),

        new("online", "Plan ostateczny, wersja siódma", "Trenerzy online",
            "Plany krążą w plikach i nikt nie wie, który jest aktualny.", "Jeden plan w telefonie klienta i widać, co jest zrobione.", 26,
            [
                new(0, "Pliki na pulpicie: plan_nowy.pdf, plan_nowy_2.pdf, plan_OSTATECZNY_7.pdf", "Plan ostateczny, wersja siódma. Znasz to?"),
                new(4, "Wiadomość od klienta: „To który plan jest aktualny?”", "A klient i tak pyta, który jest aktualny."),
                new(8, "Jeden plan otwarty w telefonie klienta", "W Hantly plan jest jeden i czeka w telefonie."),
                new(13, "Klient odhacza serie; przy ćwiczeniu widać „Ostatnio: 3 × 8, 50 kg”", "Klient odhacza serie i widzi, ile było ostatnio."),
                new(18, "Trener ogląda zrobione treningi i ciężary", "Ty widzisz, co jest zrobione i z jakim ciężarem."),
                new(22, "Plik numer siedem ląduje w koszu; przycisk „Zobacz demo” i adres hantly.pl", "Wersji ósmej nie będzie. Hantly, zobacz demo.")
            ],
            "Nazwy plików są żartem, który trener online rozumie w sekundę, bez żadnego wstępu.",
            "Nazwy plików duże i czytelne. Nie obiecywać, że aplikacja sama układa plan.",
            ["Plan treningowy w telefonie klienta jest od planu Solo (demo go pokazuje).", "Przy ćwiczeniu widać ostatni wynik.", "Trener widzi wykonane serie i ciężary."]),

        new("luty", "Luty robi się cichy", "Trenerzy personalni",
            "Styczniowi klienci znikają bez słowa i nikt nie zauważa tego na czas.", "Widać, kto może odejść, zanim odejdzie.", 27,
            [
                new(0, "Dwie kartki kalendarza: styczeń pełny, luty z dziurami", "Styczeń: komplet. Luty: robi się cicho."),
                new(4, "Rozmowa z klientem kończy się trzy tygodnie temu", "Nikt nie pisze, że rezygnuje. Po prostu przestaje przychodzić."),
                new(9, "Lista „Klienci, którzy mogą odejść” z powodami: przerwa, kończący się pakiet; mały dopisek „w planie Pro”", "Hantly pokazuje, kto może odejść i dlaczego."),
                new(14, "Szkic wiadomości; trener zmienia jedno słowo i wysyła", "Podpowiada, co napisać. Ty decydujesz, czy wysłać."),
                new(18, "Odpowiedź na telefonie: „Dobrze, że piszesz! Czwartek?”", "Jedna wiadomość i Marek wraca w czwartek."),
                new(22, "Dziury w lutym się wypełniają; przycisk i adres hantly.pl", "Napisz, zanim znikną. Hantly, zobacz demo.")
            ],
            "Trafia dokładnie w moment: w lutym widać, kto odpada po noworocznych postanowieniach.",
            "Nie obiecywać, że każdy wróci. Wiadomość wysyła trener, nic nie idzie samo.",
            ["Strona „Klienci, którzy mogą odejść” podaje powody i szkic wiadomości; jest w planie Pro.", "Nowe konto ma plan Pro przez okres próbny.", "Trener sam wysyła wiadomość."]),
    ];

    public static Script? FindScript(string? key) => Scripts.FirstOrDefault(s => s.Key == key);

    public const int MaxNotes = 600;
    private const string NotesLabel = "Uwaga właściciela: ";

    /// <summary>To, co zapisuje się przy filmie: skrót dla człowieka i klucz, z którego ekipa dostaje pełny scenariusz (<see cref="Expand"/>).</summary>
    public static string BriefOf(Script s, bool signup, string? notes = null) => $"""
        {AdStory.ScriptMarker} [{s.Key}:{(signup ? "konto" : "demo")}] — „{s.Title}”.
        {Name}. Do kogo: {s.Who}. Jedna korzyść: {s.Benefit}
        {(string.IsNullOrWhiteSpace(notes) ? "" : NotesLabel + CampaignService.Clip(notes, MaxNotes))}
        """.TrimEnd();

    /// <summary>Skrót z filmu → pełny scenariusz z katalogu; nieznany klucz — brief bez zmian.</summary>
    public static string Expand(string brief)
    {
        var from = brief.IndexOf('[');
        var to = brief.IndexOf(']');
        if (from < 0 || to < from || brief[(from + 1)..to].Split(':') is not [var key, var ending] || FindScript(key) is not { } s) return brief;
        var notes = brief.IndexOf(NotesLabel, StringComparison.Ordinal);
        return Full(s, ending == "konto", notes < 0 ? null : brief[(notes + NotesLabel.Length)..]);
    }

    /// <summary>Pełny scenariusz wstępny z naszą analizą. Ekipa go ocenia, projektuje sceny i oddaje do akceptacji.</summary>
    public static string Full(Script s, bool signup, string? notes = null) => $"""
        {AdStory.ScriptMarker}: „{s.Title}”.
        Do kogo: {s.Who}. Problem: {s.Pain} Jedyna korzyść tego filmu: {s.Benefit}
        Długość ok. {s.Seconds:0} s.
        Sceny (sekunda | widać | lektor):
        {string.Join("\n", s.Beats.Select(b => $"{b.At:0} s | {b.See} | „{b.Say}”"))}
        Dlaczego powinien działać: {s.Works}
        Uważajcie: {s.Watch}
        Sprawdzone fakty: {string.Join(" ", s.Facts)}
        Zakończenie: {(signup ? "zaproszenie do założenia darmowego konta" : "zaproszenie do demo, które działa bez zakładania konta (nie zapraszajcie do rejestracji)")}.
        {(string.IsNullOrWhiteSpace(notes) ? "" : "Uwaga właściciela (najważniejsza): " + notes.Trim())}
        """.TrimEnd();

    // ── Etapy ────────────────────────────────────────────────────────

    /// <param name="Template">Szablon kampanii — po nim poznajemy, która kampania należy do etapu.</param>
    /// <param name="From">Najwcześniejszy dzień uruchomienia.</param>
    /// <param name="Audience">Grupa z <see cref="TrainerAudience"/>, którą kreator dobiera sam.</param>
    /// <param name="Cold">Kampania Meta do nowych osób (liczy się do <see cref="MaxCold"/>).</param>
    /// <param name="Scripts">Scenariusze do wyboru; pierwszy jest polecany.</param>
    /// <param name="Spots">Gotowe reklamy z katalogu, które pasują do etapu (bez kosztu narady).</param>
    /// <param name="Confirm">Warunek, który potwierdza człowiek, zanim etap ruszy.</param>
    public sealed record Stage(string Key, string Name, string Who, string Why, string Template, string Goal, string Platforms, decimal Daily, int Days, DateOnly From,
        string? Audience, bool Cold, bool TestSets, string[] Scripts, string[] Spots, string? Headline = null, string? Body = null, bool Warm = false, string? Confirm = null)
    {
        public bool NeedsFilm => Scripts.Length + Spots.Length > 0;
        public decimal Total => Daily * Days;
        /// <summary>Zakończenie filmu i link: konto zamiast demo. Etapy z formularzem obiecują demo, bo link do niego przychodzi mailem.</summary>
        public bool Signup => Goal == "rejestracje";
    }

    public static readonly Stage[] Stages =
    [
        new("polska", "Trenerzy — cała Polska", "trenerzy personalni", "Pierwszy test: ile kosztuje kontakt do jednego trenera i czy trener otwiera demo.",
            CampaignService.Poland, CampaignService.FormGoal, "meta", 30, 10, new(2026, 12, 28), "personalni", true, true, [], ["glowny"]),
        new("styczen", "Styczniowy nawał klientów", "trenerzy personalni", "Najmocniejszy moment roku: nowe osoby same szukają trenera, a trener nie nadąża z odpisywaniem.",
            "styczen", CampaignService.FormGoal, "meta", 30, 14, new(2027, 1, 1), "personalni", true, true, ["styczen", "pieniadze"], ["strona", "odwolanie"],
            "Styczeń bez chaosu w wiadomościach", "Nowe osoby pytają o terminy i ceny? Wyślij jeden link: oferta i wolne godziny są w środku, a nowa osoba sama wybiera termin pierwszej wizyty. Zobacz demo — bez zakładania konta."),
        new("ciepli", "Ciepli odbiorcy", "osoby, które oglądały nasze filmy albo były na profilu", "Najtańsze zapisy: te osoby już wiedzą, czym jest Hantly.",
            "ciepli", "rejestracje", "meta", 15, 14, new(2027, 1, 5), null, false, false, ["ciepli"], ["pakiet"],
            "To jak, zaczynamy?", "Podajesz nazwę, ofertę i godziny pracy, a klienci mogą sami wybierać terminy. Na start masz plan Pro na próbę, bez podawania karty.", Warm: true),
        new("google", "Koniec z Excelem (Google)", "trenerzy, którzy sami szukają aplikacji", "Kto wpisuje „aplikacja dla trenera”, jest najbliżej decyzji.",
            "excel", "rejestracje", "google", 20, 14, new(2027, 1, 4), null, false, false, [], []),
        new("grupy", "Zajęcia grupowe", "instruktorzy pilatesu, jogi i crossu", "Osobna grupa z własnym bólem: puste miejsce i telefony w ostatniej chwili.",
            "grupy", CampaignService.FormGoal, "meta", 20, 10, new(2027, 1, 8), "grupowi", true, false, ["grupy"], ["grupowe"],
            "Komplet na zajęciach bez dzwonienia", "Ktoś się wypisuje, a miejsce dostaje pierwsza osoba z listy rezerwowej. Zapisy, obecność i pakiety w jednej aplikacji. Zobacz demo — bez zakładania konta."),
        new("online", "Trenerzy online", "trenerzy, którzy prowadzą na odległość", "Dla nich liczy się plan w telefonie klienta, a nie grafik na sali.",
            "online", CampaignService.FormGoal, "meta", 20, 10, new(2027, 1, 18), "online", true, false, ["online"], ["online"],
            "Jeden plan zamiast siedmiu plików", "Klient ma plan w telefonie i odhacza serie, a Ty widzisz, co jest zrobione i z jakim ciężarem. Zobacz demo — bez zakładania konta."),
        new("miasta", "Miasto po mieście", "trenerzy w 2–3 dużych miastach", "Sprawdzamy, gdzie kontakt do trenera kosztuje najmniej — z tematem, który w lutym boli najbardziej.",
            "miasta", CampaignService.FormGoal, "meta", 20, 14, new(2027, 2, 1), "personalni", true, false, ["luty"], [],
            "Napisz, zanim klienci znikną", "Hantly pokazuje, kto może odejść, i podpowiada, co napisać. Ty decydujesz, czy wysłać. Zobacz demo — bez zakładania konta."),
        new("polecenia", "Trener poleca trenera", "trenerzy personalni", "Nic nie sprzedaje tak jak zdanie innego trenera, ale tylko prawdziwe.",
            "polecenia", CampaignService.FormGoal, "meta", 30, 14, new(2027, 2, 8), "personalni", true, false, [], [],
            Confirm: "Mam prawdziwą opinię trenera i jego pisemną zgodę na użycie jej w reklamie"),
    ];

    public static Stage? Find(string? key) => Stages.FirstOrDefault(s => s.Key == key);
    public static Stage? OfTemplate(string? template) => template is null ? null : Stages.FirstOrDefault(s => s.Template == template);

    /// <summary>Szkic kampanii etapu: cel, budżet, teksty i film z planu — w kreatorze można wszystko zmienić.</summary>
    public static AdCampaign Prefill(Stage s, int? filmId)
    {
        var c = CampaignService.FromTemplate(s.Template);
        (c.Goal, c.Platforms, c.DailyBudget, c.Days, c.Warm, c.TestSets, c.AgeMax) = (s.Goal, s.Platforms, s.Daily, s.Days, s.Warm, s.TestSets, 55);
        if (s.Headline is not null) c.Headline = s.Headline;
        if (s.Body is not null) c.Body = s.Body;
        if (s.NeedsFilm) (c.Visual, c.FilmId) = ("film", filmId);
        return c;
    }

    // ── Prowadzenie krok po kroku ────────────────────────────────────

    /// <param name="Text">Co mówi lektor w gotowym scenariuszu filmu (dla analityka).</param>
    public sealed record Film(int Id, string Title, StudioVideoStatus Status, string? Error = null, string? Text = null);

    /// <summary>Etap razem z tym, co już dla niego zrobiono.</summary>
    /// <param name="Finished">Oznaczony ręcznie jako skończony (kampania w panelu innej platformy).</param>
    public sealed record Live(Stage Stage, Film? Film, CampaignService.Row? Row, bool Skipped = false, bool Finished = false, bool Confirmed = false)
    {
        public AdCampaignStatus? Status => Row?.Campaign.Status is AdCampaignStatus.Active or AdCampaignStatus.Paused && Row.Promotion?.Status == AdPromotionStatus.Ended
            ? AdCampaignStatus.Ended : Row?.Campaign.Status;
        public bool Running => !Skipped && !Finished && (Status == AdCampaignStatus.Active || ByHand && Row!.Stats.Clicks > 0);
        /// <summary>Paczka wgrywana ręcznie (np. Google) — Portal nie wie, kiedy się kończy.</summary>
        public bool ByHand => Status == AdCampaignStatus.Paused && Row!.Promotion is null;
        public bool Done => Skipped || Finished || Status == AdCampaignStatus.Ended;
        /// <summary>Reklama już się wyświetlała (albo paczka ma wejścia) — jest co oceniać.</summary>
        public bool Started => Row?.Promotion?.ActivatedAt is not null || Status == AdCampaignStatus.Ended || Row is { Promotion: null, Stats.Clicks: > 0 };
        /// <summary>Można zamówić film: jeszcze go nie ma (albo się nie udał), a kampania nie powstała.</summary>
        public bool CanOrder => Stage.NeedsFilm && !Done && Row is null && Film?.Status is null or StudioVideoStatus.Rejected or StudioVideoStatus.Failed;
    }

    public enum Kind { Fix, Video, Script, Activate, Finish, Build, Order, Confirm, Upload, Wait, Running, Later, Done }

    /// <param name="Yours">Krok czeka na właściciela (inne to praca AI, Meta albo kalendarza).</param>
    /// <param name="When">Kiedy krok się otworzy albo kiedy zajrzeć ponownie.</param>
    public sealed record Step(Stage Stage, Kind Kind, string Title, string Text, string? Button = null, string? Href = null, DateTime? When = null)
    {
        public bool Yours => Kind <= Kind.Upload;
    }

    /// <summary>Zapisy zamknięte, ale bez daty otwarcia.</summary>
    public static readonly DateTime NoDate = DateTime.MaxValue;

    public static DateTime StartUtc(Stage s) => InstagramRules.ToUtc(s.From.ToDateTime(new TimeOnly(8, 0)));

    /// <summary>Od kiedy wolno uruchomić: dzień z planu, a dla kampanii na rejestracje nie wcześniej niż otwarcie zapisów.</summary>
    public static DateTime OpenUtc(Stage s, DateTime? registrationOpensUtc) =>
        s.Signup && registrationOpensUtc is { } r && r > StartUtc(s) ? r : StartUtc(s);

    /// <param name="registrationOpensUtc">Otwarcie zapisów, jeśli są teraz zamknięte; null — otwarte.</param>
    /// <param name="cold">Działające kampanie do nowych osób (bez tego etapu).</param>
    public static Step StepOf(Live l, DateTime now, DateTime? registrationOpensUtc, IReadOnlyList<Live> cold)
    {
        var s = l.Stage;
        var campaign = l.Row is null ? null : $"/panel/marketing/kampania/{l.Row.Campaign.Id}";
        var film = l.Film is null ? null : $"/panel/studio/film/{l.Film.Id}";
        if (l.Skipped) return new(s, Kind.Done, "Etap pominięty", "Możesz go przywrócić, dopóki kampania trwa.");
        if (l.Finished || l.Status == AdCampaignStatus.Ended) return new(s, Kind.Done, "Etap zakończony", "Wyniki zostają na tej stronie.", "Zobacz kampanię", campaign);

        if (l.Row is { } row)
        {
            var end = row.Promotion?.EndAt;
            if (l.Status == AdCampaignStatus.Active)
            {
                var watch = (row.Promotion?.ActivatedAt ?? row.Campaign.UpdatedAt).AddDays(WatchDays);
                return now < watch
                    ? new(s, Kind.Running, "Działa — na razie nic nie zmieniaj", $"Meta się uczy. Pierwsza ocena ma sens {Day(watch)}, gdy każda grupa wyda ok. {EnoughSpend:0} zł.", "Zobacz wyniki", campaign, watch)
                    : new(s, Kind.Running, "Działa i zbiera wyniki", $"{(end is { } e ? $"Skończy się sama {Day(e)}. " : "")}Co z niej wynika, tłumaczy analityk poniżej.", "Zobacz wyniki", campaign, end);
            }
            if (l.Status == AdCampaignStatus.Failed) return new(s, Kind.Fix, "Kampania nie powstała — popraw ją", row.Campaign.Error ?? "Otwórz kampanię, zobacz powód i spróbuj ponownie.", "Zobacz powód", campaign);
            if (l.Status == AdCampaignStatus.Draft) return new(s, Kind.Finish, "Dokończ kampanię", "Szkic jest zapisany. Przejdź kreator do końca — kampania powstanie wstrzymana i nic nie wyda.", "Otwórz szkic", campaign);
            if (l.ByHand)
                return row.Stats.Clicks > 0
                    ? new(s, Kind.Running, "Działa w panelu Google", $"Wejścia z linku: {row.Stats.Clicks}. Gdy się skończy, oznacz etap jako zakończony.", "Zobacz kampanię", campaign)
                    : new(s, Kind.Upload, "Wgraj paczkę w Google Ads", "Pobierz paczkę z tekstami, grafikami i linkiem, a potem ustaw kampanię na swoim koncie Google Ads. Budżet pilnujesz tam.", "Otwórz paczkę", campaign);

            var open = OpenUtc(s, registrationOpensUtc);
            if (open == NoDate) return new(s, Kind.Later, "Gotowa — czeka na otwarcie zapisów", "Zapisy są zamknięte bez podanej daty. Uruchomisz ją, gdy je otworzysz; do tego czasu nic nie kosztuje.", "Zobacz kampanię", campaign);
            if (now < open) return new(s, Kind.Later, "Gotowa — czeka na swój dzień", $"Uruchomisz ją {Day(open)}. Do tego czasu nic nie kosztuje.", "Zobacz kampanię", campaign, open);
            if (Crowded(s, cold) is { } free)
                return new(s, Kind.Later, "Gotowa — czeka na swoją kolej", $"Działają już {MaxCold} kampanie do nowych osób. Trzecia podbijałaby im ceny{(free.At is { } at ? $"; miejsce zwolni się {Day(at)}" : "")}.", "Zobacz kampanię", campaign, free.At);
            return new(s, Kind.Activate, "Uruchom kampanię", $"Wszystko gotowe. Na stronie kampanii potwierdzisz budżet: {row.Campaign.DailyBudget:0.##} zł dziennie przez {row.Campaign.Days} dni, razem najwyżej {CampaignService.Total(row.Campaign):0.##} zł.", "Przejdź do uruchomienia", campaign);
        }

        var prep = StartUtc(s).AddDays(-PrepDays);
        if (l.Film is null && now < prep) return new(s, Kind.Later, "Jeszcze nie teraz", $"Wrócimy do tego {Day(prep)}, tydzień przed startem.", When: prep);
        if (s.Confirm is not null && !l.Confirmed)
            return new(s, Kind.Confirm, "Poproś trenera o opinię", "Wystarczą dwa zdania od kogoś, kto naprawdę używa Hantly, i jego pisemna zgoda na reklamę. Bez tego pomiń ten etap — zmyślonej opinii nie używamy.", "Mam opinię i zgodę");
        if (!s.NeedsFilm) return Build(s);

        return l.Film?.Status switch
        {
            null or StudioVideoStatus.Rejected when s.Scripts.Length == 0 => new(s, Kind.Order, "Zamów gotowy film", "Reklama jest w katalogu i składa się sama w kilka minut. Potem ją obejrzysz i zatwierdzisz.", "Pokaż film"),
            null or StudioVideoStatus.Rejected => new(s, Kind.Order, "Przeczytaj scenariusz i oddaj go ekipie", "Ekipa AI go przeanalizuje, zaprojektuje sceny i odda Ci do akceptacji. Możesz dopisać uwagi.", "Pokaż scenariusz"),
            StudioVideoStatus.Writing => new(s, Kind.Wait, "Ekipa pracuje nad scenariuszem", "Możesz posłuchać narady na żywo. Gdy skończą, dostaniesz e-mail.", "Zobacz naradę", film),
            StudioVideoStatus.ScriptReview => new(s, Kind.Script, "Zatwierdź scenariusz od ekipy", "Przeczytaj tekst i obejrzyj obrazki. Po akceptacji nagra się głos i złoży film.", "Czytaj scenariusz", film),
            StudioVideoStatus.Voicing or StudioVideoStatus.Rendering => new(s, Kind.Wait, "Film się składa", "Głos i obraz łączą się w całość, zwykle trwa to kilka minut.", "Zobacz film", film),
            StudioVideoStatus.VideoReview => new(s, Kind.Video, "Obejrzyj i zatwierdź film", "Sprawdź, czy słychać i widać wszystko, co trzeba. Możesz odesłać z uwagą.", "Obejrzyj film", film),
            StudioVideoStatus.Failed => new(s, Kind.Fix, "Film utknął", l.Film.Error ?? "Otwórz film i ponów etap.", "Zobacz powód", film),
            _ => Build(s),
        };
    }

    private static Step Build(Stage s) => new(s, Kind.Build, "Utwórz kampanię",
        $"Cel, odbiorcy, teksty i budżet ({s.Daily:0} zł × {s.Days} dni) są już wpisane. Przejdź kreator — kampania powstanie wstrzymana.", "Utwórz z planu", $"/panel/marketing/kampania?plan={s.Key}");

    /// <summary>Za dużo kampanii do nowych osób naraz; <c>At</c> — kiedy zwolni się miejsce.</summary>
    private static (DateTime? At, int Count)? Crowded(Stage s, IReadOnlyList<Live> cold) =>
        s.Cold && cold.Count >= MaxCold ? (cold.Select(c => c.Row?.Promotion?.EndAt).Where(e => e is not null).Min(), cold.Count) : null;

    /// <summary>Kroki wszystkich etapów po kolei.</summary>
    public static List<Step> StepsOf(IReadOnlyList<Live> all, DateTime now, DateTime? registrationOpensUtc) =>
        [.. all.Select(l => StepOf(l, now, registrationOpensUtc, [.. all.Where(o => o != l && o.Stage.Cold && o.Status == AdCampaignStatus.Active && !o.Done)]))];

    /// <summary>
    /// Jeden krok „na teraz”: błąd, potem gotowa reklama do uruchomienia, potem akceptacje (kilka minut, a odblokowują ekipę),
    /// a przy zwykłej pracy decyduje termin — film na 1 stycznia przed kampanią na 4 stycznia. Null — nic nie czeka na człowieka.
    /// </summary>
    public static Step? NowOf(IReadOnlyList<Step> steps) => steps.Where(s => s.Yours)
        .OrderBy(s => s.Kind switch { Kind.Fix => 0, Kind.Activate => 1, Kind.Video or Kind.Script => 2, _ => 3 })
        .ThenBy(s => s.Stage.From).ThenBy(s => Array.IndexOf(Stages, s.Stage)).FirstOrDefault();

    /// <summary>Najbliższe, co się wydarzy bez udziału właściciela (gdy nic na niego nie czeka).</summary>
    public static Step? NextOf(IReadOnlyList<Step> steps, DateTime now) => steps.Where(s => s.When > now).OrderBy(s => s.When).FirstOrDefault();

    /// <summary>Czy plan ma się zamknąć sam: minął termin albo wszystkie etapy skończone od kilku dni. Nigdy, gdy jakaś reklama jeszcze działa.</summary>
    public static bool ShouldClose(IReadOnlyList<Live> all, DateTime now)
    {
        if (all.Any(l => l.Running && !l.ByHand)) return false;
        if (now >= EndsUtc) return true;
        var ends = all.Where(l => l.Status == AdCampaignStatus.Ended).Select(l => l.Row!.Promotion?.EndAt ?? l.Row.Campaign.UpdatedAt).ToList();
        return all.All(l => l.Done) && ends.Count > 0 && now >= ends.Max().AddDays(CloseAfterDays);
    }

    /// <summary>Czy wyniki etapu wolno już oceniać: minęły trzy dni i każdy działający zestaw wydał ok. 40 zł.</summary>
    public static bool Enough(Live l, DateTime now)
    {
        if (l.Row?.Promotion is not { ActivatedAt: { } from } p) return false;
        var sets = AdsService.SetsOf(p).Where(s => !s.Paused).ToList();
        return now >= from.AddDays(WatchDays) && (sets.Count > 1 ? sets.All(s => s.Spend >= EnoughSpend) : p.Spend >= EnoughSpend);
    }

    /// <summary>„1 stycznia” albo „dziś” (czas polski).</summary>
    public static string Day(DateTime utc) => InstagramRules.ToWarsaw(utc).ToString("d MMMM", new System.Globalization.CultureInfo("pl-PL"));
}
