using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PTScheduler.Portal.Data;
using PTScheduler.Portal.Entities;
using K = PTScheduler.Portal.Services.SiteSettingsService.Keys;

namespace PTScheduler.Portal.Services.Social;

/// <summary>
/// Kampanie z kreatora: jeden cel, odbiorcy, kreacja i budżet dla wielu platform.
/// Meta powstaje przez API jako promocja WSTRZYMANA (<see cref="AdsService"/>) — uruchomienie tylko po potwierdzeniu kwoty
/// i w ramach wspólnego limitu miesięcznego. Google, TikTok, LinkedIn i Pinterest dostają paczkę do ręcznego wgrania
/// (teksty w limitach znaków, grafiki w rozmiarach, linki). Każda platforma ma własny link śledzący — bez ciasteczek i pixeli.
/// </summary>
public class CampaignService(
    IDbContextFactory<PortalDbContext> dbFactory,
    AdsService ads,
    InstagramService ig,
    LinkService links,
    BrandKitService kit,
    FilmPublisher films,
    AiService ai,
    SiteSettingsService settings,
    RegistrationLockService registration,
    ILogger<CampaignService> logger)
{
    public sealed record Format(string Key, int W, int H, string Label);
    public sealed record Platform(string Key, string Label, string Icon, bool Api, string Channel, Format[] Formats, string Hint);
    public sealed record Goal(string Key, string Label, string Text, string Target);
    public sealed record Variant(string Headline, string Body);
    public sealed record Template(string Key, string When, string Name, string Text, string Goal, string Platforms, decimal Daily, int Days, Variant[] Variants);

    public static readonly Platform[] Platforms =
    [
        new("meta", "Facebook i Instagram", "bi-meta", true, "reklama",
            [new("1x1", 1080, 1080, "kwadrat 1:1"), new("4x5", 1080, 1350, "post 4:5"), new("9x16", 1080, 1920, "Stories i Reels 9:16")],
            "Przez API — reklamy powstają wstrzymane."),
        new("google", "Google: wyszukiwarka i YouTube", "bi-google", false, "google",
            [new("191x1", 1200, 628, "poziom 1,91:1"), new("1x1", 1080, 1080, "kwadrat 1:1"), new("16x9", 1920, 1080, "YouTube 16:9")],
            "Paczka do wgrania w Google Ads."),
        new("tiktok", "TikTok", "bi-tiktok", false, "tiktok", [new("9x16", 1080, 1920, "pion 9:16")], "Paczka do wgrania w TikTok Ads Manager."),
        new("linkedin", "LinkedIn", "bi-linkedin", false, "linkedin", [new("191x1", 1200, 628, "poziom 1,91:1"), new("1x1", 1080, 1080, "kwadrat 1:1")],
            "Paczka do wgrania w Campaign Manager."),
        new("pinterest", "Pinterest", "bi-pinterest", false, "pinterest", [new("2x3", 1000, 1500, "pin 2:3")], "Paczka do wgrania w Pinterest Ads.")
    ];

    public static readonly Goal[] Goals =
    [
        new("lista", "Zapisy na listę przed startem", "Ludzie zostawiają e-mail i dostają wiadomość, gdy ruszą zapisy.", "/start"),
        new("demo", "Wejścia do demo", "Trener klika i od razu widzi aplikację — bez zakładania konta.", "/demo"),
        new("strona", "Wejścia na stronę główną", "Film z aplikacji, ceny i zapis w jednym miejscu. Nagłówek sam dopasuje się do tematu kampanii.", "/"),
        new("rejestracje", "Rejestracje", "Założone konto to sukces.", "/register"),
        new(FormGoal, "Kontakty do trenerów", "Formularz w Facebooku i Instagramie pyta „Kogo trenujesz?” i o e-mail. Meta uczy się na trenerach, którzy go wypełnili, a nie na przypadkowych kliknięciach. Każdy dostaje link do demo.", "/demo")
    ];

    /// <summary>Cel „formularz kontaktowy Meta” — polecany: jedyny, przy którym Meta wie, kto naprawdę się zgłosił (nie mamy piksela).</summary>
    public const string FormGoal = "formularz";

    /// <summary>Cele w kreatorze: polecany pierwszy.</summary>
    public static readonly Goal[] GoalsInOrder = [.. Goals.OrderBy(g => g.Key == FormGoal ? 0 : 1)];

    /// <summary>Tyle zł dziennie potrzebuje jedna grupa odbiorców, żeby Meta miała się na czym uczyć.</summary>
    public const decimal PerSet = 20m;
    public const int MaxSets = 3;

    /// <summary>Na ile grup odbiorców wystarcza budżet dzienny: do 40 zł jedna, od 40 zł dwie, od 60 zł trzy.</summary>
    public static int SetCount(decimal daily) => (int)Math.Clamp(Math.Floor(daily / PerSet), 1, MaxSets);

    /// <summary>
    /// Kolejność grup, w jakiej je dokładamy. Formularz: szeroka grupa działa dobrze, bo Meta uczy się na zgłoszeniach trenerów.
    /// Kampania na wejścia: szeroko trafiają się przypadkowe kliknięcia, więc najpierw osoby, które już nas znają.
    /// </summary>
    public static string[] SetOrder(string goal) => goal == FormGoal ? ["zainteresowania", "szeroko", "ciepli"] : ["zainteresowania", "ciepli", "szeroko"];

    public static string SetLabel(string key) => key switch { "ciepli" => "Ciepli i podobni", "szeroko" => "Szeroko", _ => "Zainteresowania" };

    /// <summary>Grupy tej kampanii jednym zdaniem (kreator).</summary>
    public static string SetsText(string goal, decimal daily) =>
        string.Join(", ", SetOrder(goal).Take(SetCount(daily)).Select(k => k switch { "ciepli" => "ciepli i podobni do nich", "szeroko" => "szeroko", _ => "trenerzy (zainteresowania i stanowiska)" }));

    public static readonly string[] Cities = ["Warszawa", "Kraków", "Wrocław", "Poznań", "Gdańsk", "Łódź", "Katowice", "Lublin"];

    /// <summary>Szablon głównej kampanii: film ze Studia i zestawy testowe włączone od razu.</summary>
    public const string Poland = "polska";

    public static readonly Template[] Templates =
    [
        new(Poland, "polecana na początek", "Trenerzy — cała Polska", "Główny film sprzedażowy do trenerów personalnych na Facebooku i Instagramie. Zbiera kontakty do trenerów, a liczbę grup odbiorców dopasowuje do budżetu.", FormGoal, "meta", 30, 10,
        [
            new("Najwięcej dźwigasz po treningu", "Aplikacja dla trenera personalnego: zapisy, pakiety, płatności i plany. Klienci umawiają się sami. Zobacz demo — bez zakładania konta."),
            new("Aplikacja dla trenera personalnego", "Koniec z „masz coś wolnego w środę?”. Klienci widzą wolne terminy i stan pakietu w swoim telefonie. Otwórz demo i sprawdź."),
            new("Twoi klienci zapiszą się sami", "Ty ustawiasz godziny, oni wybierają termin. Pakiet liczy się sam, a zaległości widać od razu. Zobacz, jak to działa.")
        ]),
        new("odliczanie", "przed startem", "Odliczanie do startu", "Zapisz się na listę — dostaniesz wiadomość w dniu startu.", "lista", "meta", 30, 21,
        [
            new("Startujemy już niedługo", "Grafik, płatności i przypomnienia w jednej aplikacji dla trenera. Zapisz się na listę — damy znać w dniu startu."),
            new("Mniej telefonów, więcej treningów", "Klienci sami umawiają się na wolne terminy. Zapisz się na listę startową Hantly."),
            new("Koniec z zeszytem i Excelem", "Jedna aplikacja dla trenera i klientów. Lista oczekujących jest otwarta.")
        ]),
        new("demo", "cały czas", "Zobacz bez zakładania konta", "30 sekund z demo i przycisk „Wypróbuj demo”.", "demo", "meta,tiktok", 40, 14,
        [
            new("Zobacz aplikację w 30 sekund", "Demo Hantly działa od razu — bez zakładania konta. Grafik, klienci i płatności trenera w jednym miejscu."),
            new("Kliknij i sprawdź od razu", "Otwórz konto demo i zobacz, jak klienci umawiają się na treningi bez telefonów."),
            new("Tak wygląda dzień trenera w Hantly", "Wizyty, przypomnienia i płatności — sprawdź na koncie demo, nic nie musisz zakładać.")
        ]),
        new("ciepli", "po pierwszych filmach", "Ciepli odbiorcy → zapis", "Reklama z zapisem tylko do osób, które oglądały nasze filmy albo weszły w interakcję z profilem.", "rejestracje", "meta", 15, 14,
        [
            new("Widzisz nas już kolejny raz?", "To znak. Zacznij za darmo — Twoja aplikacja z grafikiem, płatnościami i przypomnieniami w kilka minut."),
            new("Pamiętasz Hantelka?", "Klienci zapisują się sami, pakiety odliczają się same. Plan Start jest za darmo."),
            new("Twoja aplikacja czeka", "Zbuduj ją w kilka minut — nazwa, kolory i oferta. Cena założycielska tylko dla pierwszych trenerów.")
        ]),
        new("styczen", "1–21 stycznia", "Styczniowy nawał klientów", "Nowi klienci po Nowym Roku — grafik, płatności i przypomnienia w jednym miejscu.", FormGoal, "meta", 30, 14,
        [
            new("Nowi klienci po Nowym Roku?", "Grafik, płatności i przypomnienia w jednej aplikacji. Klienci sami wybierają wolne terminy."),
            new("Styczeń bez chaosu w grafiku", "Klienci umawiają się sami, przypomnienia wychodzą automatycznie, płatności są w jednym miejscu."),
            new("Więcej klientów, mniej wiadomości", "Hantly zbiera zapisy, przypomina o treningach i pilnuje płatności za Ciebie.")
        ]),
        new("grupy", "osobna grupa odbiorców", "Zajęcia grupowe", "Instruktorzy pilatesu, jogi i crossu: zapisy na zajęcia i lista rezerwowa, która sama oddaje miejsce.", FormGoal, "meta", 20, 10,
        [
            new("Komplet na zajęciach bez dzwonienia", "Ktoś się wypisuje, a miejsce dostaje pierwsza osoba z listy rezerwowej. Zapisy, obecność i pakiety w jednej aplikacji."),
            new("Zapisy na zajęcia w jednym miejscu", "Klienci zapisują się z telefonu, a Ty widzisz listę obecności. Otwórz demo i sprawdź — bez zakładania konta."),
            new("Prowadzisz pilates, jogę albo cross?", "Limit miejsc, lista rezerwowa i przypomnienia działają same. Zobacz, jak wygląda to w demo.")
        ]),
        new("online", "osobna grupa odbiorców", "Trenerzy online", "Praca na odległość: plan w telefonie klienta i wykonane serie zamiast plików.", FormGoal, "meta", 20, 10,
        [
            new("Jeden plan zamiast siedmiu plików", "Klient ma plan w telefonie i odhacza serie, a Ty widzisz, co jest zrobione i z jakim ciężarem."),
            new("Prowadzisz klientów na odległość?", "Plany treningowe, wykonane serie i wiadomości w jednej aplikacji. Zobacz demo — bez zakładania konta."),
            new("Który plan jest aktualny?", "W Hantly zawsze ten w telefonie klienta. Otwórz demo i zobacz, jak to działa.")
        ]),
        new("excel", "po starcie", "Koniec z Excelem", "Zeszyt, WhatsApp, arkusz → jedna aplikacja.", "rejestracje", "google,meta", 25, 30,
        [
            new("Koniec z zeszytem i Excelem", "Grafik, klienci, pakiety i płatności trenera w jednej aplikacji."),
            new("Grafik trenera w jednym miejscu", "Zamiast arkusza i wiadomości — kalendarz, w którym klienci sami się zapisują."),
            new("Aplikacja dla trenera personalnego", "Rezerwacje, przypomnienia i płatności online. Załóż konto i przenieś klientów w kilka minut.")
        ]),
        new("polecenia", "po starcie", "Trener poleca trenera", "Program poleceń i opinie testerów (tylko za ich zgodą).", FormGoal, "meta", 30, 21,
        [
            new("Polecane przez trenerów", "Trenerzy, którzy testowali Hantly, prowadzą w nim grafik i płatności. Sprawdź, czy pasuje też Tobie."),
            new("Znajomy trener już korzysta?", "Dołącz z polecenia — grafik, płatności i przypomnienia w jednej aplikacji."),
            new("Grafik, który ogarnia się sam", "Zobacz, dlaczego trenerzy przenoszą klientów do Hantly.")
        ]),
        new("miasta", "test", "Miasto po mieście", "Te same reklamy na wybrane miasta — szukamy najtańszego kontaktu do trenera.", FormGoal, "meta", 20, 14,
        [
            new("Trenujesz w swoim mieście?", "Hantly porządkuje grafik, płatności i przypomnienia trenera personalnego."),
            new("Twoi klienci zapiszą się sami", "Wolne terminy, przypomnienia i płatności online — jedna aplikacja dla trenera."),
            new("Prowadzisz treningi personalne?", "Zobacz, jak wygląda grafik, w którym klienci rezerwują sami.")
        ])
    ];

    public const decimal MinDaily = 5m, MaxDaily = 500m;
    public const int MaxDays = 30;

    public static Platform? PlatformOf(string key) => Platforms.FirstOrDefault(p => p.Key == key);
    public static Goal GoalOf(string? key) => Goals.FirstOrDefault(g => g.Key == key) ?? Goals[0];

    /// <summary>Dokąd prowadzi link kampanii: cel, a z promocją — przez /promo/KOD (kod zapamiętany, ceny promocyjne).</summary>
    public static string TargetOf(AdCampaign c) =>
        PromotionService.NormalizeCode(c.PromoCode) is { } code ? $"/promo/{code}?dalej={GoalOf(c.Goal).Target}" : GoalOf(c.Goal).Target;
    public static Template? TemplateOf(string? key) => Templates.FirstOrDefault(t => t.Key == key);
    public static List<string> PlatformKeys(AdCampaign c) =>
        c.Platforms.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(k => PlatformOf(k) is not null).Distinct().ToList();
    public static decimal Total(AdCampaign c) => c.DailyBudget * c.Days;

    public static List<(string Id, string Name)> Interests(AdCampaign c)
    {
        try
        {
            using var doc = JsonDocument.Parse(c.InterestsJson);
            return doc.RootElement.EnumerateArray().Select(e => (e.GetProperty("id").GetString() ?? "", e.GetProperty("name").GetString() ?? ""))
                .Where(x => x.Item1.Length > 0).ToList();
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException) { return []; }
    }

    public static List<string> CitiesOf(AdCampaign c) =>
        c.Cities.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToList();

    public static string InterestsJsonOf(IEnumerable<(string Id, string Name)> items) =>
        JsonSerializer.Serialize(items.Select(i => new { id = i.Id, name = i.Name }));

    /// <summary>Nowa kampania (szkic) — z szablonu albo pusta.</summary>
    public static AdCampaign FromTemplate(string? key)
    {
        var t = TemplateOf(key);
        if (t is null) return new AdCampaign { Name = "Nowa kampania", Goal = FormGoal, TestSets = true, Headline = Templates[0].Variants[0].Headline, Body = Templates[0].Variants[0].Body };
        return new AdCampaign
        {
            Name = t.Name, Template = t.Key, Goal = t.Goal, Platforms = t.Platforms, DailyBudget = t.Daily, Days = t.Days, Warm = t.Key == "ciepli",
            AgeMax = t.Key == Poland ? 55 : new AdCampaign().AgeMax, TestSets = t.Goal == FormGoal, Visual = t.Key == Poland ? "film" : new AdCampaign().Visual,
            Headline = t.Variants[0].Headline, Body = t.Variants[0].Body
        };
    }

    /// <summary>Walidacja kreatora (bez wywołań API). <paramref name="room"/> — ile zostało w limicie miesięcznym.</summary>
    public static string? Validate(AdCampaign c, decimal? room = null)
    {
        if (string.IsNullOrWhiteSpace(c.Name)) return "Nazwij kampanię, np. „Odliczanie — grudzień”.";
        if (PlatformKeys(c).Count == 0) return "Wybierz co najmniej jedną platformę.";
        if (c.DailyBudget < MinDaily || c.DailyBudget > MaxDaily) return $"Budżet dzienny: od {MinDaily:0} do {MaxDaily:0} zł.";
        if (c.Days is < 1 or > MaxDays) return $"Czas trwania: od 1 do {MaxDays} dni.";
        if (Total(c) > AdsService.MaxTotal) return $"Łączny budżet najwyżej {AdsService.MaxTotal:0} zł — skróć kampanię albo zmniejsz budżet dzienny.";
        if (c.AgeMin < 18 || c.AgeMax > 65 || c.AgeMin >= c.AgeMax) return "Wiek odbiorców: od 18 do 65 lat.";
        if (string.IsNullOrWhiteSpace(c.Headline) || string.IsNullOrWhiteSpace(c.Body)) return "Uzupełnij nagłówek i tekst reklamy.";
        if (c.Visual == "grafika" && c.ImageId is null) return "Wybierz grafikę z Biblioteki albo Galerii marki.";
        if (c.Visual == "film" && c.FilmId is null) return "Wybierz film ze Studia.";
        if (c.Warm && !PlatformKeys(c).Contains("meta")) return "Ciepli odbiorcy działają tylko w reklamach Meta (Facebook i Instagram).";
        if (c.Goal == FormGoal && PlatformKeys(c).Any(k => k != "meta")) return "Formularz kontaktowy działa tylko w reklamach Meta — odznacz pozostałe platformy.";
        if (c.TestSets && !PlatformKeys(c).Contains("meta")) return "Grupy odbiorców działają tylko w reklamach Meta.";
        if (c.TestSets && c.Warm) return "Portal dobiera już grupy sam — odznacz „Tylko ciepli odbiorcy”.";
        if (CitiesOf(c).Count > 20) return "Najwyżej 20 miast.";
        if (room is decimal r && Total(c) > r) return $"To przekroczy limit miesięczny — zostało {Math.Max(0, r):0} zł. Zmniejsz budżet albo podnieś limit.";
        return null;
    }

    /// <summary>Tekst bez urwanych słów: najwyżej <paramref name="max"/> znaków, cięty na spacji.</summary>
    public static string Clip(string? text, int max)
    {
        var t = (text ?? "").Trim();
        if (t.Length <= max) return t;
        var cut = t[..max];
        var space = cut.LastIndexOf(' ');
        return (space > max / 2 ? cut[..space] : cut).TrimEnd(',', ';', ' ', '—', '-');
    }

    // ── Limit miesięczny ─────────────────────────────────────────────

    public async Task<decimal> LimitAsync() =>
        decimal.TryParse(await settings.GetAsync(K.AdsMonthlyLimit), NumberStyles.Number, CultureInfo.InvariantCulture, out var v) && v > 0 ? v : 1500m;

    public async Task SaveLimitAsync(decimal value) =>
        await settings.SetAsync(K.AdsMonthlyLimit, Math.Clamp(value, 50m, 50000m).ToString("0", CultureInfo.InvariantCulture));

    /// <summary>Ile jeszcze można zaplanować w tym miesiącu: limit − wydane − pozostały budżet działających kampanii.</summary>
    public async Task<decimal> RoomAsync(int? exceptId = null)
    {
        var limit = await LimitAsync();
        var spent = await ads.SpentThisMonthAsync();
        await using var db = await dbFactory.CreateDbContextAsync();
        var running = await (from c in db.AdCampaigns
                             join p in db.AdPromotions on c.PromotionId equals p.Id
                             where c.Status == AdCampaignStatus.Active && c.Id != exceptId
                             select new { c.DailyBudget, c.Days, p.Spend }).ToListAsync();
        var planned = running.Sum(r => Math.Max(0, r.DailyBudget * r.Days - r.Spend));
        return limit - spent - planned;
    }

    // ── Zapis i lista ────────────────────────────────────────────────

    public async Task<AdCampaign?> GetAsync(int id)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.AdCampaigns.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id);
    }

    /// <summary>Zapis szkicu (kreator zapisuje po każdym kroku).</summary>
    public async Task<int> SaveAsync(AdCampaign c)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        c.Name = Clip(c.Name, 120);
        c.Headline = Clip(c.Headline, 120);
        c.Body = Clip(c.Body, 600);
        c.Cities = Clip(c.Cities, 300);
        c.PromoCode = PromotionService.NormalizeCode(c.PromoCode);
        c.UpdatedAt = DateTime.UtcNow;
        if (c.Id == 0) db.AdCampaigns.Add(c);
        else
        {
            var cur = await db.AdCampaigns.FirstOrDefaultAsync(x => x.Id == c.Id);
            if (cur is null) return 0;
            if (cur.Status != AdCampaignStatus.Draft) return cur.Id; // utworzonej nie zmieniamy — tylko nowa kampania
            db.Entry(cur).CurrentValues.SetValues(c);
        }
        await db.SaveChangesAsync();
        return c.Id;
    }

    public async Task DeleteDraftAsync(int id)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        await db.AdCampaigns.Where(c => c.Id == id && c.Status == AdCampaignStatus.Draft).ExecuteDeleteAsync();
    }

    /// <summary>
    /// Wyniki kampanii. <see cref="Leads"/> — adresy z formularza Meta: kontakt to sukces takiej kampanii. Osoba z formularza, która potem założy
    /// konto z linku w mailu, to wciąż jedna osoba — dlatego bierzemy większą z liczb, a nie sumę (suma zaniżałaby koszt zapisu).
    /// </summary>
    /// <param name="FormTrainers">Adresy osób, które w formularzu zaznaczyły, że trenują; null — formularz bez pytania albo kampania bez formularza.</param>
    public sealed record Stats(int Clicks, int Waitlist, int Accounts, int Paid, decimal Spend, int Impressions, int Leads = 0, int? FormTrainers = null)
    {
        public int Signups => Math.Max(Leads, Waitlist + Accounts);
        /// <summary>Trenerzy: z formularza tylko ci, którzy to potwierdzili; zapis na listę i założone konto liczymy jako trenera.</summary>
        public int Trainers => FormTrainers is { } n ? Math.Max(n, Waitlist + Accounts) : Signups;
        public decimal? CostPerTrainer => Trainers > 0 && Spend > 0 ? Math.Round(Spend / Trainers, 2) : null;
        /// <summary>Osoby z formularza, które zaznaczyły „Nie jestem trenerem”.</summary>
        public int NotTrainers => FormTrainers is { } n ? Math.Max(0, Leads - n) : 0;
    }

    /// <summary>
    /// Wynik zestawu testowego: trenerzy z formularza (starsze formularze: liczba kontaktów według Meta) albo zapisy (lista + konta) z własnego linku zestawu.
    /// Null — zestaw nie ma własnego linku (kampania sprzed tej zmiany), więc jego zapisów nie da się wydzielić.
    /// </summary>
    public sealed record SetStats(AdsService.SetRow Set, int? Results)
    {
        public decimal? CostPerResult => Results > 0 && Set.Spend > 0 ? Math.Round(Set.Spend / Results.Value, 2) : null;
    }

    /// <summary>Wyniki zestawów testowych (pusta lista, gdy kampania ma jeden zestaw). <paramref name="signups"/> — zapisy według id linku.</summary>
    public static List<SetStats> SetStatsOf(AdPromotion? p, IReadOnlyDictionary<int, int> signups) =>
        p is not null && AdsService.SetsOf(p) is { Count: > 1 } sets
            ? SetStatsOf(p, sets, signups, p.LeadFormId is null ? null : MetaLeadImport.State.Parse(p.LeadStateJson))
            : [];

    private static List<SetStats> SetStatsOf(AdPromotion p, List<AdsService.SetRow> sets, IReadOnlyDictionary<int, int> signups, MetaLeadImport.State? form) =>
        [.. sets.Select(s => new SetStats(s, p.LeadFormId is not null ? form?.TrainersOf(s.AdSetId) ?? s.Leads : s.LinkId is int l ? signups.GetValueOrDefault(l) : null))];

    /// <summary>Trenerzy z formularza tej promocji; null — brak formularza albo formularz bez pytania „Kogo trenujesz?”.</summary>
    public static int? FormTrainersOf(AdPromotion? p) =>
        p?.LeadFormId is not null && MetaLeadImport.State.Parse(p.LeadStateJson) is { AsksRole: true } s ? s.Trainers() : null;

    /// <summary>Zestaw z najtańszym wynikiem — dopiero gdy jest co porównać (wyniki w co najmniej dwóch zestawach).</summary>
    public static string? CheapestSet(IReadOnlyCollection<SetStats> sets) =>
        sets.Count(s => s.Results > 0) > 1 ? sets.Where(s => s.CostPerResult is not null).MinBy(s => s.CostPerResult)?.Set.Key : null;

    public sealed record Row(AdCampaign Campaign, AdPromotion? Promotion, Stats Stats, List<SetStats> Sets);

    /// <summary>Wyniki zestawów jednej promocji (strona kampanii).</summary>
    public async Task<List<SetStats>> SetStatsAsync(AdPromotion p)
    {
        var ids = AdsService.LinksOf(p);
        await using var db = await dbFactory.CreateDbContextAsync();
        var codes = await db.TrackedLinks.AsNoTracking().Where(l => ids.Contains(l.Id)).ToDictionaryAsync(l => l.Id, l => l.Code);
        var signups = new Dictionary<int, int>();
        foreach (var (id, code) in codes)
            signups[id] = await db.LaunchSignups.CountAsync(s => s.Source == code) + await db.Tenants.CountAsync(t => t.SignupSource == code);
        return SetStatsOf(p, signups);
    }

    public async Task<List<Row>> ListAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var list = await db.AdCampaigns.AsNoTracking().OrderByDescending(c => c.Id).Take(100).ToListAsync();
        var promoIds = list.Where(c => c.PromotionId != null).Select(c => c.PromotionId!.Value).ToList();
        var promos = await db.AdPromotions.AsNoTracking().Where(p => promoIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
        var linkIds = list.SelectMany(c => LinkIds(c, c.PromotionId is int pid ? promos.GetValueOrDefault(pid) : null)).Distinct().ToList();
        var linkRows = await db.TrackedLinks.AsNoTracking().Where(l => linkIds.Contains(l.Id)).Select(l => new { l.Id, l.Code, l.Clicks }).ToListAsync();
        var codes = linkRows.Select(l => l.Code).ToList();
        var waitlist = await db.LaunchSignups.AsNoTracking().Where(s => s.Source != null && codes.Contains(s.Source)).GroupBy(s => s.Source!)
            .Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
        var tenants = await db.Tenants.AsNoTracking().Where(t => t.SignupSource != null && codes.Contains(t.SignupSource))
            .Select(t => new { t.SignupSource, Paid = t.FirstPaidAt != null }).ToListAsync();

        return list.Select(c =>
        {
            var promo = c.PromotionId is int pid ? promos.GetValueOrDefault(pid) : null;
            var mine = LinkIds(c, promo).ToHashSet();
            var rows = linkRows.Where(l => mine.Contains(l.Id)).ToList();
            var myCodes = rows.Select(r => r.Code).ToHashSet();
            var t = tenants.Where(x => myCodes.Contains(x.SignupSource!)).ToList();
            return new Row(c, promo, new Stats(rows.Sum(r => r.Clicks), myCodes.Sum(code => waitlist.GetValueOrDefault(code)), t.Count, t.Count(x => x.Paid),
                promo?.Spend ?? 0, promo?.Impressions ?? 0, promo?.Leads ?? 0, FormTrainersOf(promo)),
                SetStatsOf(promo, rows.ToDictionary(r => r.Id, r => waitlist.GetValueOrDefault(r.Code) + t.Count(x => x.SignupSource == r.Code))));
        }).ToList();
    }

    public static Dictionary<string, int> LinkMap(AdCampaign c)
    {
        try { return JsonSerializer.Deserialize<Dictionary<string, int>>(c.LinksJson) ?? []; }
        catch (JsonException) { return []; }
    }

    internal static IEnumerable<int> LinkIds(AdCampaign c, AdPromotion? promo) =>
        LinkMap(c).Values.Concat(promo is null ? [] : AdsService.LinksOf(promo));

    /// <summary>Stan do pokazania: „Paczka do wgrania”, gdy nic nie poszło przez API.</summary>
    public static (string Label, string Tone) Display(AdCampaign c, AdPromotion? promo) => c.Status switch
    {
        AdCampaignStatus.Draft => ("Szkic", "muted"),
        AdCampaignStatus.Active => ("Aktywna", "ok"),
        AdCampaignStatus.Ended => ("Zakończona", "muted"),
        AdCampaignStatus.Failed => ("Błąd", "danger"),
        _ when promo is null => ("Paczka do wgrania", "info"),
        _ => ("Wstrzymana", "warn")
    };

    // ── Tworzenie, uruchomienie, wstrzymanie ─────────────────────────

    /// <summary>
    /// Tworzy linki śledzące dla platform, a dla Meta — promocję przez API (WSTRZYMANĄ). Nic nie kosztuje,
    /// dopóki właściciel nie potwierdzi kwoty w <see cref="ActivateAsync"/>.
    /// </summary>
    public async Task<(bool Ok, string Message)> CreateAsync(int id, CancellationToken ct = default)
    {
        var c = await GetAsync(id);
        if (c is null) return (false, "Nie ma takiej kampanii.");
        if (c.Status != AdCampaignStatus.Draft) return (true, "Kampania jest już utworzona.");
        if (Validate(c, await RoomAsync()) is { } invalid) return (false, invalid);

        var goal = GoalOf(c.Goal);
        var map = LinkMap(c);
        foreach (var key in PlatformKeys(c).Where(k => k != "meta"))
        {
            if (map.ContainsKey(key)) continue;
            var p = PlatformOf(key)!;
            var (link, _) = await links.CreateAsync($"Kampania: {c.Name} · {p.Label}", p.Channel, TargetOf(c));
            if (link is not null) map[key] = link.Id;
        }

        int? promotionId = null;
        string? metaError = null;
        if (PlatformKeys(c).Contains("meta"))
        {
            var (ok, message, pid) = c.Visual == "film" ? await MetaFilmAsync(c, ct) : await MetaImageAsync(c, ct);
            if (ok) promotionId = pid;
            else metaError = message;
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var cur = await db.AdCampaigns.FirstAsync(x => x.Id == id, ct);
        cur.LinksJson = JsonSerializer.Serialize(map);
        cur.PromotionId = promotionId;
        cur.Error = metaError is null ? null : Clip(metaError, 1000);
        var onlyMeta = PlatformKeys(c).All(k => k == "meta");
        cur.Status = metaError is not null && onlyMeta ? AdCampaignStatus.Failed : AdCampaignStatus.Paused;
        cur.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);

        if (metaError is not null && onlyMeta) return (false, $"Meta: {metaError.TrimEnd('.')}. Nic nie zostało uruchomione.");
        var parts = new List<string>();
        if (promotionId is not null) parts.Add("Meta: reklama utworzona i WSTRZYMANA — potwierdź kwotę, żeby ruszyła");
        else if (metaError is not null) parts.Add($"Meta: {metaError.TrimEnd('.')} — dodaliśmy ją do paczki");
        if (map.Count > 0) parts.Add("paczka dla pozostałych platform gotowa do pobrania");
        return (true, string.Join("; ", parts) + ".");
    }

    private static AdsService.Form MetaForm(AdCampaign c, int postId, string? videoUrl, string? audienceId, List<AdsService.SetPlan>? sets) =>
        new(postId, "traffic", c.DailyBudget, c.Days, c.AgeMin, c.AgeMax, Interests(c), true, true,
            Target: TargetOf(c), LinkLabel: $"Kampania: {c.Name} · Meta", VideoUrl: videoUrl, AudienceId: audienceId,
            Cities: CitiesOf(c), Sets: sets, LeadForm: c.Goal == FormGoal);

    /// <summary>
    /// Grupy odbiorców: zainteresowania (z kampanii albo domyślne „trenerskie”), ciepli i podobni do nich, szeroko (sam wiek i miejsce).
    /// Ile ich powstanie, zależy od budżetu (<see cref="SetCount"/>), a które — od celu (<see cref="SetOrder"/>).
    /// Grupę, której nie da się zbudować (np. brak ciepłych odbiorców), zastępuje następna.
    /// </summary>
    private async Task<List<AdsService.SetPlan>?> TestSetsAsync(AdCampaign c, CancellationToken ct)
    {
        if (!c.TestSets) return null;
        var sets = new List<AdsService.SetPlan>();
        foreach (var key in SetOrder(c.Goal))
        {
            if (sets.Count == SetCount(c.DailyBudget)) break;
            if (await SetPlanAsync(c, key, ct) is { } plan) sets.Add(plan);
        }
        return sets;
    }

    private async Task<AdsService.SetPlan?> SetPlanAsync(AdCampaign c, string key, CancellationToken ct)
    {
        switch (key)
        {
            case "zainteresowania":
                var interests = Interests(c);
                if (interests.Count == 0) interests = await ads.DefaultInterestsAsync();
                return interests.Count == 0 ? null : new(key, SetLabel(key), interests, []);
            case "ciepli":
                var (warm, error) = await ads.WarmAudienceAsync(ct);
                if (warm is null) { logger.LogInformation("Grupy odbiorców bez ciepłych: {Error}", error); return null; }
                var lookalike = await ads.LookalikeAsync(warm, ct);
                return new(key, lookalike is null ? "Ciepli odbiorcy" : SetLabel(key), [], lookalike is null ? [warm] : [warm, lookalike]);
            default:
                return new(key, SetLabel(key), [], []);
        }
    }

    /// <summary>Ciepli odbiorcy (gdy kampania ich chce) — grupa z zaangażowania i filmów, bez piksela.</summary>
    private async Task<(bool Ok, string? AudienceId, string? Error)> AudienceAsync(AdCampaign c, CancellationToken ct)
    {
        if (!c.Warm) return (true, null, null);
        var (id, error) = await ads.WarmAudienceAsync(ct);
        return id is null ? (false, null, error) : (true, id, null);
    }

    /// <summary>Meta z grafiką: post-nośnik (szkic, nie publikuje się sam) z grafiką i tekstem → reklama WSTRZYMANA.</summary>
    private async Task<(bool Ok, string Message, int? Id)> MetaImageAsync(AdCampaign c, CancellationToken ct)
    {
        if (c.ImageId is not int imageId) return (false, "Wybierz grafikę reklamy.", null);
        var bytes = await kit.BytesAsync(imageId);
        if (bytes is null) return (false, "Nie znaleziono grafiki w Bibliotece.", null);
        var postId = await ig.CreatePostAsync(InstagramPostKind.Image, Clip(c.Headline, 40), "reklama", "kampania");
        await ig.SavePostAsync(postId, Clip(c.Headline, 40), c.Body, InstagramPostKind.Image, "reklama", true);
        var (photoOk, photoMsg) = await ig.AddPhotoAsync(postId, bytes);
        if (!photoOk) return (false, photoMsg, null);
        var (audOk, audience, audError) = await AudienceAsync(c, ct);
        if (!audOk) return (false, audError!, null);
        var sets = await TestSetsAsync(c, ct);
        return await ads.CreateAsync(MetaForm(c, postId, null, audience, sets), ct);
    }

    /// <summary>
    /// Meta z filmem ze Studia: Meta pobiera film z podpisanego adresu /media/film/…, przetwarza go (do kilku minut),
    /// a reklama „ruch na stronę” powstaje z filmem, tekstem i przyciskiem — WSTRZYMANA. Post-nośnik to szkic rolki.
    /// </summary>
    private async Task<(bool Ok, string Message, int? Id)> MetaFilmAsync(AdCampaign c, CancellationToken ct)
    {
        if (c.FilmId is not int filmId) return (false, "Wybierz film ze Studia.", null);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var film = await db.StudioVideos.AsNoTracking().FirstOrDefaultAsync(v => v.Id == filmId, ct);
        if (film is null) return (false, "Nie ma już tego filmu w Studiu.", null);
        if (film.RenderedAt is null || film.Status is not (StudioVideoStatus.VideoReview or StudioVideoStatus.ReadyToPublish or StudioVideoStatus.Published))
            return (false, "Film nie jest jeszcze gotowy — zaakceptuj go w Studiu, potem utwórz kampanię.", null);
        var url = await films.PublicUrlAsync(film);
        var postId = await ig.CreatePostAsync(InstagramPostKind.Reel, Clip(c.Headline, 40), "reklama", "kampania");
        await ig.SavePostAsync(postId, Clip(c.Headline, 40), c.Body, InstagramPostKind.Reel, "reklama", true);
        var (videoOk, videoMsg) = await ig.AddVideoAsync(postId, url);
        if (!videoOk) return (false, videoMsg, null);
        var (audOk, audience, audError) = await AudienceAsync(c, ct);
        if (!audOk) return (false, audError!, null);
        var sets = await TestSetsAsync(c, ct);
        return await ads.CreateAsync(MetaForm(c, postId, url, audience, sets), ct);
    }

    /// <summary>Kampania, która nie powstała, wraca do szkicu — można ją poprawić i utworzyć ponownie.</summary>
    public async Task<bool> ReopenAsync(int id)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var c = await db.AdCampaigns.FirstOrDefaultAsync(x => x.Id == id);
        if (c is null || c.Status != AdCampaignStatus.Failed) return false;
        c.Status = AdCampaignStatus.Draft;
        c.Error = null;
        c.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return true;
    }

    /// <summary>Uruchomienie po potwierdzeniu pełnej kwoty — tylko w ramach limitu miesięcznego.</summary>
    public async Task<(bool Ok, string Message)> ActivateAsync(int id, bool confirmed, CancellationToken ct = default)
    {
        if (!confirmed) return (false, "Zaznacz, że akceptujesz maksymalną kwotę.");
        var c = await GetAsync(id);
        if (c?.PromotionId is not int pid) return (false, "Ta kampania nie ma reklamy Meta do uruchomienia — wgraj paczkę na platformach.");
        var room = await RoomAsync(id);
        if (Total(c) > room) return (false, $"Uruchomienie przekroczy limit miesięczny — zostało {Math.Max(0, room):0} zł.");
        var (ok, message) = await ads.ActivateAsync(pid, ct);
        if (!ok) return (false, message);
        await SetStatusAsync(id, AdCampaignStatus.Active);
        return (true, message);
    }

    public async Task<(bool Ok, string Message)> PauseAsync(int id, CancellationToken ct = default)
    {
        var c = await GetAsync(id);
        if (c is null) return (false, "Nie ma takiej kampanii.");
        if (c.PromotionId is int pid)
        {
            var (ok, message) = await ads.PauseAsync(pid, ct);
            if (!ok) return (false, message);
        }
        await SetStatusAsync(id, AdCampaignStatus.Paused);
        return (true, "Kampania wstrzymana. Paczki wgrane ręcznie wstrzymaj w panelach platform.");
    }

    /// <summary>Wstrzymanie albo wznowienie jednego zestawu testowego kampanii (wznowienie tylko, gdy kampania działa).</summary>
    public async Task<(bool Ok, string Message)> SetPausedAsync(int id, string key, bool paused, CancellationToken ct = default)
    {
        var c = await GetAsync(id);
        if (c?.PromotionId is not int pid) return (false, "Ta kampania nie ma reklamy Meta.");
        return await ads.SetPausedAsync(pid, key, paused, ct);
    }

    /// <summary>„Wstrzymaj wszystko”: każda działająca promocja Meta (także spoza kreatora).</summary>
    public async Task<(int Paused, List<string> Errors)> PauseAllAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var active = await db.AdPromotions.AsNoTracking().Where(p => p.Status == AdPromotionStatus.Active).Select(p => p.Id).ToListAsync(ct);
        var errors = new List<string>();
        var paused = 0;
        foreach (var pid in active)
        {
            var (ok, message) = await ads.PauseAsync(pid, ct);
            if (ok) paused++; else errors.Add(message);
        }
        await db.AdCampaigns.Where(c => c.Status == AdCampaignStatus.Active).ExecuteUpdateAsync(u => u.SetProperty(c => c.Status, AdCampaignStatus.Paused), ct);
        logger.LogInformation("Marketing: wstrzymano wszystkie reklamy ({Count}).", paused);
        return (paused, errors);
    }

    private async Task SetStatusAsync(int id, AdCampaignStatus status)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        await db.AdCampaigns.Where(c => c.Id == id).ExecuteUpdateAsync(u => u.SetProperty(c => c.Status, status).SetProperty(c => c.UpdatedAt, DateTime.UtcNow));
    }

    // ── Teksty od AI ─────────────────────────────────────────────────

    /// <summary>Trzy wersje tekstu. Bez AI (albo przy błędzie) — wersje z szablonu.</summary>
    public async Task<(List<Variant> Variants, string? Note)> VariantsAsync(AdCampaign c)
    {
        var fallback = (TemplateOf(c.Template) ?? Templates[0]).Variants.ToList();
        var goal = GoalOf(c.Goal);
        var lockState = await registration.GetAsync();
        var start = lockState.Closed && lockState.OpensAt is { } at ? $"Zapisy ruszają {RegistrationLockService.Friendly(at)}." : "Zapisy są otwarte.";
        var r = await ai.CompleteAsync("ads-copy", null,
            "Piszesz krótkie teksty reklam po polsku dla Hantly — aplikacji dla trenerów personalnych (grafik, rezerwacje klientów, przypomnienia, płatności online). " +
            "Bez wymyślonych liczb i obietnic wyników, bez wykrzykników i emotek, zwracaj się do trenera na „Ty” w formie neutralnej płciowo. " +
            "Zwróć dokładnie 3 linie w formacie: Nagłówek (do 40 znaków) | Tekst (do 150 znaków). Nic więcej.",
            $"Cel kampanii: {goal.Label}. {start} Pomysł: {(TemplateOf(c.Template)?.Text ?? c.Name)}. Odbiorcy: trenerzy personalni{(c.Cities.Length > 0 ? " w miastach: " + c.Cities : " w Polsce")}.",
            maxTokens: 300);
        if (r.Text is null) return (fallback, $"AI nie działa ({r.Error ?? "brak odpowiedzi"}) — teksty z szablonu.");
        var parsed = ParseVariants(r.Text);
        return parsed.Count == 0 ? (fallback, "AI zwróciło nieczytelną odpowiedź — teksty z szablonu.") : (parsed, null);
    }

    public static List<Variant> ParseVariants(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(l => l.TrimStart('-', '*', '•', ' ', '1', '2', '3', '.', ')'))
            .Select(l => l.Split('|', 2, StringSplitOptions.TrimEntries))
            .Where(p => p.Length == 2 && p[0].Length > 2 && p[1].Length > 5)
            .Select(p => new Variant(Clip(p[0].Trim('"', '„', '”'), 40), Clip(p[1].Trim('"', '„', '”'), 150)))
            .Take(3).ToList();

    // ── Paczka do ręcznego wgrania ───────────────────────────────────

    /// <summary>ZIP: dla każdej platformy bez API — teksty w limitach znaków, grafiki w rozmiarach i link śledzący.</summary>
    public async Task<(byte[]? Zip, string FileName, string? Error)> PackageAsync(int id)
    {
        var c = await GetAsync(id);
        if (c is null) return (null, "", "Nie ma takiej kampanii.");
        if (c.Status == AdCampaignStatus.Draft) return (null, "", "Najpierw utwórz kampanię (ostatni krok kreatora).");
        await using var db = await dbFactory.CreateDbContextAsync();
        var map = LinkMap(c);
        var codes = await db.TrackedLinks.AsNoTracking().Where(l => map.Values.Contains(l.Id)).ToDictionaryAsync(l => l.Id, l => l.Code);
        var image = c.Visual == "grafika" && c.ImageId is int iid ? await kit.BytesAsync(iid) : null;
        string? filmUrl = null;
        if (c.Visual == "film" && c.FilmId is int fid && await db.StudioVideos.AsNoTracking().FirstOrDefaultAsync(v => v.Id == fid) is { } film)
            filmUrl = await films.PublicUrlAsync(film);

        // Meta bez API (np. film albo błąd) też dostaje paczkę.
        var keys = PlatformKeys(c).Where(k => k != "meta" || c.PromotionId is null).ToList();
        if (keys.Count == 0) return (null, "", "Ta kampania idzie w całości przez API — paczka nie jest potrzebna.");

        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            var readme = new StringBuilder();
            readme.AppendLine($"Kampania: {c.Name}").AppendLine($"Cel: {GoalOf(c.Goal).Label}")
                .AppendLine($"Budżet: {c.DailyBudget:0} zł dziennie przez {c.Days} dni (najwyżej {Total(c):0} zł razem — ustaw to samo w panelu platformy).")
                .AppendLine($"Odbiorcy: {(c.Cities.Length > 0 ? c.Cities : "cała Polska")}, wiek {c.AgeMin}–{c.AgeMax}.")
                .AppendLine()
                .AppendLine("Każda platforma ma własny link śledzący — wklej go bez zmian, wtedy rejestracje policzą się w Portalu.")
                .AppendLine("Nie dodawaj pixela ani tagu konwersji — liczymy bez ciasteczek śledzących.")
                .AppendLine();
            foreach (var key in keys)
            {
                var p = PlatformOf(key)!;
                var url = map.TryGetValue(key, out var lid) && codes.TryGetValue(lid, out var code) ? links.Url(code) : links.Base + TargetOf(c);
                readme.AppendLine($"[{p.Label}] {p.Hint} Link: {url}");
                Add(zip, $"{key}/teksty.txt", Texts(c, key, url));
                if (image is not null)
                    foreach (var f in p.Formats)
                        Add(zip, $"{key}/grafika-{f.W}x{f.H}.jpg", InstagramGraphics.Framed(image, f.W, f.H));
                if (filmUrl is not null) Add(zip, $"{key}/film.txt", $"Film 9:16 do pobrania (MP4):\r\n{filmUrl}\r\n");
            }
            Add(zip, "CZYTAJ.txt", readme.ToString());
        }
        var slug = string.Concat(c.Name.ToLowerInvariant().Select(ch => char.IsAsciiLetterOrDigit(ch) ? ch : '-')).Trim('-');
        return (ms.ToArray(), $"kampania-{c.Id}-{(slug.Length > 40 ? slug[..40] : slug)}.zip", null);
    }

    private static void Add(ZipArchive zip, string path, string text) => Add(zip, path, new UTF8Encoding(true).GetBytes(text.Replace("\r\n", "\n").Replace("\n", "\r\n")));

    private static void Add(ZipArchive zip, string path, byte[] data)
    {
        var e = zip.CreateEntry(path, CompressionLevel.Optimal);
        using var s = e.Open();
        s.Write(data);
    }

    /// <summary>Teksty dla platformy w jej limitach znaków.</summary>
    public static string Texts(AdCampaign c, string platform, string url)
    {
        var sb = new StringBuilder();
        void Line(string label, string value) => sb.AppendLine(label).AppendLine(value).AppendLine();
        switch (platform)
        {
            case "google":
                Line("Nagłówki (do 30 znaków — wgraj wszystkie):", string.Join("\n", new[]
                {
                    Clip(c.Headline, 30), "Aplikacja dla trenerów", "Grafik i płatności trenera", "Klienci zapisują się sami", "Przypomnienia bez pisania"
                }.Distinct()));
                Line("Teksty reklamy (do 90 znaków):", string.Join("\n", Clip(c.Body, 90),
                    "Klienci sami wybierają wolne terminy. Przypomnienia i płatności dzieją się same."));
                Line("Słowa kluczowe (propozycja):", "aplikacja dla trenera personalnego\nprogram dla trenera personalnego\ngrafik trenera personalnego\naplikacja do umawiania treningów\nrezerwacje treningów online");
                break;
            case "tiktok":
                Line("Tekst reklamy (do 100 znaków):", Clip($"{c.Headline}. {c.Body}", 100));
                break;
            case "linkedin":
                Line("Tekst wprowadzający (do 150 znaków):", Clip(c.Body, 150));
                Line("Nagłówek (do 70 znaków):", Clip(c.Headline, 70));
                break;
            case "pinterest":
                Line("Tytuł (do 100 znaków):", Clip(c.Headline, 100));
                Line("Opis (do 500 znaków):", Clip(c.Body, 500));
                break;
            default:
                Line("Tekst główny:", c.Body);
                Line("Nagłówek (do 40 znaków):", Clip(c.Headline, 40));
                break;
        }
        Line("Link (nie zmieniaj — liczy rejestracje):", url);
        return sb.ToString();
    }

    // ── Przegląd ─────────────────────────────────────────────────────

    public sealed record Overview(decimal Spent, decimal Limit, int Waitlist, DateTime? OpensAt, bool RegistrationClosed,
        long Impressions, int Clicks, int WaitlistFromAds, int Accounts, int Paid, int Trainers, decimal? CostPerTrainer,
        int Paused, int Drafts, int Failed, int Active);

    public async Task<Overview> OverviewAsync()
    {
        var rows = await ListAsync();
        var spent = await ads.SpentThisMonthAsync();
        var limit = await LimitAsync();
        var lockState = await registration.GetAsync();
        await using var db = await dbFactory.CreateDbContextAsync();
        var waiting = await db.LaunchSignups.CountAsync(s => s.NotifiedAt == null);
        var s = rows.Select(r => r.Stats).ToList();
        var spend = s.Sum(x => x.Spend);
        var trainers = s.Sum(x => x.Trainers);
        return new Overview(spent, limit, waiting, lockState.Closed ? lockState.OpensAt : null, lockState.Closed,
            s.Sum(x => (long)x.Impressions), s.Sum(x => x.Clicks), s.Sum(x => x.Waitlist), s.Sum(x => x.Accounts), s.Sum(x => x.Paid),
            trainers, trainers > 0 && spend > 0 ? Math.Round(spend / trainers, 2) : null,
            rows.Count(r => r.Campaign.Status == AdCampaignStatus.Paused && r.Promotion is not null),
            rows.Count(r => r.Campaign.Status == AdCampaignStatus.Draft),
            rows.Count(r => r.Campaign.Status == AdCampaignStatus.Failed),
            rows.Count(r => r.Campaign.Status == AdCampaignStatus.Active));
    }
}
