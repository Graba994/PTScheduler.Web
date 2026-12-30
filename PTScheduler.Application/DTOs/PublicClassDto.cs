namespace PTScheduler.Application.DTOs;

/// <summary>Termin zajęć grupowych na publicznej stronie: bez nazwisk, tylko liczba wolnych miejsc.</summary>
public sealed record PublicClassDto(int ClassId, string Name, string? Description, string? Location, DateTime Start, int DurationMinutes,
    int Capacity, int Free, bool WaitlistEnabled, decimal? Price, string TrainerUserId, string TrainerName)
{
    public DateTime End => Start.AddMinutes(DurationMinutes);
    public bool CanSignUp => Free > 0 || WaitlistEnabled;

    /// <summary>Stan miejsc słowami; liczbę podajemy dopiero przy końcówce, gdy to pomaga w decyzji.</summary>
    public string SeatsLabel => Free switch
    {
        0 => WaitlistEnabled ? "Komplet · lista rezerwowa" : "Komplet",
        1 => "Ostatnie miejsce",
        2 or 3 => $"Ostatnie {Free} miejsca",
        _ => "Wolne miejsca"
    };
}
