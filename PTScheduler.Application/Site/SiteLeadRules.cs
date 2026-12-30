using System.Net.Mail;

namespace PTScheduler.Application.Site;

/// <summary>Zasady formularza „Zostaw kontakt”: co przyjmujemy i jak długo to trzymamy.</summary>
public static class SiteLeadRules
{
    public static readonly IReadOnlyList<string> Goals = ["Schudnąć", "Nabrać siły", "Wrócić do ruchu", "Mam pytanie"];

    public const int MaxName = 80, MaxMessage = 500;
    public const int MaxPerIpPerHour = 5, MaxPerDay = 60;
    /// <summary>Załatwione znika po 30 dniach, niezałatwione po pół roku (tak samo mówi polityka prywatności).</summary>
    public const int KeepHandledDays = 30, KeepDays = 180;

    /// <summary>Jedno pole „telefon albo e-mail”: rozpoznajemy, co ktoś wpisał.</summary>
    public static (string? Phone, string? Email) ParseContact(string? value)
    {
        var v = (value ?? "").Trim();
        if (v.Length is < 6 or > 120) return (null, null);
        if (v.Contains('@'))
            return MailAddress.TryCreate(v, out var mail) && mail.Address == v && v[(v.IndexOf('@') + 1)..].Contains('.') ? (null, v) : (null, null);
        if (v.Any(c => !char.IsDigit(c) && c is not ('+' or ' ' or '-' or '(' or ')' or '.'))) return (null, null);
        return v.Count(char.IsDigit) is >= 9 and <= 15 ? (v, null) : (null, null);
    }

    /// <summary>Numer do linków tel: i wa.me — same cyfry, polski numer dostaje 48.</summary>
    public static string? Digits(string? phone)
    {
        if (string.IsNullOrWhiteSpace(phone)) return null;
        var d = new string(phone.Where(char.IsDigit).ToArray());
        if (d.StartsWith("00")) d = d[2..];
        return d.Length == 9 ? "48" + d : d.Length > 9 ? d : null;
    }
}
