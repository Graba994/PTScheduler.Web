using System.Text.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using PTScheduler.Portal.Services;
using Xunit;

namespace PTScheduler.Tests;

public class PanelNavTests
{
    private static readonly string Portal = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "PTScheduler.Portal");

    private static List<string> Routes() =>
        Directory.GetFiles(Path.Combine(Portal, "Components"), "*.razor", SearchOption.AllDirectories)
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), "@page \"([^\"]+)\"").Select(m => m.Groups[1].Value))
            .ToList();

    [Fact]
    public void Every_menu_and_search_entry_points_to_an_existing_page()
    {
        var routes = Routes();
        foreach (var e in PanelNav.SearchEntries())
        {
            var path = e.Href.Split('?', '#')[0];
            routes.Should().Contain(path, $"„{e.Title}” prowadzi do {e.Href}");
        }
    }

    [Fact]
    public void Anchors_exist_on_target_pages()
    {
        var all = string.Join("\n", Directory.GetFiles(Path.Combine(Portal, "Components"), "*.razor", SearchOption.AllDirectories).Select(File.ReadAllText));
        foreach (var e in PanelNav.SearchEntries().Where(e => e.Href.Contains('#')))
        {
            var id = e.Href[(e.Href.IndexOf('#') + 1)..];
            all.Should().Contain($"id=\"{id}\"", $"wyszukiwarka prowadzi do #{id} („{e.Title}”)");
        }
    }

    [Fact]
    public void Search_index_is_valid_json_without_closing_script_tags()
    {
        var json = PanelNav.SearchJson();
        json.Should().NotContain("</");
        using var doc = JsonDocument.Parse(json);
        doc.RootElement.GetArrayLength().Should().BeGreaterThan(60);
        PanelNav.SearchEntries().Select(e => (e.Title, e.Href)).Should().OnlyHaveUniqueItems();
        PanelNav.Sections.SelectMany(s => s.Items).Select(i => i.Href).Should().OnlyHaveUniqueItems("jedna strona — jedno miejsce w menu");
    }

    [Fact]
    public void Badges_in_menu_are_known_to_the_layout()
    {
        var layout = File.ReadAllText(Path.Combine(Portal, "Components", "Layout", "AdminLayout.razor"));
        foreach (var badge in PanelNav.Sections.SelectMany(s => s.Items).Select(i => i.Badge).Where(b => b is not null))
            layout.Should().Contain($"\"{badge}\" when", $"kropka „{badge}” musi mieć licznik w AdminLayout");
    }
}
