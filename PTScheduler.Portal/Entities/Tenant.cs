namespace PTScheduler.Portal.Entities;

public class Tenant
{
    public int Id { get; set; }
    public string Slug { get; set; } = string.Empty;
    public string Domain { get; set; } = string.Empty;
    public int Port { get; set; }
    public string CompanyName { get; set; } = string.Empty;
    public string OwnerName { get; set; } = string.Empty;
    public string OwnerEmail { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public string DbPassword { get; set; } = string.Empty;

    /// <summary>Sekret wywołań Portal ↔ ta instancja (null = wspólny sekret, instancje sprzed tej zmiany).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? InternalSecret { get; set; }
    public TenantStatus Status { get; set; } = TenantStatus.Pending;
    public string PlanId { get; set; } = "start";
    public string? SetupMode { get; set; }
    /// <summary>
    /// Dane z kreatora rejestracji (JSON: kolor, szablon strony, oferta, skrót hasła) — czekają na
    /// uruchomienie instancji, trafiają do niej przez /internal/setup/bootstrap i są wtedy czyszczone.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? SetupPayload { get; set; }
    /// <summary>Skrót hasła z kreatora — logowanie trenera do jego panelu na stronie Hantly (/moje-konto). Null — tylko link z e-maila.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? OwnerPasswordHash { get; set; }
    public string? Notes { get; set; }
    /// <summary>Rozliczenie abonamentu: „monthly” albo „yearly” (wybrane w kreatorze).</summary>
    public string BillingInterval { get; set; } = "monthly";
    /// <summary>Dane do rachunku / faktury (nabywca). Puste — dokument na imię i nazwisko właściciela.</summary>
    public string? InvoiceName { get; set; }
    /// <summary>Adres nabywcy (ulica, kod i miasto — wiele linii).</summary>
    public string? InvoiceAddress { get; set; }
    /// <summary>NIP nabywcy — z nim dokument jest fakturą (firma), bez niego rachunkiem dla osoby prywatnej.</summary>
    public string? InvoiceTaxId { get; set; }
    /// <summary>Gdzie wysyłać dokumenty sprzedaży (puste — e-mail właściciela).</summary>
    public string? InvoiceEmail { get; set; }
    public DateTime? InvoiceDataAt { get; set; }
    /// <summary>Dlaczego zgłoszenie czeka w kolejce zamiast uruchomić się samo (dla admina; null = nie czeka).</summary>
    public string? QueuedReason { get; set; }
    /// <summary>Losowy klucz kreatora: powrót z płatności kartą wraca do właściwego zgłoszenia (w adresie, nie Id).</summary>
    public string? RegistrationKey { get; set; }
    /// <summary>Płatność weryfikacyjna przy rejestracji przez Autopay / PayU / Przelewy24 (bez Stripe).</summary>
    public string? RegistrationPaymentId { get; set; }
    public string? RegistrationPaymentGateway { get; set; }
    public DateTime? RegistrationPaidAt { get; set; }
    /// <summary>Trener zrezygnował z subskrypcji (rozliczanej rachunkami) — przy następnym rozliczeniu zawieszamy zamiast wystawiać rachunek.</summary>
    public DateTime? CancelRequestedAt { get; set; }
    /// <summary>Kod zaproszenia użyty przy rejestracji.</summary>
    public string? InviteCode { get; set; }
    /// <summary>Własna domena trenera (np. annafit.pl) — działa obok adresu w domenie platformy.</summary>
    public string? CustomDomain { get; set; }
    /// <summary>„waiting” (czekamy na DNS), „active”, „failed” (DNS nie wskazał serwera w 7 dni).</summary>
    public string? CustomDomainStatus { get; set; }
    public DateTime? CustomDomainSince { get; set; }
    /// <summary>Kto polecił tego trenera (link ?ref= z aplikacji lub e-maila polecającego).</summary>
    public int? ReferredByTenantId { get; set; }
    /// <summary>Kod linku śledzącego (hantly.pl/go/…), z którego przyszedł trener — post, kanał, bio albo reklama.</summary>
    public string? SignupSource { get; set; }

    // ── Promocja abonamentu (Panel → Promocje) — kopia warunków z chwili zapisu, żeby zmiana promocji nie ruszała płacących ──
    public int? PromotionId { get; set; }
    /// <summary>„Cena założycielska (ZALOZYCIEL)” — widoczne w Trenerach i na rachunku.</summary>
    public string? PromotionName { get; set; }
    /// <summary><see cref="PromotionKind"/>.</summary>
    public string? PromotionKind { get; set; }
    public int PromotionPercent { get; set; }
    public int PromotionMonths { get; set; }
    /// <summary>Dodatkowe dni okresu próbnego z promocji (rodzaj „trial”).</summary>
    public int PromotionTrialDays { get; set; }
    public DateTime? PromotionAppliedAt { get; set; }
    /// <summary>Rezygnacja z abonamentu kończy promocję (po powrocie — zwykła cena).</summary>
    public DateTime? PromotionEndedAt { get; set; }
    /// <summary>Kiedy polecający dostał nagrodę za tego trenera (po pierwszej płatności poleconego).</summary>
    public DateTime? ReferralRewardedAt { get; set; }
    /// <summary>Darmowe miesiące z poleceń do wykorzystania na rachunkach (przy Stripe — od razu saldo w Stripe).</summary>
    public int FreeMonths { get; set; }
    /// <summary>Za który miesiąc ostatnio wykorzystano darmowy miesiąc — chroni przed podwójnym odjęciem.</summary>
    public DateOnly? LastFreeMonthPeriod { get; set; }
    /// <summary>Pierwsza prawdziwa płatność za abonament (bez płatności weryfikacyjnej) — lejek i nagroda za polecenie.</summary>
    public DateTime? FirstPaidAt { get; set; }
    /// <summary>Aktywacja: co najmniej 3 klientów i pierwszy trening w aplikacji.</summary>
    public DateTime? ActivatedAt { get; set; }
    /// <summary>Ile e-maili powitalnych już poszło (dzień 1, 3, 7 po uruchomieniu).</summary>
    public int OnboardingStage { get; set; }
    /// <summary>Asystent-maskotka wyłączony dla tego trenera (domyślnie widoczny, gdy włączony globalnie).</summary>
    public bool AssistantOff { get; set; }
    /// <summary>Teksty asystenta bez AI (z szablonów) dla tego trenera.</summary>
    public bool AiOff { get; set; }
    /// <summary>Ostatni odczyt z aplikacji trenera: liczba klientów i treningów.</summary>
    public int? MetricsClients { get; set; }
    public int? MetricsSessions { get; set; }
    public DateTime? MetricsAt { get; set; }
    /// <summary>Poczta z ostatniego odczytu: „platform” (nasza skrzynka), „own” (własna skrzynka trenera), „none”; null — starsza wersja aplikacji.</summary>
    public string? MailMode { get; set; }
    /// <summary>Własna skrzynka trenera zgłasza błąd — maile idą awaryjnie przez naszą (czas i treść błędu z aplikacji).</summary>
    public DateTime? MailOwnErrorAt { get; set; }
    public string? MailOwnError { get; set; }
    /// <summary>Ile maili poszło awaryjnie przez naszą skrzynkę od ostatniego błędu własnej.</summary>
    public int? MailFallbacks { get; set; }
    public string? WebContainerName { get; set; }
    public string? DbContainerName { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ProvisionedAt { get; set; }
    public DateTime? ExpiresAt { get; set; }
    public DateTime? TrialEndsAt { get; set; }

    // Lifecycle management
    public DateTime? LastActivityAt { get; set; }
    /// <summary>Kiedy ostatnio udało się odczytać aktywność — bez świeżego odczytu nie zawieszamy za bezczynność.</summary>
    public DateTime? LastActivityCheckedAt { get; set; }

    /// <summary>
    /// Konto testowe (ustawia tylko administrator platformy): pozwala ładować dane demo — „kilka miesięcy pracy”.
    /// Prawdziwe konta trenerów nigdy tego nie mają; trener nie widzi tej opcji.
    /// </summary>
    public bool IsTestAccount { get; set; }
    public DateTime? TestAccountSince { get; set; }

    // ── Wideo: osobna biblioteka Bunny Stream tej instancji (zakładana przez Portal) ──
    public string? BunnyLibraryId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string? BunnyLibraryApiKey { get; set; }
    public string? BunnyCdnHostname { get; set; }
    public DateTime? GraceUntil { get; set; }

    // Stripe subscription lifecycle
    public string? StripeCustomerId { get; set; }
    public string? StripeSubscriptionId { get; set; }
    public string? StripeCheckoutSessionId { get; set; }
    public string BillingStatus { get; set; } = "none"; // none | trialing | active | past_due | canceled

    // Health monitoring
    public bool? IsHealthy { get; set; }
    public DateTime? LastHealthCheckAt { get; set; }
    public string? LastHealthError { get; set; }
    public int? LastHealthResponseMs { get; set; }
    public DateTime? UnhealthySinceUtc { get; set; }
    public bool DownAlertSent { get; set; }

    // ── Cena i uprawnienia z chwili zakupu ─────────────────────────────────
    /// <summary>
    /// Cena abonamentu zablokowana dla tego studia — zmiana cennika dotyczy tylko nowych klientów.
    /// Null = aktualna cena planu (darmowy plan albo studio, którego jeszcze nie objęła zmiana ceny).
    /// </summary>
    public decimal? LockedMonthlyPrice { get; set; }
    public decimal? LockedYearlyPrice { get; set; }
    /// <summary>Plan na czas okresu próbnego (np. „pro” dla nowych kont na darmowym Starcie) — do <see cref="TrialPlanEndsAt"/>.</summary>
    public string? TrialPlanId { get; set; }
    /// <summary>
    /// Koniec okresu próbnego planu — osobno od <see cref="TrialEndsAt"/> (okres próbny rozliczeń), żeby próba wyższego
    /// planu nie wstrzymywała rachunków za obecny plan.
    /// </summary>
    public DateTime? TrialPlanEndsAt { get; set; }

    /// <summary>
    /// Program testerów: 3 miesiące za darmo za cotygodniową opinię. Do <see cref="TesterUntil"/> studio nie dostaje
    /// rachunków ani blokady po okresie próbnym, a aplikacja raz w tygodniu prosi o krótką ankietę (<see cref="TesterFeedback"/>).
    /// </summary>
    public DateTime? TesterSince { get; set; }
    public DateTime? TesterUntil { get; set; }
    /// <summary>Jednorazowe „Wypróbuj 14 dni” z zablokowanej funkcji — kiedy wykorzystane.</summary>
    public DateTime? UpgradeTrialUsedAt { get; set; }
    /// <summary>
    /// „Podłoga” uprawnień (JSON z polami planu): studio nigdy nie dostaje mniej niż tu — tak obecni klienci
    /// zachowują to, co mieli przed zmianą pakietów. Można tu też dać studiu coś ponad plan.
    /// </summary>
    public string? FeatureFloor { get; set; }

    public Plan? Plan { get; set; }
    public ICollection<Subscription> Subscriptions { get; set; } = [];
}

public enum TenantStatus
{
    Pending,
    Provisioning,
    Active,
    Suspended,
    Destroyed
}
