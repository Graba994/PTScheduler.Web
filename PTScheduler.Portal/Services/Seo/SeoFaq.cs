using System.Text.Json;

namespace PTScheduler.Portal.Services.Seo;

/// <summary>Dane strukturalne FAQPage dla Google (pytania i odpowiedzi na stronie).</summary>
public static class SeoFaq
{
    public static string JsonLd(IEnumerable<(string Q, string A)> faq) =>
        "<script type=\"application/ld+json\">" + JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["@context"] = "https://schema.org",
            ["@type"] = "FAQPage",
            ["mainEntity"] = faq.Select(f => new Dictionary<string, object>
            {
                ["@type"] = "Question", ["name"] = f.Q,
                ["acceptedAnswer"] = new Dictionary<string, object> { ["@type"] = "Answer", ["text"] = f.A }
            }).ToArray()
        }) + "</script>"; // JsonSerializer koduje < i >, więc treść nie zamknie bloku <script>
}
