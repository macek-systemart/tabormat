using System.Globalization;
using System.Text.RegularExpressions;
using Tabormat.Application.Settings;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Infrastructure.MailboxPolling;

/// <summary>
/// What the compose files give the download of the organizer's mailbox (D-100, E5): the E2E stack has a real mailbox server (GreenMail, a
/// pinned tag) that is open to its host only and the API looks at the mailboxes every few seconds, so the end to end test does not wait
/// minutes; the compose box of a deployed instance (deploy/compose) has neither. A typo in a variable name would not break the build, only the
/// test, so the files are read here.
/// </summary>
[TestFixture]
public class MailboxComposeTests
{
    private static string Compose(string path) => File.ReadAllText(RepositoryFiles.Find(path));

    private static string Service(string compose, string name)
    {
        var match = Regex.Match(compose, $@"^  {Regex.Escape(name)}:\s*\r?\n(?<body>(?:(?!  [A-Za-z][\w-]*:).*\r?\n?)*)", RegexOptions.Multiline);
        Assert.That(match.Success, Is.True, $"the compose file has the service '{name}'");
        return match.Groups["body"].Value;
    }

    private static string? Setting(string service, string variable)
    {
        var match = Regex.Match(service, $@"^\s+{Regex.Escape(variable)}:[ \t]*(?<value>.*?)[ \t]*$", RegexOptions.Multiline);
        return match.Success ? match.Groups["value"].Value.Trim().Trim('"') : null;
    }

    [Test]
    public void E2eStack_HasGreenMail_WithAPinnedTag_OpenOnLoopbackOnly()
    {
        var greenMail = Service(Compose("deploy/e2e/compose.yml"), "greenmail");

        Assert.Multiple(() =>
        {
            Assert.That(greenMail, Does.Match(@"(?m)^\s+image:\s+greenmail/standalone:\d+\.\d+\.\d+\s*$"), "a tag, never latest");
            Assert.That(Setting(greenMail, "GREENMAIL_OPTS"), Does.Contain("-Dgreenmail.setup.test.all").And.Contain("-Dgreenmail.hostname=0.0.0.0"));
            var ports = Regex.Matches(greenMail, @"(?m)^\s+-\s+""(?<port>[^""]+)""\s*$").Select(m => m.Groups["port"].Value).ToList();
            Assert.That(ports, Is.Not.Empty);
            Assert.That(ports, Is.All.StartWith("127.0.0.1:"), "the mailbox server of the tests is not open to the network");
        });
    }

    [Test]
    public void E2eStack_TheApiLooksAtTheMailboxesEveryFewSeconds_WithinWhatTheSettingsAccept()
    {
        var api = Service(Compose("deploy/e2e/compose.yml"), "tabormat");

        var interval = TimeSpan.Parse(Setting(api, "MailboxPolling__Interval")!, CultureInfo.InvariantCulture);

        Assert.Multiple(() =>
        {
            Assert.That(interval, Is.LessThanOrEqualTo(TimeSpan.FromSeconds(30)), "a test waits for a round");
            Assert.That(new MailboxPollingSettingsValidator().Validate(null, new MailboxPollingSettings { Interval = interval }).Succeeded, Is.True,
                "the API would not start with this interval");
            Assert.That(Setting(api, "MailSecurity__AllowPrivateHosts"), Is.EqualTo("true"), "the mailbox is in the network of the stack");
            Assert.That(Setting(api, "MailSecrets__Key"), Is.Not.Empty, "the password of a mailbox is encrypted with it");
        });
    }

    // The whole .env goes into the container (env_file), so the template of the .env is read too.
    [TestCase("deploy/compose/compose.yml")]
    [TestCase("deploy/compose/env.example")]
    public void ComposeBoxOfADeployedInstance_HasNoTestMailbox_AndLeavesTheIntervalToTheDefault(string path)
    {
        var file = Compose(path);

        Assert.Multiple(() =>
        {
            Assert.That(file, Does.Not.Contain("greenmail").IgnoreCase);
            Assert.That(file, Does.Not.Match(@"(?m)^[ \t]*(?![#\s])[^\r\n]*MailboxPolling__"), "the defaults of the settings apply (a comment may name them)");
        });
    }
}
