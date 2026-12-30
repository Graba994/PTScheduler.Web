namespace PTScheduler.Domain.Enums;

/// <summary>Rodzaj zajęć grupowych.</summary>
public enum GroupClassKind
{
    /// <summary>Otwarte — stały termin w tygodniu, klienci sami się zapisują (z listą rezerwową).</summary>
    Open = 0,
    /// <summary>Stała mała grupa — ten sam skład co tydzień, wizyty tworzą się same (para = grupa z limitem 2).</summary>
    Fixed = 1
}
