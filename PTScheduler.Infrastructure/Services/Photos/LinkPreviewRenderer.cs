using System.Text;
using PTScheduler.Application.Site;
using SkiaSharp;

namespace PTScheduler.Infrastructure.Services.Photos;

/// <summary>
/// Obrazek 1200×630 do podglądu linku (WhatsApp, Messenger, Facebook, LinkedIn): hasło trenera, nazwa i kolory strony,
/// obok zdjęcie albo logo. Rysowany na serwerze, bo komunikatory nie uruchamiają strony — czytają tylko gotowy plik.
/// </summary>
public static class LinkPreviewRenderer
{
    public const int Width = 1200, Height = 630;
    private const int PanelX = 772, Left = 72, TextWidth = PanelX - Left - 56;

    // Lato przychodzi z biblioteką PDF i leży obok aplikacji. Obraz kontenera nie ma żadnych czcionek systemowych.
    private static readonly Lazy<(SKTypeface Black, SKTypeface Bold)?> Fonts = new(() =>
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "LatoFont");
        var black = Load(Path.Combine(dir, "Lato-Black.ttf"));
        var bold = Load(Path.Combine(dir, "Lato-Bold.ttf"));
        return black is null || bold is null ? null : (black, bold);

        static SKTypeface? Load(string path) => File.Exists(path) ? SKTypeface.FromFile(path) : null;
    });

    /// <summary>JPEG albo null, gdy nie ma czcionki lub grafika nie działa na tym serwerze.</summary>
    public static byte[]? Render(LinkPreviewArt art, byte[]? logo, byte[]? photo)
    {
        if (Fonts.Value is not { } fonts) return null;
        using var surface = SKSurface.Create(new SKImageInfo(Width, Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        if (surface is null) return null;
        var c = surface.Canvas;
        var bg = Color(art.Bg, "#ffffff");
        var ink = Color(art.Ink, "#0f172a");
        var accent = Color(art.Accent, "#0284c7");
        var onAccent = Luminance(accent) > .45 ? Color("#0b0f17", "#0b0f17") : SKColors.White;
        c.Clear(bg);

        using (var glow = new SKPaint { IsAntialias = true, IsDither = true })
        {
            glow.Shader = SKShader.CreateRadialGradient(new(PanelX - 120, -40), 620, [accent.WithAlpha(70), accent.WithAlpha(0)], null, SKShaderTileMode.Clamp);
            c.DrawRect(0, 0, Width, Height, glow);
        }

        using var logoBitmap = Decode(logo);
        using var photoBitmap = Decode(photo);
        DrawPanel(c, art, accent, onAccent, logoBitmap, photoBitmap, fonts.Black);

        // Nazwa studia u góry (z logo, gdy po prawej jest zdjęcie).
        float x = Left;
        const float top = 64;
        if (photoBitmap is not null && logoBitmap is not null)
        {
            var plate = SKRect.Create(x, top, 76, 76);
            DrawLogo(c, logoBitmap, plate, 18, 10);
            x += 96;
        }
        using (var font = new SKFont(fonts.Bold, 32))
        using (var paint = Fill(ink))
            c.DrawText(Fit(Printable(art.Company, fonts.Bold), font, PanelX - 40 - x), x, top + 49, font, paint);

        // Hasło: największy rozmiar, który mieści się między nazwą a przyciskiem.
        const float areaTop = 158, areaBottom = Height - 64 - 72 - 34;
        var room = areaBottom - areaTop - (art.Eyebrow is null ? 0 : 44);
        var headline = Printable(art.Headline, fonts.Black);
        var size = 78f;
        List<string> lines;
        while (true)
        {
            using var probe = new SKFont(fonts.Black, size);
            lines = Wrap(headline, probe, TextWidth);
            if (size <= 44 || (lines.Count * size * 1.08f <= room && lines.All(l => probe.MeasureText(l) <= TextWidth))) break;
            size -= 4;
        }
        lines = lines.Take(6).ToList();
        var lineHeight = size * 1.08f;
        var block = lines.Count * lineHeight + (art.Eyebrow is null ? 0 : 44);
        var y = Math.Max(areaTop, areaTop + (areaBottom - areaTop - block) / 2f);
        if (art.Eyebrow is { } eyebrow)
        {
            using var font = new SKFont(fonts.Bold, 25);
            using var paint = Fill(accent);
            c.DrawText(Fit(Printable(eyebrow, fonts.Bold).ToUpperInvariant(), font, TextWidth), Left, y + 25, font, paint);
            y += 44;
        }
        using (var font = new SKFont(fonts.Black, size))
        using (var paint = Fill(ink))
            foreach (var line in lines)
            {
                c.DrawText(line, Left, y + size * .84f, font, paint);
                y += lineHeight;
            }

        // Przycisk jak na stronie — od razu widać, że link prowadzi do zapisów.
        using (var font = new SKFont(fonts.Bold, 30))
        {
            var label = Fit(Printable(art.Button, fonts.Bold), font, TextWidth - 80);
            var pill = SKRect.Create(Left, Height - 64 - 72, font.MeasureText(label) + 72, 72);
            using var fill = Fill(accent);
            using var text = Fill(onAccent);
            c.DrawRoundRect(pill, 36, 36, fill);
            c.DrawText(label, pill.Left + 36, pill.MidY + 10.5f, font, text);
        }

        c.Flush();
        using var snapshot = surface.Snapshot();
        using var data = snapshot.Encode(SKEncodedImageFormat.Jpeg, 86);
        return data?.ToArray();
    }

    private static void DrawPanel(SKCanvas c, LinkPreviewArt art, SKColor accent, SKColor onAccent, SKBitmap? logo, SKBitmap? photo, SKTypeface black)
    {
        var panel = SKRect.Create(PanelX, 0, Width - PanelX, Height);
        if (photo is not null)
        {
            var scale = Math.Max(panel.Width / photo.Width, panel.Height / photo.Height);
            var w = panel.Width / scale;
            var h = panel.Height / scale;
            // Twarz zwykle jest w górnej części zdjęcia, więc przycinamy bardziej od dołu.
            var src = SKRect.Create((photo.Width - w) / 2f, (photo.Height - h) * .3f, w, h);
            using var image = SKImage.FromBitmap(photo);
            c.DrawImage(image, src, panel, new SKSamplingOptions(SKCubicResampler.Mitchell));
            return;
        }
        using (var paint = new SKPaint { IsAntialias = true, IsDither = true })
        {
            paint.Shader = SKShader.CreateLinearGradient(new(PanelX, 0), new(Width, Height), [accent, Mix(accent, Color("#0b0f17", "#0b0f17"), .38f)], null, SKShaderTileMode.Clamp);
            c.DrawRect(panel, paint);
        }
        using (var ring = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 3, Color = onAccent.WithAlpha(46) })
        {
            c.Save();
            c.ClipRect(panel);
            foreach (var r in new[] { 190f, 270f, 350f }) c.DrawCircle(panel.MidX, panel.MidY, r, ring);
            c.Restore();
        }
        if (logo is not null)
        {
            DrawLogo(c, logo, SKRect.Create(panel.MidX - 125, panel.MidY - 125, 250, 250), 48, 30);
            return;
        }
        var initials = string.Concat(Printable(art.Company, black).Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(p => char.IsLetterOrDigit(p[0])).Take(2).Select(p => char.ToUpperInvariant(p[0])));
        using var font = new SKFont(black, 150);
        using var text = Fill(onAccent);
        c.DrawText(initials, panel.MidX - font.MeasureText(initials) / 2, panel.MidY + 54, font, text);
    }

    /// <summary>Logo zawsze na płytce: białe znika na białym, ciemne na ciemnym motywie.</summary>
    private static void DrawLogo(SKCanvas c, SKBitmap logo, SKRect plate, float radius, float padding)
    {
        using (var fill = Fill(PwaIconRenderer.IsLight(logo) ? Color("#0b0f17", "#0b0f17") : SKColors.White))
            c.DrawRoundRect(plate, radius, radius, fill);
        var inner = plate.Width - 2 * padding;
        var scale = Math.Min(inner / logo.Width, inner / logo.Height);
        var w = logo.Width * scale;
        var h = logo.Height * scale;
        using var image = SKImage.FromBitmap(logo);
        c.Save();
        using var clip = new SKRoundRect(plate, radius);
        c.ClipRoundRect(clip, antialias: true);
        c.DrawImage(image, SKRect.Create(plate.MidX - w / 2, plate.MidY - h / 2, w, h), new SKSamplingOptions(SKCubicResampler.Mitchell));
        c.Restore();
    }

    private static List<string> Wrap(string text, SKFont font, float width)
    {
        var lines = new List<string>();
        var line = "";
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var next = line.Length == 0 ? word : line + " " + word;
            if (line.Length > 0 && font.MeasureText(next) > width) { lines.Add(line); line = word; }
            else line = next;
        }
        if (line.Length > 0) lines.Add(line);
        // Krótkie słowa („z”, „i”, „w”) nie zostają na końcu linii.
        for (var i = 0; i < lines.Count - 1; i++)
        {
            var cut = lines[i].LastIndexOf(' ');
            if (cut > 0 && lines[i].Length - cut <= 2 && char.IsLetter(lines[i][^1]) && font.MeasureText(lines[i][(cut + 1)..] + " " + lines[i + 1]) <= width)
            {
                lines[i + 1] = lines[i][(cut + 1)..] + " " + lines[i + 1];
                lines[i] = lines[i][..cut];
            }
        }
        return lines;
    }

    private static string Fit(string text, SKFont font, float width)
    {
        if (font.MeasureText(text) <= width) return text;
        while (text.Length > 1 && font.MeasureText(text + "…") > width) text = text[..^1];
        return text.TrimEnd() + "…";
    }

    /// <summary>Bez znaków, których czcionka nie ma (np. emotikony) — zamiast pustych kwadratów.</summary>
    private static string Printable(string text, SKTypeface face)
    {
        var sb = new StringBuilder();
        foreach (var rune in text.EnumerateRunes())
            if (Rune.IsWhiteSpace(rune)) sb.Append(' ');
            else if (face.GetGlyph(rune.Value) != 0) sb.Append(rune.ToString());
        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    private static SKBitmap? Decode(byte[]? input)
    {
        if (input is null || input.Length == 0) return null;
        using var stream = new SKMemoryStream(input);
        using var codec = SKCodec.Create(stream);
        if (codec is null || (long)codec.Info.Width * codec.Info.Height > 60_000_000) return null;
        var bitmap = SKBitmap.Decode(codec);
        if (bitmap is null || bitmap.Width == 0 || bitmap.Height == 0) { bitmap?.Dispose(); return null; }
        return bitmap;
    }

    private static SKPaint Fill(SKColor color) => new() { IsAntialias = true, Color = color };
    private static SKColor Color(string? hex, string fallback) => SKColor.TryParse(hex, out var color) ? color : SKColor.Parse(fallback);
    private static SKColor Mix(SKColor a, SKColor b, float t) => new((byte)(a.Red + (b.Red - a.Red) * t), (byte)(a.Green + (b.Green - a.Green) * t), (byte)(a.Blue + (b.Blue - a.Blue) * t));

    private static double Luminance(SKColor c)
    {
        static double L(byte v) { var s = v / 255.0; return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
        return 0.2126 * L(c.Red) + 0.7152 * L(c.Green) + 0.0722 * L(c.Blue);
    }
}
