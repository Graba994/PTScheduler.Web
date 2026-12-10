using Microsoft.EntityFrameworkCore;
using PTScheduler.Portal.Data;
using PTScheduler.Portal.Entities;

namespace PTScheduler.Portal.Services.Studio;

/// <summary>
/// Filmy zrobione na serwerze (gdy dom nie odpowiadał) wędrują do renderera w domu, kiedy wróci — serwer nie trzyma filmów.
/// Plik na serwerze znika dopiero, gdy dom potwierdzi pełny rozmiar. Wyłączane w Studiu → Renderer filmów.
/// </summary>
public class HomeVideoMover(IDbContextFactory<PortalDbContext> dbFactory, RendererClient renderer, StudioVideos videos, ILogger<HomeVideoMover> logger)
{
    public sealed record Summary(int AtHome, int OnServer, long ServerBytes);

    public async Task<Summary> SummaryAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var list = await db.StudioVideos.AsNoTracking().Where(v => v.RenderedAt != null).ToListAsync();
        var onServer = list.Where(v => File.Exists(videos.VideoFile(v))).ToList();
        return new(list.Count(videos.AtHome), onServer.Count, onServer.Sum(v => new FileInfo(videos.VideoFile(v)).Length));
    }

    /// <summary>Przenosi filmy z serwera do domu. Zwraca liczbę przeniesionych.</summary>
    public async Task<int> MoveAsync(CancellationToken ct)
    {
        var home = await renderer.HomeAsync();
        if (!home.Configured || !home.KeepVideosHome) return 0;
        if (await renderer.HomeHealthAsync(home, fresh: true, ct) is null) return 0;
        var target = new RendererClient.Target(home.Url, home.Token, true);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        // Filmy, przy których coś się dzieje (głos, render, kontrola), poczekają do następnego przebiegu.
        var busy = await db.StudioJobs.Where(j => j.VideoId != null && (j.Status == StudioJobStatus.Pending || j.Status == StudioJobStatus.Running))
            .Select(j => j.VideoId!.Value).ToListAsync(ct);
        var candidates = await db.StudioVideos.AsNoTracking()
            .Where(v => v.RenderedAt != null && v.VideoHost != StudioVideo.HostHome && !busy.Contains(v.Id)).ToListAsync(ct);

        var moved = 0;
        foreach (var v in candidates)
        {
            var path = videos.VideoFile(v);
            if (!File.Exists(path)) continue;
            var size = new FileInfo(path).Length;
            try
            {
                await renderer.PutFileAsync(target, $"episodes/{v.Slug}/video.mp4", path, ct);
                var remote = (await renderer.ListAsync(target, $"episodes/{v.Slug}", ct)).FirstOrDefault(f => f.Name == "video.mp4");
                if (remote?.Size != size)
                {
                    logger.LogWarning("Studio: film {Slug} w domu ma inny rozmiar ({Remote} zamiast {Local}) — zostaje na serwerze.", v.Slug, remote?.Size, size);
                    continue;
                }
            }
            catch (RendererException ex)
            {
                logger.LogInformation("Studio: przenoszenie filmów do domu przerwane: {Message}", ex.Message);
                break;
            }
            // Render mógł w międzyczasie zrobić nową wersję — wtedy nic nie ruszamy.
            await using var save = await dbFactory.CreateDbContextAsync(ct);
            var e = await save.StudioVideos.FirstOrDefaultAsync(x => x.Id == v.Id, ct);
            if (e is null || e.RenderedAt != v.RenderedAt || e.VideoHost == StudioVideo.HostHome) continue;
            e.VideoHost = StudioVideo.HostHome;
            await save.SaveChangesAsync(ct);
            File.Delete(path);
            moved++;
        }
        if (moved > 0) logger.LogInformation("Studio: {Count} filmów przeniesionych z serwera do domu.", moved);
        return moved;
    }
}

/// <summary>Co 10 minut: filmy z serwera do domu (gdy dom odpowiada i przenoszenie jest włączone).</summary>
public class HomeVideoMoverBackgroundService(IServiceScopeFactory scopes, ILogger<HomeVideoMoverBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        try { await Task.Delay(TimeSpan.FromMinutes(2), ct); } catch (OperationCanceledException) { return; }
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<HomeVideoMover>().MoveAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex) { logger.LogWarning(ex, "Studio: przenoszenie filmów do domu nie powiodło się."); }
            try { await Task.Delay(TimeSpan.FromMinutes(10), ct); } catch (OperationCanceledException) { return; }
        }
    }
}
