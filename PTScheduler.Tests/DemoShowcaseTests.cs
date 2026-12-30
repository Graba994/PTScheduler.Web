using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using PTScheduler.Application.Demo;
using PTScheduler.Application.DTOs;
using PTScheduler.Application.Interfaces;
using PTScheduler.Portal.Services;
using PTScheduler.Web.Services;
using Xunit;

namespace PTScheduler.Tests;

public class DemoShowcaseTests
{
    [Fact]
    public void Presets_are_demo_named_and_use_existing_themes_and_templates()
    {
        string[] themes = ["ocean", "forest", "slate", "teal", "sunset", "crimson", "lavender", "amber", "indigo", "rose"];
        foreach (var p in DemoShowcase.Presets)
        {
            p.Name.Should().EndWith("· demo", "konto testowe ma być od razu rozpoznawalne jako pokazowe");
            themes.Should().Contain(p.Theme);
            SiteWidgets.Templates.Select(t => t.Key).Should().Contain(p.Template);
        }
        DemoShowcase.Find("nie-ma").Key.Should().Be("forma");
    }

    [Fact]
    public void Payload_has_images_and_deserializes_in_the_trainer_app()
    {
        var json = DemoShowcase.ToJson(DemoShowcase.Build(DemoShowcase.Find("forma"), null, "kontakt@demo.invalid"));
        var dto = JsonSerializer.Deserialize<ShowcaseDto>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        dto.CompanyName.Should().Be("Forma Studio · demo");
        dto.PwaShortName.Should().Be("Forma Studio");
        dto.LoginTitle.Should().Be("Witaj w Forma Studio");
        dto.SiteTemplate.Should().Be("personal");
        var logo = Convert.FromBase64String(dto.LogoPngBase64!);
        InstagramRules.ImageSize(logo).Should().Be((512, 512));
        InstagramRules.ImageSize(Convert.FromBase64String(dto.LoginBackgroundJpegBase64!)).Should().Be((1920, 1080));
        var custom = JsonSerializer.Deserialize<ShowcaseDto>(DemoShowcase.ToJson(DemoShowcase.Build(DemoShowcase.Find("ring"), "Kasia Boks · demo", "x@demo.invalid")),
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        custom.CompanyName.Should().Be("Kasia Boks · demo");
        DemoShowcase.Monogram("Kasia Boks", "R").Should().Be("K");
        DemoShowcase.Darken("#4F46E5").Should().Be("#2B267D");
    }

    [Fact]
    public async Task Trainer_app_applies_look_and_rejects_non_images()
    {
        var branding = new FakeBranding();
        var site = new FakeSite();
        var svc = new ShowcaseService(branding, site, NullLogger<ShowcaseService>.Instance);
        var dto = JsonSerializer.Deserialize<ShowcaseDto>(DemoShowcase.ToJson(DemoShowcase.Build(DemoShowcase.Find("spokoj"), null, "kontakt@demo.invalid")),
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        var (ok, message) = await svc.ApplyAsync(dto);
        ok.Should().BeTrue(message);
        branding.Saved!.CompanyName.Should().Be("Studio Spokój · demo");
        branding.Saved.ThemeName.Should().Be("teal");
        branding.Uploads.Should().Contain(["logo", "favicon", "pwa", "login"]);
        site.Saved!.SeoDescription.Should().Contain("Studio Spokój · demo");

        var bad = new ShowcaseDto { CompanyName = "Test · demo", LogoPngBase64 = Convert.ToBase64String("<svg onload=alert(1)>"u8.ToArray()) };
        var branding2 = new FakeBranding();
        (await new ShowcaseService(branding2, new FakeSite(), NullLogger<ShowcaseService>.Instance).ApplyAsync(bad)).Ok.Should().BeTrue();
        branding2.Uploads.Should().NotContain("logo", "do wyglądu trafia tylko PNG albo JPEG");
        (await svc.ApplyAsync(new ShowcaseDto { CompanyName = "x" })).Ok.Should().BeFalse();
    }

    private sealed class FakeBranding : IBrandingService
    {
        public SaveBrandingDto? Saved;
        public List<string> Uploads = [];
        public Task<AppBrandingDto> GetAsync() => Task.FromResult(new AppBrandingDto());
        public Task SaveAsync(SaveBrandingDto dto) { Saved = dto; return Task.CompletedTask; }
        public Task<string> UploadLogoAsync(Stream stream, string fileName) { Uploads.Add("logo"); return Task.FromResult("/branding/logo.png"); }
        public Task<string> UploadFaviconAsync(Stream stream, string fileName) { Uploads.Add("favicon"); return Task.FromResult("/branding/favicon.png"); }
        public Task<string> UploadPwaIconAsync(Stream stream, string fileName) { Uploads.Add("pwa"); return Task.FromResult("/branding/pwa-icon.png"); }
        public Task<string> UploadLoginBackgroundAsync(Stream stream, string fileName) { Uploads.Add("login"); return Task.FromResult("/branding/login-bg.jpg"); }
        public Task DeleteLogoAsync() => Task.CompletedTask;
        public Task DeleteFaviconAsync() => Task.CompletedTask;
        public Task DeletePwaIconAsync() => Task.CompletedTask;
        public Task DeleteLoginBackgroundAsync() => Task.CompletedTask;
    }

    private sealed class FakeSite : ISiteContentService
    {
        public SiteContentDto? Saved;
        public Task<SiteContentDto> GetAsync() => Task.FromResult(new SiteContentDto());
        public Task SaveAsync(SiteContentDto dto) { Saved = dto; return Task.CompletedTask; }
        public Task<SiteContentDto> GetDraftAsync() => Task.FromResult(new SiteContentDto());
        public Task SaveDraftAsync(SiteContentDto dto) => Task.CompletedTask;
        public Task<bool> HasUnpublishedDraftAsync() => Task.FromResult(false);
        public Task PublishDraftAsync() => Task.CompletedTask;
        public Task DiscardDraftAsync() => Task.CompletedTask;
        public Task<string> UploadImageAsync(Stream stream, string fileName) => Task.FromResult("/x.png");
    }
}

public class DemoShowcasePreview
{
    /// <summary>Podgląd znaków i teł do obejrzenia przy pracy nad wyglądem: ustaw BRAND_PREVIEW_DIR.</summary>
    [Fact]
    public void Dump_preview_when_asked()
    {
        if (Environment.GetEnvironmentVariable("BRAND_PREVIEW_DIR") is not { Length: > 0 } dir) return;
        foreach (var p in DemoShowcase.Presets)
        {
            File.WriteAllBytes(Path.Combine(dir, $"sc-{p.Key}-logo.png"), DemoShowcase.Mark(p.Monogram, p.Primary, p.Secondary, 512, true));
            File.WriteAllBytes(Path.Combine(dir, $"sc-{p.Key}-bg.jpg"), DemoShowcase.LoginBackground(p));
        }
        File.WriteAllText(Path.Combine(dir, "sc-payload.json"), DemoShowcase.ToJson(DemoShowcase.Build(DemoShowcase.Presets[0], null, "kontakt@demo.invalid")));
    }
}
