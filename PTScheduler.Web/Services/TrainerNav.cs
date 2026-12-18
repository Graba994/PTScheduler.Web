using Microsoft.AspNetCore.Components.Authorization;
using PTScheduler.Domain.Constants;

namespace PTScheduler.Web.Services;

/// <summary>
/// Nawigacja trenera w sześciu obszarach (Dziś, Kalendarz, Klienci, Treningi, Wiadomości, Biznes) zamiast
/// kilkunastu pozycji. Rzadziej używane strony są zakładkami nad stroną swojego obszaru (np. Godziny pracy
/// i Szablon tygodnia w Kalendarzu), więc nic nie znika — jest o jedno dotknięcie dalej.
/// Jedno źródło dla menu bocznego, zakładek nad stroną i arkusza „Więcej” na telefonie.
/// </summary>
public sealed class TrainerNav(EntitlementService entitlements, AuthenticationStateProvider authState)
{
    /// <param name="Short">Krótszy podpis na telefon (zakładki w jednym pasku bez przewijania).</param>
    /// <param name="Also">Inne adresy, które należą do tej zakładki (np. podstrony „Wymaga uwagi”).</param>
    public sealed record Tab(string Href, string Label, string Icon, bool Exact = false, string? Short = null, string[]? Also = null);
    public sealed record Section(string Key, string Label, string Icon, string Href, IReadOnlyList<Tab> Tabs);

    /// <summary>Adresy z dolnego paska na telefonie — w arkuszu „Więcej” ich nie powtarzamy.</summary>
    public static readonly string[] BottomBar = ["/dzis", "/calendar", "/clients"];

    private List<Section>? _cache;

    public async Task<IReadOnlyList<Section>> GetSectionsAsync()
    {
        if (_cache is not null) return _cache;
        var user = (await authState.GetAuthenticationStateAsync()).User;
        return _cache = Build(user.IsInRole(Roles.Admin) || user.IsInRole(Roles.Trainer), entitlements.IsAllowed);
    }

    /// <param name="owner">Właściciel studia (administrator albo trener), nie asystent.</param>
    /// <param name="allowed">Czy funkcja jest w planie (np. „TrainingPlansEnabled”).</param>
    public static List<Section> Build(bool owner, Func<string, bool> allowed)
    {
        var plans = allowed("TrainingPlansEnabled");
        var sections = new List<Section>
        {
            new("dzis", "Dziś", "bi-sun", "/dzis",
            [
                new("/dzis", "Dziś", "bi-sun"),
                new("/app", "Pulpit", "bi-grid-1x2", Exact: true),
                new("/uwaga", "Wymaga uwagi", "bi-person-exclamation", Short: "Uwaga",
                    Also: ["/zaleglosci", "/trainer/retencja", "/okienka", "/pakiety-koncza"])
            ])
        };

        var calendar = new List<Tab>
        {
            // Lista wizyt (/sessions) to drugi widok kalendarza — przełącznik jest na samej stronie.
            new("/calendar", "Kalendarz", "bi-calendar3", Also: ["/sessions"]),
            new("/trainer/availability", "Godziny pracy", "bi-clock", Short: "Godziny")
        };
        if (owner) calendar.Add(new("/trainer/szablon-tygodnia", "Szablon tygodnia", "bi-calendar-range", Short: "Szablon"));
        if (allowed("RecurringSessions")) calendar.Add(new("/trainer/series", "Serie wizyt", "bi-repeat", Short: "Serie"));
        sections.Add(new("calendar", "Kalendarz", "bi-calendar3", "/calendar", calendar));

        var clients = new List<Tab>
        {
            new("/clients", "Klienci", "bi-people-fill"),
            // Pary to stała grupa z limitem 2 — strona par zostaje pod zajęciami grupowymi.
            new("/zajecia", "Zajęcia grupowe", "bi-people", Short: "Grupy", Also: ["/trainer/pairs", "/trainer/contacts"])
        };
        if (plans) clients.Add(new("/trainer/activity", "Aktywność", "bi-activity"));
        sections.Add(new("clients", "Klienci", "bi-people-fill", "/clients", clients));

        if (plans)
            sections.Add(new("training", "Treningi", "pt-ico-dumbbell", "/plans",
            [
                new("/plans", "Plany", "bi-list-check"),
                new("/exercises", "Ćwiczenia", "pt-ico-dumbbell")
            ]));

        sections.Add(new("chat", "Wiadomości", "bi-chat-dots-fill", "/chat", [new("/chat", "Wiadomości", "bi-chat-dots-fill")]));

        var business = new List<Tab>();
        if (allowed("FinancialReports")) business.Add(new("/finance", "Finanse", "bi-wallet2"));
        if (allowed("AdvancedAnalytics")) business.Add(new("/stats", "Statystyki", "bi-bar-chart-line"));
        if (business.Count > 0)
            sections.Add(new("business", "Biznes", "bi-graph-up-arrow", business[0].Href, business));

        return sections;
    }

    /// <summary>Sekcja i zakładka dla bieżącego adresu (base-relative, bez parametrów).</summary>
    public static (Section? Section, Tab? Tab) Match(IReadOnlyList<Section> sections, string path)
    {
        path = "/" + path.Split('?', '#')[0].Trim('/');
        foreach (var s in sections)
            foreach (var t in s.Tabs)
                if (string.Equals(path, t.Href, StringComparison.OrdinalIgnoreCase)
                    || (t.Also?.Contains(path, StringComparer.OrdinalIgnoreCase) ?? false))
                    return (s, t);
        foreach (var s in sections)
            foreach (var t in s.Tabs)
                if (!t.Exact && (path.StartsWith(t.Href + "/", StringComparison.OrdinalIgnoreCase)
                    || (t.Also?.Any(a => path.StartsWith(a + "/", StringComparison.OrdinalIgnoreCase)) ?? false)))
                    return (s, t);
        return (null, null);
    }
}
