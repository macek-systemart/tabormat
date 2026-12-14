using System.Net;
using System.Runtime.Versioning;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Security;
using Tabormat.Application.Settings;

namespace Tabormat.Api.IntegrationTests;

// An instance that is not given the signing key of the JWT and the key of the mail passwords makes them at its first start and keeps them in
// <DataPath>/secrets.json (outside the local environments); what the environment sets wins. The real Production host: validators included.
public class GeneratedSecretsTests
{
    private static Dictionary<string, string?> Production(string? jwt, string? mail, string? dataPath = null)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Frontend:BaseUrl"] = "https://app.tabormat.test",
            ["PublicUrls:Api"] = "https://api.tabormat.test",
            ["JwtSettings:SecretKey"] = jwt,
            ["MailSecrets:Key"] = mail,
        };
        if (dataPath is not null)
        {
            settings["Instance:DataPath"] = dataPath;
        }

        return settings;
    }

    private static JsonElement ReadFile(string dataPath) =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(dataPath, "secrets.json"))).RootElement;

    [Test]
    public async Task Production_WithoutTheKeys_StartsMakesThemAndKeepsThemInTheFile()
    {
        using var factory = new TabormatApiFactory(Production(jwt: null, mail: null), environment: "Production");

        var response = await factory.CreateClient().GetAsync("/api/system/version");

        var jwt = factory.Services.GetRequiredService<IOptions<JwtSettings>>().Value.SecretKey;
        var mail = factory.Services.GetRequiredService<IOptions<MailSecretsSettings>>().Value.Key;
        var stored = ReadFile(factory.DataPath);
        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(jwt, Is.Not.Empty);
            Assert.That(mail, Is.Not.Empty);
            Assert.That(stored.GetProperty("JwtSecret").GetString(), Is.EqualTo(jwt));
            Assert.That(stored.GetProperty("MailSecretsKey").GetString(), Is.EqualTo(mail));
            Assert.That(factory.Services.GetRequiredService<ISecretProtector>().IsConfigured, Is.True, "the made mail key turns the own SMTP on");
        });
    }

    [Test]
    [UnsupportedOSPlatform("windows")]
    public void Production_TheFile_IsReadableByItsOwnerOnly()
    {
        Assume.That(OperatingSystem.IsWindows(), Is.False);
        using var factory = new TabormatApiFactory(Production(jwt: null, mail: null), environment: "Production");
        factory.CreateClient();

        Assert.That(File.GetUnixFileMode(Path.Combine(factory.DataPath, "secrets.json")), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite));
    }

    // The next start reads the keys again: the password the first start encrypted still reads, and a token it signed still verifies.
    [Test]
    public async Task Production_AtTheNextStart_ReadsTheSameKeys()
    {
        using var first = new TabormatApiFactory(Production(jwt: null, mail: null), environment: "Production");
        first.CreateClient();
        var cipher = first.Services.GetRequiredService<ISecretProtector>().Encrypt("heslo-ke-schrance");
        var jwt = first.Services.GetRequiredService<IOptions<JwtSettings>>().Value.SecretKey;

        using var second = new TabormatApiFactory(Production(jwt: null, mail: null, dataPath: first.DataPath), environment: "Production");
        var response = await second.CreateClient().GetAsync("/api/system/version");

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(second.Services.GetRequiredService<IOptions<JwtSettings>>().Value.SecretKey, Is.EqualTo(jwt));
            Assert.That(second.Services.GetRequiredService<ISecretProtector>().Decrypt(cipher), Is.EqualTo("heslo-ke-schrance"));
        });
    }

    // The data folder still gets the keys of DataProtection (DataProtectionKeysTests), which every start outside the local environments keeps there.
    [Test]
    public void Production_WithTheKeysFromTheEnvironment_UsesThemAndWritesNoFileOfTheirs()
    {
        const string Jwt = "vlastni-tajny-klic-z-prostredi-0123456789abcdef";
        using var factory = new TabormatApiFactory(Production(Jwt, TabormatApiFactory.MailSecretsKey), environment: "Production");
        factory.CreateClient();

        Assert.Multiple(() =>
        {
            Assert.That(factory.Services.GetRequiredService<IOptions<JwtSettings>>().Value.SecretKey, Is.EqualTo(Jwt));
            Assert.That(factory.Services.GetRequiredService<IOptions<MailSecretsSettings>>().Value.Key, Is.EqualTo(TabormatApiFactory.MailSecretsKey));
            Assert.That(Directory.EnumerateFileSystemEntries(factory.DataPath), Is.EqualTo(new[] { Path.Combine(factory.DataPath, "keys") }),
                "nothing was made but the keys of DataProtection: no secrets.json, no setup-token");
        });
    }

    [Test]
    public void Production_WithOnlyTheJwtKeyFromTheEnvironment_MakesJustTheMailKey()
    {
        const string Jwt = "vlastni-tajny-klic-z-prostredi-0123456789abcdef";
        using var factory = new TabormatApiFactory(Production(Jwt, mail: null), environment: "Production");
        factory.CreateClient();

        var stored = ReadFile(factory.DataPath);
        Assert.Multiple(() =>
        {
            Assert.That(factory.Services.GetRequiredService<IOptions<JwtSettings>>().Value.SecretKey, Is.EqualTo(Jwt));
            Assert.That(stored.TryGetProperty("JwtSecret", out _), Is.False, "the key of the environment is not copied into the file");
            Assert.That(stored.GetProperty("MailSecretsKey").GetString(), Is.EqualTo(factory.Services.GetRequiredService<IOptions<MailSecretsSettings>>().Value.Key));
        });
    }

    // The keys the repository publishes stay refused in a strict environment; a made key is not among them.
    [Test]
    public void Production_WithAPublicKeyFromTheRepository_StillFails()
    {
        using var factory = new TabormatApiFactory(
            Production("development-only-jwt-signing-key-never-use-outside-local-development-0123456789", TabormatApiFactory.MailSecretsKey),
            environment: "Production");

        var failure = Assert.Catch(() => factory.CreateClient());

        Assert.That(failure!.ToString(), Does.Contain("JwtSettings:SecretKey"));
    }

    // A local environment does not make keys: a blank one stays an error (JwtSigningKeyTests), and a blank mail key keeps the feature off.
    [Test]
    public void IntegrationTests_WithoutTheJwtKey_StillFails_AndNoFileIsMade()
    {
        using var factory = new TabormatApiFactory(new Dictionary<string, string?> { ["JwtSettings:SecretKey"] = "" });

        Assert.Catch(() => factory.CreateClient());
        Assert.That(Directory.Exists(factory.DataPath), Is.False);
    }
}
