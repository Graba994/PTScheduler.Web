namespace PTScheduler.Application.Site;

/// <summary>Zasady filmu w nagłówku: co przyjmujemy i do czego go zmniejszamy.</summary>
public static class HeroVideoRules
{
    public const int MaxSeconds = 15, LongSide = 1280;
    public const long MaxUploadBytes = 150L * 1024 * 1024;
    /// <summary>Bez ffmpeg film idzie na stronę bez zmian, więc musi być mały od razu.</summary>
    public const long MaxReadyBytes = 8L * 1024 * 1024;

    /// <summary>Format po pierwszych bajtach pliku (rozszerzeniu nie ufamy): „mov” dla MP4/MOV, „matroska” dla WebM/MKV.</summary>
    public static string? Format(ReadOnlySpan<byte> head)
    {
        if (head.Length < 12) return null;
        if (head[4..8].SequenceEqual("ftyp"u8)) return "mov";
        return head[0] == 0x1A && head[1] == 0x45 && head[2] == 0xDF && head[3] == 0xA3 ? "matroska" : null;
    }

    /// <summary>Tylko film wgrany w kreatorze — obcego adresu w nagłówku nie odtwarzamy.</summary>
    public static string? Local(string? url) =>
        url is not null && url.StartsWith("/branding/site/", StringComparison.Ordinal) && url.EndsWith(".mp4", StringComparison.Ordinal)
            && url.IndexOfAny(['\'', '"', '<', '>', '\\', ' ']) < 0 && !url.Contains("..") ? url : null;
}
