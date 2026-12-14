using System.Text.RegularExpressions;
using Tabormat.Application.Settings;
using Tabormat.Infrastructure;
using Tabormat.Infrastructure.Services;
using Tabormat.Tests.TestDoubles;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Options;

namespace Tabormat.Tests.Infrastructure;

// Regrese (security#11): veřejný JWT klíč z appsettings.json se bez kontroly použil v jakémkoli prostředí.
[TestFixture]
public class JwtSettingsValidatorTests
{
    private const string OwnKey = "vlastni-tajny-klic-pro-unit-test-0123456789abcdef";
    private const string OldPublicKey = "Tabormat-Super-Secret-Key-For-JWT-Token-Generation-2024-Must-Be-At-Least-32-Chars";
    private const string DevelopmentKey = "development-only-jwt-signing-key-never-use-outside-local-development-0123456789";
    private const string E2eKey = "e2e-only-jwt-secret-key-not-used-anywhere-else-0123456789";

    [TestCase("", false)]
    [TestCase("   ", false)]
    [TestCase("kratky-klic", false)]
    [TestCase("0123456789012345678901234567890", false)] // 31 bajtů
    [TestCase("01234567890123456789012345678901", true)] // 32 bajtů
    [TestCase(OwnKey, true)]
    [TestCase(OldPublicKey, false)]
    [TestCase(DevelopmentKey, false)]
    [TestCase(E2eKey, false)]
    public void Validate_InProduction(string key, bool expectedValid)
    {
        var result = Validate("Production", key);

        Assert.That(result.Succeeded, Is.EqualTo(expectedValid), result.FailureMessage);
    }

    [TestCase("", false)]
    [TestCase("kratky-klic", false)]
    [TestCase(OwnKey, true)]
    [TestCase(OldPublicKey, true)]
    [TestCase(DevelopmentKey, true)]
    [TestCase(E2eKey, false)]
    public void Validate_InDevelopment_AllowsOnlyDevelopmentRepositoryKeys(string key, bool expectedValid)
    {
        var result = Validate("Development", key);

        Assert.That(result.Succeeded, Is.EqualTo(expectedValid), result.FailureMessage);
    }

    [TestCase(OwnKey, true)]
    [TestCase(E2eKey, true)]
    [TestCase(OldPublicKey, false)]
    [TestCase(DevelopmentKey, false)]
    public void Validate_InE2e_AllowsOnlyE2eRepositoryKey(string key, bool expectedValid)
    {
        var result = Validate("E2E", key);

        Assert.That(result.Succeeded, Is.EqualTo(expectedValid), result.FailureMessage);
    }

    // Klíče se čtou ze skutečných konfiguračních souborů v repu, ne z kopie v testu: kdo klíč v souboru změní
    // a nepřidá ho do JwtSettingsValidator.PublicKeys, toho test zastaví (jinak by nový veřejný klíč prošel v produkci).
    // appsettings.json klíč nemá vůbec (AppsettingsJson_DoesNotContainJwtSigningKey) a prázdný klíč se odmítá vždy.
    [Test]
    public void AppsettingsDevelopmentJwtKey_IsRejectedOutsideDevelopment()
    {
        var configuration = new ConfigurationBuilder()
            .AddJsonFile(RepositoryFiles.Find("src/Tabormat.Api/appsettings.Development.json"))
            .Build();
        var key = configuration["JwtSettings:SecretKey"] ?? string.Empty;

        Assert.Multiple(() =>
        {
            foreach (var environment in new[] { "Production", "Staging", "E2E", "IntegrationTests" })
            {
                var result = Validate(environment, key);
                Assert.That(result.Succeeded, Is.False, environment);
            }
        });
    }

    [Test]
    public void AppsettingsDevelopmentJwtKey_IsAcceptedInDevelopment()
    {
        var configuration = new ConfigurationBuilder()
            .AddJsonFile(RepositoryFiles.Find("src/Tabormat.Api/appsettings.Development.json"))
            .Build();

        var result = Validate("Development", configuration["JwtSettings:SecretKey"] ?? string.Empty);

        Assert.That(result.Succeeded, Is.True, result.FailureMessage);
    }

    // Review security#11: commitnutý klíč e2e stacku (deploy/e2e/compose.yml) prošel v každém prostředí kromě
    // Development, takže kopie e2e compose pro instanci dostupnou ze sítě by měla veřejně známý podpisový klíč.
    // Regrese: kontrola četla jen první klíč souboru a klíč služby tabormat-demo v seznamu chyběl.
    [Test]
    public void E2eComposeJwtKeys_AreAcceptedOnlyInE2eEnvironment()
    {
        var compose = File.ReadAllText(RepositoryFiles.Find("deploy/e2e/compose.yml"));
        var keys = Regex.Matches(compose, @"JwtSettings__SecretKey:\s*""?(?<key>[^""\s]+)""?").Select(m => m.Groups["key"].Value).ToList();
        Assert.That(keys, Has.Count.GreaterThanOrEqualTo(2), "deploy/e2e/compose.yml nastavuje JwtSettings__SecretKey hlavní instance i dema");

        Assert.Multiple(() =>
        {
            for (var i = 0; i < keys.Count; i++)
            {
                var key = keys[i];
                var position = $"{i + 1}. klíč v compose.yml";
                Assert.That(JwtSettingsValidator.PublicKeys.TryGetValue(key, out var allowed) ? allowed : null, Is.EqualTo("E2E"), position);
                Assert.That(Validate("E2E", key).Succeeded, Is.True, $"{position}: E2E");
                foreach (var environment in new[] { "Production", "Staging", "Development", "IntegrationTests" })
                {
                    Assert.That(Validate(environment, key).Succeeded, Is.False, $"{position}: {environment}");
                }
            }
        });
    }

    [TestCase("Production", OldPublicKey, false)]
    [TestCase("Staging", DevelopmentKey, false)]
    [TestCase("Staging", E2eKey, false)]
    [TestCase("Development", DevelopmentKey, true)]
    [TestCase("E2E", E2eKey, true)]
    [TestCase("Production", OwnKey, true)]
    public void AddInfrastructure_ValidatesJwtKeyAgainstHostEnvironment(string environment, string key, bool expectedValid)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IHostEnvironment>(new HostingEnvironment { EnvironmentName = environment });
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["JwtSettings:SecretKey"] = key })
            .Build();
        services.AddInfrastructure(configuration);
        using var provider = services.BuildServiceProvider();

        Action resolve = () => _ = provider.GetRequiredService<IOptions<JwtSettings>>().Value;

        if (expectedValid)
        {
            Assert.DoesNotThrow(resolve);
        }
        else
        {
            Assert.Throws<OptionsValidationException>(resolve);
        }
    }

    [Test]
    public void AppsettingsJson_DoesNotContainJwtSigningKey()
    {
        var appsettings = RepositoryFiles.Find("src/Tabormat.Api/appsettings.json");
        var configuration = new ConfigurationBuilder().AddJsonFile(appsettings).Build();

        Assert.That(configuration["JwtSettings:SecretKey"], Is.Null.Or.Empty);
    }

    private static ValidateOptionsResult Validate(string environment, string key) =>
        new JwtSettingsValidator(environment).Validate(null, new JwtSettings { SecretKey = key });
}
