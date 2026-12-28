namespace PTScheduler.Application.Interfaces;

/// <summary>Krótki film w nagłówku strony trenera: przycięty, bez dźwięku i zmniejszony na serwerze.</summary>
public interface ISiteVideoService
{
    /// <summary>Czy serwer potrafi przerobić dowolny film (ffmpeg). Bez niego przyjmujemy tylko gotowy, mały plik MP4.</summary>
    bool CanConvert { get; }
    long MaxUploadBytes { get; }
    /// <param name="progress">Wgrane bajty.</param>
    /// <exception cref="InvalidDataException">Pliku nie da się użyć — treść wyjątku jest dla trenera.</exception>
    Task<SiteVideoResult> SaveAsync(Stream upload, IProgress<long>? progress = null, CancellationToken ct = default);
}

/// <param name="PosterUrl">Kadr z filmu; null, gdy serwer nie umiał go wyciąć.</param>
public sealed record SiteVideoResult(string VideoUrl, string? PosterUrl, int Seconds, long Bytes);
