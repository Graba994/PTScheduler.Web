namespace PTScheduler.Application.Interfaces;

/// <summary>
/// Stopka „Aplikacja zrobiona w Hantly” w e-mailach do klientów — tylko w planach, w których znaczek jest obowiązkowy
/// (jak na publicznej stronie). Link prowadzi na stronę platformy z poleceniem tego trenera.
/// </summary>
public interface IEmailBadgeSource
{
    /// <summary>Tekst i adres znaczka albo null (wyższy plan, brak połączenia z platformą).</summary>
    (string Text, string Url)? Badge { get; }
}
