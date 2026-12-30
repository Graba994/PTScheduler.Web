using Microsoft.EntityFrameworkCore;
using PTScheduler.Portal.Data;
using PTScheduler.Portal.Entities;
using K = PTScheduler.Portal.Services.SiteSettingsService.Keys;

namespace PTScheduler.Portal.Services.Studio;

/// <summary>
/// Przegląd podobnych filmów: pary reklam, które mówią to samo (tytuł, hak, tekst lektora, układ ujęć), z propozycją,
/// który usunąć. Nigdy nie proponuje usunięcia opublikowanego ani tego, nad którym właśnie pracuje kolejka.
/// „Zostaw oba” zapamiętuje parę, żeby nie wracała. Seria „Cześć, jestem Hantly” i filmy „Pozwól na podobny” są pominięte.
/// </summary>
public class StudioSimilar(IDbContextFactory<PortalDbContext> dbFactory, SiteSettingsService settings, StudioVideos videos)
{
    public sealed record Film(int Id, string Title, StudioVideoStatus Status, DateTime CreatedAt);

    /// <summary>Para podobnych filmów; <paramref name="DeleteId"/> — propozycja do usunięcia (null — oba zostają, np. oba opublikowane).</summary>
    public sealed record Pair(Film A, Film B, double Score, int? DeleteId)
    {
        public string Key => PairKey(A.Id, B.Id);
        public Film? ToDelete => DeleteId == A.Id ? A : DeleteId == B.Id ? B : null;
        public Film? ToKeep => DeleteId == A.Id ? B : DeleteId == B.Id ? A : null;
    }

    public const int MaxPairs = 20;

    public static string PairKey(int a, int b) => a < b ? $"{a}-{b}" : $"{b}-{a}";

    /// <summary>Jak daleko film zaszedł — zostaje ten dalej (opublikowany, gotowy, z wideo), przy remisie starszy.</summary>
    public static int Rank(StudioVideoStatus s) => s switch
    {
        StudioVideoStatus.Published => 6,
        StudioVideoStatus.ReadyToPublish => 5,
        StudioVideoStatus.VideoReview => 4,
        StudioVideoStatus.Voicing or StudioVideoStatus.Rendering => 3,
        StudioVideoStatus.ScriptReview => 2,
        StudioVideoStatus.Writing => 1,
        _ => 0, // Failed
    };

    /// <summary>Można zaproponować usunięcie: nie opublikowany i nie w trakcie pracy kolejki.</summary>
    public static bool Deletable(StudioVideoStatus s) =>
        s is not (StudioVideoStatus.Published or StudioVideoStatus.Writing or StudioVideoStatus.Voicing or StudioVideoStatus.Rendering);

    /// <summary>Który z pary usunąć: ten mniej zaawansowany, przy remisie nowszy; null — żadnego nie można.</summary>
    public static int? Suggest(Film a, Film b)
    {
        var (_, drop) = Rank(a.Status) != Rank(b.Status)
            ? Rank(a.Status) > Rank(b.Status) ? (a, b) : (b, a)
            : a.CreatedAt <= b.CreatedAt ? (a, b) : (b, a);
        return Deletable(drop.Status) ? drop.Id : null;
    }

    /// <summary>Wszystkie pary powyżej progu, najbardziej podobne pierwsze (bez par „Zostaw oba”).</summary>
    public static List<Pair> Find(IReadOnlyList<(Film Film, AdRules.FilmSummary Summary)> films, IReadOnlySet<string> ignored, double threshold = AdRules.SimilarThreshold)
    {
        var pairs = new List<Pair>();
        for (var i = 0; i < films.Count; i++)
            for (var j = i + 1; j < films.Count; j++)
            {
                var (a, b) = (films[i], films[j]);
                if (ignored.Contains(PairKey(a.Film.Id, b.Film.Id))) continue;
                var score = AdRules.Similarity(a.Summary, b.Summary);
                if (score >= threshold) pairs.Add(new Pair(a.Film, b.Film, score, Suggest(a.Film, b.Film)));
            }
        return pairs.OrderByDescending(p => p.Score).ThenBy(p => p.A.Id).Take(MaxPairs).ToList();
    }

    public async Task<List<Pair>> PairsAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var list = await db.StudioVideos.AsNoTracking().Include(v => v.Scenes)
            .Where(v => v.TipKey == null && !v.AllowSimilar && v.Status != StudioVideoStatus.Rejected && v.Scenes.Any())
            .OrderByDescending(v => v.CreatedAt).Take(120).ToListAsync(ct);
        // Brief pomijamy: briefy agenta mają wspólny wstęp fazy i zawyżałyby podobieństwo. Seria „Cześć, jestem Hantly” celowo się powtarza.
        var films = list.Where(v => !AdStory.IsIntro(v.Brief)).Select(v => (
            new Film(v.Id, string.IsNullOrWhiteSpace(v.Title) ? $"Film #{v.Id}" : v.Title, v.Status, v.CreatedAt),
            AdRules.Summary(v.Id, v.Title, "", v.Scenes.OrderBy(s => s.Order).Select(s => (s.Text, s.StoryJson))))).ToList();
        return Find(films, await IgnoredAsync());
    }

    public async Task<HashSet<string>> IgnoredAsync() =>
        ((await settings.GetAsync(K.StudioSimilarIgnored)) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet();

    /// <summary>„Zostaw oba” — para nie wraca w przeglądzie.</summary>
    public async Task KeepBothAsync(int a, int b)
    {
        var set = await IgnoredAsync();
        set.Add(PairKey(a, b));
        await settings.SetAsync(K.StudioSimilarIgnored, string.Join(',', set.TakeLast(500)));
    }

    /// <summary>Usuwa film z pary (z plikami); odmawia opublikowanego i pracującego.</summary>
    public async Task<string?> DeleteAsync(int id)
    {
        var v = await videos.GetAsync(id);
        if (v is null) return "Tego filmu już nie ma.";
        if (!Deletable(v.Status)) return v.Status == StudioVideoStatus.Published ? "Opublikowanego filmu nie usuwam stąd." : "Film jest w trakcie pracy — usuń go po zakończeniu.";
        await videos.DeleteAsync(id);
        return null;
    }
}
