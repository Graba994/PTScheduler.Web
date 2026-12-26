namespace PTScheduler.Portal.Services.Social;

/// <summary>
/// Jak trafić w trenerów, a nie w ludzi, którzy po prostu ćwiczą. Meta nie ma grupy „trenerzy personalni w Polsce”, więc składamy ją z dwóch rzeczy:
/// zainteresowań związanych z zawodem (kursy, certyfikaty, „trener personalny”) i stanowisk wpisanych w profilu („Personal trainer”).
/// Meta łączy je przez LUB. Dostępne opcje ciągle się zmieniają, dlatego nie trzymamy identyfikatorów — pytamy Meta przy każdym doborze
/// i bierzemy tylko trafienia, których nazwa pasuje do zawodu. Szerokie „Fitness” celowo pomijamy: to miliony ćwiczących, nie trenerzy.
/// </summary>
public static class TrainerAudience
{
    public sealed record Group(string Key, string Label, string Text, string[] Interests, string[] Jobs, string[] Words);

    private static readonly string[] TrainerWords =
        ["trener", "trainer", "trening person", "personal training", "instruktor", "instructor", "coach", "sports medicine", "council on exercise", "strength and conditioning"];

    public static readonly Group[] Groups =
    [
        new("personalni", "Trenerzy personalni", "Trening 1:1 i w parach",
            ["Trener personalny", "Personal trainer", "Trening personalny", "National Academy of Sports Medicine", "American Council on Exercise"],
            ["Trener personalny", "Personal trainer", "Trener fitness", "Fitness trainer"], TrainerWords),
        new("grupowi", "Instruktorzy zajęć grupowych", "Pilates, joga, cross, fitness",
            ["Instruktor fitness", "Fitness instructor", "Pilates", "Joga", "Zumba"],
            ["Instruktor fitness", "Fitness instructor", "Instruktor jogi", "Yoga instructor", "Pilates instructor"],
            [.. TrainerWords, "pilates", "joga", "yoga", "zumba", "les mills"]),
        new("online", "Trenerzy online", "Plany i prowadzenie na odległość",
            ["Online coaching", "Trener personalny", "Personal trainer", "Trening personalny"],
            ["Online coach", "Trener personalny", "Personal trainer", "Fitness coach"], [.. TrainerWords, "coaching"]),
    ];

    public static Group Find(string? key) => Groups.FirstOrDefault(g => g.Key == key) ?? Groups[0];

    /// <summary>Najwyżej tyle pozycji — więcej tylko zaciemnia, a Meta i tak łączy je w jedną grupę.</summary>
    public const int Max = 12;

    /// <summary>Pasujące do zawodu, bez powtórek; stanowiska najpierw, bo najcelniejsze.</summary>
    public static List<(string Id, string Name)> Pick(Group g, IEnumerable<AdsClient.Interest> found) =>
        found.Where(i => i.Id.Length > 0 && g.Words.Any(w => i.Name.Contains(w, StringComparison.OrdinalIgnoreCase)))
            .DistinctBy(i => i.Id).DistinctBy(i => (AdsClient.IsJob(i.Id), i.Name.Trim().ToLowerInvariant()))
            .OrderByDescending(i => AdsClient.IsJob(i.Id)).Take(Max).Select(i => (i.Id, i.Name)).ToList();
}
