using PTScheduler.Application.DTOs;

namespace PTScheduler.Application.Site;

/// <summary>Grafik zajęć grupowych na stronie trenera.</summary>
public static class ClassSchedule
{
    /// <summary>Tydzień od najbliższych zajęć, dzień po dniu — zajęcia powtarzają się co tydzień, więc to cały grafik.</summary>
    public static List<(DateOnly Day, List<PublicClassDto> Classes)> Week(IReadOnlyList<PublicClassDto> all)
    {
        if (all.Count == 0) return [];
        var first = DateOnly.FromDateTime(all.Min(c => c.Start));
        return all.Select(c => (Day: DateOnly.FromDateTime(c.Start), Class: c)).Where(x => x.Day < first.AddDays(7))
            .GroupBy(x => x.Day).OrderBy(g => g.Key)
            .Select(g => (g.Key, g.Select(x => x.Class).OrderBy(c => c.Start).ThenBy(c => c.Name).ToList())).ToList();
    }

    /// <summary>Widget z włączonymi zapisami nowych osób. Bez niego adres zapisu na zajęcia nie działa.</summary>
    public static bool SignupOpen(SiteContentDto c) =>
        c.LayoutVersion >= 2 && c.Blocks.Any(b => b.Type == "classes" && b.Visible && b.GuestSignup);

    /// <summary>Przykładowy grafik dla trenera, który nie dodał jeszcze zajęć. Goście go nie widzą.</summary>
    public static List<PublicClassDto> Samples(DateOnly today)
    {
        PublicClassDto S(int day, int hour, string name, int free, decimal price) =>
            new(0, name, null, "Sala A", today.AddDays(day).ToDateTime(new TimeOnly(hour, 0)), 55, 10, free, true, price, "", "");
        return
        [
            S(1, 18, "Trening obwodowy", 5, 40), S(1, 19, "Mobilność", 8, 35), S(2, 7, "Poranny rozruch", 2, 35),
            S(3, 18, "Trening obwodowy", 0, 40), S(4, 19, "Zdrowy kręgosłup", 6, 40),
        ];
    }
}
