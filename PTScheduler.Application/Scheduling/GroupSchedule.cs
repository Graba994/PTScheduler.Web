using System.Globalization;
using PTScheduler.Domain.Entities;

namespace PTScheduler.Application.Scheduling;

/// <summary>
/// Terminy zajęć grupowych (stały dzień i godzina w tygodniu) i zasady zapisów, wypisów oraz listy rezerwowej.
/// Wszystkie godziny to zegar ścienny studia — tak jak Session.StartTime.
/// </summary>
public static class GroupSchedule
{
    /// <summary>Na ile tygodni do przodu stała grupa ma gotowe wizyty (przypomnienia, grafik klienta).</summary>
    public const int FixedHorizonDays = 42;

    /// <summary>Terminy zajęć w przedziale [from, to] (daty), bez odwołanych.</summary>
    public static IEnumerable<DateTime> Occurrences(GroupClass c, DateOnly from, DateOnly to, bool includeCancelled = false)
    {
        var first = c.StartDate > from ? c.StartDate : from;
        var last = c.EndDate is DateOnly end && end < to ? end : to;
        if (first > last) yield break;
        var offset = ((int)c.Day - (int)first.DayOfWeek + 7) % 7;
        var cancelled = includeCancelled ? null : CancelledSet(c.CancelledDates);
        for (var d = first.AddDays(offset); d <= last; d = d.AddDays(7))
        {
            if (cancelled is not null && cancelled.Contains(d)) continue;
            yield return d.ToDateTime(c.StartTime);
        }
    }

    /// <summary>Czy w tym dniu są zajęcia (we właściwy dzień tygodnia, w okresie zajęć, nieodwołane).</summary>
    public static bool IsOccurrence(GroupClass c, DateOnly date) =>
        date.DayOfWeek == c.Day && date >= c.StartDate && (c.EndDate is null || date <= c.EndDate)
        && !CancelledSet(c.CancelledDates).Contains(date);

    public static HashSet<DateOnly> CancelledSet(string? csv) =>
        (csv ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => DateOnly.TryParseExact(x, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? (DateOnly?)d : null)
            .Where(d => d is not null).Select(d => d!.Value).ToHashSet();

    /// <summary>Dopisuje/usuwa datę z listy odwołanych; przy okazji wyrzuca daty starsze niż rok.</summary>
    public static string WithCancelled(string? csv, DateOnly date, bool cancelled, DateOnly today)
    {
        var set = CancelledSet(csv);
        if (cancelled) set.Add(date); else set.Remove(date);
        return string.Join(",", set.Where(d => d >= today.AddYears(-1)).OrderBy(d => d).Select(d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
    }

    /// <summary>Nowy termin wizyty po zmianie dnia/godziny zajęć: ten sam tydzień (od poniedziałku), nowy dzień i godzina.</summary>
    public static DateTime Moved(DateTime oldStart, DayOfWeek newDay, TimeOnly newTime)
    {
        var date = DateOnly.FromDateTime(oldStart);
        var monday = date.AddDays(-(((int)date.DayOfWeek + 6) % 7));
        return monday.AddDays(((int)newDay + 6) % 7).ToDateTime(newTime);
    }

    /// <summary>Wypis bez konsekwencji (przed terminem bezpłatnego wypisu albo zasady tego nie wymagają).</summary>
    public static bool IsFreeLeave(GroupClass c, DateTime start, DateTime localNow) =>
        !c.LateCancelCharged || start - localNow >= TimeSpan.FromHours(Math.Max(0, c.CancelHours));

    /// <summary>Do tej chwili zwolnione miejsce zajmuje sama pierwsza osoba z listy rezerwowej.</summary>
    public static bool CanAutoPromote(GroupClass c, DateTime start, DateTime localNow) =>
        c.WaitlistEnabled && start - localNow >= TimeSpan.FromHours(Math.Max(0, c.WaitlistCutoffHours));

    /// <summary>Klient może się zapisać na ten termin (zajęcia otwarte, w oknie zapisów, przed startem).</summary>
    public static bool CanEnroll(GroupClass c, DateTime start, DateTime localNow) =>
        c.IsActive && start > localNow && start <= localNow.Date.AddDays(Math.Max(1, c.BookAheadDays) + 1);

    /// <summary>„środy, 18:00” — opis stałego terminu.</summary>
    public static string When(DayOfWeek day, TimeOnly time) => $"{DayPlural(day)}, {time:HH\\:mm}";

    public static string DayPlural(DayOfWeek d) => d switch
    {
        DayOfWeek.Monday => "poniedziałki",
        DayOfWeek.Tuesday => "wtorki",
        DayOfWeek.Wednesday => "środy",
        DayOfWeek.Thursday => "czwartki",
        DayOfWeek.Friday => "piątki",
        DayOfWeek.Saturday => "soboty",
        _ => "niedziele"
    };

    /// <summary>Przychód z terminu: osoby obecne × cena za osobę (karnety liczą się osobno, przy sprzedaży).</summary>
    public static decimal Revenue(int presentPaying, decimal? pricePerPerson) => presentPaying * (pricePerPerson ?? 0);
}
