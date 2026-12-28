using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using PTScheduler.Portal.Data;
using PTScheduler.Portal.Services.Studio;

namespace PTScheduler.Portal.Services.Social;

/// <summary>
/// Nagłówek strony głównej pasujący do reklamy, z której ktoś przyszedł: kto kliknął film o zajęciach grupowych, widzi najpierw zajęcia
/// grupowe, a nie ogólne hasło. Wariant wynika z adresu (?dla=grupy) albo z linku śledzącego (?src=kod → kampania → jej szablon i film).
/// Bez cookie i bez zapisywania czegokolwiek o osobie.
/// </summary>
/// <param name="Accent">Druga część tytułu, wyróżniona kolorem.</param>
/// <param name="First">Sekcja przesunięta na górę (grupy | strona | przenosiny), null — kolejność bez zmian.</param>
/// <param name="Screens">Dwa ekrany w nagłówku.</param>
public sealed record LandingAngle(string Key, string Label, string Kicker, string Title, string Accent, string Lead, string? First, LandingAngle.Screen[] Screens)
{
    public sealed record Screen(string Role, string Image, string Alt);
}

public static class LandingAngles
{
    private static readonly LandingAngle.Screen Coach = new("Trener", "/img/lp/trener-dzis.jpg", "Pulpit trenera z podsumowaniem dnia i listą wizyt");
    private static readonly LandingAngle.Screen Client = new("Klient", "/img/lp/klient-start.webp", "Ekran klienta z najbliższym treningiem i pakietem");

    public static readonly LandingAngle[] All =
    [
        new("grupy", "Zajęcia grupowe", "Aplikacja na zajęcia grupowe", "Grupa zapisuje się sama.", "Ty prowadzisz zajęcia.",
            "Ustawiasz termin i liczbę miejsc, a klienci zapisują się w telefonie. Gdy ktoś się wypisze, miejsce dostaje pierwsza osoba z listy rezerwowej.",
            "grupy",
            [new("Trener", "/img/lp/zajecia-trener.webp", "Termin zajęć u trenera: 5 z 6 miejsc zajętych i lista osób"),
             new("Klient", "/img/lp/zajecia-klient.webp", "Zapisy na zajęcia w telefonie klientki")]),
        new("online", "Trenerzy online", "Aplikacja dla trenerów online", "Plan jest w\u00a0telefonie klienta.", "Ty widzisz, co zrobił.",
            "Układasz plan, a klient otwiera go w telefonie i odhacza serie. Bez plików PDF i bez pytania, który plan jest aktualny.",
            null,
            [new("Klient", "/img/lp/klient-trening.webp", "Plan treningowy w aplikacji klienta"),
             new("Klient", "/img/lp/klient-postepy.webp", "Postępy w aplikacji klienta")]),
        new("strona", "Strona trenera", "Strona i zapisy dla trenera", "Twoja strona z\u00a0zapisami.", "Gotowa w\u00a0jeden wieczór.",
            "Wybierasz jeden z 18 szablonów, dodajesz ofertę i zdjęcia. Nowa osoba sama umawia na niej pierwszą wizytę, a Ty widzisz ją w grafiku.",
            "strona",
            [new("Twoja strona", "/img/lp/strona-forma-tel.webp", "Przykładowa strona trenera na telefonie"), Coach]),
        new("odwolanie", "Odwołane treningi", "Aplikacja dla trenerów personalnych", "Klient odwołuje trening.", "Kto czekał, dostaje znać.",
            "Klienci zaznaczają, na jakie godziny czekają. Gdy termin się zwolni, dostają powiadomienie i rezerwują go sami.",
            null, [Coach, Client]),
        new("pakiet", "Pakiety i płatności", "Aplikacja dla trenerów personalnych", "„Ile mi zostało?”", "Klient widzi to sam.",
            "Pakiet odlicza się po każdym treningu, a klient sprawdza go w telefonie. Ty widzisz, komu się kończy i kto zalega z płatnością.",
            null, [new("Klient", "/img/lp/klient-pakiety.webp", "Pakiety w aplikacji klienta"), Coach]),
        new("excel", "Koniec z Excelem", "Zamiast Excela i zeszytu", "Zamknij arkusz.", "Grafik wypełniają klienci.",
            "Wklejasz listę klientów z arkusza, a każda osoba dostaje zaproszenie. Od tej pory klienci sami wybierają wolne godziny, a pakiety liczą się same.",
            "przenosiny", [Coach, Client])
    ];

    public static LandingAngle? Find(string? key) => key is null ? null : All.FirstOrDefault(a => a.Key == key.Trim().ToLowerInvariant());

    /// <summary>Wariant dla kampanii: najpierw film (najdokładniej mówi, co ktoś zobaczył), potem szablon kampanii.</summary>
    public static LandingAngle? Of(string? template, string? filmOrigin)
    {
        var spot = SpotCatalog.FromOrigin(filmOrigin)?.Spot.Key;
        return Find(spot == "grupowe" ? "grupy" : spot) ?? Find(template);
    }
}

public class LandingAngleService(IDbContextFactory<PortalDbContext> dbFactory, IMemoryCache cache, ILogger<LandingAngleService> logger)
{
    /// <summary>Wariant dla wejścia; null — zwykły nagłówek. Błąd bazy nigdy nie psuje strony głównej.</summary>
    public async Task<LandingAngle?> ForAsync(string? dla, string? src)
    {
        if (LandingAngles.Find(dla) is { } direct) return direct;
        var code = src?.Trim().ToLowerInvariant();
        if (!LinkService.ValidCode(code)) return null;
        if (cache.TryGetValue("lp-angle:" + code, out string? known)) return LandingAngles.Find(known);
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync();
            // Zmyślonych kodów nie zapamiętujemy — inaczej każdy mógłby zapełniać pamięć losowymi adresami.
            var linkId = await db.TrackedLinks.AsNoTracking().Where(l => l.Code == code).Select(l => (int?)l.Id).FirstOrDefaultAsync();
            if (linkId is null) return null;
            var angle = await OfLinkAsync(db, linkId.Value);
            cache.Set("lp-angle:" + code, angle?.Key, TimeSpan.FromMinutes(10));
            return angle;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Data.Common.DbException)
        {
            logger.LogWarning(ex, "Nagłówek pasujący do reklamy: nie udało się sprawdzić linku.");
            return null;
        }
    }

    private static async Task<LandingAngle?> OfLinkAsync(PortalDbContext db, int linkId)
    {
        var campaigns = await db.AdCampaigns.AsNoTracking().OrderByDescending(c => c.Id).Take(200).ToListAsync();
        var ids = campaigns.Where(c => c.PromotionId != null).Select(c => c.PromotionId!.Value).ToList();
        var promos = await db.AdPromotions.AsNoTracking().Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
        var campaign = campaigns.FirstOrDefault(c => CampaignService.LinkIds(c, c.PromotionId is int p ? promos.GetValueOrDefault(p) : null).Contains(linkId));
        if (campaign is null) return null;
        var origin = campaign is { Visual: "film", FilmId: int film } ? await db.StudioVideos.AsNoTracking().Where(v => v.Id == film).Select(v => v.Origin).FirstOrDefaultAsync() : null;
        return LandingAngles.Of(campaign.Template, origin);
    }
}
