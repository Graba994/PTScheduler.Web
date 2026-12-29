namespace PTScheduler.Portal.Services.Social;

/// <summary>
/// Pytanie „Kogo trenujesz?” w formularzu kontaktowym Meta. Dzięki niemu wiadomo, ile kosztuje jeden trener, a nie jeden formularz.
/// Odpowiedzi nie łączymy z adresem: w bazie zostają same liczby (<see cref="MetaLeadImport.State"/>).
/// </summary>
public static class LeadRole
{
    /// <summary>Klucz pytania w formularzu.</summary>
    public const string Question = "rola";
    /// <summary>„Nie jestem trenerem”.</summary>
    public const string None = "nie";

    public sealed record Option(string Key, string Label);

    public static readonly Option[] All =
    [
        new("klienci", "Klientów 1:1 albo w parach"),
        new("grupy", "Grupy na zajęciach"),
        new("online", "Klientów online"),
        new(None, "Nie jestem trenerem"),
    ];

    /// <summary>Odpowiedź z Meta → klucz. Meta oddaje raz klucz, raz treść odpowiedzi (czasem małymi literami i z podkreśleniami).</summary>
    public static string? Of(string? answer)
    {
        var a = Plain(answer);
        return a.Length == 0 ? null : All.FirstOrDefault(o => a == Plain(o.Key) || a == Plain(o.Label))?.Key;
    }

    /// <summary>Trener, dopóki sam nie zaznaczy, że nim nie jest.</summary>
    public static bool IsTrainer(string? role) => role != None;

    private static string Plain(string? s) => new((s ?? "").Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
}
