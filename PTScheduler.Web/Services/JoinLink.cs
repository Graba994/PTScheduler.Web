namespace PTScheduler.Web.Services;

/// <summary>Link zaproszenia od trenera dla obecnych klientów: /dolacz/{kod}, kod = początek Id trenera.</summary>
public static class JoinLink
{
    public const string Cookie = "pt_join";

    public static string Code(string trainerId) => trainerId.Length <= 8 ? trainerId : trainerId[..8];

    public static string Url(string baseUri, string trainerId) => $"{baseUri.TrimEnd('/')}/dolacz/{Code(trainerId)}";

    /// <summary>Gotowa wiadomość do wysłania SMS-em, WhatsAppem albo e-mailem.</summary>
    public static string Message(string studio, string url) =>
        $"Cześć! Zapisy na treningi w {studio} są teraz w aplikacji. Załóż konto tutaj: {url} — zobaczysz swoje treningi, karnet i wolne terminy.";
}
