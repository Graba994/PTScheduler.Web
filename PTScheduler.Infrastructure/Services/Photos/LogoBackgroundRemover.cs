using SkiaSharp;

namespace PTScheduler.Infrastructure.Services.Photos;

/// <summary>
/// Usuwa jednolite tło z logo (np. białe tło z JPG albo PNG): wypełnienie od krawędzi obrazu po pikselach
/// w kolorze tła — środek logo w tym samym kolorze (np. biała litera otoczona kolorem) zostaje nietknięty.
/// Krawędzie są wygładzone, a z półprzezroczystych pikseli odejmujemy kolor tła (bez białej obwódki).
/// Działa tylko wtedy, gdy obramowanie obrazu jest jednolite — zdjęć i logo już przezroczystych nie ruszamy.
/// </summary>
public static class LogoBackgroundRemover
{
    /// <summary>Odległość koloru (RGB), poniżej której piksel uznajemy za tło; połowa — w pełni przezroczysty.</summary>
    private const double Tolerance = 46;
    private const int MaxSide = 1024;

    /// <returns>PNG bez tła albo null, gdy nie ma czego (lub nie da się bezpiecznie) usunąć.</returns>
    public static byte[]? TryRemove(byte[] input)
    {
        using var codec = SKCodec.Create(new SKMemoryStream(input));
        if (codec is null) return null;
        using var decoded = SKBitmap.Decode(codec);
        if (decoded is null || decoded.Width < 8 || decoded.Height < 8) return null;

        // Logo nie potrzebuje więcej niż 1024 px — mniej pracy i lżejszy plik.
        var scale = Math.Min(1.0, (double)MaxSide / Math.Max(decoded.Width, decoded.Height));
        var info = new SKImageInfo(Math.Max(1, (int)(decoded.Width * scale)), Math.Max(1, (int)(decoded.Height * scale)), SKColorType.Rgba8888, SKAlphaType.Unpremul);
        using var bmp = new SKBitmap(info);
        if (!decoded.ScalePixels(bmp, new SKSamplingOptions(SKCubicResampler.Mitchell))) return null;

        int w = bmp.Width, h = bmp.Height;
        var px = bmp.Pixels; // kopia, zapisujemy z powrotem na końcu

        // Obramowanie: już przezroczyste → nic nie robimy; tło = kolor rogów, które muszą być do siebie podobne.
        var border = new List<int>(2 * (w + h));
        for (var x = 0; x < w; x++) { border.Add(x); border.Add((h - 1) * w + x); }
        for (var y = 1; y < h - 1; y++) { border.Add(y * w); border.Add(y * w + w - 1); }
        if (border.Count(i => px[i].Alpha < 250) > border.Count / 10) return null;

        var corners = new[] { px[0], px[w - 1], px[(h - 1) * w], px[h * w - 1] };
        var bg = new SKColor((byte)corners.Average(c => c.Red), (byte)corners.Average(c => c.Green), (byte)corners.Average(c => c.Blue));
        if (corners.Any(c => Dist(c, bg) > Tolerance / 2)) return null;
        if (border.Count(i => Dist(px[i], bg) < Tolerance) < border.Count * 0.85) return null;

        // Wypełnienie od krawędzi.
        var seen = new bool[w * h];
        var queue = new Queue<int>();
        foreach (var i in border)
            if (!seen[i] && Dist(px[i], bg) < Tolerance) { seen[i] = true; queue.Enqueue(i); }
        var removed = 0;
        while (queue.Count > 0)
        {
            var i = queue.Dequeue();
            removed++;
            int x = i % w, y = i / w;
            void Visit(int n) { if (!seen[n] && Dist(px[n], bg) < Tolerance) { seen[n] = true; queue.Enqueue(n); } }
            if (x > 0) Visit(i - 1);
            if (x < w - 1) Visit(i + 1);
            if (y > 0) Visit(i - w);
            if (y < h - 1) Visit(i + w);
        }
        var total = w * h;
        if (removed < total * 0.01 || removed > total * 0.97) return null;

        for (var i = 0; i < total; i++)
        {
            if (!seen[i]) continue;
            var c = px[i];
            var d = Dist(c, bg);
            var a = d <= Tolerance / 2 ? 0 : (d - Tolerance / 2) / (Tolerance / 2); // 0..1 — miękka krawędź
            if (a <= 0) { px[i] = new SKColor(c.Red, c.Green, c.Blue, 0); continue; }
            // Kolor bez domieszki tła: c = a·f + (1−a)·bg  →  f = (c − (1−a)·bg) / a
            byte Un(byte cc, byte bb) => (byte)Math.Clamp((cc - (1 - a) * bb) / a, 0, 255);
            px[i] = new SKColor(Un(c.Red, bg.Red), Un(c.Green, bg.Green), Un(c.Blue, bg.Blue), (byte)Math.Round(a * c.Alpha));
        }
        bmp.Pixels = px;

        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        return data?.ToArray();
    }

    private static double Dist(SKColor a, SKColor b)
    {
        double dr = a.Red - b.Red, dg = a.Green - b.Green, db = a.Blue - b.Blue;
        return Math.Sqrt(dr * dr + dg * dg + db * db);
    }
}
