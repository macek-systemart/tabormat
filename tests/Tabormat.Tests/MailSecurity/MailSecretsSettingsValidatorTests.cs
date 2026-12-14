namespace Tabormat.Tests.MailSecurity;

/// <summary>
/// Fail-fast check of <c>MailSecrets</c> at start (D-095): the key is optional (an existing deployment without it starts, the feature
/// stays off), but a key that is present must be valid. Once for each copy of the validator.
/// </summary>
[TestFixtureSource(nameof(Adapters))]
public class MailSecretsSettingsValidatorTests(ISecretProtectorAdapter adapter)
{
    public static IEnumerable<ISecretProtectorAdapter> Adapters() => SecretProtectorTests.Adapters();

    private static readonly string KeyA = SecretProtectorTests.KeyOf(1);
    private static readonly string KeyB = SecretProtectorTests.KeyOf(2);

    [Test]
    public void NoKey_IsValid_BecauseTheFeatureIsOptional()
    {
        Assert.That(adapter.Validate(string.Empty), Is.Null);
    }

    // `MailSecrets__Key: ${MAIL_SECRETS_KEY:-}` gives an empty string and `MailSecrets__PreviousKeys__0: ${…:-}` a one-element array.
    [Test]
    public void BlankKeyAndBlankPreviousEntries_AreValid()
    {
        Assert.That(adapter.Validate("  ", string.Empty, " "), Is.Null);
    }

    [Test]
    public void AValidKey_IsValid()
    {
        Assert.That(adapter.Validate(KeyA), Is.Null);
    }

    [Test]
    public void ACurrentKeyWithPreviousKeys_IsValid()
    {
        Assert.That(adapter.Validate(KeyB, KeyA), Is.Null);
    }

    // The key of deploy/e2e/compose.yml is committed to the repository, so it is public: a deployed instance built from a copy of that
    // compose must not start with it (the same rule as for the JWT key of that compose). The compose test checks that this is its key.
    private const string E2eKey = "ZTJlLW9ubHktbWFpbC1zZWNyZXRzLWtleS0zMmJ5ISE=";

    [Test]
    public void TheCommittedE2eKey_IsValidOnlyInTheE2eEnvironment()
    {
        Assert.Multiple(() =>
        {
            Assert.That(adapter.ValidateIn("E2E", E2eKey), Is.Null, "E2E");
            foreach (var environment in new[] { "Production", "Staging", "Development", "IntegrationTests", "Beta" })
            {
                var failures = adapter.ValidateIn(environment, E2eKey);

                Assert.That(failures, Is.Not.Null.And.Count.EqualTo(1), environment);
                Assert.That(failures![0], Does.Contain("MailSecrets__Key").And.Contain("E2E").And.Not.Contain(E2eKey), environment);
            }
        });
    }

    // The key of appsettings.Development.json is public as well and runs only on a developer's machine.
    private const string DevelopmentKey = "ZGV2LW9ubHktbWFpbC1zZWNyZXRzLWtleS0zMmJ5dGU=";

    [Test]
    public void TheCommittedDevelopmentKey_IsValidOnlyInTheDevelopmentEnvironment()
    {
        Assert.Multiple(() =>
        {
            Assert.That(adapter.ValidateIn("Development", DevelopmentKey), Is.Null, "Development");
            foreach (var environment in new[] { "Production", "Staging", "E2E", "IntegrationTests", "Beta" })
            {
                var failures = adapter.ValidateIn(environment, DevelopmentKey);

                Assert.That(failures, Is.Not.Null.And.Count.EqualTo(1), environment);
                Assert.That(failures![0], Does.Contain("MailSecrets__Key").And.Contain("Development").And.Not.Contain(DevelopmentKey), environment);
            }
        });
    }

    [TestCase("src/Tabormat.Api/appsettings.Development.json")]
    public void TheDevelopmentSettings_CarryTheKnownDevelopmentKey(string path)
    {
        var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(TestDoubles.RepositoryFiles.Find(path)));

        Assert.That(json.RootElement.GetProperty("MailSecrets").GetProperty("Key").GetString(), Is.EqualTo(DevelopmentKey));
    }

    [Test]
    public void TheCommittedE2eKeyAsAPreviousKey_IsValidOnlyInTheE2eEnvironment()
    {
        var failures = adapter.ValidateIn("Staging", KeyA, E2eKey);

        Assert.Multiple(() =>
        {
            Assert.That(adapter.ValidateIn("E2E", KeyA, E2eKey), Is.Null);
            Assert.That(failures, Is.Not.Null.And.Count.EqualTo(1));
            Assert.That(failures![0], Does.Contain("MailSecrets__PreviousKeys__0"));
        });
    }

    [TestCase("not base64!")]
    [TestCase("AAAA")]
    [TestCase("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    public void ACurrentKeyThatIsNotThirtyTwoBytesOfBase64_Fails_WithoutTheKeyInTheMessage(string key)
    {
        var failures = adapter.Validate(key);

        Assert.That(failures, Is.Not.Null.And.Count.EqualTo(1));
        Assert.That(failures![0], Does.Contain("MailSecrets__Key").And.Contain("openssl rand -base64 32"));
        Assert.That(failures[0], Does.Not.Contain(key));
    }

    [Test]
    public void APreviousKeyThatIsInvalid_Fails_AndNamesItsIndex()
    {
        var failures = adapter.Validate(KeyA, string.Empty, "AAAA");

        Assert.That(failures, Is.Not.Null.And.Count.EqualTo(1));
        Assert.That(failures![0], Does.Contain("MailSecrets__PreviousKeys__0"));
    }

    [Test]
    public void PreviousKeysWithoutACurrentKey_Fail()
    {
        var failures = adapter.Validate(string.Empty, KeyA);

        Assert.That(failures, Is.Not.Null.And.Count.EqualTo(1));
        Assert.That(failures![0], Does.Contain("PreviousKeys").And.Contain("MailSecrets__Key"));
    }

    [Test]
    public void ThePreviousKeyEqualToTheCurrentOne_Fails()
    {
        Assert.That(adapter.Validate(KeyA, KeyA), Is.Not.Null);
    }

    [Test]
    public void TheSameKeyTwiceInPreviousKeys_Fails()
    {
        Assert.That(adapter.Validate(KeyB, KeyA, KeyA), Is.Not.Null);
    }
}
