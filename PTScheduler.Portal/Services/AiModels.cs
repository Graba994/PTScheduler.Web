using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PTScheduler.Portal.Services;

/// <summary>
/// Aktualna lista modeli OpenRouter i dobór mocnych modeli do ról. Nazwy zmieniają się co kilka tygodni, więc nie trzymamy ich w kodzie:
/// bierzemy żywą listę, odrzucamy warianty (mini, obraz, kod, darmowe) i w każdej rodzinie wybieramy najdroższy świeży model poniżej progu ceny —
/// w obrębie jednego dostawcy cena dobrze oddaje klasę modelu.
/// </summary>
public partial class AiModels(IHttpClientFactory http, AiService ai, ILogger<AiModels> logger)
{
    /// <param name="InPerM">USD za milion tokenów wejścia.</param>
    /// <param name="OutPerM">USD za milion tokenów odpowiedzi.</param>
    /// <param name="Sees">Przyjmuje obrazy (reżyser ogląda ilustracje Grafika).</param>
    public sealed record Model(string Id, string Name, DateTime CreatedUtc, decimal InPerM, decimal OutPerM, bool Sees = true)
    {
        public string Family => Id.Split('/')[0];
        public string PriceText => FormattableString.Invariant($"{InPerM:0.##} / {OutPerM:0.##} $ za mln tokenów");
    }

    public sealed record Level(string Key, string Label, string Text, decimal StrongCap, decimal OtherCap);

    public static readonly Level[] Levels =
    [
        new("top", "Najmocniejsze", "Najlepsze pióro i ocena; narada kosztuje najwięcej.", 40m, 16m),
        new("smart", "Rozsądne", "Bardzo dobre modele za ułamek ceny — dobre na co dzień.", 16m, 6m),
    ];

    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static (DateTime At, string Url, List<Model> Items)? _cache;

    public async Task<(List<Model> Models, string? Error)> ListAsync(CancellationToken ct = default)
    {
        var url = ai.ModelsUrl;
        if (_cache is { } c && c.Url == url && DateTime.UtcNow - c.At < TimeSpan.FromHours(6)) return (c.Items, null);
        await Gate.WaitAsync(ct);
        try
        {
            if (_cache is { } again && again.Url == url && DateTime.UtcNow - again.At < TimeSpan.FromHours(6)) return (again.Items, null);
            using var client = http.CreateClient();
            client.Timeout = TimeSpan.FromSeconds(20);
            var items = Parse(await client.GetStringAsync(url, ct));
            if (items.Count == 0) return ([], "OpenRouter zwrócił pustą listę modeli.");
            _cache = (DateTime.UtcNow, url, items);
            return (items, null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException && !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Nie udało się pobrać listy modeli OpenRouter.");
            return ([], "Nie udało się pobrać listy modeli z OpenRouter — spróbuj za chwilę albo wpisz nazwy ręcznie.");
        }
        finally { Gate.Release(); }
    }

    /// <summary>Odczyt listy: tylko modele tekstowe ze znaną ceną (routery mają cenę „-1”).</summary>
    public static List<Model> Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array) return [];
        var list = new List<Model>();
        foreach (var m in data.EnumerateArray())
        {
            if (m.ValueKind != JsonValueKind.Object || !m.TryGetProperty("id", out var id) || id.GetString() is not { Length: > 0 } key || !key.Contains('/')) continue;
            if (!m.TryGetProperty("pricing", out var price) || Price(price, "prompt") is not { } pin || Price(price, "completion") is not { } pout || pin < 0 || pout <= 0) continue;
            if (m.TryGetProperty("architecture", out var arch) && arch.ValueKind == JsonValueKind.Object && arch.TryGetProperty("output_modalities", out var mod)
                && mod.ValueKind == JsonValueKind.Array && mod.EnumerateArray().All(x => x.GetString() != "text")) continue;
            var sees = !m.TryGetProperty("architecture", out var a2) || a2.ValueKind != JsonValueKind.Object || !a2.TryGetProperty("input_modalities", out var inp)
                || inp.ValueKind != JsonValueKind.Array || inp.EnumerateArray().Any(x => x.GetString() == "image"); // brak danych = zakładamy, że widzi
            var created = m.TryGetProperty("created", out var cr) && cr.TryGetInt64(out var unix) ? DateTimeOffset.FromUnixTimeSeconds(unix).UtcDateTime : DateTime.UnixEpoch;
            list.Add(new(key, m.TryGetProperty("name", out var n) && n.GetString() is { Length: > 0 } name ? name : key, created, pin * 1_000_000m, pout * 1_000_000m, sees));
        }
        return list;
    }

    private static decimal? Price(JsonElement pricing, string key)
    {
        if (!pricing.TryGetProperty(key, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number) return v.GetDecimal();
        return decimal.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;
    }

    [GeneratedRegex(@":|(^|[-/._])(mini|nano|lite|small|tiny|flash|haiku|image|audio|codex|code|coder|search|guard|embed|embedding|tts|realtime|online|oss|instruct|vision|research|customtools)([-/._]|$)", RegexOptions.IgnoreCase)]
    private static partial Regex Variant();

    /// <summary>Najmocniejszy świeży model rodziny z odpowiedzią do <paramref name="capOut"/> USD za mln tokenów.</summary>
    public static Model? Strongest(IReadOnlyList<Model> models, string family, decimal capOut, DateTime utcNow, bool sees = false)
    {
        var fit = models.Where(m => m.Family == family && !Variant().IsMatch(m.Id[(family.Length + 1)..]) && m.OutPerM <= capOut && (m.Sees || !sees)).ToList();
        // świeże (ok. 8 miesięcy) mają pierwszeństwo — starszy droższy model bywa słabszy od nowego
        var fresh = fit.Where(m => m.CreatedUtc > utcNow.AddDays(-240)).ToList();
        return (fresh.Count > 0 ? fresh : fit).OrderByDescending(m => m.OutPerM).ThenByDescending(m => m.CreatedUtc).FirstOrDefault();
    }

    /// <summary>Model dla każdej roli: pierwsza rodzina z listy roli, która ma coś w tym progu ceny.</summary>
    public static Dictionary<string, Model> Suggest(IReadOnlyList<Model> models, Level level, DateTime utcNow)
    {
        var picked = new Dictionary<string, Model>();
        foreach (var r in Studio.CrewRules.Roles)
            if (r.Families.Select(f => Strongest(models, f, r.Strong ? level.StrongCap : level.OtherCap, utcNow, sees: r.Key == Studio.CrewRules.Director)).FirstOrDefault(m => m is not null) is { } m)
                picked[r.Key] = m;
        return picked;
    }

    // Orientacyjne zużycie jednej narady nad pełnym filmem: ile razy rola zabiera głos i ile czyta/pisze (tokeny, z namysłem).
    private static readonly Dictionary<string, (int Calls, int In, int Out)> Usage = new()
    {
        [Studio.CrewRules.Writer] = (3, 9000, 5000), [Studio.CrewRules.Director] = (4, 4500, 1500), [Studio.CrewRules.Artist] = (1, 3000, 1500), [Studio.CrewRules.Trainer] = (2, 3500, 1000),
        [Studio.CrewRules.Critic] = (3, 9000, 1800), [Studio.CrewRules.VoiceDirector] = (1, 2000, 1200),
    };

    /// <summary>Szacunek kosztu narady w USD (role bez znanej ceny pomijamy).</summary>
    public static decimal Estimate(IReadOnlyDictionary<string, string> roleModels, IReadOnlyList<Model> models) =>
        roleModels.Sum(r => models.FirstOrDefault(m => m.Id == r.Value) is { } m && Usage.TryGetValue(r.Key, out var u)
            ? u.Calls * (u.In * m.InPerM + u.Out * m.OutPerM) / 1_000_000m : 0m);
}
