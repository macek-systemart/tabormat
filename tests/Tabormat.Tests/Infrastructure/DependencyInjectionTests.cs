using Tabormat.Application;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Security;
using Tabormat.Application.Services;
using Tabormat.Application.Services.InboundMail;
using Tabormat.Application.Settings;
using Tabormat.Infrastructure;
using Tabormat.Infrastructure.Backups;
using Tabormat.Infrastructure.Data;
using Tabormat.Infrastructure.MailboxPolling;
using Tabormat.Infrastructure.MailProcessing;
using Tabormat.Infrastructure.MailSending;
using Tabormat.Infrastructure.Repositories;
using Tabormat.Infrastructure.Services;
using Tabormat.Infrastructure.Services.SenderVerification;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Options;
using Moq;

namespace Tabormat.Tests.Infrastructure;

/// <summary>Registrace <c>AddApplication()</c> + <c>AddInfrastructure()</c>, jak je skládá Program.cs API.</summary>
[TestFixture]
public class DependencyInjectionTests
{
    private static ServiceProvider BuildProvider(Dictionary<string, string?>? overrides = null)
    {
        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:tabormatdb"] = "Host=localhost;Database=di-test",
            ["JwtSettings:SecretKey"] = "unit-test-only-jwt-secret-key-0123456789abcdef",
            // Production (the environment simulated below) refuses the localhost default (C7).
            ["Frontend:BaseUrl"] = "https://app.tabormat.test",
            ["PublicUrls:Api"] = "https://api.tabormat.test"
        };
        foreach (var (key, value) in overrides ?? [])
        {
            settings[key] = value;
        }
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton<IHostEnvironment>(new HostingEnvironment { EnvironmentName = "Production" });
        services.AddApplication();
        services.AddInfrastructure(configuration);
        // The reader of a draft of a reply is the guard of the texts of the MCP server, which lives in Api (AddTabormatMcp registers it, the integration tests build the whole host): a stand-in here.
        services.AddScoped(_ => Mock.Of<IInboxReplyDraftTextChecker>());
        // The version of the build and the effective keys of the instance are the API's (AddAppVersion reads the assembly of the host, InstanceSecrets of the start): the check of a new version, the update and the backups use them.
        services.AddSingleton(Mock.Of<IAppVersion>(v => v.Version == "1.0.0" && v.GitSha == "unknown"));
        services.AddSingleton(Mock.Of<IInstanceSecrets>());
        // Chybějící nebo špatně scopovaná závislost se projeví už při sestavení, ne až prvním požadavkem v produkci.
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    [Test]
    public void EveryRegistrationIsResolvable()
    {
        Assert.DoesNotThrow(() => BuildProvider().Dispose());
    }

    private static IEnumerable<TestCaseData> ProductionImplementations()
    {
        (Type Service, Type Implementation)[] pairs =
        [
            (typeof(IPasswordHasher), typeof(PasswordHasher)),
            (typeof(IJwtService), typeof(JwtService)),
            (typeof(ICurrentUserService), typeof(CurrentUserService)),
            (typeof(IFileStorageService), typeof(LocalFileStorageService)),
            (typeof(IPdfGeneratorService), typeof(QuestPdfGeneratorService)),
            (typeof(ISpdQrCodeService), typeof(SpdQrCodeService)),
            (typeof(IUserRepository), typeof(UserRepository)),
            (typeof(IApplicationRepository), typeof(ApplicationRepository)),
            (typeof(ICampRepository), typeof(CampRepository)),
            (typeof(IAuthService), typeof(AuthService)),
            // The first-run setup: the service is scoped, the token and the wizards that wait for their code are one per instance.
            (typeof(ISetupService), typeof(SetupService)),
            (typeof(ISetupTokenService), typeof(SetupTokenStore)),
            (typeof(SetupPendingStore), typeof(SetupPendingStore)),
            (typeof(IApplicationLifecycleService), typeof(ApplicationLifecycleService)),
            (typeof(IParticipantQueryService), typeof(ParticipantQueryService)),
            (typeof(IParticipantExportService), typeof(ParticipantExportService)),
            (typeof(IBulkEmailService), typeof(BulkEmailService)),
            (typeof(ICampService), typeof(CampService)),
            (typeof(IInvoiceGeneratorService), typeof(InvoiceGeneratorService)),
            (typeof(IInvoiceIssuingService), typeof(InvoiceIssuingService)),
            (typeof(IInvoiceDeliveryService), typeof(InvoiceDeliveryService)),
            (typeof(IInvoicePaymentService), typeof(InvoicePaymentService)),
            (typeof(IInvoiceQueryService), typeof(InvoiceQueryService)),
            (typeof(IInvoiceNumberAllocator), typeof(InvoiceNumberAllocator)),
            (typeof(IInvoiceNumberingService), typeof(InvoiceNumberingService)),
            (typeof(IOrganizerMailIdentityService), typeof(OrganizerMailIdentityService)),
            // The DNS clients are built here from the default settings: no query is sent before the first message.
            (typeof(ISenderVerifier), typeof(SenderVerifier)),
            (typeof(IInboundMailRepository), typeof(InboundMailRepository)),
            // The download of the mailboxes only stores and wakes the processing (E2c, E5), which is one signal and one processor.
            (typeof(IInboundMailSignal), typeof(InboundMailSignal)),
            (typeof(InboundMailRouter), typeof(InboundMailRouter)),
            (typeof(InboundMailAnalyzer), typeof(InboundMailAnalyzer)),
            (typeof(IInboundMailRoutingRepository), typeof(InboundMailRoutingRepository)),
            (typeof(IInboundMailProcessor), typeof(InboundMailProcessor)),
            // The backups of the instance run the real tools of PostgreSQL.
            (typeof(IBackupArchiveWriter), typeof(BackupArchiveWriter)),
            (typeof(IPreMigrationBackups), typeof(PreMigrationBackup)),
            (typeof(IPostgresClientTools), typeof(ProcessPostgresClientTools)),
            (typeof(IBackupDatabase), typeof(NpgsqlBackupDatabase)),
        ];
        return pairs.Select(p => new TestCaseData(p.Service, p.Implementation).SetArgDisplayNames(p.Service.Name));
    }

    [TestCaseSource(nameof(ProductionImplementations))]
    public void ServiceResolvesToItsProductionImplementation(Type service, Type implementation)
    {
        using var provider = BuildProvider();
        using var scope = provider.CreateScope();

        Assert.That(scope.ServiceProvider.GetRequiredService(service), Is.InstanceOf(implementation));
    }

    // One writer of backups (it lets one backup run at a time) and one list of the dumps before migrations, the one the start writes to.
    [Test]
    public void TheBackups_AreOneObjectEach_ForTheirInterfaceAndTheStart()
    {
        using var provider = BuildProvider();

        Assert.Multiple(() =>
        {
            Assert.That(provider.GetRequiredService<IBackupArchiveWriter>(), Is.SameAs(provider.GetRequiredService<BackupArchiveWriter>()));
            Assert.That(provider.GetRequiredService<IPreMigrationBackups>(), Is.SameAs(provider.GetRequiredService<PreMigrationBackup>()));
        });
    }

    [Test]
    public void DbContext_UsesPostgreSql()
    {
        using var provider = BuildProvider();
        using var scope = provider.CreateScope();

        var dbContext = scope.ServiceProvider.GetRequiredService<TabormatDbContext>();

        Assert.That(dbContext.Database.ProviderName, Is.EqualTo("Npgsql.EntityFrameworkCore.PostgreSQL"));
    }

    // CurrentUserService čte uživatele z HttpContextu požadavku.
    [Test]
    public void HttpContextAccessor_IsRegistered()
    {
        using var provider = BuildProvider();

        Assert.That(provider.GetService<IHttpContextAccessor>(), Is.Not.Null);
    }

    [Test]
    public void EmailQueueService_IsTheScopedTransactionalOutbox_DispatchedByAHostedService()
    {
        // gdpr-email#2: e-mails are stored in the transactional outbox (scoped, shares the request DbContext),
        // and the dispatcher sends them from there.
        using var provider = BuildProvider();
        using var scope1 = provider.CreateScope();
        using var scope2 = provider.CreateScope();

        var emailQueueService = scope1.ServiceProvider.GetRequiredService<IEmailQueueService>();

        Assert.That(emailQueueService, Is.InstanceOf<OutboxEmailQueueService>());
        Assert.That(scope1.ServiceProvider.GetRequiredService<IEmailQueueService>(), Is.SameAs(emailQueueService));
        Assert.That(scope2.ServiceProvider.GetRequiredService<IEmailQueueService>(), Is.Not.SameAs(emailQueueService));
        Assert.That(provider.GetServices<IHostedService>().Select(s => s.GetType()), Does.Contain(typeof(EmailOutboxBackgroundService)),
            "the outbox dispatcher must run as a hosted service");
    }

    // The e-mails are sent from the API: the sender is registered, the breaker of the own servers is one object for all e-mails (it remembers a
    // failing server across them), the mailer of an e-mail is a scope of its own, and there is no broker to hold a connection.
    [Test]
    public void TheSender_IsRegistered_WithOneCircuitBreakerForAllScopes()
    {
        using var provider = BuildProvider();
        using var first = provider.CreateScope();
        using var second = provider.CreateScope();

        Assert.Multiple(() =>
        {
            Assert.That(first.ServiceProvider.GetRequiredService<IEmailSender>(), Is.InstanceOf<SmtpEmailSender>());
            Assert.That(first.ServiceProvider.GetRequiredService<IMailRouteResolver>(), Is.InstanceOf<MailRouteResolver>());
            Assert.That(first.ServiceProvider.GetRequiredService<OwnSmtpCircuitBreaker>(), Is.SameAs(second.ServiceProvider.GetRequiredService<OwnSmtpCircuitBreaker>()));
            Assert.That(first.ServiceProvider.GetRequiredService<OwnSmtpMailer>(), Is.Not.SameAs(second.ServiceProvider.GetRequiredService<OwnSmtpMailer>()));
        });
    }

    // Phase 6: the public demo sends nothing; its sender keeps a copy and its routes never reach a server, the instance's or an organizer's.
    [Test]
    public void OnThePublicDemo_TheSenderAndTheRoutes_AreTheOnesThatKeepTheMail()
    {
        using var provider = BuildProvider(new Dictionary<string, string?> { ["Demo:Enabled"] = "true" });
        using var scope = provider.CreateScope();

        Assert.Multiple(() =>
        {
            Assert.That(scope.ServiceProvider.GetRequiredService<IEmailSender>(), Is.InstanceOf<DemoEmailSender>());
            Assert.That(scope.ServiceProvider.GetRequiredService<IMailRouteResolver>(), Is.InstanceOf<DemoMailRouteResolver>());
            Assert.That(scope.ServiceProvider.GetServices<IEmailSender>().Count(), Is.EqualTo(1), "replaced, not added next to the SMTP sender");
            Assert.That(scope.ServiceProvider.GetServices<IMailRouteResolver>().Count(), Is.EqualTo(1));
        });
    }

    private static readonly string[] EmailOutboxKeys =
        ["PollIntervalSeconds", "BatchSize", "MaxRetryDelaySeconds", "MaxAttempts", "SendTimeoutSeconds", "AttachmentSetGraceMinutes"];

    // I8-backend#2: BatchSize 0 made the background service loop without waiting (0 dispatched >= 0) and query the
    // database non-stop; the other values were clamped in place. Invalid settings now stop the API at startup, and
    // the message names only the key that is wrong (one message listing all five did not tell the operator which).
    [TestCase("BatchSize", "0")]
    [TestCase("BatchSize", "-5")]
    [TestCase("PollIntervalSeconds", "0")]
    [TestCase("MaxRetryDelaySeconds", "0")]
    [TestCase("MaxAttempts", "0")]
    [TestCase("SendTimeoutSeconds", "0")]
    [TestCase("AttachmentSetGraceMinutes", "-1")]
    public void EmailOutboxSettingBelowOne_FailsTheStartupValidation(string key, string value)
    {
        using var provider = BuildProvider(new Dictionary<string, string?> { [$"EmailOutbox:{key}"] = value });

        var startup = Assert.Catch(() => provider.GetRequiredService<IStartupValidator>().Validate());
        var options = Assert.Throws<OptionsValidationException>(() =>
            _ = provider.GetRequiredService<IOptions<EmailOutboxSettings>>().Value);

        Assert.That(startup!.ToString(), Does.Contain($"EmailOutbox:{key} musí být aspoň 1."));
        Assert.That(options!.Failures, Is.EqualTo(new[] { $"EmailOutbox:{key} musí být aspoň 1." }));
        foreach (var other in EmailOutboxKeys.Where(k => k != key))
        {
            Assert.That(options.Message, Does.Not.Contain(other), $"only the wrong key is named, not {other}");
        }
    }

    // A lease that ends before the sending does would let a second dispatcher send the same e-mail, so the API does not start with one.
    [TestCase("120", "120")]
    [TestCase("60", "120")]
    [TestCase("0", "120")]
    public void EmailOutboxLeaseNotLongerThanTheSendTimeout_FailsTheStartupValidation(string lease, string sendTimeout)
    {
        using var provider = BuildProvider(new Dictionary<string, string?>
        {
            ["EmailOutbox:LeaseSeconds"] = lease,
            ["EmailOutbox:SendTimeoutSeconds"] = sendTimeout
        });

        var options = Assert.Throws<OptionsValidationException>(() =>
            _ = provider.GetRequiredService<IOptions<EmailOutboxSettings>>().Value);

        Assert.That(options!.Message, Does.Contain("EmailOutbox:LeaseSeconds musí být větší než EmailOutbox:SendTimeoutSeconds."));
    }

    // D-129, D-133: the service that closes the lapsed offers of a place waits WaitlistOffers:IntervalMinutes between its runs and closes WaitlistOffers:BatchSize offers in one;
    // an interval of 0 would make it spin without waiting and a batch of 0 would close none, so a wrong value stops the API at start and names the key that is wrong.
    [TestCase("IntervalMinutes", "0")]
    [TestCase("IntervalMinutes", "-3")]
    [TestCase("BatchSize", "0")]
    [TestCase("BatchSize", "-1")]
    public void WaitlistOfferSettingBelowOne_FailsTheStartupValidation(string key, string value)
    {
        using var provider = BuildProvider(new Dictionary<string, string?> { [$"WaitlistOffers:{key}"] = value });

        var startup = Assert.Catch(() => provider.GetRequiredService<IStartupValidator>().Validate());
        var options = Assert.Throws<OptionsValidationException>(() =>
            _ = provider.GetRequiredService<IOptions<WaitlistOfferSettings>>().Value);

        Assert.That(startup!.ToString(), Does.Contain($"WaitlistOffers:{key} musí být alespoň 1"));
        Assert.That(options!.Failures.Single(), Does.StartWith($"WaitlistOffers:{key} musí být alespoň 1"));
        Assert.That(options.Message, Does.Not.Contain(key == "IntervalMinutes" ? "BatchSize" : "IntervalMinutes"), "only the wrong key is named");
    }

    [Test]
    public void TheDefaultWaitlistOfferSettings_PassTheStartupValidation()
    {
        using var provider = BuildProvider();

        Assert.DoesNotThrow(() => provider.GetRequiredService<IStartupValidator>().Validate());
        var settings = provider.GetRequiredService<IOptions<WaitlistOfferSettings>>().Value;
        Assert.That((settings.IntervalMinutes, settings.BatchSize), Is.EqualTo((10, 100)));
    }

    [Test]
    public void EmailOutboxDefaults_PassTheStartupValidation()
    {
        using var provider = BuildProvider();

        Assert.DoesNotThrow(() => provider.GetRequiredService<IStartupValidator>().Validate());
        Assert.That(provider.GetRequiredService<IOptions<EmailOutboxSettings>>().Value.BatchSize, Is.EqualTo(50));
    }

    // D-094: a wrong DNS server or a non-positive timeout stops the API at start, not at the first incoming message.
    [TestCase("MailVerification:DnsServers:0", "dns.example.test", "MailVerification:DnsServers:0")]
    [TestCase("MailVerification:DnsQueryTimeoutSeconds", "0", "MailVerification:DnsQueryTimeoutSeconds")]
    [TestCase("MailVerification:SpfTimeoutSeconds", "-1", "MailVerification:SpfTimeoutSeconds")]
    [TestCase("MailVerification:TotalTimeoutSeconds", "0", "MailVerification:TotalTimeoutSeconds")]
    [TestCase("MailVerification:DnsCacheMinutes", "0", "MailVerification:DnsCacheMinutes")]
    public void InvalidMailVerificationSettings_FailTheStartupValidation(string key, string value, string expectedKey)
    {
        using var provider = BuildProvider(new Dictionary<string, string?> { [key] = value });

        var startup = Assert.Catch(() => provider.GetRequiredService<IStartupValidator>().Validate());

        Assert.That(startup!.ToString(), Does.Contain(expectedKey));
    }

    [Test]
    public void MailVerificationSettings_AreBoundFromTheSection()
    {
        using var provider = BuildProvider(new Dictionary<string, string?>
        {
            ["MailVerification:Enabled"] = "false",
            ["MailVerification:DnsServers:0"] = "1.1.1.1",
            ["MailVerification:DnsServers:1"] = "9.9.9.9",
            ["MailVerification:DnsQueryTimeoutSeconds"] = "3",
            ["MailVerification:SpfTimeoutSeconds"] = "6",
            ["MailVerification:TotalTimeoutSeconds"] = "12",
            ["MailVerification:DnsCacheMinutes"] = "15",
        });

        Assert.DoesNotThrow(() => provider.GetRequiredService<IStartupValidator>().Validate());
        var settings = provider.GetRequiredService<IOptions<MailVerificationSettings>>().Value;

        Assert.That(
            (settings.Enabled, settings.DnsServers, settings.DnsQueryTimeoutSeconds, settings.SpfTimeoutSeconds, settings.TotalTimeoutSeconds, settings.DnsCacheMinutes),
            Is.EqualTo((false, new[] { "1.1.1.1", "9.9.9.9" }, 3, 6, 12, 15)));
    }

    [Test]
    public void MailVerificationDefaults_PassTheStartupValidation_AndTheVerifierIsOneSingleton()
    {
        using var provider = BuildProvider();

        Assert.DoesNotThrow(() => provider.GetRequiredService<IStartupValidator>().Validate());
        var first = provider.GetRequiredService<ISenderVerifier>();
        using var scope = provider.CreateScope();
        Assert.That(scope.ServiceProvider.GetRequiredService<ISenderVerifier>(), Is.SameAs(first));
    }

    // D-100: the download of the mailboxes is configured by MailboxPolling and the processing by MailProcessing; the defaults need no setting,
    // and a section that is wrong stops the API at start, naming the key.
    [Test]
    public void MailboxPollingAndMailProcessingDefaults_PassTheStartupValidation()
    {
        using var provider = BuildProvider();

        Assert.DoesNotThrow(() => provider.GetRequiredService<IStartupValidator>().Validate());
        var polling = provider.GetRequiredService<IOptions<MailboxPollingSettings>>().Value;
        Assert.That((polling.Enabled, polling.MaxMessageSizeMB), Is.EqualTo((true, 25)));
    }

    // The public demo connects to no server a visitor names (phase 6), so it never downloads a mailbox: the hosted service is not there at all, while an
    // ordinary instance runs it by default.
    [TestCase(null, true)]
    [TestCase("true", false)]
    public void TheDownloadOfTheMailboxes_RunsOutsideTheDemoOnly(string? demo, bool runs)
    {
        using var provider = BuildProvider(new Dictionary<string, string?> { ["Demo:Enabled"] = demo });

        Assert.That(provider.GetServices<IHostedService>().Select(s => s.GetType()),
            runs ? Does.Contain(typeof(MailboxPollingBackgroundService)) : Does.Not.Contain(typeof(MailboxPollingBackgroundService)));
    }

    [TestCase("MailboxPolling:Interval", "00:00:00")]
    [TestCase("MailboxPolling:MaxMessageSizeMB", "0")]
    [TestCase("MailboxPolling:MaxMessageSizeMB", "101")]
    [TestCase("MailboxPolling:MaxConcurrency", "0")]
    [TestCase("MailProcessing:BatchSize", "0")]
    [TestCase("MailProcessing:SystemDomains:0", "not a domain")]
    public void InvalidMailboxPollingOrMailProcessingSettings_FailTheStartupValidation(string key, string value)
    {
        using var provider = BuildProvider(new Dictionary<string, string?> { [key] = value });

        var startup = Assert.Catch(() => provider.GetRequiredService<IStartupValidator>().Validate());

        Assert.That(startup!.ToString(), Does.Contain(key.Replace(":0", string.Empty)));
    }

    [Test]
    public void MailboxPollingThatCouldFillTheMemory_FailsTheStartupValidation()
    {
        using var provider = BuildProvider(new Dictionary<string, string?>
        {
            ["MailboxPolling:MaxMessageSizeMB"] = "100", ["MailboxPolling:MaxConcurrency"] = "11"
        });

        var startup = Assert.Catch(() => provider.GetRequiredService<IStartupValidator>().Validate());

        Assert.That(startup!.ToString(), Does.Contain("MailboxPolling:MaxMessageSizeMB × MailboxPolling:MaxConcurrency"));
    }
}
