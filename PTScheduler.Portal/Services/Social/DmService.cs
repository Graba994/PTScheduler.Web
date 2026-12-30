using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using PTScheduler.Portal.Data;
using PTScheduler.Portal.Entities;
using K = PTScheduler.Portal.Services.SiteSettingsService.Keys;

namespace PTScheduler.Portal.Services.Social;

/// <summary>
/// Wspólna skrzynka wiadomości prywatnych (Instagram + Messenger strony) i reguły „komentarz → wiadomość”.
/// Odpowiada człowiek (AI podpowiada) albo — gdy właściciel na to pozwoli — asystent AI, zawsze podpisany i w granicach <see cref="AiReply"/>.
/// Reguły wysyłają gotowy tekst ustawiony przez administratora.
/// Do AI idą same treści wiadomości bez nazw, e-maili i numerów telefonów. Wiadomości starsze niż 180 dni są usuwane.
/// </summary>
public partial class DmService(
    IDbContextFactory<PortalDbContext> dbFactory,
    MessagesClient client,
    InstagramService ig,
    InstagramAi ai,
    LinkService links,
    SiteSettingsService settings,
    IDataProtectionProvider dataProtection,
    ILogger<DmService> logger)
{
    public const int ReplyWindowHours = 24;
    public const int RetentionDays = 180;
    /// <summary>Instagram pozwala na prywatną odpowiedź do 7 dni od komentarza.</summary>
    public const int PrivateReplyDays = 7;
    private const int MaxRulesPerRun = 20;

    private IDataProtector Secrets => dataProtection.CreateProtector("instagram");
    private string? Unprotect(string? raw)
    {
        if (string.IsNullOrEmpty(raw)) return null;
        try { return Secrets.Unprotect(raw); } catch (CryptographicException) { return null; }
    }

    // ── Skrzynki ─────────────────────────────────────────────────────

    /// <summary>Połączone skrzynki: Instagram (przez stronę albo logowanie Instagramem) i Messenger każdej strony.</summary>
    public async Task<List<MessagesClient.Box>> BoxesAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var boxes = new List<MessagesClient.Box>();
        var pages = await db.SocialChannels.AsNoTracking().Where(c => c.Platform == SocialPlatform.Facebook && c.Enabled && c.ExternalId != null).ToListAsync();
        if (await db.InstagramAccounts.AsNoTracking().OrderBy(a => a.Id).FirstOrDefaultAsync() is { } a && Unprotect(a.Token) is { } igToken)
        {
            if (a.Provider == "facebook")
            {
                var pageId = a.PageId ?? pages.FirstOrDefault()?.ExternalId;
                if (pageId is not null) boxes.Add(MessagesClient.Box.InstagramViaPage(client.FacebookGraph, pageId, a.IgUserId, igToken));
            }
            else boxes.Add(MessagesClient.Box.InstagramLogin(client.InstagramGraph, a.IgUserId, igToken));
        }
        foreach (var p in pages)
            if (Unprotect(p.Token) is { } t) boxes.Add(MessagesClient.Box.Messenger(client.FacebookGraph, p.ExternalId!, t));
        return boxes;
    }

    /// <summary>Błąd ostatniego pobrania (np. brak uprawnień do wiadomości) — pokazujemy w skrzynce.</summary>
    public async Task<string?> LastErrorAsync() => await settings.GetAsync(K.DmLastError) is { Length: > 0 } e ? e : null;

    // ── Pobieranie ───────────────────────────────────────────────────

    public async Task<(int New, string? Error)> SyncAsync(CancellationToken ct = default)
    {
        var boxes = await BoxesAsync();
        var added = 0;
        var errors = new List<string>();
        foreach (var box in boxes)
        {
            try
            {
                var conversations = await client.ConversationsAsync(box, ct);
                added += await StoreAsync(box, conversations, ct);
            }
            catch (InstagramApiException ex)
            {
                errors.Add($"{(box.Platform == "facebook" ? "Messenger" : "Instagram")}: {ex.Message}");
                logger.LogInformation("Wiadomości {Platform}: {Message}", box.Platform, ex.Message);
            }
        }
        var error = errors.Count > 0 ? string.Join(" ", errors) : null;
        await settings.SetAsync(K.DmLastError, error ?? "");
        return (added, boxes.Count == 0 ? "Połącz Instagram albo stronę na Facebooku w zakładce Kanały." : error);
    }

    /// <summary>Zapis rozmów: nowe wiadomości, stan „nieprzeczytane” i „do odpowiedzi” po wiadomości od osoby.</summary>
    public async Task<int> StoreAsync(MessagesClient.Box box, List<MessagesClient.Conversation> conversations, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var ruleTexts = await db.CommentRules.AsNoTracking().Select(r => r.Message).ToListAsync(ct);
        var fresh = DateTime.UtcNow.AddHours(-ReplyWindowHours);
        var added = 0;
        foreach (var c in conversations)
        {
            var thread = await db.SocialThreads.FirstOrDefaultAsync(t => t.Platform == box.Platform && t.ExternalId == c.Id, ct);
            if (thread is null)
            {
                thread = new SocialThread { Platform = box.Platform, ExternalId = c.Id, Done = true };
                db.SocialThreads.Add(thread);
                await db.SaveChangesAsync(ct);
            }
            thread.ParticipantId = c.ParticipantId;
            thread.ParticipantName = Clip(c.ParticipantName, 120);
            var ids = c.Messages.Select(m => m.Id).ToList();
            var known = await db.SocialMessages.Where(m => ids.Contains(m.Id)).Select(m => m.Id).ToListAsync(ct);
            foreach (var m in c.Messages.Where(m => m.Id.Length > 0 && !known.Contains(m.Id)))
            {
                var inbound = m.FromId != box.OwnId;
                db.SocialMessages.Add(new SocialMessage
                {
                    Id = Clip(m.Id, 200), ThreadId = thread.Id, Inbound = inbound, At = m.At, HasAttachment = m.HasAttachment,
                    Text = Clip(m.Text.Length > 0 ? m.Text : m.HasAttachment ? "[załącznik]" : "", 4000)
                });
                added++;
                // Prośba o człowieka albo temat, na który AI nie odpowiada — rozmowa trafia do właściciela (e-mail wysyła HandoffNotifier).
                if (inbound && m.At > fresh && thread.HumanReason is null && AiReply.HumanTopic(m.Text) is { } reason) MarkForHuman(thread, reason);
                // Odpisał człowiek (np. z telefonu) — sprawa w jego rękach.
                else if (!inbound && !AiReply.IsSigned(m.Text) && !AiReply.IsRuleText(m.Text, ruleTexts)) ClearHuman(thread);
                if (inbound && m.At >= (thread.LastInboundAt ?? DateTime.MinValue))
                {
                    thread.LastInboundAt = m.At;
                    thread.Unread = true;
                    thread.Done = false;
                    thread.Suggestion = null;
                }
            }
            if (c.Messages.Count > 0)
            {
                var last = c.Messages[^1];
                if (last.At >= thread.LastMessageAt)
                {
                    thread.LastMessageAt = last.At;
                    thread.Snippet = Clip(last.Text.Length > 0 ? last.Text : "[załącznik]", 200);
                    // Ostatnie słowo nasze (np. odpowiedź z telefonu) — rozmowa obsłużona.
                    if (last.FromId == box.OwnId) { thread.Done = true; thread.Unread = false; }
                }
            }
        }
        await db.SaveChangesAsync(ct);
        return added;
    }

    // ── Skrzynka w panelu ────────────────────────────────────────────

    public async Task<List<SocialThread>> ThreadsAsync(bool openOnly)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var q = db.SocialThreads.AsNoTracking();
        if (openOnly) q = q.Where(t => !t.Done);
        return await q.OrderByDescending(t => t.LastMessageAt).Take(100).ToListAsync();
    }

    public async Task<int> OpenCountAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.SocialThreads.CountAsync(t => !t.Done);
    }

    public async Task<List<SocialMessage>> MessagesAsync(int threadId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        if (await db.SocialThreads.FirstOrDefaultAsync(t => t.Id == threadId && t.Unread) is { } unread)
        {
            unread.Unread = false;
            await db.SaveChangesAsync();
        }
        return await db.SocialMessages.AsNoTracking().Where(m => m.ThreadId == threadId).OrderBy(m => m.At).ToListAsync();
    }

    private static void MarkForHuman(SocialThread t, string reason) => (t.HumanReason, t.HumanNotifiedAt) = (Clip(reason, 120), null);
    private static void ClearHuman(SocialThread t) => (t.HumanReason, t.HumanNotifiedAt) = (null, null);

    /// <summary>Oddaje rozmowę człowiekowi: zostaje „do odpowiedzi”, asystent AI milczy, właściciel dostaje e-mail.</summary>
    public async Task HandOffAsync(int threadId, string reason, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (await db.SocialThreads.FirstOrDefaultAsync(t => t.Id == threadId, ct) is not { HumanReason: null } t) return;
        MarkForHuman(t, reason);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Rozmowa z ostatnimi wiadomościami (najstarsze pierwsze) i tekstami reguł — do oceny, czy może odpisać AI.</summary>
    public async Task<(SocialThread? Thread, List<SocialMessage> Messages, List<string> RuleTexts)> ContextAsync(int threadId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var t = await db.SocialThreads.AsNoTracking().FirstOrDefaultAsync(x => x.Id == threadId, ct);
        var last = await db.SocialMessages.AsNoTracking().Where(m => m.ThreadId == threadId).OrderByDescending(m => m.At).Take(20).ToListAsync(ct);
        last.Reverse();
        return (t, last, await db.CommentRules.AsNoTracking().Select(r => r.Message).ToListAsync(ct));
    }

    /// <summary>
    /// Odpowiedź asystenta AI: sprawdza rozmowę tuż przed wysłaniem (mógł już odpisać człowiek), podpisuje i wysyła.
    /// Gdy temat jest dla człowieka — oddaje rozmowę.
    /// </summary>
    public async Task<(bool Ok, string Message)> AiReplyAsync(int threadId, string text, string facts, CancellationToken ct = default)
    {
        var (t, messages, rules) = await ContextAsync(threadId, ct);
        if (t is null) return (false, "Nie ma takiej rozmowy.");
        if (AiReply.ThreadBlock(t, messages, rules, DateTime.UtcNow) is { } block)
        {
            if (block.Handoff) await HandOffAsync(threadId, block.Reason.TrimEnd('.'), ct);
            return (false, block.Reason);
        }
        if (AiReply.Problem(text, facts) is { } problem) return (false, problem);
        return await SendAsync(threadId, AiReply.ForMessage(text, first: !messages.Any(m => !m.Inbound && AiReply.IsSigned(m.Text))), ct, byAi: true);
    }

    public static bool CanReply(SocialThread t) => t.LastInboundAt is { } at && DateTime.UtcNow - at < TimeSpan.FromHours(ReplyWindowHours);

    public async Task SetDoneAsync(int threadId, bool done)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        await db.SocialThreads.Where(t => t.Id == threadId).ExecuteUpdateAsync(u => u.SetProperty(t => t.Done, done).SetProperty(t => t.Unread, false));
        if (done) await db.SocialThreads.Where(t => t.Id == threadId).ExecuteUpdateAsync(u => u.SetProperty(t => t.HumanReason, (string?)null).SetProperty(t => t.HumanNotifiedAt, (DateTime?)null));
    }

    /// <summary>Odpowiedź człowieka z panelu — kończy też sprawę „dla człowieka”.</summary>
    public async Task<(bool Ok, string Message)> ReplyAsync(int threadId, string text, CancellationToken ct = default)
    {
        var r = await SendAsync(threadId, text, ct);
        if (!r.Ok) return r;
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (await db.SocialThreads.FirstOrDefaultAsync(x => x.Id == threadId && x.HumanReason != null, ct) is { } t)
        {
            ClearHuman(t);
            await db.SaveChangesAsync(ct);
        }
        return r;
    }

    private async Task<(bool Ok, string Message)> SendAsync(int threadId, string text, CancellationToken ct, bool byAi = false)
    {
        text = (text ?? "").Trim();
        if (text.Length == 0) return (false, "Wpisz odpowiedź.");
        if (text.Length > 1000) return (false, "Wiadomość może mieć najwyżej 1000 znaków.");
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var t = await db.SocialThreads.FirstOrDefaultAsync(x => x.Id == threadId, ct);
        if (t is null) return (false, "Nie ma takiej rozmowy.");
        if (!CanReply(t)) return (false, $"Minęło {ReplyWindowHours} h od ostatniej wiadomości tej osoby — Meta nie pozwala już odpowiedzieć z Portalu. Odpisz w aplikacji Instagram/Messenger.");
        var box = (await BoxesAsync()).FirstOrDefault(b => b.Platform == t.Platform);
        if (box is null) return (false, "Skrzynka nie jest połączona — sprawdź zakładkę Kanały.");
        if (text.Contains(LinkService.Placeholder, StringComparison.OrdinalIgnoreCase))
        {
            // Asystent AI zaprasza do demo (działa też przed startem zapisów) i ma własny link — widać, ile z jego odpowiedzi jest wejść.
            var link = byAi ? await links.FixedAsync("dm", "Wiadomości prywatne — asystent AI", "/demo", own: true)
                : await links.FixedAsync("dm", "Wiadomości prywatne — odpowiedzi", "/register");
            text = Regex.Replace(text, Regex.Escape(LinkService.Placeholder), links.Url(link.Code), RegexOptions.IgnoreCase);
        }
        try
        {
            var id = await client.SendAsync(box, t.ParticipantId, text, ct);
            db.SocialMessages.Add(new SocialMessage { Id = id ?? $"local-{Guid.NewGuid():N}", ThreadId = t.Id, Inbound = false, Text = Clip(text, 4000), At = DateTime.UtcNow });
            t.LastMessageAt = DateTime.UtcNow;
            t.Snippet = Clip(text, 200);
            t.Done = true;
            t.Unread = false;
            t.Suggestion = null;
            await db.SaveChangesAsync(ct);
            return (true, "Wysłano.");
        }
        catch (InstagramApiException ex) { return (false, ex.Message); }
    }

    // ── Podpowiedź AI ────────────────────────────────────────────────

    [GeneratedRegex(@"[\w.+-]+@[\w-]+\.[\w.-]+")] private static partial Regex EmailRx();
    [GeneratedRegex(@"(?<!\w)(\+?\d[\d \-]{7,}\d)")] private static partial Regex PhoneRx();

    /// <summary>Bez e-maili i numerów telefonów — tak treść idzie do AI.</summary>
    public static string Scrub(string text) => PhoneRx().Replace(EmailRx().Replace(text, "[e-mail]"), "[telefon]");

    public async Task<(string? Text, string? Error)> SuggestAsync(int threadId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var t = await db.SocialThreads.FirstOrDefaultAsync(x => x.Id == threadId, ct);
        if (t is null) return (null, "Nie ma takiej rozmowy.");
        var last = await db.SocialMessages.AsNoTracking().Where(m => m.ThreadId == threadId).OrderByDescending(m => m.At).Take(8).ToListAsync(ct);
        if (!last.Any(m => m.Inbound)) return (null, "Brak wiadomości od tej osoby.");
        var sb = new StringBuilder();
        foreach (var m in last.OrderBy(m => m.At)) sb.AppendLine($"{(m.Inbound ? "Osoba" : "Hantly")}: {Scrub(AiReply.Unsigned(m.Text))}");
        // Podpowiedź wysyła człowiek pod własnym nazwiskiem — bez podpisu AI.
        var (text, error) = await ai.DmReplyAsync(t.Platform == "facebook" ? "Messenger" : "Instagram", sb.ToString(), ct);
        if (text is not null)
        {
            t.Suggestion = Clip(text, 1000);
            await db.SaveChangesAsync(ct);
        }
        return (text, error);
    }

    // ── Reguły „komentarz → wiadomość” ──────────────────────────────

    public async Task<List<CommentRule>> RulesAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.CommentRules.AsNoTracking().OrderBy(r => r.Keyword).ToListAsync();
    }

    public static string NormalizeKeyword(string? k) => Regex.Replace((k ?? "").Trim(), @"\s+", " ").ToUpperInvariant();

    public async Task<(bool Ok, string Message)> SaveRuleAsync(int? id, string keyword, string message, string? publicReply, string target, bool enabled)
    {
        keyword = NormalizeKeyword(keyword);
        message = (message ?? "").Trim();
        publicReply = string.IsNullOrWhiteSpace(publicReply) ? null : publicReply.Trim();
        if (keyword.Length is < 2 or > 40) return (false, "Słowo-klucz: od 2 do 40 znaków, np. PLAN.");
        if (message.Length is < 5 or > 1000) return (false, "Wiadomość: od 5 do 1000 znaków.");
        if (publicReply?.Length > 300) return (false, "Odpowiedź pod komentarzem: najwyżej 300 znaków.");
        await using var db = await dbFactory.CreateDbContextAsync();
        if (await db.CommentRules.AnyAsync(r => r.Keyword == keyword && r.Id != (id ?? 0))) return (false, $"Reguła dla „{keyword}” już jest.");
        var rule = id is int x ? await db.CommentRules.FirstOrDefaultAsync(r => r.Id == x) : null;
        if (rule is null) db.CommentRules.Add(rule = new CommentRule());
        var safe = LinkService.SafeTarget(target);
        if (rule.LinkId is null || rule.Target != safe)
        {
            var (link, _) = await links.CreateAsync($"Komentarz → wiadomość: {keyword}", "dm", safe);
            rule.LinkId = link?.Id;
        }
        (rule.Keyword, rule.Message, rule.PublicReply, rule.Target, rule.Enabled) = (keyword, message, publicReply, safe, enabled);
        await db.SaveChangesAsync();
        return (true, "Zapisano regułę. Działa dla nowych komentarzy.");
    }

    /// <summary>
    /// Reguła „DEMO” (komentarz → link do demo w wiadomości), gdy wezwanie jest włączone i reguły jeszcze nie ma.
    /// Raz utworzonej nie nadpisujemy — tekst i włączenie zmieniasz w Rozmowy → Wiadomości → Reguły.
    /// </summary>
    public async Task<bool> EnsureDemoRuleAsync(string? promo = null)
    {
        if (await settings.GetAsync(K.MarketingDemoCta) == "false") return false;
        await using (var db = await dbFactory.CreateDbContextAsync())
            if (await db.CommentRules.AnyAsync(r => r.Keyword == Marketing.DemoCta.Keyword)) return false;
        var (ok, _) = await SaveRuleAsync(null, Marketing.DemoCta.Keyword, Marketing.DemoCta.Message(promo), Marketing.DemoCta.PublicReply, Marketing.DemoCta.Target, true);
        return ok;
    }

    /// <summary>Reguła DEMO: czy jest, czy działa i ile razy odesłała link.</summary>
    public async Task<CommentRule?> DemoRuleAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.CommentRules.AsNoTracking().FirstOrDefaultAsync(r => r.Keyword == Marketing.DemoCta.Keyword);
    }

    public async Task DeleteRuleAsync(int id)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        await db.CommentRules.Where(r => r.Id == id).ExecuteDeleteAsync();
    }

    /// <summary>Czy komentarz zawiera słowo-klucz (całe słowo, bez względu na wielkość liter).</summary>
    public static bool Matches(string comment, string keyword) =>
        Regex.IsMatch(comment ?? "", $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(keyword)}(?![\p{{L}}\p{{N}}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Jeden przebieg naraz: tło i przycisk w panelu nie wyślą tej samej osobie dwóch wiadomości.</summary>
    private static readonly SemaphoreSlim RulesGate = new(1, 1);

    public async Task<bool> HasRulesAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.CommentRules.AnyAsync(r => r.Enabled);
    }

    /// <summary>
    /// Nowe komentarze ze słowem-kluczem → prywatna wiadomość do autora (+ opcjonalna odpowiedź pod komentarzem).
    /// Tylko komentarze po utworzeniu reguły i nie starsze niż 7 dni; jeden komentarz — jedna wiadomość.
    /// Nieudane próby wracają do kolejki (<see cref="AfterError"/>), a te, które wymagają człowieka, widać w „Dziś”.
    /// </summary>
    public async Task<int> ApplyRulesAsync(CancellationToken ct = default)
    {
        await RulesGate.WaitAsync(ct);
        try { return await RunRulesAsync(ct); }
        finally { RulesGate.Release(); }
    }

    private async Task<int> RunRulesAsync(CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var rules = await db.CommentRules.Where(r => r.Enabled).ToListAsync(ct);
        if (rules.Count == 0) return 0;
        var now = DateTime.UtcNow;
        var since = now.AddDays(-PrivateReplyDays);

        // 1. Przypisanie: wszystkie nowe komentarze ze słowem-kluczem od razu trafiają do kolejki reguły (asystent AI już ich nie rusza).
        var oldest = rules.Min(r => r.CreatedAt);
        var fresh = await db.InstagramComments.AsNoTracking()
            .Where(c => !c.IsOwn && !c.Hidden && c.PrivateReplyAt == null && c.RuleId == null && c.At >= since && c.At >= oldest)
            .Select(c => new { c.Id, c.Text, c.At }).ToListAsync(ct);
        var matched = fresh.Select(c => (c.Id, Rule: rules.FirstOrDefault(r => c.At >= r.CreatedAt && Matches(c.Text, r.Keyword))?.Id))
            .Where(x => x.Rule is not null).ToDictionary(x => x.Id, x => x.Rule);
        if (matched.Count > 0)
        {
            var ids = matched.Keys.ToList();
            foreach (var c in await db.InstagramComments.Where(c => ids.Contains(c.Id)).ToListAsync(ct)) (c.RuleId, c.Done) = (matched[c.Id], false);
            await db.SaveChangesAsync(ct);
        }

        // 2. Wysyłka: najpierw nowe osoby, potem ponowienia, których czas nadszedł.
        var ruleIds = rules.Select(r => (int?)r.Id).ToList();
        var queue = await db.InstagramComments
            .Where(c => ruleIds.Contains(c.RuleId) && c.PrivateReplyAt == null && !c.IsOwn && !c.Hidden && !c.Done && c.At >= since
                        && (c.ReplyTries == 0 || (c.ReplyNextAt != null && c.ReplyNextAt <= now)))
            .OrderBy(c => c.ReplyTries).ThenBy(c => c.At).Take(MaxRulesPerRun).ToListAsync(ct);
        if (queue.Count == 0) return 0;
        var boxes = await BoxesAsync();
        var linkIds = rules.Where(r => r.LinkId != null).Select(r => r.LinkId!.Value).ToList();
        var linkCodes = await db.TrackedLinks.AsNoTracking().Where(l => linkIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, l => l.Code, ct);
        var down = new Dictionary<string, InstagramApiException>(); // skrzynka, do której w tym przebiegu nie ma sensu pukać dalej
        var sent = 0;
        foreach (var c in queue)
        {
            var rule = rules.First(r => r.Id == c.RuleId);
            var url = rule.LinkId is int lid && linkCodes.TryGetValue(lid, out var code) ? links.Url(code) : null;
            var error = down.GetValueOrDefault(c.Platform);
            if (error is null)
            {
                try
                {
                    var box = boxes.FirstOrDefault(b => b.Platform == c.Platform) ?? throw new InstagramApiException(NoBox, AccessCode);
                    await client.PrivateReplyAsync(box, c.Id, url is null ? rule.Message : Regex.Replace(rule.Message, Regex.Escape(LinkService.Placeholder), url, RegexOptions.IgnoreCase), ct);
                    rule.Uses++;
                    sent++;
                }
                // Meta: ta osoba już dostała prywatną odpowiedź na ten komentarz (np. poprzednia próba doszła mimo przerwanego połączenia).
                catch (InstagramApiException ex) when (ex.Code == AlreadyRepliedCode) { if (c.ReplyTries > 0) rule.Uses++; }
                catch (InstagramApiException ex) { error = ex; }
            }
            if (error is not null)
            {
                var f = AfterError(error, ++c.ReplyTries, c.At, now);
                (c.ReplyError, c.ReplyNextAt, c.ReplyNeedsYou) = (f.Text.Length > 500 ? f.Text[..500] : f.Text, f.NextAt, f.NeedsYou);
                if (f.NeedsYou || f.NextAt is null) c.Suggestion ??= PublicFallback(c.Platform, url);
                if (f.StopsBox) down[c.Platform] = error;
                logger.LogInformation("Reguła {Keyword}: prywatna odpowiedź nieudana (próba {Try}): {Message}", rule.Keyword, c.ReplyTries, error.Message);
                await db.SaveChangesAsync(ct);
                continue;
            }
            c.PrivateReplyAt = DateTime.UtcNow;
            (c.ReplyError, c.ReplyNextAt, c.ReplyNeedsYou, c.Suggestion) = (null, null, false, null);
            c.Done = rule.PublicReply is not { Length: > 0 };
            await db.SaveChangesAsync(ct);
            if (rule.PublicReply is { Length: > 0 } pub)
            {
                try { await ig.ReplyAsync(c.Id, pub); }
                catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogInformation(ex, "Reguła {Keyword}: odpowiedź pod komentarzem nieudana.", rule.Keyword); }
            }
        }
        return sent;
    }

    private const int AlreadyRepliedCode = 10900, AccessCode = 10;
    private const string NoBox = "Portal nie ma połączenia ze skrzynką wiadomości — połącz konto ponownie w zakładce Kanały.";

    /// <param name="NextAt">Kiedy spróbować znowu; null — koniec prób.</param>
    /// <param name="NeedsYou">Samo czekanie nie pomoże — właściciel musi coś zrobić.</param>
    /// <param name="StopsBox">Błąd dotyczy całego konta (limit, token, sieć), więc w tym przebiegu nie pytamy o następne osoby.</param>
    public sealed record Failure(string Text, DateTime? NextAt, bool NeedsYou, bool StopsBox);

    /// <summary>
    /// Co dalej po nieudanej wiadomości: chwilowe błędy ponawiamy szybko i coraz rzadziej, brak zgody Meta co godzinę (ruszy samo po naprawie),
    /// odmowę dla konkretnej osoby trzy razy. Po 7 dniach od komentarza Meta i tak nie przyjmie wiadomości.
    /// </summary>
    public static Failure AfterError(InstagramApiException ex, int tries, DateTime commentAt, DateTime now)
    {
        static int Step(int[] minutes, int tries) => minutes[Math.Min(tries, minutes.Length) - 1];
        var f = (ex.Code, ex.Subcode) switch
        {
            (_, 2534022) or (_, 2018278) => new Failure("Minął czas, w którym Meta pozwala wysłać wiadomość do tej osoby.", null, false, false),
            (190, _) => new(ex.Message, now.AddMinutes(15), true, true),
            (AccessCode, _) when ex.Message == NoBox => new(NoBox, now.AddMinutes(60), true, false),
            (3 or 10 or (>= 200 and <= 299), _) => new("Meta nie pozwala Portalowi wysłać wiadomości do tej osoby. Połącz konto ponownie ze zgodą na wiadomości, a jeśli to nie pomoże, aplikacja w Meta potrzebuje rozszerzonego dostępu do wiadomości.",
                now.AddMinutes(60), true, false),
            (null or 1 or 2 or 4 or 17 or 32 or 341 or 613, _) => new(ex.Message, now.AddMinutes(Step([2, 5, 15, 60, 180, 360], tries)), false, true),
            _ => new($"Meta nie przyjęła wiadomości do tej osoby: {ex.Message}", tries > 3 ? null : now.AddMinutes(Step([30, 360, 1440], tries)), false, false),
        };
        return f.NextAt is { } next && next > commentAt.AddDays(PrivateReplyDays) ? f with { NextAt = null } : f;
    }

    /// <summary>Gotowa odpowiedź pod komentarzem, gdy wiadomość nie dochodzi — wysyła ją człowiek jednym kliknięciem.</summary>
    public static string PublicFallback(string platform, string? url) =>
        "Nie mogę wysłać Ci wiadomości 🙈 " + (platform == "facebook" && url is not null ? $"Link jest tutaj: {url}" : "Link znajdziesz w naszym bio. Możesz też napisać do nas, a podeślę go od razu.");

    /// <summary>Od której nieudanej próby pokazujemy chwilowy błąd (pierwsze trzy to około 20 minut — zwykle mija samo).</summary>
    public const int ShowAfterTries = 4;

    /// <summary>Osoby, do których wiadomość z reguły nie dotarła i trzeba o tym wiedzieć (ostatnie 14 dni).</summary>
    public async Task<List<InstagramComment>> UndeliveredAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var since = DateTime.UtcNow.AddDays(-2 * PrivateReplyDays);
        return await db.InstagramComments.AsNoTracking()
            .Where(c => c.RuleId != null && c.PrivateReplyAt == null && c.ReplyTries > 0 && !c.Done && !c.Hidden && c.At >= since
                        && (c.ReplyNeedsYou || c.ReplyNextAt == null || c.ReplyTries >= ShowAfterTries))
            .OrderByDescending(c => c.At).ToListAsync();
    }

    /// <summary>„Spróbuj ponownie”: wszystkie niedostarczone wracają do kolejki od razu. Komentarzy starszych niż 7 dni Meta już nie przyjmie.</summary>
    public async Task<(int Sent, List<InstagramComment> Left)> RetryAsync(CancellationToken ct = default)
    {
        var ids = (await UndeliveredAsync()).Select(c => c.Id).ToList();
        await using (var db = await dbFactory.CreateDbContextAsync(ct))
        {
            var now = DateTime.UtcNow;
            var since = now.AddDays(-PrivateReplyDays);
            foreach (var c in await db.InstagramComments.Where(c => ids.Contains(c.Id) && c.At >= since).ToListAsync(ct)) c.ReplyNextAt = now;
            await db.SaveChangesAsync(ct);
        }
        var sent = 0;
        // Partiami po MaxRulesPerRun, dopóki coś dochodzi.
        for (var i = 0; i < 5; i++)
        {
            var n = await ApplyRulesAsync(ct);
            sent += n;
            if (n < MaxRulesPerRun) break;
        }
        return (sent, await UndeliveredAsync());
    }

    // ── Porządki ─────────────────────────────────────────────────────

    public async Task CleanupAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var cutoff = DateTime.UtcNow.AddDays(-RetentionDays);
        await db.SocialMessages.Where(m => m.At < cutoff).ExecuteDeleteAsync(ct);
        await db.SocialThreads.Where(t => t.LastMessageAt < cutoff).ExecuteDeleteAsync(ct);
    }

    private static string Clip(string s, int max) => s.Length > max ? s[..max] : s;
}
