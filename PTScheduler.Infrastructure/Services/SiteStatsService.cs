using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PTScheduler.Application.Interfaces;
using PTScheduler.Application.Site;
using PTScheduler.Domain.Entities;
using PTScheduler.Infrastructure.Data;

namespace PTScheduler.Infrastructure.Services;

/// <summary>
/// Licznik strony trenera. Zdarzenia zbierają się w pamięci i co minutę trafiają do bazy jako dzienne sumy —
/// nigdzie nie powstaje wpis o pojedynczym wejściu.
/// </summary>
public sealed class SiteStatsService(IDbContextFactory<ApplicationDbContext> dbFactory, IAppClock clock, ILogger<SiteStatsService> logger) : ISiteStatsService
{
    public const int KeepDays = 760;
    private const int MaxPending = 1000, MaxKey = 60;

    private readonly Lock _gate = new();
    private readonly SemaphoreSlim _flush = new(1, 1);
    private Dictionary<(DateOnly Day, string Kind, string Key), int> _pending = [];

    public void Count(string kind, string key = "")
    {
        if (key.Length > MaxKey) key = key[..MaxKey];
        var at = (clock.Today, kind, key);
        lock (_gate)
        {
            if (_pending.Count >= MaxPending && !_pending.ContainsKey(at)) return;
            _pending[at] = _pending.GetValueOrDefault(at) + 1;
        }
    }

    public async Task FlushAsync()
    {
        await _flush.WaitAsync();
        Dictionary<(DateOnly Day, string Kind, string Key), int> batch;
        lock (_gate) { batch = _pending; _pending = []; }
        try
        {
            if (batch.Count == 0) return;
            await using var db = await dbFactory.CreateDbContextAsync();
            var days = batch.Keys.Select(k => k.Day).Distinct().ToList();
            var rows = (await db.SiteStats.Where(s => days.Contains(s.Day)).ToListAsync()).ToDictionary(s => (s.Day, s.Kind, s.Key));
            foreach (var (k, n) in batch)
            {
                if (rows.TryGetValue(k, out var row)) row.Count += n;
                else db.SiteStats.Add(new SiteStat { Day = k.Day, Kind = k.Kind, Key = k.Key, Count = n });
            }
            await db.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            // Baza chwilowo niedostępna: liczby wracają do kolejki i pójdą za minutę.
            logger.LogWarning(ex, "Licznik strony: zapis sum nie wyszedł, spróbujemy ponownie.");
            lock (_gate)
                foreach (var (k, n) in batch) _pending[k] = _pending.GetValueOrDefault(k) + n;
        }
        finally { _flush.Release(); }
    }

    public async Task<SiteStatsReport> GetReportAsync(int days)
    {
        days = Math.Clamp(days, 1, 366);
        await FlushAsync();
        var to = clock.Today;
        var from = to.AddDays(1 - days);
        var beforeFrom = from.AddDays(-days);

        await using var db = await dbFactory.CreateDbContextAsync();
        var since = await db.SiteStats.AsNoTracking().OrderBy(s => s.Day).Select(s => (DateOnly?)s.Day).FirstOrDefaultAsync();
        var rows = await db.SiteStats.AsNoTracking().Where(s => s.Day >= beforeFrom && s.Day <= to).ToListAsync();
        var now = rows.Where(r => r.Day >= from).ToList();

        var daily = Enumerable.Range(0, days).Select(i => from.AddDays(i)).Select(d =>
        {
            var t = Totals(now.Where(r => r.Day == d));
            return new SiteStatsDay(d, t.Visits, t.Results);
        }).ToList();
        var sources = now.Where(r => r.Kind == SiteStatKinds.Visit || IsResult(r.Kind)).GroupBy(r => r.Key)
            .Select(g => new SiteStatsSource(g.Key, g.Where(r => r.Kind == SiteStatKinds.Visit).Sum(r => r.Count), g.Where(r => IsResult(r.Kind)).Sum(r => r.Count)))
            .OrderByDescending(s => s.Visits).ThenByDescending(s => s.Results).ToList();
        var goals = now.Where(r => r.Kind == SiteStatKinds.Goal).GroupBy(r => r.Key)
            .Select(g => (Goal: g.Key, Count: g.Sum(r => r.Count))).OrderByDescending(g => g.Count).Take(6).ToList();

        // Porównanie tylko wtedy, gdy licznik działał przez cały poprzedni okres — inaczej „wzrost” byłby fałszywy.
        var before = since is { } first && first <= beforeFrom ? Totals(rows.Where(r => r.Day < from)) : null;
        return new(days, from, to, since, Totals(now), before, daily, sources, goals);
    }

    public async Task<int> CleanupAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var oldest = clock.Today.AddDays(-KeepDays);
        var old = await db.SiteStats.Where(s => s.Day < oldest).ToListAsync();
        if (old.Count == 0) return 0;
        db.SiteStats.RemoveRange(old);
        await db.SaveChangesAsync();
        return old.Count;
    }

    private static bool IsResult(string kind) => kind is SiteStatKinds.Booking or SiteStatKinds.ClassBooking or SiteStatKinds.Contact;

    private static SiteStatsTotals Totals(IEnumerable<SiteStat> rows)
    {
        var by = rows.GroupBy(r => r.Kind).ToDictionary(g => g.Key, g => g.Sum(r => r.Count));
        int N(string kind) => by.GetValueOrDefault(kind);
        return new(N(SiteStatKinds.Visit), N(SiteStatKinds.Phone), N(SiteStatKinds.Start), N(SiteStatKinds.Booking), N(SiteStatKinds.ClassBooking), N(SiteStatKinds.Contact));
    }
}
