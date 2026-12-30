using PTScheduler.Application.Interfaces;

namespace PTScheduler.Web.Services;

/// <summary>Znaczek „Aplikacja zrobiona w Hantly” w mailach do klientów — gdy plan go wymaga (te same dane co stopka strony).</summary>
public class EmailBadgeSource(PlatformInfoService platform) : IEmailBadgeSource
{
    public (string Text, string Url)? Badge =>
        platform.Cached is { BadgeRequired: true } p ? ($"Aplikacja zrobiona w {p.PlatformName} — zrób swoją", p.BadgeUrl) : null;
}
