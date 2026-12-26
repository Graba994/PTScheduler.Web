using System.Text.Json;
using FluentAssertions;
using PTScheduler.Portal.Services;
using Xunit;

namespace PTScheduler.Tests;

/// <summary>Panel admina jako aplikacja: osobny manifest z zakresem /panel i plikami, które istnieją.</summary>
public class PanelPwaTests
{
    [Theory]
    [InlineData("/panel", true)]
    [InlineData("/PANEL/tenants", true)]
    [InlineData("/panel/backups", true)]
    [InlineData("/panelek", false)]
    [InlineData("/", false)]
    [InlineData("/cennik", false)]
    [InlineData(null, false)]
    public void Only_panel_pages_get_the_admin_app(string? path, bool expected) =>
        PanelPwa.IsPanelPath(path).Should().Be(expected);

    [Fact]
    public void Manifest_stays_inside_the_panel_and_points_to_real_files()
    {
        var json = JsonDocument.Parse(JsonSerializer.Serialize(PanelPwa.Manifest())).RootElement;
        json.GetProperty("scope").GetString().Should().Be("/panel");
        json.GetProperty("start_url").GetString().Should().StartWith("/panel");
        json.GetProperty("display").GetString().Should().Be("standalone");

        var root = FindPortalWwwroot();
        var files = json.GetProperty("icons").EnumerateArray().Select(i => i.GetProperty("src").GetString()!)
            .Concat(json.GetProperty("shortcuts").EnumerateArray().SelectMany(s => s.GetProperty("icons").EnumerateArray().Select(i => i.GetProperty("src").GetString()!)))
            .Concat(["/panel-sw.js", "/panel-offline.html", "/panel-pwa.js", "/brand/panel-apple-touch-icon.png"]);
        foreach (var f in files) File.Exists(Path.Combine(root, f.TrimStart('/'))).Should().BeTrue(f);
        json.GetProperty("icons").EnumerateArray().Should().Contain(i => i.GetProperty("purpose").GetString() == "maskable");
        json.GetProperty("shortcuts").EnumerateArray().Should().OnlyContain(s => PanelPwa.IsPanelPath(s.GetProperty("url").GetString()));
    }

    private static string FindPortalWwwroot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "PTScheduler.Portal", "wwwroot"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "PTScheduler.Portal", "wwwroot");
    }
}
