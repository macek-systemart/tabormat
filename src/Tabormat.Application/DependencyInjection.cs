using Tabormat.Application.Authorization.Handlers;
using Tabormat.Application.Demo;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Security;
using Tabormat.Application.Services;
using Tabormat.Application.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Tabormat.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services, IConfiguration? configuration = null)
    {
        if (configuration is not null)
        {
            // One instance, one organization: a second organizer can be registered only in the local environments (tests).
            services.AddOptions<InstanceSettings>()
                .Bind(configuration.GetSection(InstanceSettings.SectionName))
                .ValidateOnStart();
            services.AddSingleton<IValidateOptions<InstanceSettings>>(sp =>
                new InstanceSettingsValidator(StrictConfiguration.EnvironmentOf(sp)));

            // The first-run setup: the token of the environment (when there is one) must be long enough to be a secret.
            services.AddOptions<SetupSettings>()
                .Bind(configuration.GetSection(SetupSettings.SectionName))
                .ValidateOnStart();
            services.AddSingleton<IValidateOptions<SetupSettings>, SetupSettingsValidator>();

            // The public demo (Demo__Enabled): nobody registers on it, so never together with the switch that opens the registration of organizers.
            services.AddOptions<DemoSettings>()
                .Bind(configuration.GetSection(DemoSettings.SectionName))
                .ValidateOnStart();
            services.AddSingleton<IValidateOptions<DemoSettings>, DemoSettingsValidator>();

            // The organizer's own SMTP (D-095, D-097): the key for the passwords is optional (without it the feature is off and the API says so), a
            // present one must be valid and a key known from the repository only runs in the environment it is made for. The relaxation of the
            // guard for external mail servers is only for local environments.
            services.AddOptions<MailSecretsSettings>()
                .Bind(configuration.GetSection(MailSecretsSettings.SectionName))
                .ValidateOnStart();
            services.AddSingleton<IValidateOptions<MailSecretsSettings>>(sp =>
                new MailSecretsSettingsValidator(StrictConfiguration.EnvironmentOf(sp)));
            services.AddOptions<MailSecuritySettings>()
                .Bind(configuration.GetSection(MailSecuritySettings.SectionName))
                .ValidateOnStart();
            services.AddSingleton<IValidateOptions<MailSecuritySettings>>(sp =>
                new MailSecuritySettingsValidator(StrictConfiguration.EnvironmentOf(sp)));

            // The optional SMTP server of the instance (Smtp__*): empty by default, then the e-mails that no organizer's own server sends wait for the mail to
            // be set up. The port and the TLS mode of a server that is set must match outside the local environments.
            services.AddOptions<SmtpSettings>()
                .Bind(configuration.GetSection(SmtpSettings.SectionName))
                .ValidateOnStart();
            services.AddSingleton<IValidateOptions<SmtpSettings>>(sp =>
                new SmtpSettingsValidator(StrictConfiguration.EnvironmentOf(sp)));
            services.Configure<OwnSmtpSettings>(configuration.GetSection(OwnSmtpSettings.SectionName));

            // What the instance shows about the software (the link to the support of the project) and its backups (the dump before migrations, the
            // tools of PostgreSQL, the download by the owner).
            services.Configure<BrandingSettings>(configuration.GetSection(BrandingSettings.SectionName));
            services.AddOptions<BackupSettings>()
                .Bind(configuration.GetSection(BackupSettings.SectionName))
                .ValidateOnStart();
            services.AddSingleton<IValidateOptions<BackupSettings>, BackupSettingsValidator>();
        }
        else
        {
            services.Configure<InstanceSettings>(_ => { });
            services.Configure<SetupSettings>(_ => { });
            services.Configure<DemoSettings>(_ => { });
            services.Configure<MailSecretsSettings>(_ => { });
            services.Configure<MailSecuritySettings>(_ => { });
            services.Configure<SmtpSettings>(_ => { });
            services.Configure<OwnSmtpSettings>(_ => { });
            services.Configure<BrandingSettings>(_ => { });
            services.Configure<BackupSettings>(_ => { });
        }

        services.AddSingleton<IDemoMode, DemoMode>();
        services.AddHostedService<MailSecurityStartupWarning>();
        services.AddSingleton<ISecretProtector, SecretProtector>();
        services.AddSingleton<IMailHostResolver, DnsMailHostResolver>();
        services.AddSingleton<IExternalMailHostPolicy, ExternalMailHostPolicy>();

        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IEmailVerificationService, EmailVerificationService>();
        services.AddScoped<IPasswordConfirmationService, PasswordConfirmationService>();
        services.AddScoped<IOrganizerService, OrganizerService>();
        services.AddScoped<IOrganizerMailIdentityService, OrganizerMailIdentityService>();
        services.AddScoped<IOrganizerMailSettingsService, OrganizerMailSettingsService>();

        // The limit of the e-mails to one address (the notice of an existing account, the password reset) lives in memory of the one API instance.
        services.AddSingleton<AccountMailLimiter>();

        // The first-run setup: the token and the data of a wizard that waits for its code live in memory of the one API instance.
        services.AddSingleton<SetupTokenStore>();
        services.AddSingleton<ISetupTokenService>(sp => sp.GetRequiredService<SetupTokenStore>());
        services.AddSingleton<SetupPendingStore>();
        services.AddScoped<ISetupService, SetupService>();
        services.AddScoped<IEmailSignatureService, EmailSignatureService>();
        services.AddScoped<IOrganizerSignatureService, OrganizerSignatureService>();
        services.AddScoped<IOrganizerMailboxService, OrganizerMailboxService>();
        services.AddScoped<IInboxAttachmentReader, InboxAttachmentReader>();
        services.AddScoped<IInboxService, InboxService>();
        services.AddScoped<IMailThreadService, MailThreadService>();
        services.AddScoped<IApplicationFileService, ApplicationFileService>();
        services.AddScoped<IInboxAttachmentSaveService, InboxAttachmentSaveService>();
        services.AddScoped<IInboxReplyService, InboxReplyService>();
        services.AddScoped<IInboxReplyDraftService, InboxReplyDraftService>();
        services.AddScoped<IInboxNotificationService, InboxNotificationService>();
        services.AddScoped<IMailboxDisabledNotificationService, MailboxDisabledNotificationService>();
        services.AddScoped<IMcpConnectionNotificationService, McpConnectionNotificationService>();
        services.AddScoped<IAiAutoApplyNotificationService, AiAutoApplyNotificationService>();
        services.AddScoped<IApiKeyNotificationService, ApiKeyNotificationService>();
        services.AddScoped<IOrganizerMailStatusService, OrganizerMailStatusService>();
        services.AddScoped<IOrganizerOverviewService, OrganizerOverviewService>();
        services.AddScoped<IOrganizerBillingService, OrganizerBillingService>();
        services.AddScoped<ILogoService, LogoService>();
        services.AddScoped<IBrandingService, BrandingService>();
        services.AddScoped<ISingleEventHomeService, SingleEventHomeService>();
        services.AddScoped<IOrganizerHomePageService, OrganizerHomePageService>();
        services.AddScoped<ICampService, CampService>();
        services.AddScoped<ICampPhotoService, CampPhotoService>();
        services.AddScoped<ICampRequiredDocumentService, CampRequiredDocumentService>();
        services.AddScoped<ICampParentInfoService, CampParentInfoService>();
        services.AddScoped<IMcpProposalNotificationService, McpProposalNotificationService>();
        services.AddScoped<IWaitlistService, WaitlistService>();
        services.AddScoped<IApplicationLifecycleService, ApplicationLifecycleService>();
        services.AddScoped<IApplicationDraftService, ApplicationDraftService>();
        services.AddScoped<IParticipantQueryService, ParticipantQueryService>();
        services.AddScoped<IParticipantExportService, ParticipantExportService>();
        services.AddScoped<IBulkEmailService, BulkEmailService>();
        services.AddScoped<IApplicationSubmissionValidator, ApplicationSubmissionValidator>();
        services.AddScoped<IApplicationSubmissionChecklist, ApplicationSubmissionChecklist>();
        services.AddScoped<IApplicationReadinessService, ApplicationReadinessService>();
        services.AddScoped<ICampCheckInService, CampCheckInService>();
        services.AddScoped<IReplySnippetService, ReplySnippetService>();
        services.AddScoped<IApplicationDocumentService, ApplicationDocumentService>();
        services.AddScoped<IChildInfoService, ChildInfoService>();
        services.AddScoped<IGuardianService, GuardianService>();
        services.AddScoped<IApplicationChangeLogService, ApplicationChangeLogService>();
        services.AddScoped<IApplicationChangeDigestService, ApplicationChangeDigestService>();
        services.AddScoped<IApplicationEditService, ApplicationEditService>();
        services.AddScoped<IParentNoticeMailer, ParentNoticeMailer>();
        services.AddScoped<IApplicationChangeRequestService, ApplicationChangeRequestService>();
        services.AddScoped<ICampTransportService, CampTransportService>();
        services.AddScoped<IApplicationLogisticsService, ApplicationLogisticsService>();
        services.AddScoped<ITransportOverviewService, TransportOverviewService>();
        services.AddScoped<IConsentsService, ConsentsService>();
        services.AddScoped<ICustomFieldService, CustomFieldService>();
        services.AddScoped<ICustomFieldValueService, CustomFieldValueService>();
        services.AddScoped<ICampEmailTemplateService, CampEmailTemplateService>();
        services.AddScoped<IHealthInsuranceCompanyService, HealthInsuranceCompanyService>();
        services.AddScoped<IEmailTemplateRenderer, EmailTemplateRendererService>();
        services.AddScoped<IInvoiceIssuingService, InvoiceIssuingService>();
        services.AddScoped<IInvoiceDeliveryService, InvoiceDeliveryService>();
        services.AddScoped<IInvoicePaymentService, InvoicePaymentService>();
        services.AddScoped<IInvoiceQueryService, InvoiceQueryService>();
        services.AddScoped<IInvoiceNumberAllocator, InvoiceNumberAllocator>();
        services.AddScoped<IInvoiceNumberingService, InvoiceNumberingService>();
        services.AddScoped<IOverdueInvoiceService, OverdueInvoiceService>();
        services.AddScoped<IInvoiceGeneratorService, InvoiceGeneratorService>();
        services.AddScoped<ITextFieldValidator, TextFieldValidator>();
        services.AddScoped<IDateOfBirthValidator, DateOfBirthValidator>();
        services.AddScoped<IContactValidator, ContactValidator>();
        services.AddScoped<IBirthNumberValidator, BirthNumberValidator>();
        services.AddScoped<IRegistrationOpeningGuard, RegistrationOpeningGuard>();
        services.AddScoped<IRegistrationScheduleService, RegistrationScheduleService>();
        services.AddScoped<IOrganizerPrivacyPolicyService, OrganizerPrivacyPolicyService>();
        services.AddScoped<IOrganizerConsentTextsService, OrganizerConsentTextsService>();
        services.AddScoped<IApplicationPrintFormService, ApplicationPrintFormService>();

        // Register authorization handlers
        services.AddScoped<IAuthorizationHandler, RoleRequirementHandler>();

        return services;
    }
}
