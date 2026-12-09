using System.Globalization;

namespace PTScheduler.Application.Finance;

/// <summary>
/// Okres w finansach: od pierwszego dnia miesiąca <see cref="From"/> (włącznie) do pierwszego dnia miesiąca <see cref="To"/>
/// (wyłącznie), w czasie ściennym studia. Zawsze pełne miesiące — dzięki temu ZUS, zdrowotne i koszty stałe liczą się
/// za tyle miesięcy, ile obejmuje okres, a wykres ma równe słupki.
/// </summary>
/// <param name="Kind">month | quarter | year | last (ostatnie N miesięcy z bieżącym) | range (własny zakres).</param>
public sealed record FinancePeriod(DateTime From, DateTime To, string Kind)
{
    public static readonly string[] MonthNames =
        ["styczeń", "luty", "marzec", "kwiecień", "maj", "czerwiec", "lipiec", "sierpień", "wrzesień", "październik", "listopad", "grudzień"];
    /// <summary>„od stycznia”, „do października”.</summary>
    public static readonly string[] MonthGenitive =
        ["stycznia", "lutego", "marca", "kwietnia", "maja", "czerwca", "lipca", "sierpnia", "września", "października", "listopada", "grudnia"];
    public static readonly string[] MonthShort = ["sty", "lut", "mar", "kwi", "maj", "cze", "lip", "sie", "wrz", "paź", "lis", "gru"];

    /// <summary>Ile pełnych miesięcy obejmuje okres.</summary>
    public int Months => (To.Year - From.Year) * 12 + To.Month - From.Month;

    public bool IsSingleMonth => Months == 1;

    private static DateTime First(int year, int month) => new(year, month, 1, 0, 0, 0, DateTimeKind.Unspecified);

    public static FinancePeriod Month(int year, int month) => new(First(year, month), First(year, month).AddMonths(1), "month");

    public static FinancePeriod Quarter(int year, int quarter)
    {
        quarter = Math.Clamp(quarter, 1, 4);
        var from = First(year, (quarter - 1) * 3 + 1);
        return new(from, from.AddMonths(3), "quarter");
    }

    public static FinancePeriod Year(int year) => new(First(year, 1), First(year + 1, 1), "year");

    /// <summary>Ostatnie <paramref name="months"/> miesięcy razem z bieżącym (np. 6 w grudniu = lipiec–grudzień).</summary>
    public static FinancePeriod LastMonths(int months, DateTime today)
    {
        months = Math.Clamp(months, 1, 120);
        var to = First(today.Year, today.Month).AddMonths(1);
        return new(to.AddMonths(-months), to, "last");
    }

    /// <summary>Własny zakres od miesiąca do miesiąca (kolejność bez znaczenia, oba miesiące włącznie).</summary>
    public static FinancePeriod Range(DateTime a, DateTime b)
    {
        var x = First(a.Year, a.Month);
        var y = First(b.Year, b.Month);
        if (y < x) (x, y) = (y, x);
        return new(x, y.AddMonths(1), x == y ? "month" : "range");
    }

    /// <summary>Okres tej samej długości tuż przed (−1) albo po (+1) — strzałki ‹ ›.</summary>
    public FinancePeriod Shift(int direction)
    {
        var step = direction * Months;
        return this with { From = From.AddMonths(step), To = To.AddMonths(step), Kind = Kind == "last" ? "range" : Kind };
    }

    /// <summary>Czy chwila (czas ścienny studia) należy do okresu.</summary>
    public bool Contains(DateTime wallClock) => wallClock >= From && wallClock < To;

    /// <summary>Okres obejmuje przyszłość (np. bieżący miesiąc) — następnego już nie pokazujemy.</summary>
    public bool ReachesToday(DateTime today) => To > today;

    /// <summary>Kolejne miesiące okresu (początek każdego).</summary>
    public IEnumerable<DateTime> MonthStarts()
    {
        for (var m = From; m < To; m = m.AddMonths(1)) yield return m;
    }

    /// <summary>Nazwa do nagłówka: „grudzień 2026”, „III kw. 2026”, „2026”, „lip 2026 – gru 2026”.</summary>
    public string Label => Kind switch
    {
        "month" => $"{MonthNames[From.Month - 1]} {From.Year}",
        "quarter" => $"{Roman((From.Month - 1) / 3 + 1)} kw. {From.Year}",
        "year" => From.Year.ToString(CultureInfo.InvariantCulture),
        _ when IsSingleMonth => $"{MonthNames[From.Month - 1]} {From.Year}",
        _ => From.Year == To.AddMonths(-1).Year
            ? $"{MonthShort[From.Month - 1]} – {MonthShort[To.AddMonths(-1).Month - 1]} {From.Year}"
            : $"{MonthShort[From.Month - 1]} {From.Year} – {MonthShort[To.AddMonths(-1).Month - 1]} {To.AddMonths(-1).Year}",
    };

    /// <summary>Opis długości: „1 miesiąc”, „3 miesiące”, „12 miesięcy”.</summary>
    public string Length => Months switch
    {
        1 => "1 miesiąc",
        var n when n % 10 is >= 2 and <= 4 && n % 100 is < 12 or > 14 => $"{n} miesiące",
        var n => $"{n} miesięcy",
    };

    /// <summary>Etykieta słupka na wykresie: miesiąc „gru 26”, przy jednym miesiącu dzień „12”.</summary>
    public static string BarLabel(DateTime monthStart) => $"{MonthShort[monthStart.Month - 1]} {monthStart:yy}";

    private static string Roman(int q) => q switch { 1 => "I", 2 => "II", 3 => "III", _ => "IV" };

    /// <summary>Do adresu strony (?okres=2026-12, 2026-q4, 2026, 6m, 2026-07..2026-12) — da się wysłać księgowej link.</summary>
    public string ToQuery() => Kind switch
    {
        "month" => $"{From:yyyy-MM}",
        "quarter" => $"{From.Year}-q{(From.Month - 1) / 3 + 1}",
        "year" => $"{From.Year}",
        "last" => $"{Months}m",
        _ => $"{From:yyyy-MM}..{To.AddMonths(-1):yyyy-MM}",
    };

    public static FinancePeriod? FromQuery(string? q, DateTime today)
    {
        if (string.IsNullOrWhiteSpace(q)) return null;
        q = q.Trim().ToLowerInvariant();
        if (q.EndsWith('m') && int.TryParse(q[..^1], NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n is >= 1 and <= 120)
            return LastMonths(n, today);
        if (q.Length == 4 && int.TryParse(q, NumberStyles.None, CultureInfo.InvariantCulture, out var y) && y is >= 2000 and <= 2100)
            return Year(y);
        if (q.Length == 7 && q[4] == '-' && q[5] == 'q' && int.TryParse(q[..4], out var qy) && q[6] is >= '1' and <= '4')
            return Quarter(qy, q[6] - '0');
        if (q.Contains("..") && q.Split("..") is [var a, var b] && ParseMonth(a) is { } ma && ParseMonth(b) is { } mb)
            return Range(ma, mb);
        return ParseMonth(q) is { } m ? Month(m.Year, m.Month) : null;
    }

    private static DateTime? ParseMonth(string s) =>
        DateTime.TryParseExact(s, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) && d.Year is >= 2000 and <= 2100 ? d : null;
}
