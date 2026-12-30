using System.Globalization;
using System.Text.RegularExpressions;
using PTScheduler.Portal.Entities;

namespace PTScheduler.Portal.Services.Social;

/// <summary>
/// Zasady odpowiedzi wysyłanych przez AI bez udziału człowieka: podpis („pisze asystent AI Hantly”), tematy, które zawsze zostają
/// dla człowieka, i kontrola treści. Sprawdza je kod, a nie model — obowiązują nawet wtedy, gdy ktoś spróbuje modelem sterować.
/// Odpowiedzi, które wysyła człowiek (także z podpowiedzi AI), podpisu nie dostają.
/// </summary>
public static partial class AiReply
{
    public const string Name = "asystent AI Hantly";
    public const string Signature = "— pisze asystent AI Hantly";
    /// <summary>Początek pierwszej wiadomości AI w rozmowie: kto pisze i jak poprosić o człowieka.</summary>
    public const string Intro = "Cześć, pisze asystent AI Hantly. Jeśli wolisz rozmowę z człowiekiem, napisz „człowiek”.";
    public const string AskedForHuman = "prosi o rozmowę z człowiekiem";

    public const int MaxLength = 600;
    /// <summary>Tyle odpowiedzi AI na dobę w jednej rozmowie — potem przejmuje człowiek (i nie zapętlimy się z cudzym automatem).</summary>
    public const int MaxPerThread = 3;
    /// <summary>Tyle godzin po odpowiedzi człowieka AI nie wtrąca się do rozmowy.</summary>
    public const int HumanQuietHours = 48;

    private const RegexOptions Rx = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    // ── Podpis ───────────────────────────────────────────────────────

    public static bool IsSigned(string? text) => text?.Contains(Name, StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>Publiczna odpowiedź pod komentarzem — zawsze z podpisem.</summary>
    public static string ForComment(string text) => IsSigned(text) ? text.Trim() : $"{text.Trim()}\n{Signature}";

    /// <summary>Wiadomość prywatna: pierwsza w rozmowie zaczyna się od przedstawienia, następne kończą się podpisem.</summary>
    public static string ForMessage(string text, bool first) =>
        IsSigned(text) ? text.Trim() : first ? $"{Intro}\n\n{text.Trim()}" : $"{text.Trim()}\n{Signature}";

    /// <summary>Treść bez podpisu i przedstawienia (kontekst rozmowy dla modelu).</summary>
    public static string Unsigned(string text) => text.Replace(Intro, "").Replace(Signature, "").Trim();

    // ── Tematy dla człowieka ─────────────────────────────────────────

    private static readonly (Regex Rx, string Reason)[] HumanTopics =
    [
        (new(@"\b(człowiek\w*|czlowiek\w*|konsultant\w*|(żyw|zyw|prawdziw)\w+\s+osob\w+|nie\s+(chcę\s+)?(z\s+)?bot\w*|zadzwo[ńn]\w*|oddzwo[ńn]\w*|prosz[ęe]\s+o\s+(telefon|kontakt))", Rx), AskedForHuman),
        (new(@"\b(faktur\w*|zwrot\w*|reklamacj\w*|obciąż\w*|obciaz\w*|pobra(ł|l|no|li|ło|lo)\w*|nie\s+przeszła\s+płatno\w*|(anulowa|wypowiedz)\w*\s+(abonament|subskrypcj|umow)\w*)", Rx), "pieniądze i rozliczenia"),
        (new(@"\b(rodo|dan(e|ych|ymi)\s+osobow\w*|usu(ń|n|ną|nię|wa)\w*\s+(\w+\s+){0,3}(dan\w+|kont\w+)|wycof\w+\s+zgod\w+)", Rx), "dane osobowe"),
        (new(@"\b(prawnik\w*|pozew|pozwę|sąd(u|em|zie|owy|owa|owe)?\b|uokik|uodo|skarg\w*|oszu(st|k|ś)\w*|umow(a|y|ę|e|ie)\b)", Rx), "umowa, skarga albo sprawa prawna"),
        (new(@"\b(nie\s+(działa|dziala)\w*|nie\s+mogę\s+się\s+zalogowa\w*|zawiesz\w+\s+się|awari\w+|(wyskakuj\w+|mam|pokazuj\w+)\s+(\w+\s+)?bł[ąę]d\w*|błąd\s+(logowani\w+|aplikacji|serwera|przy|podczas))", Rx), "kłopot techniczny"),
        (new(@"\b(kontuzj\w*|boli\b|bóle?\b|lekar\w+|chorob\w*|ciąż(a|y|ę|e)\b|leki\b|operacj\w+)", Rx), "zdrowie"),
    ];

    /// <summary>Temat, na który AI nie odpowiada samo — powód po ludzku, albo null.</summary>
    public static string? HumanTopic(string? text) =>
        string.IsNullOrWhiteSpace(text) ? null : HumanTopics.FirstOrDefault(t => t.Rx.IsMatch(text)).Reason;

    /// <summary>Gotowy tekst reguły „komentarz → wiadomość” (automat, ale nie człowiek i nie AI) — porównujemy to, co jest przed linkiem.</summary>
    public static bool IsRuleText(string text, IEnumerable<string> ruleMessages) => ruleMessages.Any(r =>
    {
        var head = r.Split(LinkService.Placeholder, 2)[0].Trim();
        if (head.Length > 120) head = head[..120];
        return head.Length >= 10 && text.TrimStart().StartsWith(head, StringComparison.OrdinalIgnoreCase);
    });

    /// <summary>Wiadomość od nas napisana ręcznie (nie podpisana przez AI i nie z reguły).</summary>
    public static bool ByHuman(SocialMessage m, IEnumerable<string> ruleMessages) =>
        !m.Inbound && !IsSigned(m.Text) && !IsRuleText(m.Text, ruleMessages);

    /// <summary>Czy AI może odpowiedzieć w tej rozmowie. Null — może; inaczej powód. <paramref name="Handoff"/> — rozmowę trzeba oddać człowiekowi.</summary>
    public static (string Reason, bool Handoff)? ThreadBlock(SocialThread t, IReadOnlyCollection<SocialMessage> messages, IReadOnlyCollection<string> ruleMessages, DateTime now)
    {
        if (t.HumanReason is { Length: > 0 } reason) return ($"Rozmowa dla człowieka: {reason}.", false);
        if (t.Done) return ("Rozmowa jest już obsłużona.", false);
        if (t.LastInboundAt is not { } inboundAt || now - inboundAt >= TimeSpan.FromHours(DmService.ReplyWindowHours))
            return ($"Minęły {DmService.ReplyWindowHours} h od ostatniej wiadomości tej osoby.", false);
        var ordered = messages.OrderBy(m => m.At).ToList();
        if (ordered.LastOrDefault() is not { Inbound: true } last) return ("Ostatnie słowo jest już nasze.", false);
        if (ordered.LastOrDefault(m => ByHuman(m, ruleMessages)) is { } human && now - human.At < TimeSpan.FromHours(HumanQuietHours))
            return ("Rozmowę prowadzi człowiek — asystent się nie wtrąca.", false);
        // Kilka wiadomości pod rząd to jedna wypowiedź — sprawdzamy wszystkie od naszej ostatniej odpowiedzi.
        var turn = ordered.Skip(ordered.FindLastIndex(m => !m.Inbound) + 1).ToList();
        if (turn.Select(m => HumanTopic(m.Text)).FirstOrDefault(r => r is not null) is { } topic) return ($"Temat dla człowieka: {topic}.", true);
        if (last.HasAttachment) return ("W wiadomości jest załącznik, którego asystent nie widzi.", true);
        if (ordered.Count(m => !m.Inbound && IsSigned(m.Text) && now - m.At < TimeSpan.FromHours(24)) >= MaxPerThread)
            return ($"Asystent odpisał już {MaxPerThread} razy w ciągu doby — czas na człowieka.", true);
        return null;
    }

    // ── Kontrola treści ──────────────────────────────────────────────

    /// <summary>
    /// Adres inny niż hantly.pl — także bez „https://”. Treść komentarza pisze obca osoba i może próbować nakłonić model do wklejenia swojego linku.
    /// </summary>
    public static bool HasForeignAddress(string text) => AddressRx().Matches(text).Any(m => !OwnAddressRx().IsMatch(m.Value));

    [GeneratedRegex(@"(?:https?://|www\.)\S*|(?<![\w@.-])[a-z0-9-]+(?:\.[a-z0-9-]+)*\.(?:pl|com|eu|net|org|io|info|biz|link|ly|me|app|shop|site|online|xyz|ru|co)\b", Rx)]
    private static partial Regex AddressRx();
    [GeneratedRegex(@"^(?:https?://)?(?:www\.)?hantly\.pl(?![\w.-])", Rx)] private static partial Regex OwnAddressRx();

    // Obietnice, które muszą mieć pokrycie w faktach — każdy rodzaj porównujemy z tym samym rodzajem („29 miejsc” to nie „29 zł”).
    [GeneratedRegex(@"(?<n>\d[\d\s\u00A0]*(?:[.,]\d+)?)\s*(?:zł|zl|pln|euro?|€)", Rx)] private static partial Regex MoneyRx();
    [GeneratedRegex(@"(?<n>\d+(?:[.,]\d+)?)\s*(?:%|proc\w*)", Rx)] private static partial Regex PercentRx();
    [GeneratedRegex(@"(?<n>\d+)\s*(?:dni|dnia|dzień|tygodn\w+|miesi\w+|mies\.?)\s+(?:za\s+darmo|gratis|bezpłatn\w+|darmow\w+)", Rx)] private static partial Regex FreeRx();
    [GeneratedRegex(@"(?:rabat\w*|zniżk\w*|taniej)\s+(?:o\s+)?(?<n>\d+(?:[.,]\d+)?)(?!\s*(?:zł|zl|pln|%|proc|\d))", Rx)] private static partial Regex BareDiscountRx();

    private static decimal? Number(string raw) =>
        decimal.TryParse(Regex.Replace(raw, @"[\s\u00A0]", "").Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : null;

    private static HashSet<decimal> Values(Regex rx, string text) => rx.Matches(text).Select(m => Number(m.Groups["n"].Value)).OfType<decimal>().ToHashSet();

    /// <summary>Kwota, procent albo darmowy okres, którego nie ma w faktach — taka odpowiedź nie wychodzi (byłaby publiczną obietnicą).</summary>
    public static string? InventedAmount(string reply, string facts)
    {
        foreach (var (claim, source) in new[] { (MoneyRx(), MoneyRx()), (PercentRx(), PercentRx()), (FreeRx(), FreeRx()), (BareDiscountRx(), PercentRx()) })
        {
            var known = Values(source, facts);
            if (claim.Matches(reply).FirstOrDefault(m => Number(m.Groups["n"].Value) is { } n && !known.Contains(n)) is { } invented) return invented.Value.Trim();
        }
        return null;
    }

    /// <summary>Czy odpowiedź może wyjść bez człowieka. Null — tak; inaczej powód.</summary>
    public static string? Problem(string? reply, string facts)
    {
        if (string.IsNullOrWhiteSpace(reply)) return "Odpowiedź jest pusta.";
        if (reply.Trim().Length > MaxLength) return "Odpowiedź jest za długa.";
        if (HasForeignAddress(reply)) return "Odpowiedź z obcym adresem — linki tylko przez {link}.";
        if (DmService.Scrub(reply) != reply) return "Odpowiedź zawiera e-mail albo numer telefonu.";
        if (InventedAmount(reply, facts) is { } amount) return $"„{amount}” nie ma w faktach o Hantly — asystent nie może tego obiecać.";
        return null;
    }
}
