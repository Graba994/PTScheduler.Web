using System.Xml.Linq;
using FluentAssertions;
using PTScheduler.Portal.Services;
using Xunit;

namespace PTScheduler.Tests;

public class BrandArtTests
{
    private static readonly string Root = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "PTScheduler.Portal", "wwwroot", "brand");
    private static BrandArt.LogoFiles Logos() =>
        new(File.ReadAllText(Path.Combine(Root, "hantly-logo.svg")), File.ReadAllText(Path.Combine(Root, "hantly-logo-dark.svg")));

    /// <summary>Podglądy do obejrzenia przy pracy nad grafikami: ustaw BRAND_PREVIEW_DIR.</summary>
    private static void Dump(string name, byte[] data)
    {
        if (Environment.GetEnvironmentVariable("BRAND_PREVIEW_DIR") is { Length: > 0 } dir) File.WriteAllBytes(Path.Combine(dir, name), data);
    }

    [Fact]
    public void Every_mascot_with_every_accessory_is_valid_svg_and_renders()
    {
        foreach (var mood in MascotArt.Moods)
            foreach (var acc in BrandArt.Accessories)
            {
                var svg = BrandArt.MascotSvg(mood.Key, acc.Key);
                XDocument.Parse(svg);
                if (mood.Key == "hello") Dump($"m-{acc.Key}.png", BrandArt.MascotPng(mood.Key, acc.Key, 512).Data);
            }
        var big = BrandArt.MascotPng("celebrate", "santa", 2048);
        big.W.Should().Be(2048);
        big.H.Should().Be(2048);
        big.ContentType.Should().Be("image/png");
    }

    [Fact]
    public void Logo_gets_a_hat_but_wordmark_stays_clean()
    {
        var logo = File.ReadAllText(Path.Combine(Root, "hantly-logo.svg"));
        var withHat = BrandArt.LogoSvg("hantly-logo", logo, "santa");
        XDocument.Parse(withHat);
        withHat.Should().Contain("acs").And.Contain("viewBox=\"-8 -16 228 88\"");
        var word = File.ReadAllText(Path.Combine(Root, "hantly-wordmark.svg"));
        BrandArt.LogoSvg("hantly-wordmark", word, "santa").Should().Be(word);
        foreach (var acc in BrandArt.LogoAccessories)
        {
            var mark = BrandArt.LogoSvg("hantly-mark", File.ReadAllText(Path.Combine(Root, "hantly-mark.svg")), acc);
            Dump($"logo-mark-{acc}.png", BrandArt.Raster(mark, 512, (int)(512 / BrandArt.Aspect(mark))).Data);
        }
        Dump("logo-santa.png", BrandArt.Raster(withHat, 1600, (int)(1600 / BrandArt.Aspect(withHat))).Data);
    }

    [Fact]
    public void Designs_render_in_every_format_at_high_resolution()
    {
        foreach (var f in BrandArt.Formats)
        {
            var d = new BrandArt.Design
            {
                Format = f.Key, Palette = "swieta", Accessory = "santa", Mood = "celebrate", Eyebrow = "Promocja świąteczna",
                Headline = "Rok treningów taniej o 30%", Sub = "Plan roczny Hantly w świątecznej cenie — tylko do Wigilii.",
                Badge = "−30%", BadgeNote = "do 24.12", Cta = "hantly.pl"
            };
            var o = BrandArt.Render(d, Logos(), 2);
            o.W.Should().Be(f.W * BrandArt.SafeScale(f, 2));
            o.H.Should().Be(f.H * BrandArt.SafeScale(f, 2));
            Dump($"d-{f.Key}.png", o.Data);
        }
    }

    [Fact]
    public void Palettes_and_decors_render_backgrounds()
    {
        foreach (var p in BrandArt.Palettes)
        {
            var o = BrandArt.Render(new BrandArt.Design { Palette = p.Key, Headline = "Nowy rok, nowa forma", Sub = "Zacznij z Hantly.", Cta = "Link w bio", Accessory = "party", Badge = "NOWOŚĆ" }, Logos(), 1, preview: true);
            o.ContentType.Should().Be("image/jpeg");
            Dump($"p-{p.Key}.jpg", o.Data);
        }
        var bg = BrandArt.Background("story", "zima", "auto", 2);
        bg.W.Should().Be(2160);
        bg.H.Should().Be(3840);
    }

    [Fact]
    public void Mascot_only_poster_and_scale_is_capped()
    {
        var o = BrandArt.Render(new BrandArt.Design { Format = "square", Palette = "fiolet", Accessory = "crown", Mood = "happy", Logo = false }, Logos(), 1);
        Dump("poster.png", o.Data);
        BrandArt.SafeScale(BrandArt.FindFormat("yt-banner"), 4).Should().Be(2);
        BrandArt.SafeScale(BrandArt.FindFormat("post"), 4).Should().Be(4);
    }
}

public class BrandKitAiTests
{
    [Fact]
    public void Ai_design_keeps_only_known_values_and_trims_texts()
    {
        var current = new BrandArt.Design { Format = "story", Headline = "stary", Cta = "hantly.pl" };
        var text = """
            Oto projekt:
            ```json
            {"format":"square","palette":"swieta","decor":"snieg","mood":"celebrate","accessory":"santa","eyebrow":"Promocja",
             "headline":"Plan roczny taniej o 20%","sub":"Świąteczna cena.","badge":"−20%","badgeNote":"do 24.12","cta":"Link w bio"}
            ```
            """;
        var d = PTScheduler.Portal.Services.Social.BrandKitService.ParseDesign(text, current)!;
        d.Format.Should().Be("square");
        d.Palette.Should().Be("swieta");
        d.Accessory.Should().Be("santa");
        d.Headline.Should().Be("Plan roczny taniej o 20%");
        d.Badge.Should().Be("−20%");

        var bad = PTScheduler.Portal.Services.Social.BrandKitService.ParseDesign("""{"format":"billboard","palette":"neon","mood":"angry","accessory":"gun","headline":"X"}""", current)!;
        bad.Format.Should().Be("story");
        bad.Palette.Should().Be(current.Palette);
        bad.Mood.Should().Be(current.Mood);
        bad.Accessory.Should().Be("none");
        PTScheduler.Portal.Services.Social.BrandKitService.ParseDesign("nie wiem", current).Should().BeNull();
    }

    [Fact]
    public void Image_response_is_parsed_from_data_url()
    {
        var png = BrandArt.MascotPng("happy", "crown", 64).Data;
        var body = "{\"choices\":[{\"message\":{\"content\":\"Gotowe\",\"images\":[{\"type\":\"image_url\",\"image_url\":{\"url\":\"data:image/png;base64,"
            + Convert.ToBase64String(png) + "\"}}]}}],\"usage\":{\"cost\":0.12,\"prompt_tokens\":10,\"completion_tokens\":1290}}";
        var (data, text, cost, prompt, completion) = AiService.ParseImage(body);
        data.Should().Equal(png);
        text.Should().Be("Gotowe");
        cost.Should().Be(0.12m);
        completion.Should().Be(1290);
        AiService.ParseImage("""{"choices":[{"message":{"content":"Nie mogę"}}]}""").Data.Should().BeNull();
    }

    [Fact]
    public void Image_prompt_asks_for_no_text_and_describes_the_mascot()
    {
        var p = PTScheduler.Portal.Services.Social.BrandKitService.ImagePrompt("hantelek", "jeździ na nartach", "4:5", "santa");
        p.Should().Contain("jeździ na nartach").And.Contain("dumbbell").And.Contain("Do not add any text").And.Contain("4:5");
        PTScheduler.Portal.Services.Social.BrandKitService.ImagePrompt("tlo", "siłownia zimą", "9:16", null).Should().Contain("space").And.Contain("9:16");
    }

    [Fact]
    public void Thumbnail_shrinks_big_images_only()
    {
        var big = BrandArt.Background("post", "fiolet", "auto", 2).Data;
        var t = BrandArt.Thumbnail(big, 400);
        var (w, h) = InstagramRules.ImageSize(t);
        Math.Max(w, h).Should().Be(400);
        var small = BrandArt.MascotPng("happy", null, 200).Data;
        BrandArt.Thumbnail(small, 400).Should().BeSameAs(small);
    }
}
