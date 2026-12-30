using Microsoft.EntityFrameworkCore;
using PTScheduler.Portal.Data;
using PTScheduler.Portal.Entities;

namespace PTScheduler.Portal.Services;

/// <summary>
/// Lejek trenerów na Pulpicie: wejście na hantly.pl → (demo) → kreator → start → konto → zgłoszenie → uruchomienie →
/// aktywacja (3 klientów i pierwszy trening) → pierwsza płatność. Kroki do konta to dzienne
/// liczniki (bez danych osobowych), reszta wynika z dat zapisanych przy trenerach.
/// </summary>
public class FunnelService(IDbContextFactory<PortalDbContext> dbFactory, ILogger<FunnelService> logger)
{
    public static readonly IReadOnlyDictionary<string,string> Landing = new Dictionary<string,string>
    {
        ["hero"] = "Demo na początku strony", ["dock"] = "Demo z przycisku mobilnego", ["demo"] = "Pozostałe wejścia do demo",
        ["tour"] = "Dzień trenera", ["zoom"] = "Powiększenie ekranu", ["brand"] = "Personalizacja", ["exercise"] = "Mapa mięśni",
        ["price"] = "Cennik na ekranie", ["signup"] = "Przycisk zakładania konta lub powiadomienia", ["more"] = "Rozwinięta sekcja na telefonie",
        ["assistant"] = "Pytania do AI", ["income"] = "Wartość terminów", ["booking"] = "Symulacja zapisu", ["film"] = "Film z aplikacji (co najmniej połowa)",
        ["site"] = "Style strony trenera", ["group"] = "Próbny zapis na zajęcia"
    };

    public async Task<Dictionary<string,int>> LandingAsync(int days)
    {
        var since = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1-days);
        await using var db = await dbFactory.CreateDbContextAsync();
        var counts = await db.FunnelCounters.AsNoTracking().Where(c => c.Day >= since && c.Kind.StartsWith("lp_"))
            .GroupBy(c => c.Kind).Select(g => new { g.Key, N = g.Sum(c => c.Count) }).ToDictionaryAsync(x => x.Key, x => x.N);
        return Landing.ToDictionary(x => x.Value, x => counts.GetValueOrDefault("lp_" + x.Key));
    }

    public async Task TrackAsync(string kind)
    {
        try
        {
            var day = DateOnly.FromDateTime(DateTime.UtcNow);
            await using var db = await dbFactory.CreateDbContextAsync();
            var updated = await db.FunnelCounters.Where(c => c.Day == day && c.Kind == kind)
                .ExecuteUpdateAsync(u => u.SetProperty(c => c.Count, c => c.Count + 1));
            if (updated > 0) return;
            db.FunnelCounters.Add(new FunnelCounter { Day = day, Kind = kind, Count = 1 });
            try { await db.SaveChangesAsync(); }
            catch (DbUpdateException)
            {
                // Ktoś równolegle dodał wiersz na dziś — wystarczy zwiększyć licznik.
                await using var retry = await dbFactory.CreateDbContextAsync();
                await retry.FunnelCounters.Where(c => c.Day == day && c.Kind == kind)
                    .ExecuteUpdateAsync(u => u.SetProperty(c => c.Count, c => c.Count + 1));
            }
        }
        catch (Exception ex) { logger.LogDebug(ex, "Licznik lejka {Kind} nie zapisany.", kind); }
    }

    /// <param name="Optional">Krok obok głównej drogi (demo) — kto go pominie, nie „odpada”.</param>
    public sealed record Stage(string Key, string Label, string Hint, int Count, bool Optional = false);

    /// <summary>Poprzedni krok głównej drogi (demo pomijamy) — względem niego liczymy procent.</summary>
    public static Stage? Previous(IReadOnlyList<Stage> stages, int index) =>
        stages.Take(index).LastOrDefault(s => !s.Optional);

    /// <summary>Procent osób z poprzedniego kroku. Pusty, gdy nie ma z czego liczyć albo wychodzi ponad 100% (licznik młodszy niż dane).</summary>
    public static int? Rate(IReadOnlyList<Stage> stages, int index) =>
        Previous(stages, index) is { Count: > 0 } prev && stages[index].Count <= prev.Count
            ? (int)Math.Round(stages[index].Count * 100.0 / prev.Count) : null;

    /// <summary>
    /// Krok z największym spadkiem (od 3 osób w poprzednim kroku, spadek ponad 10%). Bez przejścia ze strony do kreatora:
    /// większość gości tylko ogląda, więc zasłaniałoby to kroki, które da się poprawić.
    /// </summary>
    public static Stage? WorstDrop(IReadOnlyList<Stage> stages) =>
        stages.Select((s, i) => (Stage: s, Prev: Previous(stages, i)))
            .Where(x => !x.Stage.Optional && x.Prev is { Count: >= 3, Key: not "visit" } && x.Stage.Count < x.Prev.Count * 0.9)
            .OrderBy(x => (double)x.Stage.Count / x.Prev!.Count).Select(x => x.Stage).FirstOrDefault();

    public async Task<List<Stage>> BuildAsync(int days)
    {
        var since = DateTime.UtcNow.Date.AddDays(-(days - 1));
        var sinceDay = DateOnly.FromDateTime(since);
        await using var db = await dbFactory.CreateDbContextAsync();
        var counters = await db.FunnelCounters.AsNoTracking().Where(c => c.Day >= sinceDay)
            .GroupBy(c => c.Kind).Select(g => new { g.Key, Count = g.Sum(c => c.Count) }).ToDictionaryAsync(x => x.Key, x => x.Count);
        int C(string k) => counters.GetValueOrDefault(k);

        // Zgłoszenia z kreatora (SetupMode „self”) — bez trenerów dodanych ręcznie w Panelu.
        var tenants = db.Tenants.AsNoTracking().Where(t => t.SetupMode == "self" && t.CreatedAt >= since);
        return
        [
            new("visit", "Weszli na hantly.pl", "z reklam, wyszukiwarki i linków", C(FunnelKinds.Visit)),
            new("demo", "Otworzyli demo", "krok dodatkowy, można go pominąć", C(FunnelKinds.Demo), Optional: true),
            new("view", "Otworzyli kreator", "wejścia na /register", C(FunnelKinds.View)),
            new("start", "Zaczęli budować", "wpisali nazwę i „Dalej”", C(FunnelKinds.Start)),
            new("account", "Doszli do konta", "ostatni krok kreatora", C(FunnelKinds.Account)),
            new("published", "Opublikowali", "zgłoszenie zapisane", await tenants.CountAsync()),
            new("launched", "Uruchomieni", "aplikacja działa", await tenants.CountAsync(t => t.ProvisionedAt != null)),
            new("active", "Aktywni", "3 klientów i pierwszy trening", await tenants.CountAsync(t => t.ActivatedAt != null)),
            new("paying", "Płacą", "pierwsza płatność za abonament", await tenants.CountAsync(t => t.FirstPaidAt != null))
        ];
    }
}
