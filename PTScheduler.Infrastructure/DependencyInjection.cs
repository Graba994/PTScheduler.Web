using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PTScheduler.Application.Interfaces;
using PTScheduler.Infrastructure.Data;
using PTScheduler.Infrastructure.Services;

namespace PTScheduler.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration,
        string contentRootPath)
    {
        services.AddDbContextFactory<ApplicationDbContext>(options =>
        {
            var connStr = configuration.GetConnectionString("DefaultConnection")
                ?? throw new InvalidOperationException("Connection string 'DefaultConnection' not found.");
            options.UseNpgsql(connStr)
                   .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning));
        });

        // Scoped ApplicationDbContext for Identity (derived from the Singleton factory)
        services.AddScoped(sp =>
            sp.GetRequiredService<IDbContextFactory<ApplicationDbContext>>().CreateDbContext());

        var settingsFilePath = Path.Combine(contentRootPath, "connections.json");
        services.AddScoped<IDatabaseSettingsService>(sp =>
            new DatabaseSettingsService(sp.GetRequiredService<IConfiguration>(), settingsFilePath));

        // Jedyne źródło czasu. Singleton — strefa jest rozwiązywana raz i nie
        // zmienia się w trakcie życia instancji. Zob. IAppClock po opis
        // konwencji instant / zegar ścienny.
        services.AddSingleton<IAppClock, AppClock>();
        services.AddSingleton<IPushActionTokens, PushActionTokens>();

        services.AddScoped<IBrandingService, BrandingService>();
        services.AddScoped<ISiteContentService, SiteContentService>();
        services.AddScoped<IModuleSettingsService, ModuleSettingsService>();
        services.AddScoped<IPaymentSettingsService, PaymentSettingsService>();
        services.AddHttpClient();
        services.AddScoped<IBunnyService, BunnyService>();
        services.AddScoped<IGoogleMeetService, GoogleMeetService>();
        services.AddSingleton<PTScheduler.Infrastructure.Services.Google.IGoogleTokenBroker, PTScheduler.Infrastructure.Services.Google.GoogleTokenBroker>();
        services.AddSingleton<PTScheduler.Infrastructure.Services.Google.IGoogleCalendarApi, PTScheduler.Infrastructure.Services.Google.GoogleCalendarApi>();
        services.AddScoped<IGoogleCalendarService, PTScheduler.Infrastructure.Services.Google.GoogleCalendarService>();
        services.AddScoped<ICouponService, CouponService>();
        // Payment gateways (resolved as a set by the orchestrator).
        services.AddScoped<Services.Payments.IPaymentProvider, Services.Payments.SimulatorProvider>();
        services.AddScoped<Services.Payments.IPaymentProvider, Services.Payments.PayUProvider>();
        services.AddScoped<Services.Payments.IPaymentProvider, Services.Payments.Przelewy24Provider>();
        services.AddScoped<Services.Payments.IPaymentProvider, Services.Payments.KlarnaProvider>();
        services.AddScoped<Services.Payments.IPaymentProvider, Services.Payments.AutoPayProvider>();
        services.AddScoped<IPaymentService, PaymentService>();
        services.AddScoped<IPackageOfferService, PackageOfferService>();
        services.AddScoped<ICourseService, CourseService>();
        services.AddScoped<IBackupService, BackupService>();
        services.AddScoped<IDatabaseMaintenanceService, DatabaseMaintenanceService>();
        services.AddScoped<IUserManagementService, UserManagementService>();
        services.AddScoped<ISessionPackageService, SessionPackageService>();
        services.AddScoped<ISessionTypeService, SessionTypeService>();
        services.AddScoped<IIntroSessionService, IntroSessionService>();
        services.AddScoped<ISessionService, SessionService>();
        services.AddScoped<IOffPackageService, OffPackageService>();
        services.AddScoped<IClientService, ClientService>();
        services.AddScoped<IAuditLogService, AuditLogService>();
        services.AddScoped<ITrainerAvailabilityService, TrainerAvailabilityService>();
        services.AddScoped<ISessionSeriesService, SessionSeriesService>();
        services.AddScoped<IPairService, PairService>();
        services.AddScoped<IGroupClassService, GroupClassService>();
        services.AddScoped<IGroupNotifier, NullGroupNotifier>();
        services.AddScoped<IEmailSettingsService, EmailSettingsService>();
        services.AddSingleton<PlatformEmailProvider>();
        services.AddScoped<IEmailService, SmtpEmailService>();
        services.AddScoped<IBodyMeasurementService, BodyMeasurementService>();
        services.AddScoped<IAutomationService, AutomationService>();
        services.AddScoped<IClientDocumentService, ClientDocumentService>();
        services.AddScoped<IBusinessReportService, BusinessReportService>();
        services.AddScoped<IAccountService, AccountService>();
        services.AddScoped<ITrainerConfigService, TrainerConfigService>();
        services.AddScoped<INotificationPreferencesService, NotificationPreferencesService>();
        services.AddScoped<IPublicBookingService, PublicBookingService>();
        services.AddScoped<IClientInvitationService, ClientInvitationService>();
        services.AddScoped<IClientAttentionService, ClientAttentionService>();
        services.AddScoped<IWorkoutCommentService, WorkoutCommentService>();
        services.AddScoped<ISurveyService, SurveyService>();
        services.AddScoped<IClientReportService, ClientReportService>();
        services.AddScoped<ITrainingPlanPdfService, TrainingPlanPdfService>();
        services.AddScoped<IClientProgressService, ClientProgressService>();
        services.AddScoped<IPermissionService, PermissionService>();
        services.AddScoped<IEmailTemplateService, EmailTemplateService>();
        services.AddScoped<IWebPushService, WebPushService>();
        services.AddScoped<IFinanceService, FinanceService>();
        services.AddScoped<IDataExportService, DataExportService>();
        services.AddScoped<IReceiptService, ReceiptService>();
        services.AddScoped<IInvoiceService, InvoiceService>();
        services.AddScoped<IMembershipService, MembershipService>();
        services.AddSingleton<IChatNotifier, ChatNotifier>();
        services.AddScoped<IChatService, ChatService>();
        services.AddScoped<IProgressPhotoService, ProgressPhotoService>();
        services.AddScoped<IMarketingSettingsService, MarketingSettingsService>();
        services.AddScoped<IReferralService, ReferralService>();
        services.AddScoped<IReviewService, ReviewService>();
        services.AddScoped<ISiteLeadService, SiteLeadService>();
        services.AddScoped<ISiteVideoService, SiteVideoService>();
        // Singleton: sumy zbierają się w pamięci i co minutę idą do bazy.
        services.AddSingleton<ISiteStatsService, SiteStatsService>();
        services.AddScoped<IGiftVoucherService, GiftVoucherService>();
        services.AddScoped<IAppFeedbackService, AppFeedbackService>();
        services.AddHttpClient<PTScheduler.Infrastructure.Services.Ksef.KsefClient>(c => c.Timeout = TimeSpan.FromSeconds(60));
        services.AddScoped<IKsefService, PTScheduler.Infrastructure.Services.Ksef.KsefService>();
        services.AddScoped<ISmsSettingsService, SmsSettingsService>();
        services.AddScoped<ISmsService, SmsApiService>();
        services.AddScoped<ISetupService, SetupService>();
        services.AddScoped<IExerciseCatalogService, ExerciseCatalogService>();
        services.AddScoped<IWgerCatalogImporter, PTScheduler.Infrastructure.Services.Wger.WgerCatalogImporter>();
        services.AddScoped<ITrainingPlanService, TrainingPlanService>();
        services.AddScoped<IWorkoutLogService, WorkoutLogService>();
        services.AddScoped<IProgressionService, ProgressionService>();
        services.AddScoped<IWorkoutSessionService, WorkoutSessionService>();

        // QuestPDF community license — free for orgs <$1M annual revenue.
        // Set globally; safe to call multiple times in tests.
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;

        return services;
    }
}
