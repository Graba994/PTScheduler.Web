using SkiaSharp;

namespace PTScheduler.Infrastructure.Services.Photos;

/// <summary>
/// Ikona aplikacji (PWA) w dokładnym, kwadratowym rozmiarze. Chrome sprawdza, czy ikona z manifestu
/// ma zadeklarowany rozmiar — ikona „udająca” 512×512 potrafi zablokować instalację jednym dotknięciem.
/// Obraz jest wpisywany w kwadrat (bez przycinania) na przezroczystym tle.
/// </summary>
public static class PwaIconRenderer
{
    /// <returns>PNG albo null, gdy plik nie jest obsługiwanym obrazem rastrowym (np. SVG).</returns>
    public static byte[]? RenderSquarePng(byte[] input, int size)
    {
        using var codec = SKCodec.Create(new SKMemoryStream(input));
        if (codec is null) return null;
        using var bitmap = SKBitmap.Decode(codec);
        if (bitmap is null || bitmap.Width == 0 || bitmap.Height == 0) return null;

        using var surface = SKSurface.Create(new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Premul));
        if (surface is null) return null;
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);

        var scale = Math.Min((float)size / bitmap.Width, (float)size / bitmap.Height);
        var w = bitmap.Width * scale;
        var h = bitmap.Height * scale;
        var dest = SKRect.Create((size - w) / 2f, (size - h) / 2f, w, h);
        using (var image = SKImage.FromBitmap(bitmap))
            canvas.DrawImage(image, dest, new SKSamplingOptions(SKCubicResampler.Mitchell));
        canvas.Flush();

        using var snapshot = surface.Snapshot();
        using var data = snapshot.Encode(SKEncodedImageFormat.Png, 100);
        return data?.ToArray();
    }

    /// <summary>
    /// Ikona z logo: logo wpisane w kwadrat z marginesem na pełnym tle (ikony na telefonie nie mogą być przezroczyste —
    /// iOS podkłada wtedy czarne tło). Jasne logo (np. białe na przezroczystym) dostaje tło w kolorze marki, reszta białe.
    /// </summary>
    /// <param name="padding">Margines z każdej strony jako ułamek boku (0 = bez marginesu i bez tła).</param>
    public static byte[]? RenderLogoIcon(byte[] input, int size, string brandHex, float padding)
    {
        using var codec = SKCodec.Create(new SKMemoryStream(input));
        if (codec is null) return null;
        using var bitmap = SKBitmap.Decode(codec);
        if (bitmap is null || bitmap.Width == 0 || bitmap.Height == 0) return null;

        using var surface = SKSurface.Create(new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Premul));
        if (surface is null) return null;
        var canvas = surface.Canvas;
        if (padding <= 0) canvas.Clear(SKColors.Transparent);
        else canvas.Clear(IsLight(bitmap) && SKColor.TryParse(brandHex, out var brand) ? brand : SKColors.White);

        var inner = size * (1 - 2 * padding);
        var scale = Math.Min(inner / bitmap.Width, inner / bitmap.Height);
        var w = bitmap.Width * scale;
        var h = bitmap.Height * scale;
        var dest = SKRect.Create((size - w) / 2f, (size - h) / 2f, w, h);
        using (var image = SKImage.FromBitmap(bitmap))
            canvas.DrawImage(image, dest, new SKSamplingOptions(SKCubicResampler.Mitchell));
        canvas.Flush();

        using var snapshot = surface.Snapshot();
        using var data = snapshot.Encode(SKEncodedImageFormat.Png, 100);
        return data?.ToArray();
    }

    /// <summary>Czy widoczne piksele logo są jasne (średnio) — wtedy na białym tle by zniknęło.</summary>
    internal static bool IsLight(SKBitmap bmp)
    {
        double sum = 0; var n = 0;
        var step = Math.Max(1, Math.Min(bmp.Width, bmp.Height) / 64);
        for (var y = 0; y < bmp.Height; y += step)
            for (var x = 0; x < bmp.Width; x += step)
            {
                var c = bmp.GetPixel(x, y);
                if (c.Alpha < 128) continue;
                sum += (0.2126 * c.Red + 0.7152 * c.Green + 0.0722 * c.Blue) / 255.0;
                n++;
            }
        return n > 0 && sum / n > 0.82;
    }
}
