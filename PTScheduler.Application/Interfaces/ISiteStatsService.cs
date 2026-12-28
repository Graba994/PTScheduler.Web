namespace PTScheduler.Application.Interfaces;

/// <summary>Licznik strony trenera: dzienne sumy wejść, zapisów i kontaktów — bez ciasteczek i bez danych osób.</summary>
public interface ISiteStatsService
{
    /// <summary>Dopisuje jedynkę do dzisiejszej sumy. Nie dotyka bazy, więc nie spowalnia strony.</summary>
    void Count(string kind, string key = "");
    /// <summary>Zapisuje zebrane sumy do bazy.</summary>
    Task FlushAsync();
    Task<SiteStatsReport> GetReportAsync(int days);
    Task<int> CleanupAsync();
}

public sealed record SiteStatsDay(DateOnly Day, int Visits, int Results);
public sealed record SiteStatsSource(string Key, int Visits, int Results);

/// <param name="Since">Pierwszy policzony dzień (null — licznik jest jeszcze pusty).</param>
/// <param name="Before">Te same sumy z poprzedniego okresu; null, gdy licznik wtedy jeszcze nie działał.</param>
public sealed record SiteStatsReport(int Days, DateOnly From, DateOnly To, DateOnly? Since, SiteStatsTotals Now, SiteStatsTotals? Before,
    IReadOnlyList<SiteStatsDay> Daily, IReadOnlyList<SiteStatsSource> Sources, IReadOnlyList<(string Goal, int Count)> Goals);

public sealed record SiteStatsTotals(int Visits, int Phone, int Starts, int Bookings, int Classes, int Contacts)
{
    /// <summary>Umówione spotkania, zapisy na zajęcia i zostawione kontakty razem.</summary>
    public int Results => Bookings + Classes + Contacts;
    /// <summary>Ile wejść na 100 kończy się zapisem albo kontaktem.</summary>
    public double? Rate => Visits > 0 ? Math.Min(100d, Results * 100d / Visits) : null;
    public int? PhoneShare => Visits > 0 ? (int)Math.Round(Math.Min(Phone, Visits) * 100d / Visits) : null;
}
