using System.Net;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Api.IntegrationTests.Infrastructure;

namespace Tabormat.Api.IntegrationTests;

// The keys of ASP.NET Core DataProtection outside the local environments are in <DataPath>/keys/dataprotection (the volume /data of the image), so what
// they protect outlives a new container: update.sh recreates it at every update. The real Production host.
public class DataProtectionKeysTests
{
    private const string Purpose = "Tabormat.IntegrationTests.DataProtectionKeys";

    private static Dictionary<string, string?> Production(string? dataPath = null)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Frontend:BaseUrl"] = "https://app.tabormat.test",
            ["PublicUrls:Api"] = "https://api.tabormat.test",
        };
        if (dataPath is not null)
        {
            settings["Instance:DataPath"] = dataPath;
        }

        return settings;
    }

    private static string KeysFolder(string dataPath) => Path.Combine(dataPath, "keys", "dataprotection");

    private static IDataProtector Protector(TabormatApiFactory factory) =>
        factory.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector(Purpose);

    // The restart is a new host over the same data folder; a host over another data folder is the control: the keys are those of the data folder, not
    // of the profile of the user (~/.aspnet/DataProtection-Keys, which every host of this machine shares).
    [Test]
    public void Production_WhatAHostProtected_TheNextHostOverTheSameDataFolderReads()
    {
        using var first = new TabormatApiFactory(Production(), environment: "Production");
        var payload = Protector(first).Protect("obsah tokenu");

        using var restarted = new TabormatApiFactory(Production(first.DataPath), environment: "Production");
        using var other = new TabormatApiFactory(Production(), environment: "Production");

        Assert.Multiple(() =>
        {
            Assert.That(Directory.EnumerateFiles(KeysFolder(first.DataPath), "key-*.xml"), Is.Not.Empty);
            Assert.That(Protector(restarted).Unprotect(payload), Is.EqualTo("obsah tokenu"));
            Assert.Throws<CryptographicException>(() => Protector(other).Unprotect(payload));
        });
    }

    [Test]
    [UnsupportedOSPlatform("windows")]
    public void Production_TheFolderOfTheKeys_IsOpenToItsOwnerOnly()
    {
        Assume.That(OperatingSystem.IsWindows(), Is.False);
        using var factory = new TabormatApiFactory(Production(), environment: "Production");
        factory.CreateClient();

        const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        Assert.Multiple(() =>
        {
            Assert.That(File.GetUnixFileMode(Path.Combine(factory.DataPath, "keys")), Is.EqualTo(OwnerOnly));
            Assert.That(File.GetUnixFileMode(KeysFolder(factory.DataPath)), Is.EqualTo(OwnerOnly));
        });
    }

    // Nothing of Tabormat keeps anything lasting under these keys, so a data folder they cannot be written to does not stop an instance that has the rest
    // of its keys from its environment: the keys stay where ASP.NET Core keeps them by default.
    [Test]
    public async Task Production_ADataFolderTheKeysCannotBeWrittenTo_DoesNotStopTheStart()
    {
        var file = Path.GetTempFileName();
        try
        {
            var settings = Production(Path.Combine(file, "data"));
            settings["JwtSettings:SecretKey"] = "vlastni-tajny-klic-z-prostredi-0123456789abcdef";
            settings["MailSecrets:Key"] = TabormatApiFactory.MailSecretsKey;
            using var factory = new TabormatApiFactory(settings, environment: "Production");

            var response = await factory.CreateClient().GetAsync("/api/system/version");

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(Protector(factory).Unprotect(Protector(factory).Protect("obsah")), Is.EqualTo("obsah"));
        }
        finally
        {
            File.Delete(file);
        }
    }
}
