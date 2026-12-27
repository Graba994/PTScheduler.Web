using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PTScheduler.Portal.Data;
using PTScheduler.Portal.Entities;
using R = PTScheduler.Portal.Services.Studio.StudioRules;

namespace PTScheduler.Portal.Services.Studio;

/// <summary>
/// Filmy reklamowe 9:16 — potok z dwiema akceptacjami właściciela:
/// write (AI) → ScriptReview → [akceptacja tekstu] → voice → render → qa → VideoReview → [akceptacja wideo] → ReadyToPublish.
/// Każdy etap można odrzucić z uwagą (AI poprawia tylko to). Publikacja zawsze ręczna: mp4 + opis.txt do pobrania.
/// Pliki filmu: {Studio:DataDir}/episodes/{Slug}/ (ten sam katalog renderer widzi jako /data/episodes/{Slug}).
/// </summary>
public class StudioVideos(
    IDbContextFactory<PortalDbContext> dbFactory,
    StudioJobs jobs,
    StudioMedia media,
    StudioScreens screens,
    AiService ai,
    RendererClient renderer,
    IConfiguration config)
{
    private string DataDir => config["Studio:DataDir"] is { Length: > 0 } d ? d : "/opt/ptscheduler/studio";
    public string Dir(StudioVideo v) => Path.Combine(DataDir, "episodes", v.Slug);
    public string VideoFile(StudioVideo v) => Path.Combine(Dir(v), "video.mp4");

    // ── Odczyt ───────────────────────────────────────────────────────

    public async Task<StudioVideo?> GetAsync(int id)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.StudioVideos.AsNoTracking().Include(v => v.Scenes.OrderBy(s => s.Order)).FirstOrDefaultAsync(v => v.Id == id);
    }

    /// <summary>Filmy po promocjach (do listy w Studiu).</summary>
    public async Task<Dictionary<int, StudioVideo>> ByPromotionAsync(IEnumerable<int> promotionIds)
    {
        var ids = promotionIds.ToList();
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.StudioVideos.AsNoTracking().Where(v => v.PromotionId != null && ids.Contains(v.PromotionId.Value))
            .ToDictionaryAsync(v => v.PromotionId!.Value);
    }

    /// <summary>Gotowy film jest na serwerze albo w domu.</summary>
    public bool HasVideo(StudioVideo v) => File.Exists(VideoFile(v)) || v.VideoHost == StudioVideo.HostHome;

    /// <summary>Plik filmu leży w domu (Portal go przekazuje).</summary>
    public bool AtHome(StudioVideo v) => !File.Exists(VideoFile(v)) && v.VideoHost == StudioVideo.HostHome;

    /// <summary>Film dla przeglądarki albo Meta: z dysku serwera albo strumieniem z domu (z obsługą Range).</summary>
    public async Task<IResult> VideoResultAsync(StudioVideo v, HttpContext ctx, string? downloadName)
    {
        if (File.Exists(VideoFile(v))) return Results.File(VideoFile(v), "video/mp4", downloadName, enableRangeProcessing: true);
        if (v.VideoHost == StudioVideo.HostHome && await renderer.ProxyHomeAsync(ctx, $"episodes/{v.Slug}/video.mp4", "video/mp4", downloadName) is { } r)
            return r;
        return Results.NotFound();
    }

    // ── Nowy film ────────────────────────────────────────────────────

    /// <summary>Film z AI (zadanie „write”) albo ręczny (gotowy szablon scen do wypełnienia).</summary>
    /// <param name="allowSimilar">true — świadomie podobny film (wariant): AI nie dostaje listy zrobionych filmów i nie ma kontroli powtórek.</param>
    public async Task<(int VideoId, string? Error)> CreateAsync(int promotionId, string brief, bool garmin, bool manual, ShortStory? story = null, bool shortCut = false, bool allowSimilar = false)
    {
        if (!manual && await ai.UnavailableReasonAsync() is { } reason) return (0, $"{reason} Możesz napisać scenariusz sam.");
        await using var db = await dbFactory.CreateDbContextAsync();
        var v = new StudioVideo
        {
            PromotionId = promotionId, Slug = AdRules.NewSlug(DateTime.UtcNow), Brief = brief.Trim(), Garmin = garmin, Manual = manual, AllowSimilar = allowSimilar,
            Status = manual ? StudioVideoStatus.ScriptReview : StudioVideoStatus.Writing,
            Title = manual ? "Reklama Hantly 💪" : "",
        };
        if (manual)
        {
            var available = shortCut && story is not null ? null : StudioScreens.Usable(await screens.StateAsync(), v.Garmin)
                .Where(s => File.Exists(Path.Combine(screens.ScreensDir, s.File)));
            if (story is null) v.Scenes = ManualTemplate(available);
            else
            {
                v.Title = story.Title;
                v.Description = $"{story.Hook} {story.Action} {story.Invitation}";
                v.TagsJson = JsonSerializer.Serialize(new[] { "hantly", "trenerpersonalny", "treningpersonalny" });
                v.Scenes = StoryScenes(story, shortCut, available);
            }
        }
        db.StudioVideos.Add(v);
        await db.SaveChangesAsync();
        if (!manual) await jobs.EnqueueAsync("write", v.Id);
        return (v.Id, null);
    }

    /// <summary>Kto zlecił film (np. „intro:grafik” — seria przedstawiająca markę, „agent:…” — agent startu).</summary>
    public async Task SetOriginAsync(int videoId, string origin)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        if (await db.StudioVideos.FirstOrDefaultAsync(x => x.Id == videoId) is { } v) { v.Origin = origin.Length > 40 ? origin[..40] : origin; await db.SaveChangesAsync(); }
    }

    /// <summary>Szablon ręcznego scenariusza: hak, Hantelek, ekran, asystent, korzyści, CTA.</summary>
    public static List<StudioScene> ManualTemplate(IEnumerable<StudioScreens.Screen>? available = null) =>
    [
        Scene(0, "hook", "Wiadomość", "💬", "Właśnie zwolniła ci się szesnasta. I co teraz?",
            new JsonObject { ["template"] = "ad-hook", ["messages"] = new JsonArray("Przepraszam, utknąłem w pracy. Dziś nie zdążę."), ["big"] = "16:00", ["line"] = "Godzina do *treningu*", ["mood"] = "think" }),
        Scene(1, "fact", "Hantelek", "👋", "Ktoś wczoraj pytał, czy da się wpaść wcześniej. Pamiętasz kto? Bo ja mam pewien trop.",
            new JsonObject { ["template"] = "ad-mascot", ["bubble"] = "Chyba wiem, gdzie szukać.", ["mood"] = "think", ["name"] = "Hantelek" }),
        Scene(2, "fact", "Wolny termin", "📱", "Otwórz wolne okienka w Hantly. Przy szesnastej zobaczysz, kto zazwyczaj ćwiczy u ciebie o tej porze.",
            ProductShot("okienka.png", "Komu pasuje *szesnasta*?", "right", available)),
        Scene(3, "fact", "Propozycja", "🤖", "Jest Ania! Zanim napiszesz do niej od zera, zerknij, co podpowiada asystent. Możesz zmienić każde słowo.",
            new JsonObject { ["template"] = "ad-assistant", ["title"] = "Jak *zagadać* do Ani?", ["agent"] = "Hantelek", ["messages"] = new JsonArray(
                new JsonObject { ["from"] = "ai", ["text"] = "Hej, Aniu! Zwolniła mi się dziś szesnasta. Chcesz wpaść wcześniej?" },
                new JsonObject { ["from"] = "me", ["text"] = "Dopiszę jeszcze, że możemy zostać przy starej godzinie." }), ["mood"] = "hello" }),
        Scene(4, "fact", "Decyzja", "✅", "Ty wybierasz, komu i co wyślesz. A jeśli Ania ma czas, oboje możecie skończyć dziś trochę wcześniej.",
            new JsonObject { ["template"] = "ad-benefits", ["title"] = "Co robisz w *Hantly*?", ["items"] = new JsonArray("Sprawdzasz wolne godziny", "Wybierasz klienta", "Dopasowujesz wiadomość"), ["mood"] = "happy" }),
        Scene(5, "outro", "Start", "🚀", "Zajrzyj na hantly.pl. Sprawdź, gdzie znajdziesz wolne okienka, zanim kolejny raz ktoś odwoła trening.",
            new JsonObject { ["template"] = "ad-cta", ["headline"] = "Zobacz *wolne terminy*", ["button"] = "Sprawdź Hantly", ["note"] = "Dla trenerów personalnych" }),
    ];

    public sealed record ShortStory(string Mode, string Title, string Question, string Hook, string Reply, string Action,
        string Cue, string Result, string Opening, string Aside, string Punchline,
        string FirstFile, string FirstCaption, string FirstText, string SecondFile, string SecondCaption, string SecondText,
        string Invitation, string Cta);

    public static readonly ShortStory[] Stories =
    [
        new("snooze", "Nocna zmiana", "Masz jutro coś po pracy?", "Jedenasta wieczorem. Odpisujesz czy śpisz?",
            "Jeszcze wczoraj o tej porze ustalaliście z klientką termin. Dziś ona kończy zmianę, a ty już śpisz.",
            "Rano zaglądasz do Hantly. Trening umówiony. A ciebie obudził dopiero budzik.", "budzik",
            "A wiadomości tej nocy? Ani jednej. Tak to ja mogę pracować na nocną zmianę.",
            "23:07", "Ja tam wybieram sen.", "Ani jednej wiadomości.",
            "trainer-availability.png", "Ty ustalasz *godziny*", "W Hantly zaznaczasz, kiedy pracujesz. Klientce wysyłasz link do grafiku. Raz. Potem już sama sprawdza wolne godziny.",
            "app-klient.png", "Termin w *telefonie*", "A gdy klientka zapomni, na którą się umówiła? Otwiera aplikację i od razu widzi dzień i godzinę kolejnego treningu.",
            "Wejdź na hantly.pl i zobacz grafik od strony klienta. Którą godzinę wybierasz?", "Jak *zapisać się na trening*?"),
        new("lift", "Jeszcze pięć kilo", "Ile było ostatnio?", "Pamiętasz, ile Bartek wycisnął we wtorek?",
            "Bartek twierdzi, że pięćdziesiąt. Ty dajesz sobie rękę uciąć, że więcej. Dobrze, że nikt się nie założył.",
            "Bartek miał rację. Było pięćdziesiąt. A dziś? Pięćdziesiąt pięć! Taki rekord warto zapisać w Hantly.", "rekord",
            "I kiedy Bartek znów powie, że od miesiąca stoi w miejscu, obaj macie co obejrzeć.",
            "50 kg", "Kto przegra, robi pompki?", "Dobrze, że się nie założyłem.",
            "my-stats-klient.png", "Który to był *wtorek*?", "Bartek zagląda do historii wizyt w Hantly. Już wie, o który wtorek chodzi. Teraz wystarczy porównać wyniki.",
            "my-workouts-klient.png", "Zobacz *cały miesiąc*", "Na wykresie widać też, ile pracy wykonał na kolejnych treningach i które partie ćwiczył najczęściej.",
            "Zajrzyj na hantly.pl. Sprawdź, jak pokazać klientowi jego postępy po treningu.", "Pokaż klientowi *postępy*"),
        new("send", "Godzina do treningu", "Nie dam rady dziś o 16.", "Za godzinę trening. Właśnie ktoś go odwołał.",
            "Pamiętasz, kto ostatnio pytał o popołudnia? Ktoś na pewno. Tylko gdzie była ta wiadomość?",
            "Wybierasz, do kogo napisać. Czytasz propozycję, dopisujesz dwa słowa i zaproszenie leci prosto do klienta.", "leci",
            "Czy ktoś skorzysta? To już zależy od klienta. Ale przynajmniej nie piszesz po kolei do wszystkich.",
            "16:00", "Kto chciał wpaść po pracy?", "Bez pisania do całej grupy.",
            "okienka.png", "Kto zwykle *ma czas*?", "Zajrzyj do wolnych terminów w Hantly. Przy tej godzinie zobaczysz, kto zwykle trenuje u ciebie o tej porze.",
            "chat.png", "Rozmowa *z klientem*", "Na przykład tak. „Hej, zwolniła mi się dziś czwarta. Pasuje ci, czy zostajemy przy piątku?”",
            "Na hantly.pl zobacz, gdzie w grafiku znaleźć wolne okienka przed kolejnym treningiem.", "Zajrzyj w *wolne terminy*"),
        new("calendar", "Czwartek po pracy", "To może jednak czwartek?", "Ile wiadomości potrzeba, żeby umówić jeden trening?",
            "W środę możesz ty. W piątek może Ola. A w czwartek? Chwileczkę, już sprawdzam. Brzmi znajomo?",
            "Ola otwiera link z Hantly. Wybiera czwartek, klika osiemnastą i już masz ją w grafiku.", "osiemnastą",
            "A teraz wyobraź sobie, że tak umawia się cała grupa twoich stałych klientów. Ile rozmów odpada w poniedziałek?",
            "18:00", "Środa? Piątek? A może…", "Widzimy się w czwartek!",
            "trainer-availability.png", "Ułóż *swój tydzień*", "W Hantly ustawiasz godziny pracy. Jeśli w czwartki zaczynasz dopiero po południu, Ola zobaczy tylko popołudniowe terminy.",
            "dzis.png", "Twój *plan dnia*", "Przed wyjściem na salę otwierasz plan dnia. Widzisz, kto przychodzi, o której i co masz jeszcze do zrobienia.",
            "Otwórz hantly.pl i sprawdź, jak wyglądałby w Hantly twój najbliższy czwartek.", "Zaplanuj *swój tydzień*"),
        new("pass", "Jeszcze jedno wejście?", "Mam jeszcze coś w pakiecie?", "Marta już w kurtce. I jeszcze jedno pytanie.",
            "Ile treningów mi zostało? Ty sięgasz po telefon. Marta też. Każde z was zaczyna liczyć od innej daty.",
            "W Hantly widać to od razu. Marta wykorzystała sześć wejść z ośmiu. Zostały jej jeszcze dwa.", "Zostały",
            "Przy następnym spotkaniu możecie już ustalić, czy Marta chce dalej ćwiczyć w te same dni.",
            "6 / 8", "Liczymy od wtorku czy od środy?", "Wtorki zostają?",
            "clients-id.png", "Sprawdź *pakiet*", "Na karcie klienta masz historię wizyt i podsumowanie pakietu. Wystarczy sprawdzić, czy dzisiejszy trening jest już na liście.",
            "pakiety-koncza.png", "Które pakiety *wygasają*?", "W Hantly sprawdzisz też, komu kończy się pakiet. Możesz zaproponować kolejny jeszcze przed ostatnim treningiem.",
            "Zajrzyj na hantly.pl i zobacz, jak sprawdzić stan pakietu przed wyjściem klienta z sali.", "Sprawdź *stan pakietu*"),
        new("strength", "Nic się nie zmieniło?", "Chyba stoję w miejscu…", "„Od miesiąca stoję w miejscu”. Na pewno?",
            "Kuba zerka na wagę w szatni. Ani drgnęła. Tyle że dziś robiliście przysiady, więc mam dla niego inną liczbę.",
            "Miesiąc temu pięćdziesiąt kilo. Dziś pięćdziesiąt pięć. Kuba właśnie pobił swój rekord w przysiadzie.", "rekord",
            "Kuba zerka na wykres i pyta, ile brakuje mu do sześćdziesiątki. I już macie cel na kolejne treningi.",
            "+5 kg", "A ile było na sztandze?", "To kiedy sześćdziesiąt?",
            "my-stats-klient.png", "Ile treningów *za tobą*?", "Otwieracie w Hantly historię wizyt. Kuba widzi, ile razy w tym miesiącu przyszedł na trening. A teraz najlepsze.",
            "my-workouts-klient.png", "Porównaj *objętość*", "W aplikacji możecie też porównać objętość treningów na przestrzeni kilku tygodni. To coś, czego domowa waga nie pokaże.",
            "Na hantly.pl sprawdź, co po treningu może zobaczyć w telefonie twój klient.", "Zobacz *wyniki klienta*"),
    ];

    private static JsonObject ProductShot(string file, string caption, string side, IEnumerable<StudioScreens.Screen>? available)
    {
        var screen = available?.FirstOrDefault(s => s.Good && s.File == file);
        if (screen is null)
            return new JsonObject { ["template"] = "ad-mascot", ["bubble"] = caption.Replace("*", ""), ["mood"] = "think", ["name"] = "Hantelek" };

        var callouts = new JsonArray();
        foreach (var point in screen.Highlights.Where(h => !string.IsNullOrWhiteSpace(h.Label)).Take(file == "app-klient.png" ? 1 : 2))
            callouts.Add(new JsonObject { ["text"] = AdRules.Cut(point.Label, 26), ["y"] = Math.Clamp(point.Y, .1, .88) });
        return new JsonObject { ["template"] = "ad-screen", ["caption"] = caption, ["screen"] = file,
            ["callouts"] = callouts, ["side"] = side, ["scroll"] = callouts.Count == 0 ? .35 : 0, ["mood"] = "happy" };
    }

    public static List<StudioScene> StoryScenes(ShortStory story, bool shortCut, IEnumerable<StudioScreens.Screen>? available = null)
    {
        var scenes = new List<StudioScene>();
        scenes.Add(Scene(0, "hook", "Pytanie", "💬", story.Hook, new JsonObject
        {
            ["template"] = "ad-hook", ["messages"] = new JsonArray(story.Question),
            ["big"] = story.Opening,
            ["line"] = story.Title, ["mood"] = "think"
        }));
        if (!shortCut) scenes.Add(Scene(scenes.Count, "fact", "Hantelek", "👋", story.Reply,
            new JsonObject { ["template"] = "ad-mascot", ["bubble"] = story.Aside, ["mood"] = story.Mode switch { "snooze" => "sleep", "lift" => "think", "send" => "remind", _ => "hello" }, ["name"] = "Hantelek" }));
        if (!shortCut) scenes.Add(Scene(scenes.Count, "fact", "W aplikacji", "📱", story.FirstText,
            ProductShot(story.FirstFile, story.FirstCaption, "left", available)));
        scenes.Add(Scene(scenes.Count, "fact", story.Title, "🎬", story.Action,
            new JsonObject { ["template"] = "ad-story", ["mode"] = story.Mode, ["cue"] = story.Cue }));
        if (!shortCut) scenes.Add(Scene(scenes.Count, "fact", "Zbliżenie", "🔍", story.SecondText,
            ProductShot(story.SecondFile, story.SecondCaption, "right", available)));
        if (!shortCut) scenes.Add(Scene(scenes.Count, "fact", "Efekt", "💪", story.Result,
            new JsonObject { ["template"] = "ad-mascot", ["bubble"] = story.Punchline, ["mood"] = story.Mode switch { "snooze" => "sleep", "send" => "happy", _ => "celebrate" }, ["name"] = "Hantelek" }));
        scenes.Add(Scene(scenes.Count, "outro", "Hantly", "🚀", story.Invitation,
            new JsonObject { ["template"] = "ad-cta", ["headline"] = story.Cta, ["button"] = "Wejdź na stronę", ["note"] = "Dla trenerów personalnych" }));
        return scenes;
    }

    private static StudioScene Scene(int order, string kind, string headline, string icon, string text, JsonObject story) => new()
    {
        Order = order, Kind = kind, Number = kind == "fact" ? order : null, Headline = headline, Icon = icon, Text = text,
        StoryJson = story.ToJsonString(R.Json), NeedsVoice = true,
    };

    // ── Akceptacje i poprawki ────────────────────────────────────────

    /// <summary>Akceptacja tekstu → głos (tylko sceny ze zmienionym tekstem) → render.</summary>
    public async Task<string?> ApproveScriptAsync(int id)
    {
        if (await media.VoiceUnavailableAsync() is { } reason) return reason;
        if (await SetStatusAsync(id, StudioVideoStatus.Voicing, [StudioVideoStatus.ScriptReview, StudioVideoStatus.VideoReview, StudioVideoStatus.ReadyToPublish, StudioVideoStatus.Failed]) is { } err) return err;
        await jobs.EnqueueAsync("voice", id);
        return null;
    }

    /// <summary>„Przepisz” z uwagą — AI zmienia tylko to, czego dotyczy uwaga (także po obejrzeniu wideo).</summary>
    public async Task<string?> RewriteAsync(int id, string comment)
    {
        if (string.IsNullOrWhiteSpace(comment)) return "Napisz, co poprawić.";
        await using var db = await dbFactory.CreateDbContextAsync();
        var v = await db.StudioVideos.FirstOrDefaultAsync(x => x.Id == id);
        if (v is null) return "Nie ma takiego filmu.";
        if (SpotCatalog.FromOrigin(v.Origin) is { Voice: false }) return "W tej wersji nie ma lektora, więc nie ma czego przepisać — zamów wersję z lektorem.";
        if (v.TipKey is not null) return "Poradnik poprawiasz ręcznie — zmień tekst lektora albo napis w scenie i zapisz.";
        if (v.Status is StudioVideoStatus.Writing or StudioVideoStatus.Voicing or StudioVideoStatus.Rendering) return "Poczekaj, aż skończy się bieżący etap.";
        if (await ai.UnavailableReasonAsync() is { } reason) return reason;
        v.ReviewComment = comment.Trim();
        v.Status = StudioVideoStatus.Writing;
        v.LastError = null;
        v.UpdatedAt = DateTime.UtcNow;
        if (SpotCatalog.IsSpot(v)) v.CrewJson = null; // nowa narada od czystego stołu
        await db.SaveChangesAsync();
        await jobs.EnqueueAsync(SpotCatalog.IsSpot(v) ? CrewJobHandler.JobType : "write", id);
        return null;
    }

    /// <summary>Znacznik emocji zapisany jako zwykłe słowo („(confident) Masz…”) — lektor przeczytał go na głos, więc scena wymaga nowego nagrania.</summary>
    public static bool ReadsTagAloud(StudioScene s) =>
        s.SpeechText.Length > 0 && AudioTags.Repair(s.SpeechText, true, s.Text) != AudioTags.Clean(s.SpeechText, true);

    /// <summary>Gotowa reklama bez lektora: nie ma głosu do nagrania, więc od razu render.</summary>
    private static bool IsSilentSpot(StudioVideo v) => SpotCatalog.FromOrigin(v.Origin) is { Voice: false };

    /// <summary>Ponowny render po zmianie samej animacji — głos zostaje (chyba że zmienił się tekst sceny).</summary>
    public async Task<string?> RerenderAsync(int id)
    {
        var v = await GetAsync(id);
        if (v is null) return "Nie ma takiego filmu.";
        if (!IsSilentSpot(v) && (v.Scenes.Any(s => s.NeedsVoice || ReadsTagAloud(s)) || !File.Exists(Path.Combine(Dir(v), "timeline.json")))) return await ApproveScriptAsync(id);
        if (await SetStatusAsync(id, StudioVideoStatus.Rendering, [StudioVideoStatus.ScriptReview, StudioVideoStatus.VideoReview, StudioVideoStatus.ReadyToPublish, StudioVideoStatus.Failed]) is { } err) return err;
        await jobs.EnqueueAsync("render", id);
        return null;
    }

    /// <summary>Muzyka i głośność tego filmu (null — ustawienia ogólne Studia). Nowy dźwięk wymaga ponownego renderu.</summary>
    public async Task<string?> SaveSoundAsync(int id, string? music, double? volume)
    {
        if (music is not null && !StudioMedia.IsMusicChoice(music)) return "Nie ma takiej muzyki.";
        await using var db = await dbFactory.CreateDbContextAsync();
        var v = await db.StudioVideos.FirstOrDefaultAsync(x => x.Id == id);
        if (v is null) return "Nie ma takiego filmu.";
        v.Music = music;
        v.MusicVolume = volume is double d ? Math.Clamp(d, 0, 0.5) : null;
        await db.SaveChangesAsync();
        return null;
    }

    public Task<string?> ApproveVideoAsync(int id) =>
        SetStatusAsync(id, StudioVideoStatus.ReadyToPublish, [StudioVideoStatus.VideoReview]);

    public async Task<string?> MarkPublishedAsync(int id)
    {
        var err = await SetStatusAsync(id, StudioVideoStatus.Published, [StudioVideoStatus.ReadyToPublish]);
        if (err is null)
        {
            await using var db = await dbFactory.CreateDbContextAsync();
            await db.StudioVideos.Where(v => v.Id == id).ExecuteUpdateAsync(u => u.SetProperty(v => v.PublishedAt, DateTime.UtcNow));
        }
        return err;
    }

    /// <summary>Ponów etap, który się nie udał (status Failed) — od miejsca, w którym stanął.</summary>
    public async Task<string?> RetryAsync(int id)
    {
        var v = await GetAsync(id);
        if (v is null || v.Status != StudioVideoStatus.Failed) return "Ten film nie czeka na ponowienie.";
        if (SpotCatalog.IsSpot(v)) return await RerenderAsync(id);
        if (v.TipKey is not null && TipShots(v).Count < v.Scenes.Count(s => s.StoryJson.Contains("\"tip-step\"", StringComparison.Ordinal)))
        {
            // poradnik stanął na zrzutach z konta demo — robot jeszcze raz
            await SetStatusAsync(id, StudioVideoStatus.Writing, [StudioVideoStatus.Failed]);
            await jobs.EnqueueAsync(TipVideos.JobType, id);
            return null;
        }
        if (v.Scenes.Count == 0)
        {
            await SetStatusAsync(id, StudioVideoStatus.Writing, [StudioVideoStatus.Failed]);
            await jobs.EnqueueAsync("write", id);
            return null;
        }
        return v.Scenes.Any(s => s.NeedsVoice) || !File.Exists(Path.Combine(Dir(v), "timeline.json")) ? await ApproveScriptAsync(id) : await RerenderAsync(id);
    }

    /// <summary>Zapis narady w trakcie pracy (osobny kontekst — zadanie trzyma swój film otwarty).</summary>
    public static async Task SaveCrewAsync(IDbContextFactory<PortalDbContext> dbFactory, int id, CrewRules.Minutes minutes)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        if (await db.StudioVideos.FirstOrDefaultAsync(x => x.Id == id) is not { } v) return;
        v.CrewJson = CrewRules.ToJson(minutes);
        await db.SaveChangesAsync();
    }

    /// <summary>Tylko narada (lekki odczyt dla widoku na żywo).</summary>
    public async Task<(CrewRules.Minutes? Minutes, StudioVideoStatus Status)?> CrewAsync(int id)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var row = await db.StudioVideos.AsNoTracking().Where(v => v.Id == id).Select(v => new { v.CrewJson, v.Status }).FirstOrDefaultAsync();
        return row is null ? null : (CrewRules.FromJson(row.CrewJson), row.Status);
    }

    private async Task<string?> SetStatusAsync(int id, StudioVideoStatus to, StudioVideoStatus[] from)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var v = await db.StudioVideos.FirstOrDefaultAsync(x => x.Id == id);
        if (v is null) return "Nie ma takiego filmu.";
        if (!from.Contains(v.Status)) return "Ten krok nie jest teraz dostępny — odśwież stronę.";
        v.Status = to;
        v.LastError = null;
        v.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return null;
    }

    // ── Ręczna edycja ────────────────────────────────────────────────

    public sealed record SceneEdit(int Id, string Headline, string Icon, string Text, string StoryJson);

    /// <summary>
    /// Zapis scenariusza z panelu. Zmiana tekstu lektora = nowy głos tej sceny; zmiana samego ujęcia = tylko ponowny render.
    /// Zwraca błąd, gdy ujęcie nie jest poprawnym JSON-em albo ma nieznany szablon.
    /// </summary>
    public async Task<string?> SaveScenesAsync(int id, string title, string description, string pinned, IReadOnlyList<SceneEdit> edits)
    {
        foreach (var (e, i) in edits.Select((e, i) => (e, i)))
        {
            JsonObject? story;
            try { story = JsonNode.Parse(e.StoryJson) as JsonObject; } catch (JsonException) { return $"Scena {i + 1}: ujęcie nie jest poprawnym JSON-em."; }
            if (story is not null && AdRules.Template(story) == SpotCatalog.VoiceTemplate)
            {
                if (string.IsNullOrWhiteSpace(e.Text)) return $"Lektor, linia {i + 1}: pusty tekst.";
                if (e.Text.Trim().Length > 120) return $"Lektor, linia {i + 1}: najwyżej 120 znaków — inaczej nie zmieści się w montażu.";
                continue;
            }
            if (story is null || !AdRules.EditableTemplates.Contains(AdRules.Template(story))) return $"Scena {i + 1}: nieznane ujęcie — dozwolone: {string.Join(", ", AdRules.EditableTemplates)}.";
            if (string.IsNullOrWhiteSpace(e.Text)) return $"Scena {i + 1}: pusty tekst lektora.";
        }
        await using var db = await dbFactory.CreateDbContextAsync();
        var v = await db.StudioVideos.Include(x => x.Scenes).FirstOrDefaultAsync(x => x.Id == id);
        if (v is null) return "Nie ma takiego filmu.";
        if (v.Status is StudioVideoStatus.Writing or StudioVideoStatus.Voicing or StudioVideoStatus.Rendering) return "Poczekaj, aż skończy się bieżący etap.";
        v.Title = title.Trim();
        v.Description = description.Trim();
        v.PinnedComment = pinned.Trim();
        foreach (var e in edits)
        {
            if (v.Scenes.FirstOrDefault(s => s.Id == e.Id) is not { } s) continue;
            // Linia lektora w gotowej reklamie idzie do nagrania tak, jak jest wpisana; AI przygotowuje ją tylko, gdy są w niej cyfry.
            if (s.Text.Trim() != e.Text.Trim())
            {
                s.Text = e.Text.Trim();
                s.SpeechText = SpotCatalog.IsSpot(v) && !s.Text.Any(char.IsDigit) ? s.Text : "";
                s.NeedsVoice = true;
            }
            if (AdRules.Pace(JsonNode.Parse(s.StoryJson) as JsonObject) != AdRules.Pace(JsonNode.Parse(e.StoryJson) as JsonObject))
                s.NeedsVoice = true;
            s.Headline = AdRules.Cut(e.Headline.Trim(), 60);
            s.Icon = AdRules.Cut(e.Icon.Trim(), 8);
            s.StoryJson = JsonNode.Parse(e.StoryJson)!.ToJsonString(R.Json);
        }
        v.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return null;
    }

    public async Task DeleteAsync(int id)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var v = await db.StudioVideos.FirstOrDefaultAsync(x => x.Id == id);
        if (v is null) return;
        var dir = Dir(v);
        await db.StudioJobs.Where(j => j.VideoId == id && j.Status == StudioJobStatus.Pending).ExecuteDeleteAsync();
        if (v.PromotionId is { } pid) await db.StudioPromotions.Where(p => p.Id == pid).ExecuteDeleteAsync();
        db.StudioVideos.Remove(v);
        await db.SaveChangesAsync();
        if (Directory.Exists(dir) && Path.GetFileName(dir).StartsWith("reklama-", StringComparison.Ordinal)) Directory.Delete(dir, recursive: true);
        if (v.Slug.StartsWith("reklama-", StringComparison.Ordinal)) await renderer.DeleteHomeAsync($"episodes/{v.Slug}");
    }

    // ── Pliki ────────────────────────────────────────────────────────

    /// <summary>Zrzuty kroków poradnika w katalogu filmu (tip-N.png → wymiary).</summary>
    public Dictionary<string, (int W, int H)> TipShots(StudioVideo v)
    {
        var dir = Dir(v);
        if (!Directory.Exists(dir)) return [];
        return Directory.EnumerateFiles(dir, "tip-*.png").Select(f => (Name: Path.GetFileName(f), Size: TipVideos.PngSize(f)))
            .Where(x => RendererClient.IsTipShot(x.Name) && x.Size is not null).ToDictionary(x => x.Name, x => x.Size!.Value);
    }

    /// <summary>Plik kroku poradnika do podglądu w panelu; null = brak albo zła nazwa.</summary>
    /// <summary>Zrzut kroku poradnika (tip-N.png) albo ilustracja AI sceny (art-….png) z katalogu filmu — do podglądu w scenorysie.</summary>
    public string? TipShotPath(StudioVideo v, string file) =>
        (RendererClient.IsTipShot(file) || StudioArt.IsArtFile(file)) && File.Exists(Path.Combine(Dir(v), file)) ? Path.Combine(Dir(v), file) : null;

    public static List<string> List(string json) => JsonSerializer.Deserialize<List<string>>(string.IsNullOrWhiteSpace(json) ? "[]" : json) ?? [];

    public async Task<string> DescriptionTxtAsync(StudioVideo v, string website) =>
        AdRules.DescriptionTxt(v, List(v.TagsJson), List(v.HooksJson), website, v.Garmin);

    /// <summary>Zapisuje episode.json dla renderera (zrzuty z wymiarami, dźwięk wg ustawień).</summary>
    public async Task<string> WriteEpisodeAsync(StudioVideo v, string website, CancellationToken ct)
    {
        var state = await screens.StateAsync();
        var sizes = (state?.Screens ?? []).Where(s => File.Exists(Path.Combine(screens.ScreensDir, s.File)))
            .ToDictionary(s => s.File, s => (s.W, s.H));
        // RODO / Garmin: zrzut spoza dozwolonych nie trafi do filmu (telefon pokaże planszę)
        var allowed = StudioScreens.Usable(state, v.Garmin).Select(s => s.File).ToHashSet();
        foreach (var key in sizes.Keys.Where(k => !allowed.Contains(k)).ToList()) sizes.Remove(key);
        var sound = StudioMedia.SoundSection(await media.SoundOptionsAsync(), media.AvailableSounds(), v.Id, v.Music, StudioMedia.MoodFor(v), v.MusicVolume);
        var arts = Directory.Exists(Dir(v))
            ? Directory.EnumerateFiles(Dir(v), "art-*.png").Select(Path.GetFileName).OfType<string>().Where(StudioArt.IsArtFile).ToHashSet()
            : [];
        var json = AdRules.EpisodeJson(v, v.Scenes.OrderBy(s => s.Order).ToList(), website, StudioScreens.Dir, sizes, sound, TipShots(v), arts);
        Directory.CreateDirectory(Dir(v));
        await File.WriteAllTextAsync(Path.Combine(Dir(v), "episode.json"), json, ct);
        return json;
    }
}

// ── Zadania kolejki ──────────────────────────────────────────────────

/// <summary>„write”: scenariusz od AI (albo poprawka z uwagą) → ScriptReview.</summary>
public class WriteVideoJobHandler(IDbContextFactory<PortalDbContext> dbFactory, AdWriter writer, StudioNotifier notifier,
    StudioVideos videos, StudioArtist artist, StudioArt art, StudioCrew crew) : IStudioJobHandler
{
    public string Type => "write";

    /// <summary>Ile razy AI przepisuje scenariusz zbyt podobny do zrobionego, zanim zostawi ostrzeżenie.</summary>
    public const int MaxRepeatRetries = 2;

    public async Task HandleAsync(StudioJob job, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var v = await db.StudioVideos.Include(x => x.Scenes).FirstOrDefaultAsync(x => x.Id == job.VideoId, ct)
            ?? throw new StudioJobFatalException("Film został usunięty.");
        var previous = v.Scenes.Count > 0 && v.ReviewComment is not null ? ToDraft(v) : null;
        // Świadomie podobny film (checkbox „Pozwól na podobny”) i seria „Cześć, jestem Hantly” — bez listy i bez kontroli powtórek.
        var checkRepeats = previous is null && !v.AllowSimilar && !AdStory.IsIntro(v.Brief);
        var existing = checkRepeats ? await ExistingAsync(db, v.Id, ct) : [];
        // Każda wypowiedź narady od razu do bazy — strona filmu pokazuje ekipę przy stole na żywo.
        Task Live(CrewRules.Minutes m) => StudioVideos.SaveCrewAsync(dbFactory, v.Id, m);
        var draft = await writer.WriteAsync(v.Brief, v.Garmin, previous, v.ReviewComment, ct, existing, Live);

        // Bez powtórek: za podobny do zrobionego → do dwóch ponowień z konkretną uwagą (koszt tylko przy powtórce), potem ostrzeżenie.
        string? similar = null;
        for (var attempt = 0; checkRepeats && attempt < MaxRepeatRetries; attempt++)
        {
            if (AdRules.MostSimilar(AdRules.Summary(draft), existing) is not { Score: >= AdRules.SimilarThreshold } hit) break;
            var close = existing.Select(f => (Film: f, Score: AdRules.Similarity(AdRules.Summary(draft), f)))
                .Where(x => x.Score >= AdRules.SimilarThreshold * 0.8).OrderByDescending(x => x.Score).Take(3)
                .Select(x => $"„{x.Film.Title}” (hak: {AdRules.Cut(x.Film.Hook, 80)})");
            draft = await writer.WriteAsync(v.Brief, v.Garmin, null,
                $"Za podobny do: {string.Join("; ", close)}. Zrób wyraźnie inną bolączkę trenera, inną funkcję Hantly, inny hak i inny układ ujęć — nie parafrazuj tamtych.", ct, existing, Live);
        }
        if (checkRepeats && AdRules.MostSimilar(AdRules.Summary(draft), existing) is { Score: >= AdRules.SimilarThreshold } again)
            similar = $"#{again.Film.Id} „{again.Film.Title}” — {again.Score:P0}";

        var old = v.Scenes.OrderBy(s => s.Order).ToList();
        // Obrazki przed akceptacją: nowy film — Grafik z ekipą; poprawka z uwagą — tylko sceny ze zmienionym opisem, w tym samym stylu.
        StudioArt.Carry([.. old.Select(s => AdRules.StoryOf(JsonNode.Parse(s.StoryJson)))], [.. draft.Scenes.Select(s => s.Story)]);
        if (draft.Crew is not null) await artist.IllustrateAsync(videos.Dir(v), draft, Live, ct);
        else if (previous is not null && await crew.OptionsAsync() is { Enabled: true, Paint: true })
            await art.EnsureAsync(videos.Dir(v), [.. draft.Scenes.Select((s, i) => (i, s.Story))], ct);
        db.StudioScenes.RemoveRange(v.Scenes);
        v.Scenes = draft.Scenes.Select((s, i) =>
        {
            // ten sam tekst w tym samym miejscu = głos zostaje
            var same = i < old.Count && old[i].Text.Trim() == s.Text.Trim() && !old[i].NeedsVoice &&
                AdRules.Pace(JsonNode.Parse(old[i].StoryJson) as JsonObject) == AdRules.Pace(s.Story);
            return new StudioScene
            {
                Order = i, Kind = s.Kind, Number = s.Number, Headline = s.Headline, Icon = s.Icon, Text = s.Text,
                StoryJson = s.Story.ToJsonString(R.Json), NeedsVoice = !same, SpeechText = same ? old[i].SpeechText : "",
            };
        }).ToList();
        v.Title = draft.Title;
        v.Description = draft.Description;
        v.TagsJson = JsonSerializer.Serialize(draft.Tags);
        v.HooksJson = JsonSerializer.Serialize(draft.Hooks);
        v.SourcesJson = JsonSerializer.Serialize(new[] { await writer.WebsiteAsync() });
        v.PinnedComment = draft.PinnedComment;
        v.Music ??= draft.Music; // własny wybór w filmie ma pierwszeństwo przed propozycją scenarzysty
        v.Similar = previous is null ? similar : v.Similar;
        if (draft.Crew is { } minutes) v.CrewJson = CrewRules.ToJson(minutes);
        v.ReviewComment = null;
        v.LastError = null;
        v.Status = StudioVideoStatus.ScriptReview;
        v.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        await notifier.NotifyAsync("Studio reklam: scenariusz czeka na akceptację", $"„{v.Title}” — przeczytaj i zaakceptuj albo poproś o poprawkę.", v.Id);
    }

    /// <summary>Ostatnie 30 reklam (bez poradników i odrzuconych) — do promptu i kontroli powtórek.</summary>
    public static async Task<List<AdRules.FilmSummary>> ExistingAsync(PortalDbContext db, int exceptId, CancellationToken ct)
    {
        var films = await db.StudioVideos.AsNoTracking().Include(x => x.Scenes)
            .Where(x => x.Id != exceptId && x.TipKey == null && x.Status != StudioVideoStatus.Rejected && x.Scenes.Any())
            .OrderByDescending(x => x.CreatedAt).Take(30).ToListAsync(ct);
        return films.Select(f => AdRules.Summary(f.Id, f.Title, f.Brief, f.Scenes.OrderBy(s => s.Order).Select(s => (s.Text, s.StoryJson)))).ToList();
    }

    public static AdRules.Draft ToDraft(StudioVideo v) => new()
    {
        Title = v.Title, Description = v.Description, PinnedComment = v.PinnedComment,
        Tags = StudioVideos.List(v.TagsJson), Hooks = StudioVideos.List(v.HooksJson),
        Scenes = v.Scenes.OrderBy(s => s.Order).Select(s => new AdRules.DraftScene
        {
            Kind = s.Kind, Number = s.Number, Headline = s.Headline, Icon = s.Icon, Text = s.Text, Story = AdRules.StoryOf(JsonNode.Parse(s.StoryJson)),
        }).ToList(),
    };
}

/// <summary>
/// „crew”: ekipa AI pisze tekst lektora do gotowej reklamy (narada na żywo) → akceptacja tekstu przez właściciela.
/// Gdy ekipa nie może się zebrać (AI wyłączone, brak modelu), zostaje sprawdzony tekst z katalogu — film i tak da się nagrać.
/// </summary>
public class CrewJobHandler(IDbContextFactory<PortalDbContext> dbFactory, StudioCrew crew, StudioService studio, StudioMedia media, AiService ai,
    StudioNotifier notifier) : IStudioJobHandler
{
    public const string JobType = "crew";
    public string Type => JobType;

    public async Task HandleAsync(StudioJob job, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var v = await db.StudioVideos.Include(x => x.Scenes).FirstOrDefaultAsync(x => x.Id == job.VideoId, ct)
            ?? throw new StudioJobFatalException("Film został usunięty.");
        if (SpotCatalog.FromOrigin(v.Origin) is not { Voice: true } spot) throw new StudioJobFatalException("Ten film nie ma lektora.");

        CrewRules.Minutes minutes = new();
        var scenes = v.Scenes.OrderBy(s => s.Order).ToList();
        if (await ai.UnavailableReasonAsync() is { } off) minutes.Note = $"Ekipa się nie zebrała ({off}) — został sprawdzony tekst z katalogu.";
        else
        {
            var meeting = (await crew.OpenAsync(m => StudioVideos.SaveCrewAsync(dbFactory, v.Id, m), force: true))!;
            var k = await studio.KnowledgeAsync();
            var text = await crew.NarrationAsync(meeting, spot.Spot, spot.Signup, k is null ? null : StudioService.ForPrompt(k, false), v.ReviewComment,
                v.ReviewComment is null ? null : scenes.Select(s => s.Text).ToList(), StudioMedia.Expressive(await media.VoiceAsync()), ct);
            for (var i = 0; i < scenes.Count && i < text.Lines.Count; i++)
            {
                // ten sam tekst w tym samym miejscu = głos zostaje
                if (scenes[i].Text == text.Lines[i] && !scenes[i].NeedsVoice) continue;
                (scenes[i].Text, scenes[i].SpeechText, scenes[i].NeedsVoice) = (text.Lines[i], text.Speech[i], true);
            }
            minutes = meeting.Minutes;
        }
        v.CrewJson = CrewRules.ToJson(minutes);
        v.ReviewComment = null;
        v.LastError = null;
        v.Status = StudioVideoStatus.ScriptReview;
        v.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        await notifier.NotifyAsync("Studio reklam: ekipa napisała lektora", $"„{v.Title}” — przeczytaj tekst i kliknij „Nagraj”.", v.Id);
    }
}

/// <summary>„voice”: tekst dla lektora (liczby słownie) + nagranie scen ze zmienionym tekstem → render.</summary>
public class VoiceJobHandler(IDbContextFactory<PortalDbContext> dbFactory, AdWriter writer, StudioMedia media, RendererClient renderer,
    StudioVideos videos, StudioJobs jobs) : IStudioJobHandler
{
    public string Type => "voice";

    public async Task HandleAsync(StudioJob job, CancellationToken ct)
    {
        if (await media.VoiceUnavailableAsync() is { } reason) throw new StudioJobFatalException(reason);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var v = await db.StudioVideos.Include(x => x.Scenes).FirstOrDefaultAsync(x => x.Id == job.VideoId, ct)
            ?? throw new StudioJobFatalException("Film został usunięty.");
        var scenes = v.Scenes.OrderBy(s => s.Order).ToList();
        if (scenes.Count == 0) throw new StudioJobFatalException("Film nie ma scen.");

        var chosenVoice = await media.VoiceAsync();
        foreach (var s in scenes)
        {
            s.Text = AudioTags.Strip(s.Text);
            if (StudioVideos.ReadsTagAloud(s)) (s.SpeechText, s.NeedsVoice) = (AudioTags.Repair(s.SpeechText, true, s.Text), true);
        }
        var missing = scenes.Where(s => string.IsNullOrWhiteSpace(s.SpeechText)).ToList();
        if (missing.Count > 0)
        {
            Dictionary<int, string> speech;
            try { speech = await writer.SpeechAsync(missing.Select(s => (s.Order, s.Text)).ToList(), ct, StudioMedia.Expressive(chosenVoice)); }
            // Gotowa reklama ma tekst „pod ucho” — bez podpowiedzi emocji lektor po prostu czyta go tak, jak jest.
            catch (InvalidOperationException) when (SpotCatalog.IsSpot(v) && missing.All(s => !s.Text.Any(char.IsDigit))) { speech = missing.ToDictionary(s => s.Order, s => s.Text); }
            foreach (var s in missing) s.SpeechText = speech[s.Order];
            await db.SaveChangesAsync(ct);
        }

        // Po zmianie liczby scen stare nagrania nie pasują do pozycji — nagrywamy wszystko.
        var all = !File.Exists(Path.Combine(DirOf(v), "timeline.json")) || TimelineCount(DirOf(v)) != scenes.Count;
        var voice = StudioMedia.RendererVoice(chosenVoice);
        var say = await media.PronunciationAsync();
        await renderer.TtsAsync(v.Slug, voice, await media.CredentialsAsync(),
            scenes.Select((s, i) => new RendererClient.TtsScene(i, Pronunciation.Apply(s.SpeechText, say), all || s.NeedsVoice, AdRules.Pace(JsonNode.Parse(s.StoryJson) as JsonObject))), ct,
            Pronunciation.Display(say));

        foreach (var s in scenes) s.NeedsVoice = false;
        v.Status = StudioVideoStatus.Rendering;
        v.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        await jobs.EnqueueAsync("render", v.Id);
    }

    private string DirOf(StudioVideo v) => videos.Dir(v);

    internal static int TimelineCount(string dir)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "timeline.json")));
            return doc.RootElement.TryGetProperty("audio", out var a) ? a.GetArrayLength() : -1;
        }
        catch (Exception ex) when (ex is IOException or JsonException) { return -1; }
    }
}

/// <summary>„render”: episode.json → video.mp4; potem kontrola klatek (jeśli włączona) albo od razu do akceptacji.</summary>
public class RenderJobHandler(IDbContextFactory<PortalDbContext> dbFactory, StudioVideos videos, AdWriter writer, RendererClient renderer,
    StudioMedia media, AiService ai, StudioJobs jobs, StudioNotifier notifier, StudioArt art) : IStudioJobHandler
{
    public string Type => "render";

    public async Task HandleAsync(StudioJob job, CancellationToken ct)
    {
        var v = await videos.GetAsync(job.VideoId ?? 0) ?? throw new StudioJobFatalException("Film został usunięty.");
        var spot = SpotCatalog.FromOrigin(v.Origin);
        if (spot is not null)
        {
            Directory.CreateDirectory(videos.Dir(v));
            await File.WriteAllTextAsync(Path.Combine(videos.Dir(v), "episode.json"), SpotCatalog.EpisodeJson(v, spot), ct);
        }
        else
        {
            // Ilustracje AI do ujęć ad-scene (raz na opis; brak = renderer pokaże tło zamiast obrazu).
            await art.EnsureAsync(videos.Dir(v), v.Scenes.OrderBy(s => s.Order)
                .Select(s => (s.Order, JsonNode.Parse(string.IsNullOrWhiteSpace(s.StoryJson) ? "{}" : s.StoryJson) as JsonObject ?? []))
                .ToList(), ct);
            await videos.WriteEpisodeAsync(v, await writer.WebsiteAsync(), ct);
        }
        RendererClient.RenderResult r;
        try { r = await renderer.RenderAsync(v.Slug, ct); }
        catch (RendererException ex) when (spot is not null && IsOldRenderer(ex.Message)) { throw new StudioJobFatalException(OldRenderer); }
        // Za długa linia nie skróci się od ponawiania — film wraca z informacją, którą poprawić.
        catch (RendererException ex) when (spot is not null && ex.Message.Contains("Lektor", StringComparison.Ordinal)) { throw new StudioJobFatalException(ex.Message); }
        // Błąd z wnętrza starszego renderera („Cannot read properties of undefined…”) — człowiek ma dostać przyczynę, nie zdanie z JavaScriptu.
        catch (RendererException ex) when (IsScriptError(ex.Message))
        {
            if (RendererClient.Outdated(await renderer.HealthAsync(ct))) throw new StudioJobFatalException(OldRenderer);
            throw;
        }
        if (spot is { Voice: true } && !r.Voice) throw new StudioJobFatalException(OldRenderer);

        // Gotowe reklamy były obejrzane klatka po klatce przy tworzeniu — kontrola AI tylko dla filmów ze scenariusza.
        var qa = spot is null && (await media.SoundOptionsAsync()).Qa && await ai.UnavailableReasonAsync() is null;
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var e = await db.StudioVideos.FirstAsync(x => x.Id == v.Id, ct);
        e.VideoSeconds = Math.Round(r.DurationSeconds, 1);
        e.RenderedAt = DateTime.UtcNow;
        e.VideoHost = r.Home ? StudioVideo.HostHome : "";
        // Nowy film powstał w domu — stara wersja z serwera tylko zajmowałaby miejsce (i zasłaniała nową).
        if (r.Home && File.Exists(videos.VideoFile(v))) File.Delete(videos.VideoFile(v));
        e.QaJson = null;
        e.Status = qa ? StudioVideoStatus.Rendering : StudioVideoStatus.VideoReview;
        e.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        if (qa) await jobs.EnqueueAsync("qa", v.Id);
        else await notifier.NotifyAsync("Studio reklam: film czeka na akceptację", $"„{v.Title}” ({r.DurationSeconds:0} s) — obejrzyj i zaakceptuj.", v.Id);
    }

    /// <summary>Starszy renderer nie zna formatu „spot”: „Nieznany format filmu” albo szuka głosu, którego ten film nie ma.</summary>
    public static bool IsOldRenderer(string message) =>
        message.Contains("Nieznany format", StringComparison.Ordinal) || message.Contains("timeline.json", StringComparison.Ordinal) || message.Contains("Nie ma spotu", StringComparison.Ordinal)
        // z nagranym lektorem stary renderer przechodzi dalej i potyka się o brak scen w pliku gotowej reklamy
        || IsScriptError(message) && message.Contains("'length'", StringComparison.Ordinal);

    public static bool IsScriptError(string message) =>
        message.Contains("Cannot read properties of", StringComparison.Ordinal) || message.Contains("is not a function", StringComparison.Ordinal) || message.Contains("is not iterable", StringComparison.Ordinal);

    public const string OldRenderer =
        "Renderer filmów jest starszy niż Portal i nie umie złożyć tego filmu. Zaktualizuj go: na serwerze w Aktualizacje → Renderer filmów, w domu tym samym poleceniem co przy instalacji (Studio → Ustawienia → Renderer filmów). Potem kliknij „Ponów” — nagrany głos zostaje.";
}

/// <summary>„qa”: AI ogląda klatki kontrolne i zgłasza usterki. Błąd kontroli nie blokuje filmu.</summary>
public class QaJobHandler(IDbContextFactory<PortalDbContext> dbFactory, StudioVideos videos, AdWriter writer, RendererClient renderer,
    StudioNotifier notifier, ILogger<QaJobHandler> logger) : IStudioJobHandler
{
    public string Type => "qa";

    public async Task HandleAsync(StudioJob job, CancellationToken ct)
    {
        var v = await videos.GetAsync(job.VideoId ?? 0) ?? throw new StudioJobFatalException("Film został usunięty.");
        string qa;
        try
        {
            var stills = await renderer.StillsAsync(v.Slug, ct);
            var episode = await File.ReadAllTextAsync(Path.Combine(videos.Dir(v), "episode.json"), ct);
            qa = await writer.ReviewFramesAsync(episode, stills.Stills, ct);
        }
        catch (Exception ex) when (ex is RendererException or InvalidOperationException or JsonException or IOException)
        {
            logger.LogWarning(ex, "Studio: kontrola klatek pominięta.");
            qa = JsonSerializer.Serialize(new { ok = true, summary = $"Kontrola klatek się nie udała ({ex.Message}) — obejrzyj film sam.", issues = Array.Empty<object>() });
        }
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var e = await db.StudioVideos.FirstAsync(x => x.Id == v.Id, ct);
        e.QaJson = qa;
        e.Status = StudioVideoStatus.VideoReview;
        e.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        await notifier.NotifyAsync("Studio reklam: film czeka na akceptację", $"„{v.Title}” ({v.VideoSeconds:0} s) — obejrzyj i zaakceptuj.", v.Id);
    }
}

/// <summary>Pasek etapów filmu: scenariusz → głos → obraz → akceptacja → publikacja.</summary>
public static class FilmStages
{
    public static readonly string[] Order = ["script", "voice", "render", "video", "ready"];

    /// <summary>Etap, na którym film teraz jest (null — opublikowany albo poza paskiem).</summary>
    public static string? Current(StudioVideoStatus? s) => s switch
    {
        StudioVideoStatus.Writing or StudioVideoStatus.ScriptReview => "script",
        StudioVideoStatus.Voicing => "voice",
        StudioVideoStatus.Rendering => "render",
        StudioVideoStatus.VideoReview => "video",
        StudioVideoStatus.ReadyToPublish => "ready",
        _ => null,
    };

    /// <summary>„done”, „current” albo „todo” dla etapu <paramref name="key"/>.</summary>
    public static string State(StudioVideoStatus? s, string key)
    {
        if (s == StudioVideoStatus.Published) return "done";
        if (Current(s) is not { } current) return "todo";
        var c = Array.IndexOf(Order, current);
        var k = Array.IndexOf(Order, key);
        return k < c ? "done" : k == c ? "current" : "todo";
    }
}
