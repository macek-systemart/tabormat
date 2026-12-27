using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Tabormat.Application.Authorization;
using Tabormat.Application.Authorization.Requirements;
using Tabormat.Application.Interfaces;
using Tabormat.Shared.Enums;
using Microsoft.AspNetCore.Http;
using Tabormat.Application.Settings;
using Tabormat.Infrastructure.ApiKeys;
using Tabormat.Infrastructure.Audit;
using Tabormat.Infrastructure.Backups;
using Tabormat.Infrastructure.Data;
using Tabormat.Infrastructure.Demo;
using Tabormat.Infrastructure.GoogleSignIn;
using Tabormat.Infrastructure.MailboxPolling;
using Tabormat.Infrastructure.MailProcessing;
using Tabormat.Infrastructure.MailSending;
using Tabormat.Infrastructure.OAuth;
using Tabormat.Infrastructure.Repositories;
using Tabormat.Infrastructure.Services;
using Tabormat.Infrastructure.Services.SenderVerification;
using Tabormat.Infrastructure.Updates;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Tabormat.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("tabormatdb");

        services.AddDbContext<TabormatDbContext>(options =>
            options.UseNpgsql(connectionString));

        services.TryAddSingleton(TimeProvider.System);
        // The cost of the BCrypt hashes (D-135): 12 unless a local environment lowers it for its tests; any other environment is held at 12 or more.
        services.AddOptions<PasswordHashingSettings>()
            .Bind(configuration.GetSection(PasswordHashingSettings.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<PasswordHashingSettings>>(sp =>
            new PasswordHashingSettingsValidator(StrictConfiguration.EnvironmentOf(sp)));
        services.AddScoped<IPasswordHasher>(sp =>
            new PasswordHasher(sp.GetRequiredService<IOptions<PasswordHashingSettings>>().Value.PasswordHashWorkFactor));
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<ILoginThrottleRepository, LoginThrottleRepository>();
        services.AddScoped<IOrganizerRepository, OrganizerRepository>();
        services.AddScoped<IOrganizerBillingRepository, OrganizerBillingRepository>();
        services.AddScoped<ICampRepository, CampRepository>();
        services.AddScoped<IApplicationChangeRepository, ApplicationChangeRepository>();
        services.AddScoped<ILogisticsRepository, LogisticsRepository>();
        services.AddScoped<ICampRequiredDocumentRepository, CampRequiredDocumentRepository>();
        services.AddScoped<IReplySnippetRepository, ReplySnippetRepository>();
        services.AddScoped<IPasswordResetTokenRepository, PasswordResetTokenRepository>();
        services.AddScoped<IEmailVerificationCodeRepository, EmailVerificationCodeRepository>();
        services.AddScoped<IRefreshTokenRepository, RefreshTokenRepository>();
        services.AddScoped<IApplicationRepository, ApplicationRepository>();
        services.AddScoped<IApplicationDocumentRepository, ApplicationDocumentRepository>();
        services.AddScoped<IChildInfoRepository, ChildInfoRepository>();
        services.AddScoped<IPrimaryGuardianRepository, PrimaryGuardianRepository>();
        services.AddScoped<ISecondaryGuardianRepository, SecondaryGuardianRepository>();
        services.AddScoped<IApplicationConsentsRepository, ApplicationConsentsRepository>();
        services.AddScoped<IOrganizerPrivacyPolicyRepository, OrganizerPrivacyPolicyRepository>();
        services.AddScoped<IOrganizerConsentTextsRepository, OrganizerConsentTextsRepository>();
        services.AddScoped<ICustomFieldRepository, CustomFieldRepository>();
        services.AddScoped<ICustomFieldValueRepository, CustomFieldValueRepository>();
        services.AddScoped<IHealthInsuranceCompanyRepository, HealthInsuranceCompanyRepository>();
        services.AddScoped<IEmailSendLogRepository, EmailSendLogRepository>();
        services.AddScoped<IEmailTemplateRepository, EmailTemplateRepository>();
        services.AddScoped<ICampEmailTemplateRepository, CampEmailTemplateRepository>();
        services.AddScoped<IInvoiceRepository, InvoiceRepository>();
        services.AddScoped<IPaymentRepository, PaymentRepository>();
        services.AddScoped<IApplicationEmailLogRepository, ApplicationEmailLogRepository>();
        services.AddScoped<IOrganizerMailSettingsRepository, OrganizerMailSettingsRepository>();
        services.AddScoped<IOrganizerMailboxRepository, OrganizerMailboxRepository>();
        services.AddScoped<IInboxRepository, InboxRepository>();
        services.AddScoped<IMailThreadRepository, MailThreadRepository>();
        services.AddScoped<IMcpProposalRepository, McpProposalRepository>();
        services.AddScoped<IMcpInstanceSettingsRepository, McpInstanceSettingsRepository>();
        services.AddScoped<IApplicationFileRepository, ApplicationFileRepository>();
        services.AddScoped<IApplicationConversationService, ApplicationConversationService>();
        services.AddScoped<IWaitlistOfferRepository, WaitlistOfferRepository>();
        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUserService, CurrentUserService>();
        services.AddScoped(sp => sp.GetRequiredService<IHttpContextAccessor>().HttpContext?.Features.Get<TeamAccess>() ?? TeamAccess.None);
        services.Configure<FileStorageSettings>(configuration.GetSection(FileStorageSettings.SectionName));
        services.AddScoped<IFileStorageService, LocalFileStorageService>();
        services.AddSingleton<IFileContentExtractor, FileContentExtractor>();
        services.AddScoped<IPdfGeneratorService, QuestPdfGeneratorService>();
        services.AddScoped<ISpdQrCodeService, SpdQrCodeService>();

        // Configure frontend settings
        // Frontend:BaseUrl must be a real, non-localhost URL outside local environments (C7).
        services.AddOptions<FrontendSettings>()
            .Bind(configuration.GetSection(FrontendSettings.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<FrontendSettings>>(sp =>
            new FrontendSettingsValidator(StrictConfiguration.EnvironmentOf(sp)));

        // The public address of the API (D-107): the logo in the signature of the e-mails, later the issuer of the OAuth sign-in (D-108). Absolute, without
        // a closing slash; outside the local environments https and not localhost.
        services.AddOptions<PublicUrlsSettings>()
            .Bind(configuration.GetSection(PublicUrlsSettings.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<PublicUrlsSettings>>(sp =>
            new PublicUrlsSettingsValidator(StrictConfiguration.EnvironmentOf(sp)));

        // The OAuth sign-in of the MCP server (D-108): settings, the guarded download of client metadata, the grants and tokens.
        services.AddOAuthServer(configuration);

        // The sign-in of parents with Google: the client the owner enters, the exchange of the code, the Google accounts tied to accounts.
        services.AddGoogleSignIn(configuration);

        // Passkeys of parents (WebAuthn): the relying party is the frontend (Frontend:BaseUrl), nothing else to set up.
        services.AddScoped<IPasskeyService, Passkeys.PasskeyService>();

        // Verification of the sender of incoming mail: SPF, DKIM, DMARC (D-094); only a warning for the organizer.
        services.AddSenderVerification(configuration);

        services.AddScoped<IInboundMailRepository, InboundMailRepository>();
        // The one way a received message enters the queue: the download of the organizers' own mailboxes stores through it.
        services.AddSingleton<InboundMessageWriter>();
        // The processing of the stored messages (E2c, D-096): the signal the download wakes it with, the processor and its hosted service.
        services.AddInboundMailProcessing(configuration);
        // The download of the organizers' own mailboxes by IMAP and POP3 (E5, D-100).
        services.AddMailboxPolling(configuration);

        // The demo data of an empty demo database and of the nightly demo-reset (DemoStartup, DemoReset).
        services.AddScoped<DemoSeeder>();
        // The trial organization of a visitor of the demo.
        services.AddSingleton<DemoTrialGate>();
        services.AddScoped<IDemoTrialOrganizerService, DemoTrialOrganizerService>();

        // Configure overdue invoice detection
        services.Configure<OverdueInvoiceSettings>(configuration.GetSection(OverdueInvoiceSettings.SectionName));
        services.AddHostedService<OverdueInvoiceBackgroundService>();
        services.Configure<ChangeDigestSettings>(configuration.GetSection(ChangeDigestSettings.SectionName));
        services.AddHostedService<ChangeDigestBackgroundService>();

        // Configure registration schedule
        services.Configure<RegistrationScheduleSettings>(configuration.GetSection(RegistrationScheduleSettings.SectionName));
        services.AddHostedService<RegistrationScheduleBackgroundService>();

        // Offers of a place to the waiting applications that nobody answered in time (D-129)
        // An interval or a batch that is no number of minutes or offers stops the API at start (D-133).
        services.AddOptions<WaitlistOfferSettings>()
            .Bind(configuration.GetSection(WaitlistOfferSettings.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<WaitlistOfferSettings>, WaitlistOfferSettingsValidator>();
        services.AddHostedService<WaitlistOfferBackgroundService>();

        // Delivery events of the outbox dispatcher (D-095, D-097): the status of the e-mail history, the failure banner of the organizer's own SMTP.
        services.AddScoped<IEmailEventProcessor, EmailEventProcessor>();

        // The test of an organizer's own SMTP (D-097).
        services.AddSingleton<IOwnSmtpTester, MailKitOwnSmtpTester>();

        // Forgot-password: žádost se v požadavku jen trvale uloží (doba odpovědi neprozradí existenci účtu) a token
        // s e-mailem vytvoří zpracování na pozadí; uložená žádost přežije restart i nasazení.
        services.AddSingleton<IPasswordResetRequestSignal, PasswordResetRequestSignal>();
        services.AddScoped<IPasswordResetRequestStore, PasswordResetRequestStore>();
        services.AddScoped<IPasswordResetRequestProcessor, PasswordResetRequestProcessor>();
        services.AddHostedService<PasswordResetRequestBackgroundService>();

        // E-mails go through a transactional outbox in the main DB; the dispatcher sends them directly through SMTP.
        // Validated at startup: e.g. BatchSize 0 made the dispatcher loop without waiting and hammer the database.
        // One rule per key, so that the message names exactly the keys that are wrong.
        static string AtLeastOne(string key) => $"{EmailOutboxSettings.SectionName}:{key} musí být aspoň 1.";
        services.AddOptions<EmailOutboxSettings>()
            .Bind(configuration.GetSection(EmailOutboxSettings.SectionName))
            .Validate(s => s.PollIntervalSeconds >= 1, AtLeastOne(nameof(EmailOutboxSettings.PollIntervalSeconds)))
            .Validate(s => s.BatchSize >= 1, AtLeastOne(nameof(EmailOutboxSettings.BatchSize)))
            .Validate(s => s.MaxRetryDelaySeconds >= 1, AtLeastOne(nameof(EmailOutboxSettings.MaxRetryDelaySeconds)))
            .Validate(s => s.MaxAttempts >= 1, AtLeastOne(nameof(EmailOutboxSettings.MaxAttempts)))
            .Validate(s => s.LeaseSeconds >= 1, AtLeastOne(nameof(EmailOutboxSettings.LeaseSeconds)))
            .Validate(s => s.SendTimeoutSeconds >= 1, AtLeastOne(nameof(EmailOutboxSettings.SendTimeoutSeconds)))
            // A lease that ends before the sending does would let a second dispatcher send the same e-mail.
            .Validate(s => s.LeaseSeconds > s.SendTimeoutSeconds,
                $"{EmailOutboxSettings.SectionName}:{nameof(EmailOutboxSettings.LeaseSeconds)} musí být větší než {EmailOutboxSettings.SectionName}:{nameof(EmailOutboxSettings.SendTimeoutSeconds)}.")
            .Validate(s => s.AttachmentSetGraceMinutes >= 1, AtLeastOne(nameof(EmailOutboxSettings.AttachmentSetGraceMinutes)))
            .ValidateOnStart();
        services.AddSingleton<IEmailOutboxSignal, EmailOutboxSignal>();
        services.AddScoped<IEmailQueueService, OutboxEmailQueueService>();
        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddScoped<IEmailOutboxDispatcher, EmailOutboxDispatcher>();
        services.AddHostedService<EmailOutboxBackgroundService>();

        // The sending (D-095): the SMTP server of the instance and the organizers' own servers. One try through the organizer's server, no fallback to
        // another one; the circuit breaker of the own servers is shared by all e-mails.
        services.AddTransient<ISmtpClientWrapper, SmtpClientWrapper>();
        services.AddScoped<Func<ISmtpClientWrapper>>(sp => () => sp.GetRequiredService<ISmtpClientWrapper>());
        services.AddSingleton<OwnSmtpCircuitBreaker>();
        services.AddScoped<OwnSmtpMailer>();
        services.AddScoped<IEmailSender, SmtpEmailSender>();
        services.AddScoped<IMailRouteResolver, MailRouteResolver>();
        // The public demo (Demo:Enabled) sends nothing: every e-mail is kept for its page „Odeslaná pošta (ukázka)“ and no server is ever connected to.
        if (configuration.GetValue<bool>($"{DemoSettings.SectionName}:{nameof(DemoSettings.Enabled)}"))
        {
            services.Replace(ServiceDescriptor.Scoped<IEmailSender, DemoEmailSender>());
            services.Replace(ServiceDescriptor.Scoped<IMailRouteResolver, DemoMailRouteResolver>());
        }

        services.AddScoped<IDemoEmailService, DemoEmailService>();

        // The audit of the instance: what a person did with the instance as a whole (backups, updates).
        services.AddInstanceAudit();
        services.AddScoped<IApiKeyService, ApiKeyService>();
        services.AddScoped<ITeamService, TeamService>();

        // The check of a new version (latest.json, no telemetry) and the update of the instance by its owner (the deploy hook of Render).
        services.AddUpdates(configuration);

        // The backups of the instance: the ZIP for its owner, the dump before migrations at the start and the restore (the command restore of the image).
        services.AddBackups();
        // The page of backups of the owner: the overview, the one-time links of the downloads and their audit.
        services.AddBackupDownloads();

        // GDPR: erasure of accounts and retention of operational records (gdpr-email#13)
        services.Configure<DataRetentionSettings>(configuration.GetSection(DataRetentionSettings.SectionName));
        services.AddScoped<IChildProfileService, ChildProfileService>();
        services.AddScoped<IAccountDeletionService, AccountDeletionService>();
        services.AddScoped<IParentProfileService, ParentProfileService>();
        services.AddScoped<IDataRetentionService, DataRetentionService>();
        services.AddHostedService<DataRetentionBackgroundService>();

        // Configure refresh token settings
        services.Configure<RefreshTokenSettings>(configuration.GetSection(RefreshTokenSettings.SectionName));
        // Registration codes: lifetime, attempts, codes per hour (D-059)
        services.Configure<EmailVerificationSettings>(configuration.GetSection(EmailVerificationSettings.SectionName));

        // Configure JWT settings. Podpisový klíč se ověří při startu (JwtSettingsValidator): chybějící, krátký nebo
        // veřejně známý klíč z repa mimo prostředí, pro které je určený, aplikaci nespustí.
        services.AddOptions<JwtSettings>()
            .Bind(configuration.GetSection(JwtSettings.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<JwtSettings>>(sp =>
            new JwtSettingsValidator(sp.GetService<IHostEnvironment>()?.EnvironmentName ?? string.Empty));
        services.AddScoped<IJwtService, JwtService>();

        // Configure JWT authentication
        services.AddAuthentication(options =>
        {
            options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
            options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
        })
        .AddJwtBearer();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<JwtSettings>>((options, jwtOptions) =>
            {
                var jwtSettings = jwtOptions.Value;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSettings.SecretKey)),
                    ValidateIssuer = true,
                    ValidIssuer = jwtSettings.Issuer,
                    ValidateAudience = true,
                    ValidAudience = jwtSettings.Audience,
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.Zero
                };
                options.Events = new JwtBearerEvents
                {
                    // A deleted (anonymized) account's access token stays cryptographically valid until it expires.
                    // Reject it, otherwise another tab could keep adding personal data to an account nobody can sign
                    // in to - and therefore delete - any more (gdpr-email#13). The same lookup compares the token's
                    // security stamp: a password change or reset rotates it, so an access token issued before it
                    // (e.g. a stolen one) dies at once instead of living on for its full hour (audit B2).
                    OnTokenValidated = async context =>
                    {
                        var subject = context.Principal?.FindFirst(ClaimTypes.NameIdentifier)?.Value
                                      ?? context.Principal?.FindFirst(JwtRegisteredClaimNames.Sub)?.Value;
                        if (!Guid.TryParse(subject, out var userId))
                        {
                            context.Fail("The token has no user.");
                            return;
                        }

                        var db = context.HttpContext.RequestServices.GetRequiredService<TabormatDbContext>();
                        var user = await db.Users.AsNoTracking()
                            .Where(u => u.Id == userId)
                            .Select(u => new { u.DeletedAt, u.SecurityStamp, u.Role })
                            .FirstOrDefaultAsync(context.HttpContext.RequestAborted);
                        var principal = context.Principal!;
                        if (user is null || user.DeletedAt is not null || principal.FindFirst(ClaimTypes.Role)?.Value != user.Role.ToString()
                            || principal.FindFirst(JwtService.SecurityStampClaim)?.Value != user.SecurityStamp.ToString())
                        {
                            context.Fail("The account or its credentials have changed.");
                            return;
                        }

                        if (user.Role != UserRole.Organizer)
                            return;

                        var organizations = context.HttpContext.RequestServices.GetRequiredService<IOrganizerRepository>();
                        var ct = context.HttpContext.RequestAborted;
                        var role = principal.FindFirst(TeamRequirement.RoleClaim)?.Value;
                        if (role is null)
                        {
                            if (!await organizations.ExistsByUserIdAsync(userId, ct))
                                context.Fail("The account is not an owner.");
                            return;
                        }

                        var member = await organizations.GetActiveMemberAsync(userId, ct);
                        if (member is not { Role: TeamRole.Leader or TeamRole.Viewer } || role != member.Role.ToString()
                            || principal.FindFirst("organizerId")?.Value != member.OrganizerId.ToString())
                        {
                            context.Fail("The team access has changed.");
                            return;
                        }
                        context.HttpContext.Features.Set(new TeamAccess(userId, member.OrganizerId, member.Role));
                    }
                };
            });

        return services;
    }
}
