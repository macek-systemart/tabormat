using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using Tabormat.Application;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Security;
using Tabormat.Application.Settings;
using Tabormat.Infrastructure;
using Tabormat.Infrastructure.MailSending;
using Tabormat.Tests.MailSecurity;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.MailSending;

/// <summary>
/// What the API's configuration of the e-mail sending (D-095) does at start in the environments it really runs in: an instance without the
/// key keeps starting (the feature is off), an invalid key, the key of the repository or the dev relaxation outside a local environment does
/// not, and the sender of the real registration really goes through the server the message names. The compose passes the unset variables as
/// empty strings, which is what these tests configure.
/// </summary>
[TestFixture]
public class MailSecurityRegistrationTests
{
    private const string BrandName = "Oddil Vlcata";

    private static ServiceProvider BuildProvider(string environment, params (string Key, string? Value)[] settings)
    {
        var values = new Dictionary<string, string?>
        {
            ["ConnectionStrings:tabormatdb"] = "Host=localhost;Database=mail-security-di-test",
            ["JwtSettings:SecretKey"] = "unit-test-only-jwt-secret-key-0123456789abcdef",
            ["Frontend:BaseUrl"] = "https://app.tabormat.test",
            ["PublicUrls:Api"] = "https://api.tabormat.test"
        };
        foreach (var (key, value) in settings)
        {
            values[key] = value;
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton<IHostEnvironment>(new HostingEnvironment { EnvironmentName = environment });
        services.AddApplication(configuration);
        services.AddInfrastructure(configuration);
        services.AddScoped(_ => Mock.Of<IInboxReplyDraftTextChecker>());
        // The version of the build is the API's (AddAppVersion): the check of a new version among the hosted services needs it.
        services.AddSingleton(Mock.Of<IAppVersion>(v => v.Version == "1.0.0" && v.GitSha == "unknown"));
        // The brand of the instance (the name of the sender without Smtp:FromName) comes from a database these tests do not have.
        services.AddScoped(_ => Mock.Of<IBrandingService>(b => b.GetAsync(It.IsAny<CancellationToken>()) == Task.FromResult(new BrandInfo(BrandName, null, null, null))));
        return services.BuildServiceProvider();
    }

    // Opens the options like the validation at start does (ValidateOnStart calls the same Value).
    private static void Start(ServiceProvider provider)
    {
        _ = provider.GetRequiredService<IOptions<MailSecretsSettings>>().Value;
        _ = provider.GetRequiredService<IOptions<MailSecuritySettings>>().Value;
        _ = provider.GetRequiredService<IOptions<SmtpSettings>>().Value;
    }

    [TestCase("Staging")]
    [TestCase("Production")]
    public void WithoutTheKey_TheApiStartsAndTheFeatureIsOff(string environment)
    {
        using var provider = BuildProvider(environment, ("MailSecrets:Key", ""), ("MailSecrets:PreviousKeys:0", ""));

        Assert.DoesNotThrow(() => Start(provider));
        Assert.That(provider.GetRequiredService<ISecretProtector>().IsConfigured, Is.False);
        Assert.That(provider.GetRequiredService<IExternalMailHostPolicy>().IsRelaxed, Is.False);
    }

    // The box has no SMTP server of the instance by default: the empty Smtp section is a valid configuration, the e-mails wait for the mail to be set up.
    [TestCase("Staging")]
    [TestCase("Production")]
    public void WithoutAnyMailConfiguration_TheApiStartsWithoutAnInstanceSmtp(string environment)
    {
        using var provider = BuildProvider(environment);

        Assert.DoesNotThrow(() => Start(provider));
        Assert.That(provider.GetRequiredService<IOptions<SmtpSettings>>().Value.IsConfigured, Is.False);
        Assert.That(provider.GetRequiredService<ISecretProtector>().IsConfigured, Is.False);
    }

    [Test]
    public void AnInstanceSmtpWithAPortAndATlsModeThatDoNotMatch_TheApiDoesNotStart()
    {
        using var provider = BuildProvider("Staging", ("Smtp:Host", "smtp.example.com"), ("Smtp:Port", "587"), ("Smtp:UseSsl", "true"),
            ("Smtp:FromEmail", "noreply@example.com"));

        var ex = Assert.Throws<OptionsValidationException>(() => Start(provider));

        Assert.That(ex!.Message, Does.Contain("Smtp:UseSsl"));
    }

    [Test]
    public void WithAValidKey_TheProtectorIsConfigured()
    {
        using var provider = BuildProvider("Staging", ("MailSecrets:Key", SecretProtectorTests.KeyOf(1)));

        Assert.DoesNotThrow(() => Start(provider));
        Assert.That(provider.GetRequiredService<ISecretProtector>().IsConfigured, Is.True);
    }

    [Test]
    public void WithAnInvalidKey_TheApiDoesNotStart_AndTheMessageNamesTheVariable()
    {
        using var provider = BuildProvider("Staging", ("MailSecrets:Key", "not-a-key"));

        var ex = Assert.Throws<OptionsValidationException>(() => Start(provider));

        Assert.That(ex!.Message, Does.Contain("MailSecrets__Key").And.Not.Contain("not-a-key"));
    }

    // The key of deploy/e2e/compose.yml is public (the repository is readable): only the E2E stack may run with it.
    [Test]
    public void TheCommittedE2eKey_TheApiStartsOnlyInTheE2eEnvironment()
    {
        const string e2eKey = "ZTJlLW9ubHktbWFpbC1zZWNyZXRzLWtleS0zMmJ5ISE=";
        using var e2e = BuildProvider("E2E", ("MailSecrets:Key", e2eKey));
        using var staging = BuildProvider("Staging", ("MailSecrets:Key", e2eKey));

        Assert.DoesNotThrow(() => Start(e2e));
        var ex = Assert.Throws<OptionsValidationException>(() => Start(staging));

        Assert.That(ex!.Message, Does.Contain("MailSecrets__Key").And.Not.Contain(e2eKey));
    }

    [TestCase("Staging")]
    [TestCase("Production")]
    [TestCase("Beta")]
    public void TheRelaxationOutsideALocalEnvironment_TheApiDoesNotStart(string environment)
    {
        using var provider = BuildProvider(environment, ("MailSecurity:AllowPrivateHosts", "true"));

        var ex = Assert.Throws<OptionsValidationException>(() => Start(provider));

        Assert.That(ex!.Message, Does.Contain("MailSecurity__AllowPrivateHosts"));
    }

    [TestCase("E2E")]
    [TestCase("Development")]
    public void TheRelaxationInALocalEnvironment_IsOnAndTheStartLogsAWarning(string environment)
    {
        using var provider = BuildProvider(environment, ("MailSecurity:AllowPrivateHosts", "true"));
        var logger = new RecordingLogger<MailSecurityStartupWarning>();

        Start(provider);
        new MailSecurityStartupWarning(provider.GetRequiredService<IOptions<MailSecuritySettings>>(), logger).StartAsync(CancellationToken.None).GetAwaiter().GetResult();

        Assert.That(provider.GetRequiredService<IExternalMailHostPolicy>().IsRelaxed, Is.True);
        Assert.That(logger.At(LogLevel.Warning).Select(e => e.Message), Has.One.Contain("MailSecurity:AllowPrivateHosts"));
    }

    [Test]
    public void WithoutTheRelaxation_TheStartLogsNoWarning()
    {
        using var provider = BuildProvider("Staging");
        var logger = new RecordingLogger<MailSecurityStartupWarning>();

        new MailSecurityStartupWarning(provider.GetRequiredService<IOptions<MailSecuritySettings>>(), logger).StartAsync(CancellationToken.None).GetAwaiter().GetResult();

        Assert.That(logger.Entries, Is.Empty);
    }

    [Test]
    public void TheWarningIsARegisteredHostedService()
    {
        using var provider = BuildProvider("E2E");

        Assert.That(provider.GetServices<IHostedService>().Select(s => s.GetType()), Does.Contain(typeof(MailSecurityStartupWarning)));
    }

    // ===== the registration really sends the way the message asks =====

    private static (string Key, string? Value)[] LocalApi(int instancePort, string key) =>
    [
        ("Smtp:Host", "127.0.0.1"), ("Smtp:Port", instancePort.ToString()), ("Smtp:UseSsl", "false"),
        ("Smtp:FromEmail", "noreply@tabormat.cz"), ("MailSecrets:Key", key), ("MailSecurity:AllowPrivateHosts", "true")
    ];

    private static EmailMessage MessageForTheOwnServer(int ownPort, string passwordCipher) => new()
    {
        MessageId = Guid.NewGuid(),
        TemplateCode = "application_received",
        To = "rodic@example.com",
        ToName = "Rodič",
        Subject = "Přihláška přijata",
        Body = "<p>Dobrý den</p>",
        Transport = new EmailTransport
        {
            Host = "127.0.0.1",
            Port = ownPort,
            Security = EmailTransportSecurity.StartTls,
            Username = "tabor@example.cz",
            PasswordCipher = passwordCipher,
            FromEmail = "tabor@example.cz"
        }
    };

    [Test]
    public async Task TheSenderOfTheRealRegistration_SendsThroughTheOrganizersServer()
    {
        await using var own = new ScriptedSmtpServer { AdvertiseAuth = true };
        await using var instance = new ScriptedSmtpServer();
        using var provider = BuildProvider("E2E", LocalApi(instance.Port, SecretProtectorTests.KeyOf(1)));
        using var scope = provider.CreateScope();
        var cipher = provider.GetRequiredService<ISecretProtector>().Encrypt("S3cret-Passw0rd-ZZ");

        var result = await scope.ServiceProvider.GetRequiredService<IEmailSender>().SendAsync(MessageForTheOwnServer(own.Port, cipher));

        Assert.Multiple(() =>
        {
            Assert.That(result.Route, Is.EqualTo(EmailRoute.OwnSmtp));
            Assert.That(own.Commands, Has.One.StartWith("MAIL FROM:<tabor@example.cz>"));
            Assert.That(instance.Commands, Is.Empty, "the SMTP server of the instance was not even connected");
        });
    }

    // The API without the key (the instance before the key is set) cannot read the password. The e-mail is not sent through the server of the
    // instance instead (D-095: no fallback): the attempt fails with its category, and the dispatcher keeps the e-mail for the next one.
    [Test]
    public async Task TheSenderOfTheRealRegistration_WithoutTheKey_FailsAndDoesNotFallBackToTheInstanceServer()
    {
        await using var own = new ScriptedSmtpServer { AdvertiseAuth = true };
        await using var instance = new ScriptedSmtpServer();
        using var provider = BuildProvider("E2E", LocalApi(instance.Port, ""));
        using var scope = provider.CreateScope();
        var cipher = new SecretProtector(Options.Create(new MailSecretsSettings { Key = SecretProtectorTests.KeyOf(1) })).Encrypt("S3cret-Passw0rd-ZZ");

        var failure = await Assert.CatchAsync<EmailSendException>(
            () => scope.ServiceProvider.GetRequiredService<IEmailSender>().SendAsync(MessageForTheOwnServer(own.Port, cipher)));

        Assert.Multiple(() =>
        {
            Assert.That(failure!.Category, Is.EqualTo(EmailEventCategories.SecretsNotConfigured));
            Assert.That(own.Commands, Is.Empty, "the organizer's server was not even connected");
            Assert.That(instance.Commands, Is.Empty, "and nobody sent it instead");
        });
    }

    [Test]
    public async Task TheSenderOfTheRealRegistration_ForAMessageWithoutAnOrganizersServer_SendsThroughTheInstanceServer()
    {
        await using var instance = new ScriptedSmtpServer();
        using var provider = BuildProvider("E2E", LocalApi(instance.Port, ""));
        using var scope = provider.CreateScope();
        var message = MessageForTheOwnServer(1, "unused");
        message.Transport = null;

        var result = await scope.ServiceProvider.GetRequiredService<IEmailSender>().SendAsync(message);

        Assert.Multiple(() =>
        {
            Assert.That(result.Route, Is.EqualTo(EmailRoute.Instance));
            Assert.That(instance.Commands, Has.One.StartWith("MAIL FROM:<noreply@tabormat.cz>"));
            // No Smtp:FromName: the registered sender names the organization of the instance.
            Assert.That(MimeKit.MimeMessage.Load(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(instance.ReceivedData))).From.Mailboxes.Single().Name,
                Is.EqualTo(BrandName));
        });
    }
}
