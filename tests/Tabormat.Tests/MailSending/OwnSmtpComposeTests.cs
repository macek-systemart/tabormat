using System.Text.RegularExpressions;
using Tabormat.Application.Settings;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.MailSending;

/// <summary>
/// What the compose files give the API for the organizer's own SMTP (D-095): a valid key (the API encrypts the password and decrypts it when
/// it sends), the SMTP server of the instance in the E2E stack, the relaxation of the guard for external servers only in the E2E stack and only
/// for the API that is told it runs in E2E, never in the compose box of a deployed instance (deploy/compose). A typo in a variable name would
/// not break the build, only the feature, so the files are read here.
/// </summary>
[TestFixture]
public class OwnSmtpComposeTests
{
    private static string Compose(string path) => File.ReadAllText(RepositoryFiles.Find(path));

    /// <summary>The lines of one service of a compose file: from <c>  name:</c> to the next two-space key.</summary>
    private static string Service(string compose, string name)
    {
        var match = Regex.Match(compose, $@"^  {Regex.Escape(name)}:\s*\r?\n(?<body>(?:(?!  [A-Za-z][\w-]*:).*\r?\n?)*)", RegexOptions.Multiline);
        Assert.That(match.Success, Is.True, $"the compose file has the service '{name}'");
        return match.Groups["body"].Value;
    }

    private static string? Setting(string service, string variable)
    {
        var match = Regex.Match(service, $@"^\s+{Regex.Escape(variable)}:[ \t]*(?<value>.*?)[ \t]*$", RegexOptions.Multiline);
        return match.Success ? match.Groups["value"].Value.Trim() : null;
    }

    private static string Unquoted(string? value) => (value ?? string.Empty).Trim('"');

    /// <summary>A line that is not a comment and names the text anywhere, also at its start.</summary>
    private static string UncommentedLineWith(string text) => $@"(?m)^[ \t]*(?![#\s])[^\r\n]*{Regex.Escape(text)}";

    // ===== the E2E stack =====

    [Test]
    public void E2eStack_TheAppHasAValidKey()
    {
        var key = Unquoted(Setting(Service(Compose("deploy/e2e/compose.yml"), "tabormat"), "MailSecrets__Key"));

        Assert.Multiple(() =>
        {
            Assert.That(key, Is.Not.Empty, "the app encrypts the passwords with it and decrypts them when it sends");
            Assert.That(new MailSecretsSettingsValidator("E2E").Validate(null, new MailSecretsSettings { Key = key }).Succeeded, Is.True, "32 bytes of base64");
        });
    }

    // The key of the e2e compose is public (the repository is readable), so a deployed instance built from a copy of it must not start.
    [Test]
    public void E2eStack_TheKeyIsAcceptedOnlyInTheE2eEnvironment()
    {
        var key = Unquoted(Setting(Service(Compose("deploy/e2e/compose.yml"), "tabormat"), "MailSecrets__Key"));

        Assert.Multiple(() =>
        {
            Assert.That(new MailSecretsSettingsValidator("E2E").Validate(null, new MailSecretsSettings { Key = key }).Succeeded, Is.True, "E2E");
            foreach (var environment in new[] { "Production", "Staging", "Development", "IntegrationTests" })
            {
                Assert.That(new MailSecretsSettingsValidator(environment).Validate(null, new MailSecretsSettings { Key = key }).Succeeded, Is.False, environment);
            }
        });
    }

    // The app sends the e-mails itself, through the organizer's own server and through the SMTP of the instance, which is Mailpit here;
    // the test of the connection (D-097) runs in it too, so it needs the relaxation for external servers, and only in the E2E environment.
    [Test]
    public void E2eStack_TheAppRunsInE2e_AndOnlyThereRelaxesTheGuardForExternalServers()
    {
        var api = Service(Compose("deploy/e2e/compose.yml"), "tabormat");

        Assert.Multiple(() =>
        {
            Assert.That(Setting(api, "ASPNETCORE_ENVIRONMENT"), Is.EqualTo("E2E"), "the relaxation is refused in any other environment");
            Assert.That(Setting(api, "MailSecurity__AllowPrivateHosts"), Is.EqualTo("\"true\""), "quoted: YAML 'true' would be a boolean, the compose wants a string");
        });
    }

    [Test]
    public void E2eStack_TheAppSendsThroughMailpit_AndNoBrokerOrWorkerIsLeft()
    {
        var compose = Compose("deploy/e2e/compose.yml");
        var api = Service(compose, "tabormat");
        var smtp = new SmtpSettings
        {
            Host = Unquoted(Setting(api, "Smtp__Host")),
            Port = int.Parse(Unquoted(Setting(api, "Smtp__Port"))!),
            UseSsl = bool.Parse(Unquoted(Setting(api, "Smtp__UseSsl"))!),
            FromEmail = Unquoted(Setting(api, "Smtp__FromEmail"))!
        };

        Assert.Multiple(() =>
        {
            Assert.That(smtp.IsConfigured, Is.True, "Smtp__Host is set and the server is on");
            Assert.That((smtp.Host, smtp.Port, smtp.UseSsl), Is.EqualTo(("mailpit", 1025, false)), "the Mailpit of the stack");
            Assert.That(compose, Does.Not.Match(@"(?mi)^\s+(rabbitmq|emailservice):"), "no broker and no worker service");
        });
    }

    // The app takes no mail over SMTP: mail comes in only through the mailboxes the organizers connect (E5, D-100). Nothing is published on the
    // port 25 of the host, nor on the port of the app that listened there.
    [TestCase("deploy/e2e/compose.yml")]
    [TestCase("deploy/compose/compose.yml")]
    public void TheComposeFiles_PublishNoPortOfAnInboundSmtpServer(string path)
    {
        // The ports that are published, not the comments that may say what was taken away.
        var compose = Regex.Replace(Compose(path), @"(?m)^\s*#.*$", string.Empty);

        Assert.That(compose, Does.Not.Match(@"(?m)^\s*-\s*""[^""]*:(25|2525)"""), "no published port of an inbound SMTP server (25 on the host, 2525 in the app)");
    }

    // ===== the compose box of a deployed instance =====

    // The whole .env goes into the container (env_file), so the template of the .env is read too: a line of it that is not a comment would
    // reach the app of every new installation.
    [Test]
    public void ComposeBox_NeverRelaxesTheGuard_AndTakesTheKeyFromTheEnvFile()
    {
        var compose = Compose("deploy/compose/compose.yml");
        var app = Service(compose, "tabormat");

        Assert.Multiple(() =>
        {
            Assert.That(compose, Does.Not.Match(UncommentedLineWith("AllowPrivateHosts")), "the relaxation is a switch of local environments, not of a deployed instance (a comment may name it)");
            Assert.That(Compose("deploy/compose/env.example"), Does.Not.Match(UncommentedLineWith("AllowPrivateHosts")), "nor in the template of its .env");
            Assert.That(Setting(app, "ASPNETCORE_ENVIRONMENT"), Is.EqualTo("Production"), "the relaxation is refused there even if somebody adds it");
            Assert.That(Setting(app, "env_file"), Is.EqualTo(".env"));
            Assert.That(Setting(app, "MailSecrets__Key"), Is.EqualTo("${MAIL_SECRETS_KEY:-}"), "empty = the app generates the key into /data/secrets.json");
        });
    }

    [Test]
    public void ComposeBoxEnvExample_NamesTheKeyVariablesWithoutAValue()
    {
        var env = Compose("deploy/compose/env.example");

        Assert.Multiple(() =>
        {
            foreach (var variable in new[] { "MAIL_SECRETS_KEY", "JWT_SECRET", "POSTGRES_PASSWORD", "SETUP_TOKEN" })
            {
                Assert.That(env, Does.Match($@"(?m)^{variable}=[ \t]*$"), $"{variable} is named");
                Assert.That(env, Does.Not.Match($@"(?m)^[ \t]*{variable}=[ \t]*[^\s#]"), $"{variable}: an example never carries a key or a password");
            }
            Assert.That(env, Does.Not.Match(UncommentedLineWith("MailSecrets__")), "the key is set only through MAIL_SECRETS_KEY");
        });
    }
}
