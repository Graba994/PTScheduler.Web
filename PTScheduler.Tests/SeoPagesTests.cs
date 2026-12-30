using System.Text.RegularExpressions;
using FluentAssertions;
using PTScheduler.Portal.Services.Seo;
using Xunit;

namespace PTScheduler.Tests;

/// <summary>Strony pod wyszukiwarkę: każda ma trasę w SeoPage.razor, sensowne długości tytułu i opisu oraz FAQ.</summary>
public partial class SeoPagesTests
{
    private static string Razor()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "PTScheduler.Portal"))) dir = dir.Parent;
        return File.ReadAllText(Path.Combine(dir!.FullName, "PTScheduler.Portal", "Components", "Pages", "SeoPage.razor"));
    }

    [Fact]
    public void EveryPage_HasRoute_AndEveryRoute_HasPage()
    {
        var routes = PageRx().Matches(Razor()).Select(m => m.Groups[1].Value).ToList();
        routes.Should().BeEquivalentTo(SeoPages.All.Keys);
        SeoPages.All.Count.Should().BeGreaterThanOrEqualTo(15);
    }

    [Fact]
    public void Pages_AreComplete_AndUnique()
    {
        foreach (var (path, p) in SeoPages.All)
        {
            path.Should().MatchRegex("^/[a-z0-9/-]+$", "adres bez polskich znaków i wielkich liter");
            p.Title.Length.Should().BeInRange(30, 75, path);
            p.Description.Length.Should().BeInRange(110, 175, path);
            p.H1.Should().NotBeNullOrWhiteSpace();
            p.Faq.Should().HaveCountGreaterThanOrEqualTo(3, path);
            (p.Features.Length + p.Rows.Length + p.Steps.Length).Should().BeGreaterThan(0, path);
            if (p.Rows.Length > 0) p.Other.Should().NotBeNullOrWhiteSpace(path);
        }
        SeoPages.All.Values.Select(p => p.Title).Should().OnlyHaveUniqueItems();
        SeoPages.All.Values.Select(p => p.Description).Should().OnlyHaveUniqueItems();
        SeoPages.All.Values.Select(p => p.Eyebrow).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void Texts_AreGenderNeutral()
    {
        // Teksty w 2. osobie bez form „zrobiłeś/zrobiłaś”.
        var all = string.Join("\n", SeoPages.All.Values.SelectMany(p =>
            new[] { p.Title, p.Description, p.H1, p.Lead }.Concat(p.Features.Select(f => f.Text)).Concat(p.Steps.Select(s => s.Text))
                .Concat(p.Faq.SelectMany(f => new[] { f.Q, f.A })).Concat(p.Honest is { } h ? [h.Text] : [])));
        GenderedRx().Matches(all).Select(m => m.Value).Should().BeEmpty();
    }

    [GeneratedRegex("^@page \"([^\"]+)\"", RegexOptions.Multiline)]
    private static partial Regex PageRx();
    [GeneratedRegex(@"\b\w+(łeś|łaś|łbyś|łabyś)\b", RegexOptions.IgnoreCase)]
    private static partial Regex GenderedRx();
}
