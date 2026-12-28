using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using PTScheduler.Portal.Entities;

namespace PTScheduler.Portal.Data;

public class PortalDbContext(DbContextOptions<PortalDbContext> options)
    : IdentityDbContext<IdentityUser>(options), IDataProtectionKeyContext
{
    // Klucze ASP.NET Data Protection w bazie — aktualizacja portalu (odtworzenie
    // kontenera przez Guardiana) nie wylogowuje administratorów.
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<Plan> Plans => Set<Plan>();
    public DbSet<Subscription> Subscriptions => Set<Subscription>();
    public DbSet<LoginLog> LoginLogs => Set<LoginLog>();
    public DbSet<SiteSetting> SiteSettings => Set<SiteSetting>();
    public DbSet<BackupEntry> BackupEntries => Set<BackupEntry>();
    public DbSet<BackupCopy> BackupCopies => Set<BackupCopy>();
    public DbSet<BackupPin> BackupPins => Set<BackupPin>();
    public DbSet<PaymentRecord> PaymentRecords => Set<PaymentRecord>();
    public DbSet<TenantEvent> TenantEvents => Set<TenantEvent>();
    public DbSet<ServiceItem> ServiceItems => Set<ServiceItem>();
    public DbSet<TenantServicePrice> TenantServicePrices => Set<TenantServicePrice>();
    public DbSet<ServiceOrder> ServiceOrders => Set<ServiceOrder>();
    public DbSet<TenantCredit> TenantCredits => Set<TenantCredit>();
    public DbSet<AppFeedback> AppFeedbacks => Set<AppFeedback>();
    public DbSet<BugReport> BugReports => Set<BugReport>();
    public DbSet<GoogleCalendarGrant> GoogleCalendarGrants => Set<GoogleCalendarGrant>();
    public DbSet<TenantMailCounter> TenantMailCounters => Set<TenantMailCounter>();
    public DbSet<TenantAddon> TenantAddons => Set<TenantAddon>();
    public DbSet<TenantFeatureException> TenantFeatureExceptions => Set<TenantFeatureException>();
    public DbSet<PlanChangeLog> PlanChangeLogs => Set<PlanChangeLog>();
    public DbSet<UptimeMonitor> UptimeMonitors => Set<UptimeMonitor>();
    public DbSet<UptimeBeat> UptimeBeats => Set<UptimeBeat>();
    public DbSet<UptimeIncident> UptimeIncidents => Set<UptimeIncident>();
    public DbSet<InstagramAccount> InstagramAccounts => Set<InstagramAccount>();
    public DbSet<InstagramPost> InstagramPosts => Set<InstagramPost>();
    public DbSet<InstagramAsset> InstagramAssets => Set<InstagramAsset>();
    public DbSet<InstagramMedia> InstagramMedia => Set<InstagramMedia>();
    public DbSet<InstagramDaily> InstagramDaily => Set<InstagramDaily>();
    public DbSet<InstagramComment> InstagramComments => Set<InstagramComment>();
    public DbSet<SocialChannel> SocialChannels => Set<SocialChannel>();
    public DbSet<SocialPostTarget> SocialPostTargets => Set<SocialPostTarget>();
    public DbSet<TrackedLink> TrackedLinks => Set<TrackedLink>();
    public DbSet<TrackedLinkDay> TrackedLinkDays => Set<TrackedLinkDay>();
    public DbSet<BioItem> BioItems => Set<BioItem>();
    public DbSet<SocialThread> SocialThreads => Set<SocialThread>();
    public DbSet<SocialMessage> SocialMessages => Set<SocialMessage>();
    public DbSet<CommentRule> CommentRules => Set<CommentRule>();
    public DbSet<ContentSeries> ContentSeries => Set<ContentSeries>();
    public DbSet<LibraryItem> LibraryItems => Set<LibraryItem>();
    public DbSet<LaunchSignup> LaunchSignups => Set<LaunchSignup>();
    public DbSet<MarketingLead> MarketingLeads => Set<MarketingLead>();
    public DbSet<PricePromotion> PricePromotions => Set<PricePromotion>();
    public DbSet<AdPromotion> AdPromotions => Set<AdPromotion>();
    public DbSet<AdCampaign> AdCampaigns => Set<AdCampaign>();
    public DbSet<CommunityGroup> CommunityGroups => Set<CommunityGroup>();
    public DbSet<CommunityGroupPost> CommunityGroupPosts => Set<CommunityGroupPost>();
    public DbSet<WatchItem> WatchItems => Set<WatchItem>();
    public DbSet<WatchDay> WatchDays => Set<WatchDay>();
    public DbSet<StudioPromotion> StudioPromotions => Set<StudioPromotion>();
    public DbSet<StudioVideo> StudioVideos => Set<StudioVideo>();
    public DbSet<StudioScene> StudioScenes => Set<StudioScene>();
    public DbSet<StudioJob> StudioJobs => Set<StudioJob>();
    public DbSet<TesterFeedback> TesterFeedback => Set<TesterFeedback>();
    public DbSet<TenantOfferItem> TenantOfferItems => Set<TenantOfferItem>();
    public DbSet<TenantSmsCounter> TenantSmsCounters => Set<TenantSmsCounter>();
    public DbSet<TenantBill> TenantBills => Set<TenantBill>();
    public DbSet<TenantBillLine> TenantBillLines => Set<TenantBillLine>();
    public DbSet<ResourceSample> ResourceSamples => Set<ResourceSample>();
    public DbSet<InviteCode> InviteCodes => Set<InviteCode>();
    public DbSet<FunnelCounter> FunnelCounters => Set<FunnelCounter>();
    public DbSet<TrainerMeeting> TrainerMeetings => Set<TrainerMeeting>();
    public DbSet<TrainerSurveyResponse> TrainerSurveyResponses => Set<TrainerSurveyResponse>();
    public DbSet<MascotAsset> MascotAssets => Set<MascotAsset>();
    public DbSet<AiUsageLog> AiUsageLogs => Set<AiUsageLog>();
    public DbSet<TenantMetricSnapshot> TenantMetricSnapshots => Set<TenantMetricSnapshot>();
    public DbSet<LegalAcceptance> LegalAcceptances => Set<LegalAcceptance>();
    public DbSet<InboxThread> InboxThreads => Set<InboxThread>();
    public DbSet<InboxMessage> InboxMessages => Set<InboxMessage>();
    public DbSet<TenantVideo> TenantVideos => Set<TenantVideo>();
    public DbSet<TenantVideoFolder> TenantVideoFolders => Set<TenantVideoFolder>();
    public DbSet<TenantImage> TenantImages => Set<TenantImage>();
    public DbSet<CommunityExercise> CommunityExercises => Set<CommunityExercise>();
    public DbSet<SalesDocument> SalesDocuments => Set<SalesDocument>();
    public DbSet<SalesDocumentLine> SalesDocumentLines => Set<SalesDocumentLine>();
    public DbSet<SalesLedgerEntry> SalesLedger => Set<SalesLedgerEntry>();
    public DbSet<Expense> Expenses => Set<Expense>();
    public DbSet<FinanceEvent> FinanceEvents => Set<FinanceEvent>();
    public DbSet<GarminConnection> GarminConnections => Set<GarminConnection>();
    public DbSet<GarminAuthRequest> GarminAuthRequests => Set<GarminAuthRequest>();
    public DbSet<GarminInboxItem> GarminInbox => Set<GarminInboxItem>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);

        b.Entity<InviteCode>(e =>
        {
            e.HasIndex(c => c.Code).IsUnique();
            e.Property(c => c.Code).HasMaxLength(40);
        });

        b.Entity<LegalAcceptance>(e =>
        {
            e.HasIndex(a => new { a.TenantId, a.DocKey, a.Version });
            e.Property(a => a.DocKey).HasMaxLength(40);
            e.Property(a => a.Version).HasMaxLength(20);
        });

        b.Entity<TenantMetricSnapshot>(e => e.HasIndex(m => new { m.TenantId, m.Date }).IsUnique());

        b.Entity<MascotAsset>(e =>
        {
            e.HasKey(m => m.Mood);
            e.Property(m => m.Mood).HasMaxLength(20);
            e.Property(m => m.ContentType).HasMaxLength(40);
        });

        b.Entity<AiUsageLog>(e =>
        {
            e.HasIndex(l => l.CreatedAt);
            e.HasIndex(l => new { l.TenantId, l.CreatedAt });
            e.Property(l => l.Feature).HasMaxLength(40);
            e.Property(l => l.Model).HasMaxLength(120);
            e.Property(l => l.Error).HasMaxLength(500);
            e.Property(l => l.CostUsd).HasPrecision(12, 6);
        });

        b.Entity<FunnelCounter>(e =>
        {
            e.HasIndex(c => new { c.Day, c.Kind }).IsUnique();
            e.Property(c => c.Kind).HasMaxLength(32);
        });

        b.Entity<Tenant>(e =>
        {
            e.HasIndex(t => t.Slug).IsUnique();
            e.HasIndex(t => t.ReferredByTenantId);
            e.HasIndex(t => t.SignupSource);
            e.Property(t => t.SignupSource).HasMaxLength(16);
            e.HasIndex(t => t.PromotionId);
            e.Property(t => t.PromotionName).HasMaxLength(140);
            e.Property(t => t.PromotionKind).HasMaxLength(16);
            e.HasIndex(t => t.RegistrationKey);
            e.HasIndex(t => t.Domain).IsUnique();
            e.HasIndex(t => t.Port).IsUnique();
            e.HasOne(t => t.Plan).WithMany(p => p.Tenants).HasForeignKey(t => t.PlanId);
            e.Property(t => t.InvoiceName).HasMaxLength(300);
            e.Property(t => t.InvoiceAddress).HasMaxLength(500);
            e.Property(t => t.InvoiceTaxId).HasMaxLength(32);
            e.Property(t => t.InvoiceEmail).HasMaxLength(256);
        });

        b.Entity<Plan>(e =>
        {
            e.HasKey(p => p.Id);
        });

        b.Entity<Subscription>(e =>
        {
            e.HasOne(s => s.Tenant).WithMany(t => t.Subscriptions).HasForeignKey(s => s.TenantId);
            e.HasOne(s => s.Plan).WithMany().HasForeignKey(s => s.PlanId);
        });

        b.Entity<LoginLog>(e =>
        {
            e.HasIndex(l => l.Email);
            e.HasIndex(l => l.CreatedAt);
        });

        b.Entity<SiteSetting>(e =>
        {
            e.HasKey(s => s.Key);
        });

        b.Entity<ResourceSample>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.At });
            e.HasIndex(x => x.At);
        });

        b.Entity<BackupEntry>(e =>
        {
            e.HasIndex(x => x.Slug);
            e.HasIndex(x => x.CreatedAt);
            e.Property(x => x.VerifyInfo).HasMaxLength(1000);
            e.Property(x => x.OffsiteInfo).HasMaxLength(1000);
        });
        b.Entity<BackupCopy>(e =>
        {
            e.HasIndex(x => new { x.BackupEntryId, x.Target }).IsUnique();
            e.Property(x => x.Target).HasMaxLength(16);
            e.Property(x => x.Info).HasMaxLength(1000);
        });
        b.Entity<BackupPin>(e =>
        {
            e.HasIndex(x => x.Stem).IsUnique();
            e.Property(x => x.Stem).HasMaxLength(200);
        });

        b.Entity<PaymentRecord>(e =>
        {
            e.HasIndex(p => p.TenantId);
            e.HasIndex(p => p.CreatedAt);
            e.HasIndex(p => p.StripeInvoiceId);
            e.HasIndex(p => p.ExternalPaymentId);
            e.HasOne(p => p.Tenant).WithMany().HasForeignKey(p => p.TenantId);
            e.HasOne(p => p.ServiceOrder).WithMany().HasForeignKey(p => p.ServiceOrderId);
        });

        b.Entity<TenantVideo>(e =>
        {
            e.HasIndex(x => x.VideoGuid).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.Kind });
            e.Property(x => x.VideoGuid).HasMaxLength(64);
            e.Property(x => x.Kind).HasMaxLength(20);
            e.Property(x => x.Title).HasMaxLength(200);
            e.HasOne(x => x.Tenant).WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<TenantImage>(e =>
        {
            e.HasIndex(x => x.Path).IsUnique();
            e.HasIndex(x => x.TenantId);
            e.Property(x => x.Path).HasMaxLength(200);
            e.Property(x => x.Kind).HasMaxLength(20);
            e.HasOne(x => x.Tenant).WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<TenantVideoFolder>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.Kind }).IsUnique();
            e.Property(x => x.Kind).HasMaxLength(20);
            e.Property(x => x.CollectionId).HasMaxLength(64);
        });

        b.Entity<CommunityExercise>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.SourceExerciseId }).IsUnique();
            e.HasIndex(x => new { x.Hidden, x.NamePl });
            e.Property(x => x.NamePl).HasMaxLength(200);
            e.Property(x => x.NameEn).HasMaxLength(200);
            e.Property(x => x.Description).HasMaxLength(4000);
            e.Property(x => x.PrimaryMuscles).HasMaxLength(300);
            e.Property(x => x.SecondaryMuscles).HasMaxLength(300);
            e.Property(x => x.Category).HasMaxLength(40);
            e.Property(x => x.Level).HasMaxLength(20);
            e.Property(x => x.Equipment).HasMaxLength(60);
            e.Property(x => x.Force).HasMaxLength(20);
            e.Property(x => x.Mechanic).HasMaxLength(20);
            e.Property(x => x.Tracking).HasMaxLength(30);
            e.Property(x => x.ImageUrls).HasMaxLength(2000);
            e.Property(x => x.VideoType).HasMaxLength(20);
            e.Property(x => x.VideoRef).HasMaxLength(500);
            e.Property(x => x.AuthorName).HasMaxLength(200);
            e.HasOne(x => x.Tenant).WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<InboxThread>(e =>
        {
            e.HasIndex(x => new { x.Folder, x.LastAt });
            e.HasIndex(x => new { x.Counterpart, x.SubjectKey });
            e.Property(x => x.Subject).HasMaxLength(300);
            e.Property(x => x.SubjectKey).HasMaxLength(300);
            e.Property(x => x.Counterpart).HasMaxLength(320);
            e.Property(x => x.CounterpartName).HasMaxLength(200);
            e.Property(x => x.Snippet).HasMaxLength(200);
            e.Property(x => x.Category).HasMaxLength(30);
            e.Property(x => x.Summary).HasMaxLength(220);
            e.Property(x => x.TriageSource).HasMaxLength(12);
            e.Property(x => x.Folder).HasConversion<string>().HasMaxLength(16);
            e.HasOne(x => x.Tenant).WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<InboxMessage>(e =>
        {
            e.HasIndex(x => x.ThreadId);
            e.HasIndex(x => x.MessageId);
            e.Property(x => x.MessageId).HasMaxLength(500);
            e.Property(x => x.InReplyTo).HasMaxLength(500);
            e.Property(x => x.FromAddress).HasMaxLength(320);
            e.Property(x => x.FromName).HasMaxLength(200);
            e.Property(x => x.ToAddress).HasMaxLength(320);
            e.Property(x => x.Subject).HasMaxLength(300);
            e.Property(x => x.SentBy).HasMaxLength(320);
            e.HasOne(x => x.Thread).WithMany(t => t.Messages).HasForeignKey(x => x.ThreadId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<AppFeedback>(e =>
        {
            e.Property(x => x.Text).HasMaxLength(2000);
            e.Property(x => x.AuthorEmail).HasMaxLength(256);
            e.Property(x => x.ContactEmail).HasMaxLength(256);
            e.Property(x => x.PublicAuthor).HasMaxLength(120);
            e.HasIndex(x => x.CreatedAt);
            e.HasOne(x => x.Tenant).WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<BugReport>(e =>
        {
            e.Property(x => x.Comment).HasMaxLength(2000);
            e.Property(x => x.PageUrl).HasMaxLength(500);
            e.Property(x => x.PageTitle).HasMaxLength(200);
            e.Property(x => x.AuthorEmail).HasMaxLength(256);
            e.Property(x => x.AuthorName).HasMaxLength(120);
            e.Property(x => x.AuthorRole).HasMaxLength(40);
            e.Property(x => x.UserAgent).HasMaxLength(400);
            e.Property(x => x.Viewport).HasMaxLength(40);
            e.Property(x => x.AppVersion).HasMaxLength(80);
            e.Property(x => x.ClientErrors).HasMaxLength(8000);
            e.Property(x => x.ScreenshotType).HasMaxLength(20);
            e.Property(x => x.AdminNote).HasMaxLength(2000);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            e.HasIndex(x => new { x.Status, x.CreatedAt });
            e.HasOne(x => x.Tenant).WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<TenantMailCounter>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.Day }).IsUnique();
            e.HasOne(x => x.Tenant).WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<GoogleCalendarGrant>(e =>
        {
            e.Property(x => x.UserKey).HasMaxLength(64);
            e.Property(x => x.GoogleEmail).HasMaxLength(256);
            e.Property(x => x.RefreshToken).HasMaxLength(1024);
            e.HasIndex(x => new { x.TenantId, x.UserKey }).IsUnique();
            e.HasOne(x => x.Tenant).WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<TenantEvent>(e =>
        {
            e.HasIndex(x => x.TenantId);
            e.HasIndex(x => x.OccurredAt);
            e.HasIndex(x => x.EventType);
            e.HasOne(x => x.Tenant).WithMany().HasForeignKey(x => x.TenantId);
        });

        b.Entity<ServiceItem>(e =>
        {
            e.HasIndex(x => x.Category);
            e.HasIndex(x => x.IsActive);
            e.HasIndex(x => x.FulfillmentType);
            e.Property(x => x.FulfillmentType).HasDefaultValue("manual");
            e.Property(x => x.StripePriceId).HasMaxLength(100);
        });

        b.Entity<TenantAddon>(e =>
        {
            e.Property(x => x.Status).HasMaxLength(16);
            e.Property(x => x.StripeSubscriptionItemId).HasMaxLength(100);
            e.HasIndex(x => new { x.TenantId, x.Status });
            e.HasOne(x => x.Tenant).WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.ServiceItem).WithMany().HasForeignKey(x => x.ServiceItemId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<TenantOfferItem>(e =>
        {
            e.Property(x => x.Kind).HasMaxLength(16);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Description).HasMaxLength(1000);
            e.Property(x => x.InternalNote).HasMaxLength(1000);
            e.Property(x => x.Billing).HasMaxLength(16);
            e.Property(x => x.Effect).HasMaxLength(32);
            e.Property(x => x.UnitPrice).HasPrecision(12, 2);
            e.Property(x => x.CreatedBy).HasMaxLength(256);
            e.Ignore(x => x.Total);
            e.Ignore(x => x.TotalEffect);
            e.HasIndex(x => x.TenantId);
            e.HasOne(x => x.Tenant).WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.ServiceItem).WithMany().HasForeignKey(x => x.ServiceItemId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<TenantBill>(e =>
        {
            e.Property(x => x.Number).HasMaxLength(32);
            e.Property(x => x.Amount).HasPrecision(12, 2);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.PaidVia).HasMaxLength(32);
            e.Property(x => x.PayToken).HasMaxLength(64);
            e.Property(x => x.PaymentGateway).HasMaxLength(32);
            e.Property(x => x.PaymentExternalId).HasMaxLength(200);
            e.Property(x => x.AdminNote).HasMaxLength(1000);
            e.HasIndex(x => x.Number).IsUnique();
            e.HasIndex(x => x.PayToken).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.PeriodStart });
            e.Property(x => x.PaymentSessionId).HasMaxLength(64);
            e.HasIndex(x => x.PaymentExternalId);
            e.HasIndex(x => x.PaymentSessionId);
            e.HasOne(x => x.Tenant).WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Lines).WithOne(l => l.Bill).HasForeignKey(l => l.BillId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<SalesDocument>(e =>
        {
            e.Property(x => x.Kind).HasMaxLength(16);
            e.Property(x => x.Number).HasMaxLength(64);
            e.Property(x => x.PaymentMethod).HasMaxLength(40);
            e.Property(x => x.Mode).HasMaxLength(16);
            e.Property(x => x.CorrectionReason).HasMaxLength(500);
            e.Property(x => x.Seller).HasMaxLength(1000);
            e.Property(x => x.BuyerName).HasMaxLength(300);
            e.Property(x => x.BuyerAddress).HasMaxLength(500);
            e.Property(x => x.BuyerTaxId).HasMaxLength(32);
            e.Property(x => x.BuyerEmail).HasMaxLength(256);
            e.Property(x => x.Net).HasPrecision(12, 2);
            e.Property(x => x.Vat).HasPrecision(12, 2);
            e.Property(x => x.Gross).HasPrecision(12, 2);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.VatNote).HasMaxLength(300);
            e.Property(x => x.Note).HasMaxLength(1000);
            e.Property(x => x.Provider).HasMaxLength(16);
            e.Property(x => x.ExternalId).HasMaxLength(64);
            e.Property(x => x.ExternalUrl).HasMaxLength(500);
            e.Property(x => x.ExternalError).HasMaxLength(1000);
            e.Property(x => x.CancelReason).HasMaxLength(500);
            e.Property(x => x.CreatedBy).HasMaxLength(256);
            // Jeden numer w serii raz na rok — chroni przed dziurą i duplikatem przy równoczesnym wystawianiu.
            e.Property(x => x.Series).HasMaxLength(16);
            e.HasIndex(x => new { x.Series, x.Year, x.Seq }).IsUnique().HasFilter("\"Seq\" > 0");
            // Jedna wpłata = najwyżej jeden dokument sprzedaży (korekty mają własne wpisy).
            e.HasIndex(x => x.PaymentRecordId).IsUnique().HasFilter("\"PaymentRecordId\" IS NOT NULL AND \"Kind\" <> 'korekta' AND \"Status\" <> 2");
            e.HasIndex(x => x.IssueDate);
            e.HasIndex(x => x.TenantId);
            e.HasOne(x => x.Tenant).WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.Corrects).WithMany().HasForeignKey(x => x.CorrectsId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne(l => l.Document).HasForeignKey(l => l.DocumentId);
        });

        b.Entity<SalesDocumentLine>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(300);
            e.Property(x => x.Unit).HasMaxLength(16);
            e.Property(x => x.VatRate).HasMaxLength(8);
            e.Property(x => x.Quantity).HasPrecision(12, 3);
            e.Property(x => x.UnitGross).HasPrecision(12, 2);
            e.Property(x => x.Net).HasPrecision(12, 2);
            e.Property(x => x.Vat).HasPrecision(12, 2);
            e.Property(x => x.Gross).HasPrecision(12, 2);
        });

        b.Entity<SalesLedgerEntry>(e =>
        {
            e.Property(x => x.Amount).HasPrecision(12, 2);
            e.Property(x => x.Description).HasMaxLength(500);
            e.Property(x => x.Source).HasMaxLength(16);
            e.Property(x => x.CreatedBy).HasMaxLength(256);
            e.Property(x => x.ExcludedReason).HasMaxLength(500);
            // Wpłata trafia do ewidencji dokładnie raz, nawet gdy synchronizacja ruszy dwa razy naraz.
            e.HasIndex(x => x.PaymentRecordId).IsUnique().HasFilter("\"PaymentRecordId\" IS NOT NULL AND \"Source\" = 'payment'");
            e.HasIndex(x => x.Date);
        });

        b.Entity<Expense>(e =>
        {
            e.Property(x => x.Amount).HasPrecision(12, 2);
            e.Property(x => x.Vendor).HasMaxLength(200);
            e.Property(x => x.Description).HasMaxLength(500);
            e.Property(x => x.Category).HasMaxLength(40);
            e.Property(x => x.DocumentNumber).HasMaxLength(100);
            e.Property(x => x.ExternalId).HasMaxLength(64);
            e.HasIndex(x => x.ExternalId);
            e.Property(x => x.AttachmentName).HasMaxLength(200);
            e.Property(x => x.AttachmentType).HasMaxLength(100);
            e.Property(x => x.CreatedBy).HasMaxLength(256);
            e.Property(x => x.DeletedReason).HasMaxLength(500);
            e.HasIndex(x => x.Date);
        });

        b.Entity<FinanceEvent>(e =>
        {
            e.Property(x => x.Actor).HasMaxLength(256);
            e.Property(x => x.Action).HasMaxLength(60);
            e.Property(x => x.Entity).HasMaxLength(40);
            e.Property(x => x.Detail).HasMaxLength(2000);
            e.HasIndex(x => x.At);
        });

        b.Entity<TenantBillLine>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Detail).HasMaxLength(500);
            e.Property(x => x.UnitPrice).HasPrecision(12, 2);
            e.Property(x => x.Amount).HasPrecision(12, 2);
        });

        b.Entity<TenantSmsCounter>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.Month }).IsUnique();
            e.HasOne(x => x.Tenant).WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<TenantCredit>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.CreditType }).IsUnique();
            e.HasOne(x => x.Tenant).WithMany().HasForeignKey(x => x.TenantId);
        });

        b.Entity<TenantServicePrice>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.ServiceItemId }).IsUnique();
            e.HasOne(x => x.Tenant).WithMany().HasForeignKey(x => x.TenantId);
            e.HasOne(x => x.ServiceItem).WithMany().HasForeignKey(x => x.ServiceItemId);
        });

        b.Entity<ServiceOrder>(e =>
        {
            e.HasIndex(x => x.TenantId);
            e.HasIndex(x => x.CreatedAt);
            e.HasIndex(x => x.Status);
            e.HasIndex(x => x.OrderGroupId);
            e.HasIndex(x => x.PaymentExternalId);
            e.HasOne(x => x.Tenant).WithMany().HasForeignKey(x => x.TenantId);
            e.HasOne(x => x.ServiceItem).WithMany().HasForeignKey(x => x.ServiceItemId);
        });

        b.Entity<TenantFeatureException>(e =>
        {
            e.HasIndex(x => x.TenantId);
            e.Property(x => x.Key).HasMaxLength(64);
            e.Property(x => x.ValueJson).HasMaxLength(64);
            e.Property(x => x.Note).HasMaxLength(500);
            e.Property(x => x.CreatedBy).HasMaxLength(256);
            e.HasOne(x => x.Tenant).WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<TesterFeedback>(e =>
        {
            e.HasIndex(x => new { x.TenantId, x.Week }).IsUnique();
            e.HasIndex(x => x.CreatedAt);
            e.Property(x => x.Annoyed).HasMaxLength(2000);
            e.Property(x => x.Missing).HasMaxLength(2000);
        });

        b.Entity<UptimeMonitor>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(120);
            e.Property(x => x.Url).HasMaxLength(500);
            e.Property(x => x.Keyword).HasMaxLength(200);
            e.Property(x => x.LastError).HasMaxLength(500);
            e.HasIndex(x => x.TenantId);
        });
        b.Entity<UptimeBeat>(e =>
        {
            e.HasIndex(x => new { x.MonitorId, x.At });
            e.HasIndex(x => x.At);
            e.Property(x => x.Error).HasMaxLength(300);
        });
        b.Entity<UptimeIncident>(e =>
        {
            e.HasIndex(x => new { x.MonitorId, x.StartedAt });
            e.Property(x => x.Error).HasMaxLength(500);
        });

        b.Entity<InstagramAccount>(e =>
        {
            e.Property(x => x.PageId).HasMaxLength(64);
            e.Property(x => x.IgUserId).HasMaxLength(64);
            e.Property(x => x.Username).HasMaxLength(64);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.PictureUrl).HasMaxLength(2000);
            e.Property(x => x.LastError).HasMaxLength(500);
            e.Property(x => x.Provider).HasMaxLength(16);
        });
        b.Entity<InstagramPost>(e =>
        {
            e.HasIndex(x => new { x.Status, x.ScheduledAt });
            e.HasIndex(x => x.SeriesId);
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.Caption).HasMaxLength(2200);
            e.Property(x => x.Pillar).HasMaxLength(32);
            e.Property(x => x.Source).HasMaxLength(16);
            e.Property(x => x.ContainerId).HasMaxLength(64);
            e.Property(x => x.IgMediaId).HasMaxLength(64);
            e.Property(x => x.Permalink).HasMaxLength(500);
            e.Property(x => x.Error).HasMaxLength(1000);
            e.HasMany(x => x.Assets).WithOne(x => x.Post).HasForeignKey(x => x.PostId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<InstagramAsset>(e =>
        {
            e.HasIndex(x => x.Token).IsUnique();
            e.HasIndex(x => new { x.PostId, x.Order });
            e.Property(x => x.Kind).HasMaxLength(8);
            e.Property(x => x.Token).HasMaxLength(32);
            e.Property(x => x.ExternalUrl).HasMaxLength(2000);
        });
        b.Entity<InstagramMedia>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(64);
            e.HasIndex(x => x.PostedAt);
            e.Property(x => x.MediaType).HasMaxLength(32);
            e.Property(x => x.ProductType).HasMaxLength(32);
            e.Property(x => x.Platform).HasMaxLength(16);
            e.Property(x => x.Permalink).HasMaxLength(500);
            e.Property(x => x.ThumbnailUrl).HasMaxLength(2000);
        });
        b.Entity<InstagramDaily>(e => e.HasKey(x => x.Day));
        b.Entity<SocialChannel>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Handle).HasMaxLength(100);
            e.Property(x => x.ExternalId).HasMaxLength(64);
            e.Property(x => x.PictureUrl).HasMaxLength(2000);
            e.Property(x => x.ProfileUrl).HasMaxLength(500);
            e.Property(x => x.LastError).HasMaxLength(500);
        });
        b.Entity<SocialPostTarget>(e =>
        {
            e.HasIndex(x => new { x.PostId, x.ChannelId }).IsUnique();
            e.HasIndex(x => x.Status);
            e.Property(x => x.Caption).HasMaxLength(5000);
            e.Property(x => x.ContainerId).HasMaxLength(64);
            e.Property(x => x.ExternalId).HasMaxLength(128);
            e.Property(x => x.Permalink).HasMaxLength(500);
            e.Property(x => x.Error).HasMaxLength(1000);
            e.HasOne(x => x.Post).WithMany().HasForeignKey(x => x.PostId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Channel).WithMany().HasForeignKey(x => x.ChannelId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<TrackedLink>(e =>
        {
            e.HasIndex(x => x.Code).IsUnique();
            e.HasIndex(x => new { x.PostId, x.Channel });
            e.Property(x => x.Code).HasMaxLength(16);
            e.Property(x => x.Channel).HasMaxLength(16);
            e.Property(x => x.Label).HasMaxLength(120);
            e.Property(x => x.Target).HasMaxLength(300);
            e.HasOne<InstagramPost>().WithMany().HasForeignKey(x => x.PostId).OnDelete(DeleteBehavior.SetNull);
        });
        b.Entity<SocialThread>(e =>
        {
            e.HasIndex(x => new { x.Platform, x.ExternalId }).IsUnique();
            e.Property(x => x.HumanReason).HasMaxLength(120);
            e.HasIndex(x => x.LastMessageAt);
            e.Property(x => x.Platform).HasMaxLength(16);
            e.Property(x => x.ExternalId).HasMaxLength(128);
            e.Property(x => x.ParticipantId).HasMaxLength(64);
            e.Property(x => x.ParticipantName).HasMaxLength(120);
            e.Property(x => x.Snippet).HasMaxLength(200);
            e.Property(x => x.Suggestion).HasMaxLength(1000);
        });
        b.Entity<SocialMessage>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(200);
            e.Property(x => x.Text).HasMaxLength(4000);
            e.HasIndex(x => new { x.ThreadId, x.At });
            e.HasOne<SocialThread>().WithMany().HasForeignKey(x => x.ThreadId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<ContentSeries>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(80);
            e.Property(x => x.Pillar).HasMaxLength(32);
            e.Property(x => x.Format).HasMaxLength(16);
            e.Property(x => x.Brief).HasMaxLength(500);
            e.Property(x => x.Hashtag).HasMaxLength(60);
        });
        b.Entity<WatchItem>(e =>
        {
            e.HasIndex(x => new { x.Kind, x.Value }).IsUnique();
            e.Property(x => x.Kind).HasMaxLength(16);
            e.Property(x => x.Value).HasMaxLength(100);
            e.Property(x => x.HashtagId).HasMaxLength(64);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Bio).HasMaxLength(500);
            e.Property(x => x.PictureUrl).HasMaxLength(2000);
            e.Property(x => x.Insights).HasMaxLength(4000);
            e.Property(x => x.LastError).HasMaxLength(500);
        });
        b.Entity<WatchDay>(e =>
        {
            e.HasKey(x => new { x.WatchId, x.Day });
            e.HasOne<WatchItem>().WithMany().HasForeignKey(x => x.WatchId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<AdPromotion>(e =>
        {
            e.HasIndex(x => x.PostId);
            e.Property(x => x.Mode).HasMaxLength(16);
            e.Property(x => x.Account).HasMaxLength(40);
            e.Property(x => x.Currency).HasMaxLength(8);
            e.Property(x => x.CampaignId).HasMaxLength(40);
            e.Property(x => x.AdSetId).HasMaxLength(40);
            e.Property(x => x.CreativeId).HasMaxLength(40);
            e.Property(x => x.AdId).HasMaxLength(40);
            e.Property(x => x.LeadFormId).HasMaxLength(40);
            e.Property(x => x.SetsJson).HasMaxLength(4000);
            e.Property(x => x.DailyBudget).HasPrecision(10, 2);
            e.Property(x => x.Spend).HasPrecision(12, 2);
            e.Property(x => x.InterestsJson).HasMaxLength(2000);
            e.Property(x => x.Error).HasMaxLength(1000);
            e.Property(x => x.Title).HasMaxLength(200);
            e.HasOne<InstagramPost>().WithMany().HasForeignKey(x => x.PostId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<TrackedLink>().WithMany().HasForeignKey(x => x.LinkId).OnDelete(DeleteBehavior.SetNull);
        });
        b.Entity<AdCampaign>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(120);
            e.Property(x => x.Template).HasMaxLength(32);
            e.Property(x => x.Goal).HasMaxLength(16);
            e.Property(x => x.Cities).HasMaxLength(300);
            e.Property(x => x.InterestsJson).HasMaxLength(2000);
            e.Property(x => x.Visual).HasMaxLength(16);
            e.Property(x => x.Headline).HasMaxLength(120);
            e.Property(x => x.Body).HasMaxLength(600);
            e.Property(x => x.Platforms).HasMaxLength(100);
            e.Property(x => x.DailyBudget).HasPrecision(10, 2);
            e.Property(x => x.LinksJson).HasMaxLength(1000);
            e.Property(x => x.Error).HasMaxLength(1000);
            e.HasOne<AdPromotion>().WithMany().HasForeignKey(x => x.PromotionId).OnDelete(DeleteBehavior.SetNull);
        });
        b.Entity<CommunityGroup>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(160);
            e.Property(x => x.Url).HasMaxLength(500);
            e.Property(x => x.Members).HasMaxLength(40);
            e.Property(x => x.PromoDays).HasMaxLength(20);
            e.Property(x => x.Rules).HasMaxLength(1000);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.HasOne<TrackedLink>().WithMany().HasForeignKey(x => x.LinkId).OnDelete(DeleteBehavior.SetNull);
        });
        b.Entity<CommunityGroupPost>(e =>
        {
            e.HasIndex(x => x.GroupId);
            e.Property(x => x.Tone).HasMaxLength(16);
            e.Property(x => x.Text).HasMaxLength(3000);
            e.HasOne<CommunityGroup>().WithMany().HasForeignKey(x => x.GroupId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<LibraryItem>(e =>
        {
            e.HasIndex(x => new { x.Source, x.Ref }).IsUnique();
            e.Property(x => x.Source).HasMaxLength(16);
            e.Property(x => x.Ref).HasMaxLength(200);
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.Tags).HasMaxLength(500);
        });
        b.Entity<PricePromotion>(e =>
        {
            e.HasIndex(x => x.Code).IsUnique();
            e.Property(x => x.Code).HasMaxLength(40);
            e.Property(x => x.Name).HasMaxLength(80);
            e.Property(x => x.Kind).HasMaxLength(16);
            e.Property(x => x.PlanIds).HasMaxLength(200);
            e.Property(x => x.BannerText).HasMaxLength(200);
        });

        b.Entity<MarketingLead>(e =>
        {
            e.HasIndex(x => x.Email).IsUnique();
            e.HasIndex(x => x.Token).IsUnique();
            e.HasIndex(x => x.NextAt);
            e.Property(x => x.Email).HasMaxLength(160);
            e.Property(x => x.Tool).HasMaxLength(20);
            e.Property(x => x.Source).HasMaxLength(40);
            e.Property(x => x.Token).HasMaxLength(40);
        });

        b.Entity<LaunchSignup>(e =>
        {
            e.HasIndex(x => x.PromotionId);
            e.HasIndex(x => x.Email).IsUnique();
            e.Property(x => x.Email).HasMaxLength(160);
            e.Property(x => x.Source).HasMaxLength(40);
        });
        b.Entity<CommentRule>(e =>
        {
            e.Property(x => x.Keyword).HasMaxLength(40);
            e.Property(x => x.Message).HasMaxLength(1000);
            e.Property(x => x.PublicReply).HasMaxLength(300);
            e.Property(x => x.Target).HasMaxLength(300);
            e.HasOne<TrackedLink>().WithMany().HasForeignKey(x => x.LinkId).OnDelete(DeleteBehavior.SetNull);
        });
        b.Entity<BioItem>(e =>
        {
            e.Property(x => x.Title).HasMaxLength(80);
            e.Property(x => x.Subtitle).HasMaxLength(120);
            e.Property(x => x.Target).HasMaxLength(500);
            e.Property(x => x.Icon).HasMaxLength(40);
            e.HasOne<TrackedLink>().WithMany().HasForeignKey(x => x.LinkId).OnDelete(DeleteBehavior.SetNull);
        });
        b.Entity<TrackedLinkDay>(e =>
        {
            e.HasKey(x => new { x.LinkId, x.Day });
            e.HasOne<TrackedLink>().WithMany().HasForeignKey(x => x.LinkId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<InstagramComment>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(64);
            e.Property(x => x.MediaId).HasMaxLength(64);
            e.Property(x => x.ParentId).HasMaxLength(64);
            e.Property(x => x.Username).HasMaxLength(64);
            e.Property(x => x.Text).HasMaxLength(2200);
            e.Property(x => x.Suggestion).HasMaxLength(1000);
            e.Property(x => x.Platform).HasMaxLength(16);
            e.Property(x => x.ReplyError).HasMaxLength(500);
            e.HasIndex(x => new { x.Done, x.At });
            e.HasIndex(x => x.MediaId);
        });

        b.Entity<StudioPromotion>(e =>
        {
            e.HasIndex(x => new { x.Status, x.RunAfter });
            e.HasIndex(x => x.CreatedAt);
            e.Property(x => x.Brief).HasMaxLength(2000);
            e.Property(x => x.Comment).HasMaxLength(2000);
            e.Property(x => x.Error).HasMaxLength(1000);
            e.Property(x => x.ResultJson).HasColumnType("jsonb");
        });

        b.Entity<StudioVideo>(e =>
        {
            e.HasIndex(x => x.Slug).IsUnique();
            e.HasIndex(x => x.Status);
            e.HasIndex(x => x.PromotionId);
            e.Property(x => x.Slug).HasMaxLength(64);
            e.Property(x => x.VideoHost).HasMaxLength(16).HasDefaultValue("");
            e.Property(x => x.TipKey).HasMaxLength(60);
            e.Property(x => x.Music).HasMaxLength(40);
            e.Property(x => x.Similar).HasMaxLength(200);
            e.Property(x => x.Origin).HasMaxLength(40);
            e.Property(x => x.Brief).HasMaxLength(2000);
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.Description).HasMaxLength(2000);
            e.Property(x => x.PinnedComment).HasMaxLength(1000);
            e.Property(x => x.ReviewComment).HasMaxLength(2000);
            e.Property(x => x.LastError).HasMaxLength(2000);
            e.Property(x => x.TagsJson).HasColumnType("jsonb");
            e.Property(x => x.SourcesJson).HasColumnType("jsonb");
            e.Property(x => x.HooksJson).HasColumnType("jsonb");
            e.Property(x => x.QaJson).HasColumnType("jsonb");
            e.HasMany(x => x.Scenes).WithOne(s => s.Video).HasForeignKey(s => s.VideoId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<StudioScene>(e =>
        {
            e.HasIndex(x => new { x.VideoId, x.Order });
            e.Property(x => x.Kind).HasMaxLength(16);
            e.Property(x => x.Headline).HasMaxLength(120);
            e.Property(x => x.Icon).HasMaxLength(16);
            e.Property(x => x.Text).HasMaxLength(1000);
            e.Property(x => x.SpeechText).HasMaxLength(1500);
            e.Property(x => x.StoryJson).HasColumnType("jsonb");
        });

        b.Entity<StudioJob>(e =>
        {
            e.HasIndex(x => new { x.Status, x.RunAfter });
            e.HasIndex(x => x.VideoId);
            e.Property(x => x.Type).HasMaxLength(32);
            e.Property(x => x.Error).HasMaxLength(2000);
            e.Property(x => x.PayloadJson).HasColumnType("jsonb");
        });

        b.Entity<PlanChangeLog>(e =>
        {
            e.HasIndex(x => x.ChangedAt);
            e.Property(x => x.PlanId).HasMaxLength(64);
            e.Property(x => x.ChangedBy).HasMaxLength(256);
        });

        SeedPlans(b);
        b.Entity<GarminConnection>(e =>
        {
            e.HasIndex(x => x.GarminUserId).IsUnique();
            e.HasIndex(x => new { x.TenantId, x.TenantClientId });
            e.Property(x => x.GarminUserId).HasMaxLength(100);
            e.Property(x => x.Permissions).HasMaxLength(300);
            e.HasOne(x => x.Tenant).WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<GarminAuthRequest>(e =>
        {
            e.HasIndex(x => x.State).IsUnique();
            e.Property(x => x.State).HasMaxLength(64);
            e.Property(x => x.CodeVerifier).HasMaxLength(128);
            e.Property(x => x.ReturnPath).HasMaxLength(200);
        });
        b.Entity<GarminInboxItem>(e =>
        {
            e.HasIndex(x => new { x.ProcessedAt, x.Id });
            e.Property(x => x.Kinds).HasMaxLength(200);
            e.Property(x => x.Error).HasMaxLength(500);
        });

        SeedServiceItems(b);
    }

    private static void SeedPlans(ModelBuilder b)
    {
        // Pakiety od 2026-11: Start (darmowy, po 14 dniach Pro), Solo, Pro (najczęściej wybierany), Business (zespół i marka).
        // Obecne studia zachowują cenę (Tenant.LockedMonthlyPrice) i uprawnienia sprzed zmiany (Tenant.FeatureFloor).
        const int unlimited = int.MaxValue;
        b.Entity<Plan>().HasData(
            new Plan
            {
                Id = "start",
                Name = "Start",
                Description = "Za darmo — na początek 14 dni pełnego planu Pro",
                MonthlyPrice = 0,
                TrialDays = 0,
                MaxClients = 3,
                MaxSessionsPerMonth = 30,
                MaxStorageGB = 1,
                BodyMeasurements = true,
                EmailReminders = true,
                PushNotifications = true,
                RecurringSessions = true,
                TwoFactorAuth = true,
                CustomLogo = false,
                CustomFavicon = false,
                BasicAnalytics = true,
                BrandingTier = "preview",
                VideoProvider = "youtube",
                MuscleMapLevel = "basic",
                SortOrder = 1,
                IsFeatured = false
            },
            new Plan
            {
                Id = "starter",
                Name = "Solo",
                Description = "Trener, który przyjmuje klientów online",
                MonthlyPrice = 59,
                YearlyPrice = 590,
                TrialDays = 14,
                MaxClients = 20,
                MaxTrainers = 0,
                MaxSubordinates = 0,
                MaxCourses = 0,
                MaxSessionsPerMonth = 400,
                MaxStorageGB = 5,
                MaxVideoStorageGB = 5,
                MaxSmsPerMonth = 0,
                PaymentsEnabled = true,
                TrainingPlansEnabled = true,
                BodyMeasurements = true,
                EmailReminders = true,
                PushNotifications = true,
                RecurringSessions = true,
                TwoFactorAuth = true,
                CustomLogo = true,
                CustomFavicon = true,
                BasicAnalytics = true,
                FinancialReports = true,
                IntegrationPayU = true,
                IntegrationPrzelewy24 = true,
                Surveys = true,
                Documents = true,
                BrandingTier = "basic",
                VideoProvider = "youtube",
                MuscleMapLevel = "basic",
                SortOrder = 2,
                IsFeatured = false
            },
            new Plan
            {
                Id = "pro",
                Name = "Pro",
                Description = "Wszystko, żeby klienci wracali i polecali Cię dalej",
                MonthlyPrice = 119,
                YearlyPrice = 1190,
                TrialDays = 14,
                MaxClients = 75,
                MaxTrainers = 1,
                MaxSubordinates = 1,
                MaxCourses = 5,
                MaxSessionsPerMonth = unlimited,
                MaxStorageGB = 20,
                MaxVideoStorageGB = 20,
                MaxVideoBandwidthGBPerMonth = 100,
                MaxSmsPerMonth = 150,
                PaymentsEnabled = true,
                Coupons = true,
                CoursesEnabled = true,
                TrainingPlansEnabled = true,
                BodyMeasurements = true,
                EmailReminders = true,
                SmsReminders = true,
                PushNotifications = true,
                RecurringSessions = true,
                TwoFactorAuth = true,
                CustomLogo = true,
                CustomFavicon = true,
                CustomDomain = true,
                CustomEmailTemplates = true,
                BasicAnalytics = true,
                AdvancedAnalytics = true,
                FinancialReports = true,
                ClientReports = true,
                DataExport = true,
                IntegrationPayU = true,
                IntegrationPrzelewy24 = true,
                IntegrationGoogleMeet = true,
                ReferralProgram = true,
                Wearables = true,
                SalesTools = true,
                Surveys = true,
                Automations = true,
                Documents = true,
                AiAssistant = true,
                MaxAiActionsPerMonth = 300,
                BrandingTier = "full",
                VideoProvider = "bunny",
                SortOrder = 3,
                IsFeatured = true
            },
            new Plan
            {
                Id = "studio",
                Name = "Business",
                Description = "Studio z zespołem, Twoja marka i opieka wdrożeniowa",
                MonthlyPrice = 249,
                YearlyPrice = 2490,
                TrialDays = 14,
                MaxClients = unlimited,
                MaxTrainers = 5,
                MaxSubordinates = 5,
                MaxCourses = unlimited,
                MaxSessionsPerMonth = unlimited,
                MaxStorageGB = 100,
                MaxVideoStorageGB = 200,
                MaxVideoBandwidthGBPerMonth = 1000,
                MaxSmsPerMonth = 750,
                PaymentsEnabled = true,
                Coupons = true,
                CoursesEnabled = true,
                TrainingPlansEnabled = true,
                BodyMeasurements = true,
                EmailReminders = true,
                SmsReminders = true,
                PushNotifications = true,
                RecurringSessions = true,
                RoleBasedAccess = true,
                AuditLog = true,
                TwoFactorAuth = true,
                CustomLogo = true,
                CustomFavicon = true,
                CustomDomain = true,
                CustomEmailTemplates = true,
                BasicAnalytics = true,
                AdvancedAnalytics = true,
                FinancialReports = true,
                ClientReports = true,
                DataExport = true,
                IntegrationPayU = true,
                IntegrationPrzelewy24 = true,
                IntegrationGoogleMeet = true,
                ReferralProgram = true,
                Wearables = true,
                SalesTools = true,
                Surveys = true,
                Automations = true,
                Documents = true,
                AiAssistant = true,
                MaxAiActionsPerMonth = 1500,
                WhiteLabel = true,
                PrioritySupport = true,
                BrandingTier = "premium",
                VideoProvider = "bunny",
                SortOrder = 4,
                IsFeatured = false
            }
        );
    }

    private static void SeedServiceItems(ModelBuilder b)
    {
        b.Entity<ServiceItem>().HasData(
            new ServiceItem
            {
                Id = 1,
                CreatedAt = new DateTime(2026, 8, 29, 12, 0, 0, DateTimeKind.Utc),
                Name = "Zmiana logo / kolorów strony",
                Description = "Wymiana logo, dopasowanie kolorystyki i motywu strony trenera.",
                Category = "branding",
                DefaultPrice = 30,
                PriceType = "one_time",
                Icon = "bi-palette",
                SortOrder = 1
            },
            new ServiceItem
            {
                Id = 2,
                CreatedAt = new DateTime(2026, 8, 29, 12, 0, 0, DateTimeKind.Utc),
                Name = "Konfiguracja grafiku zajęć",
                Description = "Ustawienie typów wizyt, godzin pracy, cyklicznych zajęć.",
                Category = "setup",
                DefaultPrice = 30,
                PriceType = "one_time",
                Icon = "bi-calendar-week",
                SortOrder = 2
            },
            new ServiceItem
            {
                Id = 3,
                CreatedAt = new DateTime(2026, 8, 29, 12, 0, 0, DateTimeKind.Utc),
                Name = "Ustawienie płatności online",
                Description = "Konfiguracja PayU lub Przelewy24, testowanie procesu płatności.",
                Category = "setup",
                DefaultPrice = 50,
                PriceType = "one_time",
                Icon = "bi-credit-card",
                SortOrder = 3
            },
            new ServiceItem
            {
                Id = 4,
                CreatedAt = new DateTime(2026, 8, 29, 12, 0, 0, DateTimeKind.Utc),
                Name = "Import bazy klientów",
                Description = "Import listy klientów z pliku Excel/CSV do systemu.",
                Category = "setup",
                DefaultPrice = 50,
                PriceType = "one_time",
                Icon = "bi-people",
                SortOrder = 4
            },
            new ServiceItem
            {
                Id = 5,
                CreatedAt = new DateTime(2026, 8, 29, 12, 0, 0, DateTimeKind.Utc),
                Name = "Szkolenie 1:1 (30 min)",
                Description = "Indywidualne szkolenie wideo z obsługi systemu.",
                Category = "training",
                DefaultPrice = 80,
                PriceType = "one_time",
                Icon = "bi-camera-video",
                SortOrder = 5
            },
            new ServiceItem
            {
                Id = 6,
                CreatedAt = new DateTime(2026, 8, 29, 12, 0, 0, DateTimeKind.Utc),
                Name = "Pełna konfiguracja strony",
                Description = "Kompleksowe ustawienie strony: branding, grafik, usługi, płatności.",
                Category = "setup",
                DefaultPrice = 150,
                PriceType = "one_time",
                Icon = "bi-wrench-adjustable",
                SortOrder = 6
            },
            new ServiceItem
            {
                Id = 7,
                CreatedAt = new DateTime(2026, 8, 29, 12, 0, 0, DateTimeKind.Utc),
                Name = "Pakiet Wsparcie Podstawowy",
                Description = "2 drobne zmiany/mies., email 24h, 1 szkolenie/kwartał.",
                Category = "support",
                DefaultPrice = 29,
                PriceType = "monthly",
                Unit = "miesiąc",
                Icon = "bi-headset",
                SortOrder = 10
            },
            new ServiceItem
            {
                Id = 8,
                CreatedAt = new DateTime(2026, 8, 29, 12, 0, 0, DateTimeKind.Utc),
                Name = "Pakiet Wsparcie Premium",
                Description = "Bez limitu drobnych zmian, priorytet + telefon, 1 szkolenie/mies.",
                Category = "support",
                DefaultPrice = 79,
                PriceType = "monthly",
                Unit = "miesiąc",
                Icon = "bi-star",
                SortOrder = 11
            },
            // Pomoc z „Pierwszych ustawień” (/witaj) — zamówienie trafia do Zgłoszeń, kwota na rachunek po wykonaniu.
            new ServiceItem
            {
                Id = 9,
                CreatedAt = new DateTime(2026, 10, 27, 0, 0, 0, DateTimeKind.Utc),
                Name = "Podłączenie własnej skrzynki e-mail",
                Description = "Podłączymy Twoją pocztę (Gmail, WP, Onet, firmową), żeby e-maile do klientów wychodziły z Twojego adresu. Wyślemy test i sprawdzimy, czy nie trafiają do spamu.",
                Category = "setup",
                DefaultPrice = 49,
                PriceType = "one_time",
                Icon = "bi-envelope-at",
                SortOrder = 7
            },
            new ServiceItem
            {
                Id = 10,
                CreatedAt = new DateTime(2026, 10, 27, 0, 0, 0, DateTimeKind.Utc),
                Name = "Strona główna pod klucz",
                Description = "Ułożymy Twoją stronę: teksty o Tobie i ofercie, zdjęcia, opinie i kontakt — gotowa do pokazania klientom.",
                Category = "setup",
                DefaultPrice = 99,
                PriceType = "one_time",
                Icon = "bi-window-desktop",
                SortOrder = 8
            },
            // SMS credit packs
            new ServiceItem
            {
                Id = 100,
                CreatedAt = new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc),
                Name = "SMS +100 miesięcznie",
                Description = "100 SMS-ów więcej co miesiąc na przypomnienia o treningach. Doliczane do abonamentu — rezygnujesz, kiedy chcesz.",
                Category = "addon",
                DefaultPrice = 19,
                PriceType = "monthly",
                Unit = "miesiąc",
                Icon = "bi-chat-dots",
                FulfillmentType = "credit_sms",
                CreditAmount = 100,
                SortOrder = 20
            },
            new ServiceItem
            {
                Id = 101,
                CreatedAt = new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc),
                Name = "SMS +300 miesięcznie",
                Description = "300 SMS-ów więcej co miesiąc — dla studiów z dużą liczbą klientów. Doliczane do abonamentu.",
                Category = "addon",
                DefaultPrice = 49,
                PriceType = "monthly",
                Unit = "miesiąc",
                Icon = "bi-chat-dots",
                FulfillmentType = "credit_sms",
                CreditAmount = 300,
                SortOrder = 21
            },
            new ServiceItem
            {
                Id = 102,
                CreatedAt = new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc),
                Name = "Jednorazowe doładowanie 100 SMS",
                Description = "Na wyjątkowo pracowity miesiąc: SMS-y nie wygasają i schodzą dopiero po wyczerpaniu miesięcznego limitu.",
                Category = "addon",
                DefaultPrice = 29,
                PriceType = "one_time",
                Unit = "100 szt.",
                Icon = "bi-chat-dots",
                FulfillmentType = "credit_sms",
                CreditAmount = 100,
                SortOrder = 22
            },
            // CDN storage packs
            new ServiceItem
            {
                Id = 110,
                CreatedAt = new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc),
                Name = "Wideo +10 GB miejsca",
                Description = "10 GB więcej na lekcje i instruktaże wideo, dopóki dodatek jest aktywny. Doliczane do abonamentu.",
                Category = "addon",
                DefaultPrice = 15,
                PriceType = "monthly",
                Unit = "miesiąc",
                Icon = "bi-cloud-upload",
                FulfillmentType = "credit_cdn_storage",
                CreditAmount = 10,
                SortOrder = 30
            },
            new ServiceItem
            {
                Id = 111,
                CreatedAt = new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc),
                Name = "Wideo +50 GB miejsca",
                Description = "50 GB więcej na kursy wideo — dla rozbudowanej biblioteki ćwiczeń i programów. Doliczane do abonamentu.",
                Category = "addon",
                DefaultPrice = 49,
                PriceType = "monthly",
                Unit = "miesiąc",
                Icon = "bi-cloud-upload",
                FulfillmentType = "credit_cdn_storage",
                CreditAmount = 50,
                SortOrder = 31
            },
            // CDN bandwidth packs
            new ServiceItem
            {
                Id = 120,
                CreatedAt = new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc),
                Name = "Transfer wideo +100 GB miesięcznie",
                Description = "Podnosi miesięczny limit odtwarzania kursów wideo o 100 GB. Doliczane do abonamentu — rezygnujesz, kiedy chcesz.",
                Category = "addon",
                DefaultPrice = 25,
                PriceType = "monthly",
                Unit = "miesiąc",
                Icon = "bi-speedometer2",
                FulfillmentType = "credit_cdn_bandwidth",
                CreditAmount = 100,
                SortOrder = 32
            }
        );
    }
}
