using System.Text.RegularExpressions;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Infrastructure;

/// <summary>
/// The wiring of the e2e stack that runs Playwright in a container (D-136): the container reaches the services through
/// <c>tools/e2e-forward.mjs</c> on the same ports the host publishes, so the browser sees the same origins as on the host. A port that
/// drifts in one place only would not break the build, only the e2e run (and then as a baffling connection refusal), so the files are read here.
/// </summary>
[TestFixture]
public class E2eStackWiringTests
{
    private static string Read(string path) => File.ReadAllText(RepositoryFiles.Find(path));

    private static string Service(string compose, string name)
    {
        var match = Regex.Match(compose, $@"^  {Regex.Escape(name)}:\s*\r?\n(?<body>(?:(?!  [A-Za-z][\w-]*:).*\r?\n?)*)", RegexOptions.Multiline);
        Assert.That(match.Success, Is.True, $"the compose file has the service '{name}'");
        return match.Groups["body"].Value;
    }

    /// <summary>The map of the forwarder: the port on the localhost of the container, the service of the stack and its port.</summary>
    private static List<(int Port, string Service, int TargetPort)> Forwarded() =>
        Regex.Matches(Read("tools/e2e-forward.mjs"), @"\[(?<port>\d+), '(?<service>[\w-]+)', (?<target>\d+)\]")
            .Select(m => (int.Parse(m.Groups["port"].Value), m.Groups["service"].Value, int.Parse(m.Groups["target"].Value)))
            .ToList();

    [Test]
    public void TheForwarderMapsEveryPortTheHostPublishes_ToThePortOfTheSameService()
    {
        var compose = Read("deploy/e2e/compose.yml");
        var published = new List<(int Port, string Service, int TargetPort)>();
        foreach (var service in new[] { "postgres", "mailpit", "greenmail", "tabormat", "tabormat-demo", "fake-google" })
        {
            foreach (Match m in Regex.Matches(Service(compose, service), @"(?m)^\s+-\s+""127\.0\.0\.1:(?<host>\d+):(?<container>\d+)""\s*$"))
            {
                published.Add((int.Parse(m.Groups["host"].Value), service, int.Parse(m.Groups["container"].Value)));
            }
        }

        Assert.Multiple(() =>
        {
            Assert.That(published, Is.Not.Empty);
            Assert.That(Forwarded(), Is.EquivalentTo(published), "the container reaches what the host reaches, on the same ports");
        });
    }

    [Test]
    public void TheTestsAddressTheStackOnThePortsTheForwarderServes()
    {
        var env = Read("tests/e2e/support/env.ts");
        var forwardedPorts = Forwarded().Select(f => f.Port).ToHashSet();
        var used = Regex.Matches(env, @"(?:localhost|127\.0\.0\.1):(?<port>\d+)").Select(m => int.Parse(m.Groups["port"].Value)).Distinct().ToList();
        used.AddRange(new[] { 18081, 13025 }); // support/greenmail.ts (REST and SMTP of GreenMail)

        Assert.Multiple(() =>
        {
            Assert.That(used, Has.Count.GreaterThan(3));
            Assert.That(used, Is.All.Matches<int>(forwardedPorts.Contains), "every address the tests use is served inside the container");
            Assert.That(Read("tests/e2e/support/greenmail.ts"), Does.Contain("127.0.0.1:18081").And.Contain("13025"));
        });
    }

    // The files of the apps (photos, documents, invoices) live in the tmpfs /data of their containers, which a rebuild throws away. A database that
    // outlived the rebuild kept rows that point at them: a camp photo of the previous run answered 404 to every parent catalog of the next one.
    [Test]
    public void ARebuildOfTheApps_RecreatesTheDatabaseToo_SoNoRowOutlivesItsFiles()
    {
        var compose = Read("deploy/e2e/compose.yml");
        const string label = "tabormat.e2e.fingerprint: \"${E2E_FINGERPRINT:-none}\"";

        Assert.Multiple(() =>
        {
            foreach (var app in new[] { "tabormat", "tabormat-demo" })
            {
                Assert.That(Service(compose, app), Does.Contain(label), $"{app} is rebuilt when the fingerprint changes");
                Assert.That(Service(compose, app), Does.Contain("- /data:"), $"{app} keeps its files in tmpfs");
            }
            Assert.That(Service(compose, "postgres"), Does.Contain(label), "the database is recreated with the apps");
            Assert.That(Service(compose, "postgres"), Does.Contain("- /var/lib/postgresql/data"), "and recreating it empties it (tmpfs)");
        });
    }

    [Test]
    public void ThePlaywrightImage_FollowsTheVersionOfThePackage_AndIsOnlyStartedOnRequest()
    {
        var playwright = Service(Read("deploy/e2e/compose.yml"), "playwright");
        var script = Read("tools/e2e-stack.sh");

        Assert.Multiple(() =>
        {
            Assert.That(playwright, Does.Contain("profiles: [\"runner\"]"), "`up` does not start it");
            Assert.That(playwright, Does.Contain("image: mcr.microsoft.com/playwright:v${PLAYWRIGHT_VERSION"), "the tag is the version of @playwright/test");
            Assert.That(script, Does.Contain("devDependencies['@playwright/test']"), "the script takes the version from tests/e2e/package.json");
            Assert.That(Read("tests/e2e/package.json"), Does.Match(@"""@playwright/test"": ""\d+\.\d+\.\d+"""), "pinned, so the image and the package cannot differ");
        });
    }
}
