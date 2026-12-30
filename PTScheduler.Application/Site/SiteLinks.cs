using System.Globalization;
using PTScheduler.Application.DTOs;

namespace PTScheduler.Application.Site;

/// <summary>
/// Linki ze strony trenera do rezerwacji: kliknięta godzina, dzień albo pakiet jadą w adresie, więc nikt nie wybiera
/// drugi raz tego samego. Nowa osoba idzie do /book, zalogowany klient do swojego grafiku albo sklepu z pakietami.
/// </summary>
public static class SiteLinks
{
    public const string LeadAnchor = "zostaw-kontakt";
    private const string SlotFormat = "yyyy-MM-ddTHH:mm";

    public static string Slot(DateTime start, bool client) =>
        (client ? "/my?termin=" : "/book?termin=") + start.ToString(SlotFormat, CultureInfo.InvariantCulture);

    public static string Day(DateOnly day, bool client) =>
        client ? "/my" : "/book?dzien=" + day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string Package(int offerId, bool client) => (client ? "/packages?kup=" : "/book?pakiet=") + offerId;

    /// <summary>Zapis na konkretny termin zajęć grupowych.</summary>
    public static string Class(int classId, DateTime start, bool client) =>
        client ? "/my#zajecia" : $"/book?zajecia={classId}&termin={start.ToString(SlotFormat, CultureInfo.InvariantCulture)}";

    /// <summary>Formularz „Zostaw kontakt” na stronie, z zapamiętanym pakietem.</summary>
    public static string Lead(int? offerId) => (offerId is int id ? $"/?pakiet={id}" : "/") + "#" + LeadAnchor;

    /// <summary>
    /// Dopisuje do linku rezerwacji (i pytania o pakiet) źródło wejścia (?z=instagram). Dzięki temu wiadomo, skąd przyszły zapisy,
    /// a w przeglądarce gościa nic nie zostaje.
    /// </summary>
    public static string WithSource(string url, string? source)
    {
        if (string.IsNullOrEmpty(source) || source == SiteVisits.Direct) return url;
        if (!url.StartsWith("/book", StringComparison.Ordinal) && !url.StartsWith("/?", StringComparison.Ordinal)) return url;
        var hash = url.IndexOf('#');
        var (path, anchor) = hash < 0 ? (url, "") : (url[..hash], url[hash..]);
        return $"{path}{(path.Contains('?') ? '&' : '?')}{SiteVisits.Tag}={Uri.EscapeDataString(source)}{anchor}";
    }

    public static DateTime? ParseSlot(string? value) =>
        DateTime.TryParseExact(value, SlotFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) ? at : null;

    public static DateOnly? ParseDay(string? value) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;

    /// <summary>
    /// Kilka godzin z całego dnia (rano, w południe, wieczorem) zamiast czterech pierwszych porannych —
    /// osoba pracująca od razu widzi, że jest też coś po pracy.
    /// </summary>
    public static List<BookingSlotDto> Spread(IReadOnlyList<BookingSlotDto> slots, int take)
    {
        if (slots.Count <= take || take < 2) return slots.Take(take).ToList();
        return Enumerable.Range(0, take).Select(i => slots[(int)Math.Round(i * (slots.Count - 1) / (double)(take - 1))]).ToList();
    }

    /// <summary>
    /// Kolejność sekcji na telefonie: wolne terminy i grafik zajęć zaraz pod nagłówkiem (i paskiem haseł), reszta bez zmian.
    /// Zwraca pozycję każdej sekcji; null — kolejność jak na komputerze.
    /// </summary>
    /// <param name="withData">Sekcje na żywo, które mają co pokazać (null — wszystkie). Pustej nie wynosimy na górę.</param>
    public static Dictionary<string, int>? PhoneOrder(IReadOnlyList<SiteBlock> shown, IReadOnlyCollection<string>? withData = null)
    {
        var top = shown.Where(b => b.Type is "slots" or "classes" && b.PhoneTop && withData?.Contains(b.Type) != false).ToList();
        if (top.Count == 0) return null;
        var rest = shown.Where(b => !top.Contains(b)).ToList();
        rest.InsertRange(rest.TakeWhile(b => b.Type is "hero" or "marquee").Count(), top);
        if (rest.SequenceEqual(shown)) return null;
        return rest.Select((b, i) => (b.Id, i)).DistinctBy(x => x.Id).ToDictionary(x => x.Id, x => x.i);
    }
}
