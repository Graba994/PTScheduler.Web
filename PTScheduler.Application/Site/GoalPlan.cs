using System.Globalization;
using PTScheduler.Application.DTOs;

namespace PTScheduler.Application.Site;

/// <summary>
/// „Jaki masz cel?”: trzy kliknięcia (cel, ile razy w tygodniu, kiedy) i odpowiedź, od czego zacząć — pakiet z oferty
/// trenera i najbliższe pasujące godziny. Zwykłe reguły, bez AI; gość niczego nie wysyła, dopóki nie zarezerwuje.
/// </summary>
public static class GoalPlan
{
    public sealed record Option(string Key, string Label, string? Hint, string Phrase);
    public sealed record PackageTip(PackageOfferDto Offer, string Why);
    /// <param name="Exact">Godziny pasują do wybranej pory; inaczej to po prostu najbliższe wolne.</param>
    public sealed record SlotTip(IReadOnlyList<DateTime> Slots, bool Exact);

    public const string AnyTime = "obojetnie", UnknownPace = "0";

    public static readonly IReadOnlyList<Option> Paces =
    [
        new("1", "Raz w tygodniu", null, "raz w tygodniu"),
        new("2", "2 razy w tygodniu", null, "2 razy w tygodniu"),
        new("3", "3 razy lub więcej", null, "3 razy w tygodniu lub więcej"),
        new(UnknownPace, "Jeszcze nie wiem", null, "tempo do ustalenia"),
    ];

    public static readonly IReadOnlyList<Option> Times =
    [
        new("rano", "Rano", "do 12:00", "rano"),
        new("dzien", "W ciągu dnia", "12:00–17:00", "w ciągu dnia"),
        new("wieczor", "Wieczorem", "od 17:00", "wieczorem"),
        new("weekend", "W weekend", "sobota, niedziela", "w weekend"),
        new(AnyTime, "Bez różnicy", null, "pora bez różnicy"),
    ];

    /// <summary>Cele z widgetu „Jaki masz cel?” na opublikowanej stronie.</summary>
    public static IReadOnlyList<string> Goals(SiteContentDto content) =>
        content.LayoutVersion >= 2 && content.Blocks.FirstOrDefault(b => b.Type == "quiz" && b.Visible) is { } quiz ? Goals(quiz) : [];

    public static List<string> Goals(SiteBlock quiz) =>
        quiz.Items.Where(i => !string.IsNullOrWhiteSpace(i.Title)).Select(i => i.Title!.Trim()).Take(6).ToList();

    /// <summary>Odpowiedzi z adresu na zdanie dla trenera: „Schudnąć · 2 razy w tygodniu · wieczorem”. Nieznane wartości pomijamy.</summary>
    public static (string? Goal, string? Text) Read(SiteContentDto content, string? goal, string? pace, string? time)
    {
        var goals = Goals(content);
        if (!int.TryParse(goal, NumberStyles.None, CultureInfo.InvariantCulture, out var i) || i >= goals.Count) return (null, null);
        var parts = new[] { goals[i], Paces.FirstOrDefault(p => p.Key == pace)?.Phrase, Times.FirstOrDefault(t => t.Key == time)?.Phrase };
        return (goals[i], string.Join(" · ", parts.Where(p => p is not null)));
    }

    /// <summary>To samo dla formularza kontaktu, gdzie odpowiedzi jadą w jednym polu: „0.2.wieczor”.</summary>
    public static (string? Goal, string? Text) Read(SiteContentDto content, string? code)
    {
        var p = (code ?? "").Split('.');
        return p.Length == 3 ? Read(content, p[0], p[1], p[2]) : (null, null);
    }

    /// <summary>
    /// Pakiet na mniej więcej 1–2,5 miesiąca przy wybranym tempie. Pakiet, którego nie da się wykorzystać przed końcem
    /// ważności, przegrywa z każdym innym. Pakiety dla par pomijamy — o parę nie pytamy.
    /// </summary>
    public static PackageTip? PackageFor(IEnumerable<PackageOfferDto> offers, string pace)
    {
        var list = offers.Where(o => !o.IsForPair && o.SessionsCount > 0).ToList();
        if (list.Count == 0) return null;
        if (!int.TryParse(pace, out var perWeek) || perWeek < 1)
        {
            var start = list.FirstOrDefault(o => o.IsFeatured) ?? list.OrderBy(o => o.SessionsCount < 4).ThenBy(o => o.SessionsCount).ThenBy(o => o.Price).First();
            return new(start, "Dobry na początek. Tempo ustalicie na pierwszym spotkaniu.");
        }

        var best = list.OrderBy(o => Expires(o, perWeek)).ThenBy(o => Distance(Weeks(o, perWeek)))
            .ThenByDescending(o => o.IsFeatured).ThenBy(o => o.Price / o.SessionsCount).First();
        if (best.SessionsCount == 1) return new(best, "Jeden trening, żeby sprawdzić, czy to dla Ciebie.");
        var trainings = perWeek switch { 1 => "jednym treningu", 2 => "dwóch treningach", _ => "trzech treningach" };
        var weeks = Math.Max(1, (int)Math.Round(Weeks(best, perWeek)));
        var last = weeks == 1 ? "tydzień" : $"{weeks} {(weeks is >= 2 and <= 4 or >= 22 and <= 24 ? "tygodnie" : "tygodni")}";
        return new(best, $"Przy {trainings} w tygodniu wystarczy mniej więcej na {last}.");
    }

    private static double Weeks(PackageOfferDto o, int perWeek) => o.SessionsCount / (double)perWeek;
    private static bool Expires(PackageOfferDto o, int perWeek) => o.ValidDays is int days && Weeks(o, perWeek) * 7 > days * 1.1;
    private static double Distance(double weeks) => weeks < 4 ? (4 - weeks) / 4 : weeks > 10 ? (weeks - 10) / 10 : 0;

    /// <summary>Do trzech godzin o wybranej porze, najlepiej z różnych dni.</summary>
    public static SlotTip SlotsFor(IEnumerable<BookingDayDto> days, string time, int take = 3)
    {
        var all = days.OrderBy(d => d.Date).ToList();
        var fit = Pick(all, s => Fits(s, time), take);
        return fit.Count > 0 ? new(fit, true) : new(Pick(all, _ => true, take), false);
    }

    private static List<DateTime> Pick(List<BookingDayDto> days, Func<DateTime, bool> ok, int take)
    {
        var perDay = days.Select(d => d.Slots.Select(s => s.Start).Where(ok).Order().ToList()).Where(l => l.Count > 0).ToList();
        // Środek pasującego przedziału: 18:00 mówi „wieczorem” lepiej niż pierwsza możliwa 17:00.
        var picked = perDay.Take(take).Select(l => l[(l.Count - 1) / 2]).ToList();
        // Mało dni: dokładamy godziny odległe od wybranych (rano, południe, popołudnie), nie trzy sąsiednie.
        var rest = perDay.SelectMany(l => l).Except(picked).ToList();
        while (picked.Count < take && rest.Count > 0)
        {
            var next = rest.MaxBy(s => picked.Min(p => Math.Abs((s - p).TotalMinutes)));
            picked.Add(next);
            rest.Remove(next);
        }
        return picked.Order().ToList();
    }

    public static bool Fits(DateTime start, string time) => time switch
    {
        "rano" => start.Hour < 12,
        "dzien" => start.Hour is >= 12 and < 17,
        "wieczor" => start.Hour >= 17,
        "weekend" => start.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday,
        _ => true
    };
}
