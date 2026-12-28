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

    /// <summary>Formularz „Zostaw kontakt” na stronie, z zapamiętanym pakietem.</summary>
    public static string Lead(int? offerId) => (offerId is int id ? $"/?pakiet={id}" : "/") + "#" + LeadAnchor;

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
    /// Kolejność sekcji na telefonie: wolne terminy zaraz pod nagłówkiem (i paskiem haseł), reszta bez zmian.
    /// Zwraca pozycję każdej sekcji; null — kolejność jak na komputerze.
    /// </summary>
    public static Dictionary<string, int>? PhoneOrder(IReadOnlyList<SiteBlock> shown)
    {
        var slots = shown.FirstOrDefault(b => b.Type == "slots" && b.PhoneTop);
        if (slots is null) return null;
        var rest = shown.Where(b => b != slots).ToList();
        var at = rest.TakeWhile(b => b.Type is "hero" or "marquee").Count();
        if (shown.Count > at && shown[at] == slots) return null;
        rest.Insert(at, slots);
        return rest.Select((b, i) => (b.Id, i)).DistinctBy(x => x.Id).ToDictionary(x => x.Id, x => x.i);
    }
}
