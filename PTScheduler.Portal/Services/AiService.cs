using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using PTScheduler.Portal.Data;
using PTScheduler.Portal.Entities;
using K = PTScheduler.Portal.Services.SiteSettingsService.Keys;

namespace PTScheduler.Portal.Services;

/// <summary>
/// Wywołania modeli AI przez OpenRouter (jeden klucz, wiele modeli — model to jedno ustawienie).
/// Pilnuje włącznika i miesięcznego budżetu, a każde wywołanie zapisuje w AiUsageLogs (tokeny, koszt, błąd).
/// </summary>
public class AiService(
    IDbContextFactory<PortalDbContext> dbFactory,
    SiteSettingsService settings,
    IDataProtectionProvider dataProtection,
    IHttpClientFactory httpFactory,
    IConfiguration config,
    ILogger<AiService> logger)
{
    private const string DefaultEndpoint = "https://openrouter.ai/api/v1/chat/completions";
    /// <summary>Adres API (w testach lokalnych można podmienić przez Ai:Endpoint).</summary>
    private string Endpoint => config.GetValue<string>("Ai:Endpoint") is { Length: > 0 } e ? e : DefaultEndpoint;
    private IDataProtector Secrets => dataProtection.CreateProtector("ai-api-key");

    public sealed record Result(string? Text, string? Error, decimal CostUsd, string Model);

    public async Task<string?> GetApiKeyAsync()
    {
        var raw = await settings.GetAsync(K.AiApiKey);
        if (string.IsNullOrEmpty(raw)) return null;
        try { return Secrets.Unprotect(raw); }
        catch (CryptographicException)
        {
            logger.LogWarning("Nie da się odszyfrować klucza AI — klucze Data Protection się zmieniły. Wpisz klucz ponownie w Panelu.");
            return null;
        }
    }

    public Task SetApiKeyAsync(string? key) =>
        settings.SetAsync(K.AiApiKey, string.IsNullOrWhiteSpace(key) ? "" : Secrets.Protect(key.Trim()));

    public async Task<bool> HasApiKeyAsync() => !string.IsNullOrEmpty(await settings.GetAsync(K.AiApiKey));

    public async Task<decimal> SpentThisMonthUsdAsync()
    {
        var start = new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.AiUsageLogs.Where(l => l.CreatedAt >= start).SumAsync(l => (decimal?)l.CostUsd) ?? 0m;
    }

    public const string SwitchedOffReason = "AI jest wyłączone.";

    /// <summary>
    /// Zapytanie odrzucone, bo AI nie może działać (brak klucza, modelu, budżetu) — trafia do dziennika jako błąd,
    /// żeby monitor AI i właściciel widzieli, że funkcje próbują i nie dostają odpowiedzi. Świadome wyłączenie pomijamy.
    /// </summary>
    private async Task LogRefusedAsync(string feature, int? tenantId, string model, string reason)
    {
        if (reason == SwitchedOffReason) return;
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync();
            db.AiUsageLogs.Add(new AiUsageLog { TenantId = tenantId, Feature = feature, Model = model, Ok = false, Error = reason });
            await db.SaveChangesAsync();
        }
        catch (Exception ex) { logger.LogWarning(ex, "Nie udało się zapisać odrzuconego wywołania AI."); }
    }

    /// <summary>Czy AI może teraz odpowiadać: włącznik, klucz, model i budżet. Null = tak, inaczej powód.</summary>
    public async Task<string?> UnavailableReasonAsync(bool ignoreSwitch = false)
    {
        var s = await settings.GetAllAsync(K.AiEnabled, K.AiModel, K.AiMonthlyBudgetUsd);
        if (!ignoreSwitch && s[K.AiEnabled] != "true") return SwitchedOffReason;
        if (!await HasApiKeyAsync()) return "Brak klucza OpenRouter.";
        if (string.IsNullOrWhiteSpace(s[K.AiModel])) return "Nie wybrano modelu.";
        if (decimal.TryParse(s[K.AiMonthlyBudgetUsd], System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var budget)
            && budget > 0 && await SpentThisMonthUsdAsync() >= budget)
            return $"Wyczerpany budżet miesięczny ({budget:0.##} $).";
        return null;
    }

    /// <summary>Plan studia ma asystenta AI i nie wyczerpał limitu akcji w tym miesiącu. Null = może, inaczej powód.</summary>
    public async Task<string?> TenantUnavailableReasonAsync(int tenantId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var tenant = await db.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.Id == tenantId);
        if (tenant is null || await PlanFeatureCatalog.EffectiveAsync(db, tenant) is not { } plan) return null;
        if (!plan.AiAssistant || plan.MaxAiActionsPerMonth <= 0) return "Asystent AI nie jest dostępny w planie studia.";
        if (plan.MaxAiActionsPerMonth >= PlanFeatureCatalog.Unlimited) return null;
        var start = new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var used = await db.AiUsageLogs.CountAsync(l => l.TenantId == tenantId && l.Ok && l.CreatedAt >= start);
        return used >= plan.MaxAiActionsPerMonth ? $"Wykorzystano limit akcji AI w tym miesiącu ({plan.MaxAiActionsPerMonth})." : null;
    }

    /// <summary>
    /// Treść zapytania do OpenRouter. <paramref name="effort"/> („low”, „medium”, „high”) — ile model ma się zastanowić;
    /// podajemy tylko, gdy ktoś o to prosi, bo namysł zużywa limit odpowiedzi.
    /// </summary>
    internal static Dictionary<string, object> Payload(string model, string system, object userContent, int maxTokens, string? effort)
    {
        var body = new Dictionary<string, object>
        {
            ["model"] = model,
            ["messages"] = new object[] { new { role = "system", content = system }, new { role = "user", content = userContent } },
            ["max_tokens"] = maxTokens,
            ["temperature"] = 0.7,
            ["usage"] = new { include = true },
        };
        if (!string.IsNullOrWhiteSpace(effort)) body["reasoning"] = new { effort };
        return body;
    }

    /// <summary>Lista modeli dostawcy — ten sam serwer co zapytania (/chat/completions → /models).</summary>
    public string ModelsUrl => Endpoint.Replace("/chat/completions", "/models", StringComparison.Ordinal);

    /// <summary>
    /// Jedno krótkie zapytanie do modelu. Zwraca tekst albo błąd (nigdy wyjątek) — wywołujący
    /// ma zawsze gotowy tekst zapasowy. <paramref name="ignoreSwitch"/> = test z Panelu przy wyłączonym AI.
    /// </summary>
    /// <param name="imagesJpegBase64">Obrazy JPEG (base64) dołączone do wiadomości użytkownika — dla modeli, które widzą obrazy
    /// (np. opis zrzutów ekranu, kontrola klatek filmu). Bez obrazów wiadomość jest zwykłym tekstem.</param>
    public async Task<Result> CompleteAsync(string feature, int? tenantId, string system, string user,
        int maxTokens = 220, bool ignoreSwitch = false, CancellationToken ct = default, string? modelOverride = null, int timeoutSeconds = 25,
        IReadOnlyList<string>? imagesJpegBase64 = null, string? reasoningEffort = null)
    {
        object userContent = imagesJpegBase64 is not { Count: > 0 } images ? user
            : new object[] { new { type = "text", text = user } }
                .Concat(images.Select(b64 => (object)new { type = "image_url", image_url = new { url = "data:image/jpeg;base64," + b64 } }))
                .ToArray();
        // Model z ustawień; moduł (np. Studio reklam) może mieć własny — pusty = ten z ustawień AI.
        var model = string.IsNullOrWhiteSpace(modelOverride) ? (await settings.GetAsync(K.AiModel)).Trim() : modelOverride.Trim();
        if (await UnavailableReasonAsync(ignoreSwitch) is { } reason)
        {
            await LogRefusedAsync(feature, tenantId, model, reason);
            return new(null, reason, 0, model);
        }
        // Limit planu studia — wywołujący ma tekst zapasowy, więc bez AI wszystko dalej działa.
        if (!ignoreSwitch && tenantId is int tid && await TenantUnavailableReasonAsync(tid) is { } planReason) return new(null, planReason, 0, model);
        var key = await GetApiKeyAsync();
        if (string.IsNullOrEmpty(key)) return new(null, "Brak klucza OpenRouter.", 0, model);

        var log = new AiUsageLog { TenantId = tenantId, Feature = feature, Model = model };
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, Endpoint)
            {
                Content = JsonContent.Create(Payload(model, system, userContent, maxTokens, reasoningEffort))
            };
            req.Headers.Authorization = new("Bearer", key);
            if (config.GetValue<string>("Portal:PublicUrl") is { Length: > 0 } site) req.Headers.TryAddWithoutValidation("HTTP-Referer", site);
            req.Headers.TryAddWithoutValidation("X-Title", await settings.GetAsync(K.BrandName) is { Length: > 0 } brand ? brand : ReferralService.PlatformName);

            var http = httpFactory.CreateClient();
            http.Timeout = TimeSpan.FromSeconds(Math.Clamp(timeoutSeconds, 10, 300));
            using var resp = await http.SendAsync(req, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                log.Error = $"HTTP {(int)resp.StatusCode}: {Trim(ErrorMessage(body), 400)}";
                return new(null, log.Error, 0, model);
            }

            var parsed = JsonSerializer.Deserialize<ChatResponse>(body);
            log.PromptTokens = parsed?.Usage?.PromptTokens ?? 0;
            log.CompletionTokens = parsed?.Usage?.CompletionTokens ?? 0;
            log.CostUsd = parsed?.Usage?.Cost ?? await EstimateAsync(log.PromptTokens, log.CompletionTokens);
            var text = parsed?.Choices?.FirstOrDefault()?.Message?.Content?.Trim();
            if (string.IsNullOrEmpty(text))
            {
                log.Error = "Pusta odpowiedź modelu.";
                return new(null, log.Error, log.CostUsd, model);
            }
            log.Ok = true;
            return new(text, null, log.CostUsd, model);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            log.Error = ex is TaskCanceledException ? "Przekroczony czas odpowiedzi." : Trim(ex.Message, 400);
            return new(null, log.Error, 0, model);
        }
        finally
        {
            try
            {
                await using var db = await dbFactory.CreateDbContextAsync(CancellationToken.None);
                db.AiUsageLogs.Add(log);
                await db.SaveChangesAsync(CancellationToken.None);
            }
            catch (Exception ex) { logger.LogWarning(ex, "Nie udało się zapisać wywołania AI w dzienniku."); }
        }
    }

    public sealed record ImageResult(byte[]? Data, string? Error, decimal CostUsd, string Model, string? Text = null);

    /// <summary>
    /// Obraz z modelu AI (OpenRouter, odpowiedź z „modalities: image”). <paramref name="references"/> — obrazy wzorcowe
    /// (np. Hantelek), na których model ma się oprzeć. Zwraca bajty obrazu albo błąd (nigdy wyjątek); każde wywołanie trafia do dziennika AI.
    /// </summary>
    public async Task<ImageResult> ImageAsync(string feature, string prompt, string model, string aspectRatio, string? imageSize,
        IReadOnlyList<byte[]>? references = null, CancellationToken ct = default)
    {
        model = model.Trim();
        if (string.IsNullOrEmpty(model)) return new(null, "Nie wybrano modelu do obrazów.", 0, model);
        if (await UnavailableReasonAsync() is { } reason)
        {
            await LogRefusedAsync(feature, null, model, reason);
            return new(null, reason, 0, model);
        }
        var key = await GetApiKeyAsync();
        if (string.IsNullOrEmpty(key)) return new(null, "Brak klucza OpenRouter.", 0, model);

        object content = references is not { Count: > 0 } refs ? prompt
            : new object[] { new { type = "text", text = prompt } }
                .Concat(refs.Select(b => (object)new { type = "image_url", image_url = new { url = $"data:{ImageMime(b)};base64," + Convert.ToBase64String(b) } }))
                .ToArray();
        var log = new AiUsageLog { Feature = feature, Model = model };
        try
        {
            var imageConfig = new Dictionary<string, string> { ["aspect_ratio"] = aspectRatio };
            if (imageSize is "1K" or "2K" or "4K") imageConfig["image_size"] = imageSize;
            using var req = new HttpRequestMessage(HttpMethod.Post, Endpoint)
            {
                Content = JsonContent.Create(new
                {
                    model,
                    messages = new object[] { new { role = "user", content } },
                    modalities = new[] { "image", "text" },
                    image_config = imageConfig,
                    usage = new { include = true }
                })
            };
            req.Headers.Authorization = new("Bearer", key);
            if (config.GetValue<string>("Portal:PublicUrl") is { Length: > 0 } site) req.Headers.TryAddWithoutValidation("HTTP-Referer", site);
            req.Headers.TryAddWithoutValidation("X-Title", await settings.GetAsync(K.BrandName) is { Length: > 0 } brand ? brand : ReferralService.PlatformName);

            var http = httpFactory.CreateClient();
            http.Timeout = TimeSpan.FromSeconds(240);
            using var resp = await http.SendAsync(req, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                log.Error = $"HTTP {(int)resp.StatusCode}: {Trim(ErrorMessage(body), 400)}";
                return new(null, log.Error, 0, model);
            }
            var (data, text, cost, prompts, completions) = ParseImage(body);
            log.PromptTokens = prompts;
            log.CompletionTokens = completions;
            log.CostUsd = cost;
            if (data is null)
            {
                log.Error = string.IsNullOrWhiteSpace(text) ? "Model nie zwrócił obrazu." : "Model nie zwrócił obrazu: " + Trim(text, 300);
                return new(null, log.Error, cost, model, text);
            }
            log.Ok = true;
            return new(data, null, cost, model, text);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or FormatException)
        {
            log.Error = ex is TaskCanceledException ? "Przekroczony czas odpowiedzi." : Trim(ex.Message, 400);
            return new(null, log.Error, 0, model);
        }
        finally
        {
            try
            {
                await using var db = await dbFactory.CreateDbContextAsync(CancellationToken.None);
                db.AiUsageLogs.Add(log);
                await db.SaveChangesAsync(CancellationToken.None);
            }
            catch (Exception ex) { logger.LogWarning(ex, "Nie udało się zapisać wywołania AI w dzienniku."); }
        }
    }

    /// <summary>Pierwszy obraz z odpowiedzi (message.images[].image_url.url jako data URL), tekst modelu i koszt.</summary>
    public static (byte[]? Data, string? Text, decimal Cost, int Prompt, int Completion) ParseImage(string body)
    {
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        decimal cost = 0; int prompt = 0, completion = 0;
        if (root.TryGetProperty("usage", out var u) && u.ValueKind == JsonValueKind.Object)
        {
            if (u.TryGetProperty("cost", out var c) && c.ValueKind == JsonValueKind.Number) cost = c.GetDecimal();
            if (u.TryGetProperty("prompt_tokens", out var pt) && pt.ValueKind == JsonValueKind.Number) prompt = pt.GetInt32();
            if (u.TryGetProperty("completion_tokens", out var ctk) && ctk.ValueKind == JsonValueKind.Number) completion = ctk.GetInt32();
        }
        if (!root.TryGetProperty("choices", out var choices) || choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() == 0
            || !choices[0].TryGetProperty("message", out var msg))
            return (null, null, cost, prompt, completion);
        var text = msg.TryGetProperty("content", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
        if (msg.TryGetProperty("images", out var images) && images.ValueKind == JsonValueKind.Array)
            foreach (var img in images.EnumerateArray())
                if (img.TryGetProperty("image_url", out var iu) && iu.TryGetProperty("url", out var url) && url.GetString() is { } s
                    && s.StartsWith("data:image/", StringComparison.Ordinal) && s.IndexOf(";base64,", StringComparison.Ordinal) is var i and > 0)
                    return (Convert.FromBase64String(s[(i + 8)..]), text, cost, prompt, completion);
        return (null, text, cost, prompt, completion);
    }

    private static string ImageMime(byte[] d) =>
        d.Length > 4 && d[0] == 0x89 && d[1] == 'P' ? "image/png" : d.Length > 12 && d[0] == 'R' && d[8] == 'W' ? "image/webp" : "image/jpeg";

    private async Task<decimal> EstimateAsync(int prompt, int completion)
    {
        var s = await settings.GetAllAsync(K.AiPriceInputPerM, K.AiPriceOutputPerM);
        static decimal P(string v) => decimal.TryParse(v, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : 0m;
        return Math.Round((prompt * P(s[K.AiPriceInputPerM]) + completion * P(s[K.AiPriceOutputPerM])) / 1_000_000m, 6);
    }

    private static string ErrorMessage(string body)
    {
        try { return JsonDocument.Parse(body).RootElement.GetProperty("error").GetProperty("message").GetString() ?? body; }
        catch { return body; }
    }

    private static string Trim(string s, int max) => s.Length <= max ? s : s[..max];

    private sealed class ChatResponse
    {
        [JsonPropertyName("choices")] public List<Choice>? Choices { get; set; }
        [JsonPropertyName("usage")] public UsageInfo? Usage { get; set; }
    }
    private sealed class Choice { [JsonPropertyName("message")] public Msg? Message { get; set; } }
    private sealed class Msg { [JsonPropertyName("content")] public string? Content { get; set; } }
    private sealed class UsageInfo
    {
        [JsonPropertyName("prompt_tokens")] public int PromptTokens { get; set; }
        [JsonPropertyName("completion_tokens")] public int CompletionTokens { get; set; }
        [JsonPropertyName("cost")] public decimal? Cost { get; set; }
    }
}
