using PTScheduler.Portal.Services.Social;

namespace PTScheduler.Portal.Services.Marketing;

/// <summary>
/// „Napisz DEMO w komentarzu”: wezwanie w filmach i opisach + reguła „komentarz → wiadomość”, która odsyła link do demo.
/// Komentarze podbijają zasięg rolki, a link trafia prosto do zainteresowanych — bez masowych wiadomości do obcych.
/// </summary>
public static class DemoCta
{
    public const string Keyword = "DEMO";
    public const string Target = "/demo";

    public const string CaptionLine = "💬 Napisz DEMO w komentarzu — wyślę Ci link do aplikacji demo.";
    public const string PinnedLine = "Napisz DEMO 👇 a wyślę Ci link — zobaczysz Hantly bez zakładania konta.";

    public static string Message(string? promo) =>
        "Cześć! 👋 Tu Hantly. Zobacz aplikację od środka, bez zakładania konta: " + LinkService.Placeholder +
        (string.IsNullOrWhiteSpace(promo) ? "" : $"\n\nJak się spodoba — {promo.Trim()}") +
        "\n\nGdyby coś było niejasne, odpisz tutaj. 💪";

    public const string PublicReply = "Wysłane w wiadomości 📩";

    /// <summary>Polecenie dla scenarzysty: ostatnia scena zachęca do komentarza.</summary>
    public const string PromptRule =
        "Zakończenie: w ostatniej scenie (ad-cta) lektor mówi krótko i wprost, że wystarczy napisać DEMO w komentarzu, a dostanie się link " +
        "(np. „Napisz DEMO w komentarzu — wyślę ci link.”). Przycisk ad-cta: „Napisz DEMO”. Adres strony zostaw w note.";

    /// <summary>Dopisuje wezwanie do opisu posta — przed hasztagami, raz.</summary>
    public static string AddTo(string caption)
    {
        caption ??= "";
        if (caption.Contains($"{Keyword} w komentarzu", StringComparison.OrdinalIgnoreCase)) return caption;
        var tags = caption.IndexOf("\n#", StringComparison.Ordinal);
        return tags >= 0
            ? caption[..tags].TrimEnd() + "\n\n" + CaptionLine + "\n" + caption[tags..]
            : caption.TrimEnd() + "\n\n" + CaptionLine;
    }

    /// <summary>Dopisuje wezwanie do komentarza do przypięcia, raz.</summary>
    public static string AddToPinned(string pinned) =>
        string.IsNullOrWhiteSpace(pinned) ? PinnedLine
        : pinned.Contains(Keyword, StringComparison.Ordinal) ? pinned : pinned.TrimEnd() + "\n\n" + PinnedLine;
}
