namespace PTScheduler.Portal.Entities;

public enum AdCampaignStatus
{
    /// <summary>Szkic w kreatorze — nic nie powstało na platformach.</summary>
    Draft = 0,
    /// <summary>Utworzona i wstrzymana — czeka na potwierdzenie kwoty (Meta) albo na ręczne wgranie paczki.</summary>
    Paused = 1,
    Active = 2,
    Ended = 3,
    Failed = 4
}

/// <summary>
/// Kampania z kreatora: jeden cel, odbiorcy, kreacja i budżet dla wielu platform. Meta powstaje przez API
/// (jako promocja <see cref="AdPromotion"/>, wstrzymana), pozostałe platformy dostają paczkę do ręcznego wgrania.
/// Każda platforma ma własny link śledzący, więc rejestracje liczą się bez ciasteczek.
/// </summary>
public class AdCampaign
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    /// <summary>Klucz szablonu startu (np. „odliczanie”), pusty — kampania od zera.</summary>
    public string? Template { get; set; }
    /// <summary>lista | demo | rejestracje.</summary>
    public string Goal { get; set; } = "lista";
    /// <summary>Kod promocji abonamentu (Panel → Promocje) — linki kampanii prowadzą przez /promo/KOD.</summary>
    public string? PromoCode { get; set; }
    /// <summary>Miasta po przecinku; puste — cała Polska.</summary>
    public string Cities { get; set; } = "";
    /// <summary>Zainteresowania Meta: [{id, name}].</summary>
    public string InterestsJson { get; set; } = "[]";
    public int AgeMin { get; set; } = 22;
    public int AgeMax { get; set; } = 45;
    /// <summary>Tylko „ciepli odbiorcy” Meta: widzowie naszych filmów reklamowych i osoby zaangażowane na Instagramie/Facebooku (bez piksela).</summary>
    public bool Warm { get; set; }
    /// <summary>Zestawy testowe Meta: trzy grupy odbiorców (zainteresowania, ciepli + podobni, szeroko) z równym podziałem budżetu.</summary>
    public bool TestSets { get; set; }
    /// <summary>grafika | film.</summary>
    public string Visual { get; set; } = "grafika";
    /// <summary>Grafika z Biblioteki (LibraryItem, źródło „upload”).</summary>
    public int? ImageId { get; set; }
    /// <summary>Film ze Studia (StudioVideo).</summary>
    public int? FilmId { get; set; }
    public string Headline { get; set; } = "";
    public string Body { get; set; } = "";
    /// <summary>Platformy po przecinku: meta, google, tiktok, linkedin, pinterest.</summary>
    public string Platforms { get; set; } = "meta";
    public decimal DailyBudget { get; set; } = 30;
    public int Days { get; set; } = 21;
    public AdCampaignStatus Status { get; set; } = AdCampaignStatus.Draft;
    /// <summary>Promocja Meta utworzona przez API.</summary>
    public int? PromotionId { get; set; }
    /// <summary>Linki śledzące platform: {"google": 12, …} (id TrackedLink).</summary>
    public string LinksJson { get; set; } = "{}";
    public string? Error { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>Czy w grupie wolno się promować: zawsze, tylko w wybrane dni, wcale (tylko po kontakcie z adminem).</summary>
public enum GroupRule { Allowed = 0, Days = 1, Banned = 2 }

/// <summary>
/// Grupa albo społeczność (np. na Facebooku), w której właściciel publikuje SAM — Portal pilnuje zasad grupy,
/// przypomina o dniach autopromocji, pisze szkic posta i daje osobny link śledzący. Żadnego automatycznego publikowania.
/// </summary>
public class CommunityGroup
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Url { get; set; } = "";
    /// <summary>Liczba członków jak w grupie (tekst, np. „8,4 tys.”).</summary>
    public string Members { get; set; } = "";
    public GroupRule Rule { get; set; }
    /// <summary>Dni autopromocji (1 = poniedziałek … 7 = niedziela) po przecinku.</summary>
    public string PromoDays { get; set; } = "";
    /// <summary>Zasady grupy własnymi słowami (AI pisze szkic pod nie).</summary>
    public string Rules { get; set; } = "";
    public string Notes { get; set; } = "";
    public int? LinkId { get; set; }
    public DateTime? LastPostAt { get; set; }
    public bool Archived { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>Post skopiowany do grupy (historia: co i kiedy).</summary>
public class CommunityGroupPost
{
    public int Id { get; set; }
    public int GroupId { get; set; }
    public string Tone { get; set; } = "";
    public string Text { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
