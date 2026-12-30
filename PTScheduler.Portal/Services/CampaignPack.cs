using System.Text.Json;
using PTScheduler.Portal.Entities;
using static PTScheduler.Portal.Entities.InstagramPostKind;

namespace PTScheduler.Portal.Services;

public static class CampaignPack
{
    public record Slot(InstagramPostKind Kind, string Label, string Pillar, string Angle);
    public static readonly Slot[] Slots =
    [
        new(Reel, "Reklama", "funkcja", "Z życia trenera. Pokaż problem i jedno rozwiązanie w aplikacji"),
        new(Story, "Relacja", "pytanie", "Ankieta z dwiema odpowiedziami"),
        new(Image, "Post", "porada", "Jedna rzecz do wdrożenia dziś"),
        new(Reel, "Rolka edukacyjna", "porada", "Instrukcja w trzech krokach"),
        new(Story, "Relacja", "funkcja", "Pokaż ekran z perspektywy klienta"),
        new(Carousel, "Karuzela", "porada", "Pięć slajdów z konkretnymi wskazówkami"),
        new(Story, "Relacja", "pytanie", "Zbierz pytania o pracę z klientem"),
        new(Reel, "Reklama", "funkcja", "Odpowiedz na obiekcję i pokaż funkcję"),
        new(Image, "Post", "pytanie", "Zapytaj innych trenerów o ich sposób"),
        new(Story, "Relacja", "porada", "Krótka odpowiedź na typową wątpliwość"),
        new(Reel, "Rolka edukacyjna", "porada", "Pokaż częsty błąd i jego poprawkę"),
        new(Image, "Post", "funkcja", "Porównaj dwa sposoby pracy"),
        new(Story, "Relacja", "funkcja", "Jedna funkcja w zbliżeniu"),
        new(Reel, "Reklama", "oferta", "Podsumuj korzyść i zaproś do wypróbowania Hantly")
    ];

    public sealed class Piece
    {
        public int Day { get; set; }
        public string Title { get; set; } = "";
        public string Caption { get; set; } = "";
        public string Direction { get; set; } = "";
    }

    public static List<Piece> Parse(string answer)
    {
        try
        {
            using var doc = JsonDocument.Parse(InstagramRules.JsonPart(answer) ?? "{}");
            var items = doc.RootElement.GetProperty("items").Deserialize<List<Piece>>(JsonSerializerOptions.Web);
            if (Valid(items)) return items!;
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException) { }
        throw new InvalidOperationException("Brakuje pełnych materiałów na 14 dni. Nie zapisano serii.");
    }

    public static bool Valid(List<Piece>? items) =>
        items?.Count == Slots.Length && items.Select((p, i) => p != null && p.Day == i + 1 &&
            !string.IsNullOrWhiteSpace(p.Title) && p.Title.Length <= 160 &&
            !string.IsNullOrWhiteSpace(p.Caption) && p.Caption.Length <= InstagramRules.MaxCaption &&
            !string.IsNullOrWhiteSpace(p.Direction) && p.Direction.Length <= 1200).All(ok => ok) &&
        items.Select(p => p.Caption.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() == Slots.Length;

    public static List<InstagramPost> Drafts(List<Piece> items, DateOnly start)
    {
        if (!Valid(items)) throw new InvalidOperationException("Sprawdź tytuły, opisy i wskazówki. Każdy opis musi być inny.");
        return items.Select((p, i) => new InstagramPost
        {
            Title = $"{start.AddDays(i):dd.MM.yyyy} · {p.Title.Trim()}", Caption = p.Caption.Trim(),
            Kind = Slots[i].Kind, Pillar = Slots[i].Pillar, Source = "ai", Status = InstagramPostStatus.Draft
        }).ToList();
    }

    public static string? Suggest(IEnumerable<InstagramMedia> media, Dictionary<int, string> pillars)
    {
        var groups = media.Where(m => m.ProductType != "STORY" && m.Reach > 0 && m.PostId.HasValue)
            .GroupBy(m => pillars.GetValueOrDefault(m.PostId!.Value))
            .Where(g => InstagramRules.FindPillar(g.Key) != null && g.Count() >= 3)
            .Select(g => {
                var rates = g.Select(m => 100d * (m.Likes + m.Comments) / m.Reach!.Value).Order().ToArray();
                var median = (rates[(rates.Length - 1) / 2] + rates[rates.Length / 2]) / 2;
                return (Name: InstagramRules.PillarLabel(g.Key), Count: rates.Length, Rate: Math.Round(median, 1));
            }).OrderByDescending(x => x.Rate).Take(2).ToArray();
        if (groups.Length < 2 || groups[0].Rate == groups[1].Rate) return null;
        static string Describe((string Name, int Count, double Rate) x) =>
            string.Create(System.Globalization.CultureInfo.GetCultureInfo("pl-PL"), $"„{x.Name}” (n = {x.Count}) – {x.Rate:F1}%");
        return $"Warto powtórzyć temat, który uzyskał najlepszy wynik. {Describe(groups[0])}, dalej {Describe(groups[1])}. Porównujemy medianę sumy polubień i komentarzy w stosunku do zasięgu.";
    }
}
