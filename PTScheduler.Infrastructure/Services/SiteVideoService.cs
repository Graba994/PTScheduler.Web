using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Logging;
using PTScheduler.Application.DTOs;
using PTScheduler.Application.Interfaces;
using PTScheduler.Application.Site;

namespace PTScheduler.Infrastructure.Services;

/// <summary>
/// Film do nagłówka strony. Trener wgrywa to, co nagrał telefonem (często 50–100 MB, HDR, z dźwiękiem), a na stronę
/// trafia kilkanaście sekund bez dźwięku, ok. 1–3 MB, i kadr na czas wczytywania.
/// </summary>
public sealed class SiteVideoService(IWebRootPathProvider webRoot, ISiteContentService content, ILogger<SiteVideoService> logger) : ISiteVideoService
{
    // Przeróbka obciąża procesor, więc jedna naraz na całą aplikację.
    private static readonly SemaphoreSlim OneAtATime = new(1, 1);
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(120);
    private static readonly string? Ffmpeg = Find("ffmpeg"), Ffprobe = Find("ffprobe");

    public bool CanConvert => Ffmpeg is not null && Ffprobe is not null;
    public long MaxUploadBytes => CanConvert ? HeroVideoRules.MaxUploadBytes : HeroVideoRules.MaxReadyBytes;

    private string Dir => Path.Combine(webRoot.WebRootPath, "branding", "site");

    public async Task<SiteVideoResult> SaveAsync(Stream upload, IProgress<long>? progress = null, CancellationToken ct = default)
    {
        if (!await OneAtATime.WaitAsync(TimeSpan.FromSeconds(1), ct))
            throw new InvalidDataException("Inny film właśnie się przygotowuje. Spróbuj za chwilę.");
        var work = Directory.CreateTempSubdirectory("film-");
        try
        {
            var source = Path.Combine(work.FullName, "source");
            await CopyAsync(upload, source, progress, ct);
            var head = new byte[12];
            await using (var f = File.OpenRead(source)) await f.ReadAtLeastAsync(head, 12, throwOnEndOfStream: false, ct);
            var format = HeroVideoRules.Format(head)
                ?? throw new InvalidDataException("To nie jest film, który umiemy odczytać. Wgraj MP4, MOV albo WebM.");

            var result = CanConvert ? await ConvertAsync(source, format, work.FullName, ct) : await TakeReadyAsync(source, format, ct);
            await RemoveOrphansAsync();
            return result;
        }
        finally
        {
            OneAtATime.Release();
            try { work.Delete(recursive: true); }
            catch (IOException ex) { logger.LogWarning(ex, "Nie udało się posprzątać po filmie."); }
        }
    }

    private async Task CopyAsync(Stream upload, string path, IProgress<long>? progress, CancellationToken ct)
    {
        await using var file = File.Create(path);
        var buffer = new byte[256 * 1024];
        long total = 0;
        for (int n; (n = await upload.ReadAsync(buffer, ct)) > 0;)
        {
            total += n;
            if (total > MaxUploadBytes) throw new InvalidDataException($"Plik jest za duży (maks. {MaxUploadBytes / 1024 / 1024} MB).");
            await file.WriteAsync(buffer.AsMemory(0, n), ct);
            progress?.Report(total);
        }
    }

    private async Task<SiteVideoResult> ConvertAsync(string source, string format, string work, CancellationToken ct)
    {
        // Format podajemy sami (z nagłówka pliku) i dopuszczamy tylko pliki — podrobiona „playlista” nie sięgnie do niczego innego.
        string[] input = ["-protocol_whitelist", "file", "-f", format, "-i", source];
        var (probeOk, probe) = await RunAsync(Ffprobe!, ["-v", "error", "-select_streams", "v:0",
            "-show_entries", "stream=color_transfer:format=duration", "-of", "default=noprint_wrappers=1", .. input], ct);
        if (!probeOk) throw new InvalidDataException("Nie udało się odczytać tego filmu. Wgraj MP4, MOV albo WebM.");
        var hdr = probe.Contains("arib-std-b67") || probe.Contains("smpte2084");
        var length = probe.Split('\n').FirstOrDefault(l => l.StartsWith("duration="))?[9..].Trim();
        var seconds = double.TryParse(length, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? Math.Min(d, HeroVideoRules.MaxSeconds) : 0;

        var output = Path.Combine(work, "out.mp4");
        var size = $"scale='min({HeroVideoRules.LongSide},iw)':'min({HeroVideoRules.LongSide},ih)':force_original_aspect_ratio=decrease:force_divisible_by=2,fps=30";
        // Filmy HDR z iPhone'a bez tego są na stronie szare i wyprane.
        const string toneMap = ",zscale=t=linear:npl=100,format=gbrpf32le,zscale=p=bt709,tonemap=tonemap=hable:desat=0,zscale=t=bt709:m=bt709:r=tv";
        var ok = hdr && await EncodeAsync(size + toneMap);
        if (!ok) ok = await EncodeAsync(size);
        if (!ok) throw new InvalidDataException("Nie udało się przygotować filmu. Spróbuj z innym plikiem.");

        var id = Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(Dir);
        string? poster = null;
        var frame = Path.Combine(work, "frame.png");
        var at = Math.Min(0.4, seconds / 2).ToString("0.##", CultureInfo.InvariantCulture);
        if ((await RunAsync(Ffmpeg!, ["-nostdin", "-v", "error", "-ss", at, "-i", output, "-frames:v", "1", "-update", "1", "-y", frame], ct)).Ok && File.Exists(frame))
        {
            var image = Photos.PhotoCompressor.Compress(await File.ReadAllBytesAsync(frame, ct), 1280, 80);
            poster = $"/branding/site/{id}.webp";
            await File.WriteAllBytesAsync(Path.Combine(Dir, id + ".webp"), image.Data, ct);
        }
        File.Copy(output, Path.Combine(Dir, id + ".mp4"), overwrite: true);
        return new($"/branding/site/{id}.mp4", poster, (int)Math.Round(seconds), new FileInfo(output).Length);

        async Task<bool> EncodeAsync(string filter)
        {
            var (encoded, log) = await RunAsync(Ffmpeg!, ["-nostdin", "-v", "error", .. input, "-t", HeroVideoRules.MaxSeconds.ToString(),
                "-map", "0:v:0", "-an", "-sn", "-dn", "-map_metadata", "-1", "-map_chapters", "-1", "-vf", filter + ",format=yuv420p",
                "-c:v", "libx264", "-profile:v", "high", "-preset", "veryfast", "-crf", "26", "-maxrate", "2000k", "-bufsize", "4000k",
                "-color_primaries", "bt709", "-color_trc", "bt709", "-colorspace", "bt709",
                "-movflags", "+faststart", "-threads", "2", "-y", output], ct);
            if (!encoded) logger.LogWarning("Film do nagłówka: przeróbka nie wyszła. {Log}", log);
            return encoded && new FileInfo(output) is { Exists: true, Length: > 1000 };
        }
    }

    /// <summary>Serwer bez ffmpeg: bierzemy plik bez zmian, o ile odtworzy go każda przeglądarka.</summary>
    private async Task<SiteVideoResult> TakeReadyAsync(string source, string format, CancellationToken ct)
    {
        var bytes = await File.ReadAllBytesAsync(source, ct);
        if (format != "mov" || bytes.AsSpan().IndexOf("avc1"u8) < 0)
            throw new InvalidDataException("Ten serwer przyjmuje tylko gotowe pliki MP4 (H.264) do 8 MB. Zapisz film w tym formacie i wgraj ponownie.");
        var name = Guid.NewGuid().ToString("N") + ".mp4";
        Directory.CreateDirectory(Dir);
        await File.WriteAllBytesAsync(Path.Combine(Dir, name), bytes, ct);
        return new($"/branding/site/{name}", null, 0, bytes.Length);
    }

    /// <summary>Filmy, których nie ma ani na stronie, ani w szkicu — po dobie, żeby zdążyć cofnąć zmianę.</summary>
    private async Task RemoveOrphansAsync()
    {
        try
        {
            var used = new[] { await content.GetAsync(), await content.GetDraftAsync() }
                .SelectMany(c => c.Blocks).Select(b => Path.GetFileName(b.VideoUrl)).Where(n => !string.IsNullOrEmpty(n)).ToHashSet();
            foreach (var file in new DirectoryInfo(Dir).EnumerateFiles("*.mp4"))
            {
                if (used.Contains(file.Name) || file.LastWriteTimeUtc > DateTime.UtcNow.AddDays(-1)) continue;
                file.Delete();
                File.Delete(Path.ChangeExtension(file.FullName, ".webp"));
            }
        }
        catch (Exception ex) { logger.LogWarning(ex, "Nie udało się usunąć nieużywanych filmów."); }
    }

    private async Task<(bool Ok, string Output)> RunAsync(string tool, IEnumerable<string> args, CancellationToken ct)
    {
        using var process = new Process { StartInfo = new(tool) { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false } };
        foreach (var a in args) process.StartInfo.ArgumentList.Add(a);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Timeout);
        process.Start();
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(limit.Token);
            var error = process.StandardError.ReadToEndAsync(limit.Token);
            await process.WaitForExitAsync(limit.Token);
            var text = await output + await error;
            return (process.ExitCode == 0, text.Length > 4000 ? text[^4000..] : text);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            if (ct.IsCancellationRequested) throw;
            throw new InvalidDataException("Przygotowanie filmu trwało za długo. Wgraj krótszy fragment (do 15 sekund).");
        }
    }

    private static string? Find(string tool) =>
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator).Append("/usr/bin")
            .Where(d => d.Length > 0).Select(d => Path.Combine(d, tool)).FirstOrDefault(File.Exists);
}
