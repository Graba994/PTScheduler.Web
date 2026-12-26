using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PTScheduler.Portal.Data;
using PTScheduler.Portal.Entities;

namespace PTScheduler.Portal.Services.Studio;

/// <summary>
/// Gotowe reklamy (spoty): krótkie filmy bez lektora, zmontowane w rytm muzyki, z prawdziwymi ekranami konta demo.
/// Treść i dźwięk są w paczce renderera (studio/src/spot/spots/*.json, studio/public/spots) — tutaj jest tylko opis:
/// dla kogo film jest, jaki tekst dać obok i których odbiorców Meta wybrać. Bez AI i bez kosztów poza renderem.
/// Zgodność kluczy i długości z plikami renderera pilnuje SpotsTests.
/// </summary>
public static class SpotCatalog
{
    /// <param name="Key">Nazwa pliku w studio/src/spot/spots.</param>
    /// <param name="Who">Do kogo mówi film.</param>
    /// <param name="Audience">Grupa odbiorców Meta (<see cref="Social.TrainerAudience"/>).</param>
    /// <param name="Tags">Najwyżej 5 — tyle przyjmuje Instagram w jednym poście.</param>
    public sealed record Spot(string Key, string Title, string Who, string Text, double Seconds, bool Main, string Audience, string Caption, string[] Tags);

    public const string Wide = "9x16", Feed = "4x5";
    private const string DemoLine = "Zobacz demo bez zakładania konta: hantly.pl";

    public static readonly Spot[] All =
    [
        new("glowny", "Najwięcej dźwigasz po treningu", "Trenerzy personalni", "Główny film sprzedażowy: wiadomości lądują Hantelkowi na głowie, a Hantly bierze je na siebie.", 24, true, "personalni",
            "Trening to najlżejsza część tej pracy. Najcięższe przychodzi po nim: „masz coś w środę?”, „ile mi zostało?”, „zapłacę później”.\n\nW Hantly klienci zapisują się sami, pakiet liczy się sam, a plan czeka w telefonie klienta.\n\n" + DemoLine,
            ["trenerpersonalny", "treningpersonalny", "trener", "instruktorfitness", "hantly"]),
        new("grupowe", "Najwięcej dźwigasz po zajęciach", "Instruktorzy zajęć grupowych (pilates, joga, cross)", "Zapisy na zajęcia, lista rezerwowa, która sama oddaje miejsce, i pakiety.", 22, true, "grupowi",
            "Ktoś się wypisuje, a miejsce od razu dostaje kolejna osoba z listy rezerwowej. Bez telefonów i bez kartki.\n\nZapisy na zajęcia, obecność i pakiety w jednej aplikacji.\n\n" + DemoLine,
            ["instruktorfitness", "zajeciagrupowe", "pilates", "trener", "hantly"]),
        new("online", "Najwięcej dźwigasz między treningami", "Trenerzy online", "Plan w telefonie klienta, wykonane serie i pakiety bez plików PDF.", 22, true, "online",
            "Klient otwiera plan w telefonie i odhacza serie. Ty widzisz, co jest zrobione — bez PDF-ów i zgadywania z wiadomości.\n\n" + DemoLine,
            ["treneronline", "trenerpersonalny", "plantreningowy", "treningonline", "hantly"]),
        new("odwolanie", "6:55. Klient odwołuje trening", "Trenerzy personalni", "Kto czekał na ten termin, dostaje powiadomienie z przyciskiem „Zarezerwuj”.", 8, false, "personalni",
            "Odwołany trening nie musi być pustą godziną. Klienci, którzy czekali na taki termin, dostają powiadomienie i rezerwują sami.\n\n" + DemoLine,
            ["trenerpersonalny", "treningpersonalny", "trener", "grafik", "hantly"]),
        new("pakiet", "To samo pytanie. Czwarty raz", "Trenerzy personalni", "„Ile mi zostało treningów?” — klient widzi stan pakietu w telefonie.", 8, false, "personalni",
            "„Ile mi zostało treningów?” — w Hantly pakiet liczy się sam, a klient widzi go w telefonie.\n\n" + DemoLine,
            ["trenerpersonalny", "treningpersonalny", "trener", "pakiettreningow", "hantly"]),
        new("grafik", "22:40. Nadal układasz grafik?", "Trenerzy personalni", "Klienci sami wybierają wolny termin.", 8, false, "personalni",
            "Ty ustawiasz godziny pracy, klienci wybierają wolny termin. Wieczór zostaje dla Ciebie.\n\n" + DemoLine,
            ["trenerpersonalny", "treningpersonalny", "trener", "instruktorfitness", "hantly"]),
    ];

    public static Spot? Find(string? key) => All.FirstOrDefault(s => s.Key == key);

    // Pochodzenie filmu (StudioVideo.Origin) mówi, który spot, w jakim formacie i z którym zakończeniem — renderer nie potrzebuje nic więcej.
    private const string Prefix = "spot:";
    /// <param name="Signup">Zakończenie „Załóż konto” zamiast „Zobacz demo” (gdy zapisy są otwarte).</param>
    public sealed record Ref(Spot Spot, string Aspect, bool Signup)
    {
        public string RendererKey => Signup ? $"{Spot.Key}-start" : Spot.Key;
    }

    public static string OriginOf(string key, string aspect, bool signup) => $"{Prefix}{key}:{(aspect == Feed ? Feed : Wide)}:{(signup ? "start" : "demo")}";

    public static Ref? FromOrigin(string? origin)
    {
        if (origin is null || !origin.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        var p = origin[Prefix.Length..].Split(':');
        return p.Length == 3 && Find(p[0]) is { } s ? new Ref(s, p[1] == Feed ? Feed : Wide, p[2] == "start") : null;
    }

    public static bool IsSpot(StudioVideo v) => FromOrigin(v.Origin) is not null;

    /// <summary>episode.json dla renderera (format „spot”).</summary>
    public static string EpisodeJson(StudioVideo v, Ref r) =>
        JsonSerializer.Serialize(new { id = v.Slug, format = "spot", spot = r.RendererKey, aspect = r.Aspect }, StudioRules.Json);

    public static string AspectLabel(string aspect) => aspect == Feed ? "4:5" : "9:16";
}

/// <summary>Zamawianie gotowych reklam: powstaje film w Studiu, który od razu idzie do renderu i wraca do akceptacji.</summary>
public class SpotVideos(IDbContextFactory<PortalDbContext> dbFactory, StudioJobs jobs)
{
    public async Task<(int VideoId, string? Error)> CreateAsync(string key, string aspect, bool signup)
    {
        if (SpotCatalog.Find(key) is not { } spot) return (0, "Nie ma takiej reklamy w katalogu.");
        var origin = SpotCatalog.OriginOf(key, aspect, signup);
        await using var db = await dbFactory.CreateDbContextAsync();
        // Ta sama wersja już jest w produkcji albo gotowa — nie renderujemy drugi raz tego samego.
        var same = await db.StudioVideos.AsNoTracking().Where(v => v.Origin == origin && v.Status != StudioVideoStatus.Rejected && v.Status != StudioVideoStatus.Failed)
            .OrderByDescending(v => v.Id).FirstOrDefaultAsync();
        if (same is not null) return (same.Id, null);
        var video = new StudioVideo
        {
            Slug = AdRules.NewSlug(DateTime.UtcNow), Manual = true, AllowSimilar = true, Origin = origin, Status = StudioVideoStatus.Rendering,
            Title = spot.Title, Description = signup ? spot.Caption.Replace("Zobacz demo bez zakładania konta: hantly.pl", "Zacznij za darmo: hantly.pl") : spot.Caption,
            TagsJson = JsonSerializer.Serialize(spot.Tags), Brief = $"Gotowa reklama: {spot.Who}",
        };
        db.StudioVideos.Add(video);
        await db.SaveChangesAsync();
        await jobs.EnqueueAsync("render", video.Id);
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
