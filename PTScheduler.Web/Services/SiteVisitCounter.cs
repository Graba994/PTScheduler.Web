using PTScheduler.Application.Interfaces;
using PTScheduler.Application.Site;

namespace PTScheduler.Web.Services;

/// <summary>Zamienia otwarcie strony trenera na „+1” w dziennej sumie. Zalogowanych (trenera, klientów) nie liczymy.</summary>
public static class SiteVisitCounter
{
    public static void Record(HttpContext ctx)
    {
        var path = ctx.Request.Path.Value;
        if (!HttpMethods.IsGet(ctx.Request.Method) || path is not ("/" or "/book")) return;
        if (ctx.Response.StatusCode != StatusCodes.Status200OK || ctx.User.Identity?.IsAuthenticated == true) return;
        var h = ctx.Request.Headers;
        if (!SiteVisits.IsVisit(h.Accept, h.UserAgent, h.Referer, ctx.Request.Host.Host, h.CacheControl,
                h["Sec-Purpose"].FirstOrDefault() ?? h["Purpose"].FirstOrDefault(), h["Sec-Fetch-Dest"].FirstOrDefault())) return;
        var stats = ctx.RequestServices.GetRequiredService<ISiteStatsService>();
        stats.Count(SiteStatKinds.Visit, Source(ctx));
        if (SiteVisits.IsPhone(h.UserAgent)) stats.Count(SiteStatKinds.Phone);
    }

    public static string Source(HttpContext ctx)
    {
        var q = ctx.Request.Query;
        return SiteVisits.Source(SiteVisits.FromTag(q[SiteVisits.Tag]) ?? q["utm_source"], ctx.Request.Headers.Referer,
            ctx.Request.Headers.UserAgent, ctx.Request.Host.Host, googleAd: q.ContainsKey("gclid"));
    }
}
