using System.Text.RegularExpressions;
using FluentAssertions;
using PTScheduler.Application.Branding;
using PTScheduler.Application.DTOs;
using PTScheduler.Infrastructure.Services.Photos;
using PTScheduler.Web.Components.Layout;
using PTScheduler.Web.Services;
using SkiaSharp;
using Xunit;

namespace PTScheduler.Tests;

/// <summary>Konfigurator startu: kolor marki (gotowy albo własny), ikony z logo, bramka startu i karta z postępem.</summary>
public class BrandStartTests
{
    private static string AppCss()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "PTScheduler.Web", "wwwroot", "app.css"))) dir = Path.GetDirectoryName(dir);
        return File.ReadAllText(Path.Combine(dir!, "PTScheduler.Web", "wwwroot", "app.css"));
    }

    [Fact]
    public void Presets_match_the_themes_in_app_css()
    {
        var css = AppCss();
        foreach (var p in BrandPalette.Presets)
        {
            var block = Regex.Match(css, $@"\[data-theme=""{p.Key}""\]\s*\{{(?<b>[^}}]*)\}}").Groups["b"].Value;
            block.Should().Contain($"--c-primary:        {p.Primary}", $"motyw {p.Key} w app.css");
            block.Should().Contain($"--c-primary-light:  {p.Light}", $"motyw {p.Key} w app.css");
        }
    }

    [Theory]
    [InlineData("#db2777", "#DB2777")]
    [InlineData("ocean-dark", "ocean")]
    [InlineData("indigo", "indigo")]
    [InlineData("nieznany", "ocean")]
    [InlineData("#12345", "ocean")]
    [InlineData(null, "ocean")]
    public void Normalize_keeps_presets_and_valid_hex(string? input, string expected) =>
        BrandPalette.Normalize(input).Should().Be(expected);

    [Fact]
    public void Custom_color_gets_shades_contrast_and_dark_variant()
    {
        BrandPalette.DataTheme("#DB2777").Should().Be("custom");
        BrandPalette.DataTheme("forest").Should().Be("forest");
        var css = BrandPalette.Css("#DB2777");
        css.Should().Contain("[data-theme=\"custom\"]").And.Contain("[data-theme=\"custom-dark\"]").And.Contain("--c-primary:#DB2777");
        BrandPalette.Css("forest").Should().BeEmpty();
        BrandPalette.Primary("#DB2777").Should().Be("#DB2777");
    }

    [Theory]
    [InlineData("#FACC15", "#16122A")] // żółty: ciemny tekst
    [InlineData("#1E3A8A", "#FFFFFF")] // granat: biały tekst
    public void Text_on_brand_color_has_better_contrast(string color, string expected) =>
        BrandPalette.OnColor(color).Should().Be(expected);

    [Fact]
    public void Very_dark_custom_color_is_lightened_for_dark_mode() =>
        BrandPalette.Luminance(BrandPalette.DarkPrimary("#111111")).Should().BeGreaterThan(BrandPalette.Luminance("#111111") * 3);

    [Fact]
    public void Medals_and_pdfs_use_the_custom_color() =>
        PTScheduler.Application.Medals.MedalArt.BrandColors("#0F766E").Primary.Should().Be("#0F766E");

    private static byte[] Png(SKColor color, int w = 300, int h = 120)
    {
        using var bmp = new SKBitmap(w, h);
        using (var c = new SKCanvas(bmp)) { c.Clear(SKColors.Transparent); using var paint = new SKPaint { Color = color }; c.DrawRect(20, 20, w - 40, h - 40, paint); }
        using var img = SKImage.FromBitmap(bmp);
        return img.Encode(SKEncodedImageFormat.Png, 100).ToArray();
    }

    [Fact]
    public void Logo_icon_is_exact_square_on_white_for_dark_logo()
    {
        using var icon = SKBitmap.Decode(PwaIconRenderer.RenderLogoIcon(Png(SKColors.Black), 512, "#DB2777", .14f));
        icon.Width.Should().Be(512);
        icon.Height.Should().Be(512);
        icon.GetPixel(4, 4).Should().Be(SKColors.White); // pełne tło — iOS nie podłoży czarnego
    }

    [Fact]
    public void Light_logo_gets_brand_background()
    {
        using var icon = SKBitmap.Decode(PwaIconRenderer.RenderLogoIcon(Png(SKColors.White), 192, "#DB2777", .14f));
        var corner = icon.GetPixel(3, 3);
        corner.Red.Should().Be(0xDB);
        corner.Blue.Should().Be(0x77);
    }

    [Fact]
    public void Favicon_from_logo_keeps_transparency()
    {
        using var fav = SKBitmap.Decode(PwaIconRenderer.RenderLogoIcon(Png(SKColors.Black), 64, "#DB2777", 0));
        fav.Width.Should().Be(64);
        fav.GetPixel(0, 0).Alpha.Should().Be(0);
    }

    [Fact]
    public void Start_gate_opens_only_new_unfinished_installs()
    {
        var none = new HashSet<string>();
        StartGate.Required(StartGate.Since.AddDays(1), none).Should().BeTrue();
        StartGate.Required(StartGate.Since.AddDays(-30), none).Should().BeFalse("starsze aplikacje nie są przekierowywane");
        StartGate.Required(null, none).Should().BeFalse();
        StartGate.Required(StartGate.Since.AddDays(1), new HashSet<string> { StartGate.Later }).Should().BeFalse();
        StartGate.Required(StartGate.Since.AddDays(1), new HashSet<string> { StartGate.Done }).Should().BeFalse();
    }

    [Fact]
    public void Steps_link_to_the_configurator_when_it_has_them()
    {
        new SetupStep("Ustaw godziny pracy", "", "/trainer/availability", "bi-clock", false, "hours").Link.Should().Be("/witaj?krok=hours");
        new SetupStep("Zaplanuj pierwszą wizytę", "", "/calendar?nowa=1", "bi-calendar-plus", false).Link.Should().Be("/calendar?nowa=1");
    }

    [Fact]
    public void Dark_start_template_follows_brand_color()
    {
        var t = SiteWidgets.ThemeOf(SiteWidgets.BrandDarkTheme);
        t.Key.Should().Be(SiteWidgets.BrandDarkTheme);
        t.Dark.Should().BeTrue();
        t.Accent.Should().BeEmpty("przyciski biorą kolor marki");
    }
}
