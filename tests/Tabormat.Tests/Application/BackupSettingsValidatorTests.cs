using Microsoft.Extensions.Options;
using Tabormat.Application.Settings;

namespace Tabormat.Tests.Application;

// The backups of the instance (Backups__*): the number of kept dumps before migrations and the tools of PostgreSQL are checked at start, and the dump before
// migrations is on by default only outside the local environments, where pg_dump is often missing.
[TestFixture]
public class BackupSettingsValidatorTests
{
    private static ValidateOptionsResult Validate(BackupSettings settings) =>
        new BackupSettingsValidator().Validate(null, settings);

    [Test]
    public void Defaults_AreValid()
    {
        var defaults = new BackupSettings();

        Assert.That(Validate(defaults).Succeeded, Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(defaults.DumpBeforeMigrations, Is.Null, "unset = the default of the environment");
            Assert.That(defaults.RetainBeforeMigrations, Is.EqualTo(5));
            Assert.That(defaults.PgDumpPath, Is.EqualTo("pg_dump"));
            Assert.That(defaults.PgRestorePath, Is.EqualTo("pg_restore"));
            Assert.That(defaults.DownloadEnabled, Is.True);
        });
    }

    [TestCase(1)]
    [TestCase(5)]
    [TestCase(50)]
    public void ARetentionFromOneToFifty_IsValid(int retain) =>
        Assert.That(Validate(new BackupSettings { RetainBeforeMigrations = retain }).Succeeded, Is.True);

    [TestCase(0)]
    [TestCase(-1)]
    [TestCase(51)]
    [TestCase(int.MaxValue)]
    public void ARetentionOutOfRange_Fails_NamingTheKeyAndNotTheValue(int retain)
    {
        var result = Validate(new BackupSettings { RetainBeforeMigrations = retain });

        Assert.That(result.Failed, Is.True);
        Assert.That(result.Failures!.Single(), Does.StartWith("Backups:RetainBeforeMigrations musí být od 1 do 50")
            .And.Contain("Backups__RetainBeforeMigrations")
            .And.Not.Contain($" {retain}"));
    }

    [TestCase(nameof(BackupSettings.PgDumpPath), "")]
    [TestCase(nameof(BackupSettings.PgDumpPath), "   ")]
    [TestCase(nameof(BackupSettings.PgRestorePath), "")]
    [TestCase(nameof(BackupSettings.PgRestorePath), "\t")]
    public void ABlankTool_Fails_NamingOnlyThatKey(string key, string value)
    {
        var settings = new BackupSettings();
        typeof(BackupSettings).GetProperty(key)!.SetValue(settings, value);

        var result = Validate(settings);

        Assert.That(result.Failed, Is.True);
        Assert.That(result.Failures!.Single(), Does.StartWith($"Backups:{key} nesmí být prázdný").And.Contain($"Backups__{key}"));
    }

    [Test]
    public void EveryWrongKey_IsNamed() =>
        Assert.That(Validate(new BackupSettings { RetainBeforeMigrations = 0, PgDumpPath = "", PgRestorePath = "" }).Failures!.Count(), Is.EqualTo(3));

    [Test]
    public void AToolWithAPath_IsValid() =>
        Assert.That(Validate(new BackupSettings { PgDumpPath = "/usr/lib/postgresql/17/bin/pg_dump", PgRestorePath = "/usr/lib/postgresql/17/bin/pg_restore" }).Succeeded,
            Is.True);

    // Unset: on in every environment that is not local (Production, Staging, any stage), off in Development, E2E and IntegrationTests.
    [TestCase("Production", true)]
    [TestCase("Staging", true)]
    [TestCase("Demo", true)]
    [TestCase("Development", false)]
    [TestCase("E2E", false)]
    [TestCase("IntegrationTests", false)]
    public void UnsetDumpBeforeMigrations_FollowsTheEnvironment(string environment, bool dumps) =>
        Assert.That(new BackupSettings().DumpsBeforeMigrations(environment), Is.EqualTo(dumps));

    // A set value wins in every environment: the operator turns the dump off knowingly, a test turns it on.
    [TestCase("Production", false)]
    [TestCase("Development", true)]
    [TestCase("IntegrationTests", true)]
    public void ASetDumpBeforeMigrations_Wins(string environment, bool value) =>
        Assert.That(new BackupSettings { DumpBeforeMigrations = value }.DumpsBeforeMigrations(environment), Is.EqualTo(value));
}
