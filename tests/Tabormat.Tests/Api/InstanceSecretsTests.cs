using System.Text;
using System.Runtime.Versioning;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Options;
using Tabormat.Api.Startup;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Security;
using Tabormat.Application.Settings;
using Tabormat.Infrastructure.Services;
using Tabormat.Shared.Enums;

namespace Tabormat.Tests.Api;

/// <summary>
/// The keys an instance is not given (<see cref="InstanceSecrets"/>): made at the first start outside the local environments, kept in
/// <c>secrets.json</c> (0600), read again at the next start, never replacing what the environment sets, and never touching the folder when
/// there is nothing to make.
/// </summary>
[TestFixture]
public class InstanceSecretsTests
{
    private const string Jwt = "JwtSettings:SecretKey";
    private const string Mail = "MailSecrets:Key";

    private string _folder = null!;

    [SetUp]
    public void SetUp() => _folder = Path.Combine(Path.GetTempPath(), $"tabormat-secrets-{Guid.NewGuid():N}");

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private string SecretsFile => Path.Combine(_folder, InstanceSecrets.FileName);

    private ConfigurationManager Configuration(params (string Key, string? Value)[] values)
    {
        var configuration = new ConfigurationManager();
        configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Instance:DataPath"] = _folder,
            // What appsettings.json carries: a blank key, not a missing one.
            [Jwt] = "",
        }.Concat(values.Select(v => KeyValuePair.Create(v.Key, v.Value))).GroupBy(p => p.Key).ToDictionary(g => g.Key, g => g.Last().Value));
        return configuration;
    }

    private static HostingEnvironment Environment(string name) => new() { EnvironmentName = name, ContentRootPath = Path.GetTempPath() };

    [Test]
    public void Apply_InProductionWithoutKeys_MakesBothAndKeepsThemInTheFile()
    {
        var configuration = Configuration();

        InstanceSecrets.Apply(configuration, Environment("Production"));

        Assert.That(File.Exists(SecretsFile), Is.True);
        var stored = JsonDocument.Parse(File.ReadAllText(SecretsFile)).RootElement;
        Assert.Multiple(() =>
        {
            Assert.That(configuration[Jwt], Is.EqualTo(stored.GetProperty("JwtSecret").GetString()));
            Assert.That(configuration[Mail], Is.EqualTo(stored.GetProperty("MailSecretsKey").GetString()));
            Assert.That(Encoding.UTF8.GetByteCount(configuration[Jwt]!), Is.GreaterThanOrEqualTo(JwtSettingsValidator.MinimumKeyBytes));
            Assert.That(Convert.FromBase64String(configuration[Mail]!), Has.Length.EqualTo(32));
        });
    }

    [Test]
    public void Apply_MadeKeys_AreAcceptedByTheValidators_AndDifferEveryTime()
    {
        var first = Configuration();
        InstanceSecrets.Apply(first, Environment("Production"));
        Directory.Delete(_folder, recursive: true);
        var second = Configuration();
        InstanceSecrets.Apply(second, Environment("Production"));

        Assert.Multiple(() =>
        {
            foreach (var configuration in new[] { first, second })
            {
                Assert.That(new JwtSettingsValidator("Production").Validate(null, new JwtSettings { SecretKey = configuration[Jwt]! }).Succeeded, Is.True);
                Assert.That(new MailSecretsSettingsValidator("Production").Validate(null, new MailSecretsSettings { Key = configuration[Mail]! }).Succeeded, Is.True);
            }

            Assert.That(first[Jwt], Is.Not.EqualTo(second[Jwt]));
            Assert.That(first[Mail], Is.Not.EqualTo(second[Mail]));
        });
    }

    [Test]
    [UnsupportedOSPlatform("windows")]
    public void Apply_TheFile_IsReadableByItsOwnerOnly()
    {
        Assume.That(OperatingSystem.IsWindows(), Is.False, "file modes are a Unix matter");

        InstanceSecrets.Apply(Configuration(), Environment("Production"));

        Assert.That(File.GetUnixFileMode(SecretsFile), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite));
        Assert.That(File.Exists(SecretsFile + ".tmp"), Is.False, "the temporary file is gone");
    }

    [Test]
    public void Apply_AtTheNextStart_ReadsTheSameKeysFromTheFile()
    {
        var first = Configuration();
        InstanceSecrets.Apply(first, Environment("Production"));
        var written = File.ReadAllText(SecretsFile);

        var second = Configuration();
        InstanceSecrets.Apply(second, Environment("Production"));

        Assert.Multiple(() =>
        {
            Assert.That(second[Jwt], Is.EqualTo(first[Jwt]));
            Assert.That(second[Mail], Is.EqualTo(first[Mail]));
            Assert.That(File.ReadAllText(SecretsFile), Is.EqualTo(written), "nothing is rewritten");
        });
    }

    [Test]
    public void Apply_WhatTheEnvironmentSets_WinsAndIsNeverWrittenToTheFile()
    {
        var configuration = Configuration((Jwt, "vlastni-tajny-klic-z-prostredi-0123456789abcdef"));

        InstanceSecrets.Apply(configuration, Environment("Production"));

        var stored = JsonDocument.Parse(File.ReadAllText(SecretsFile)).RootElement;
        Assert.Multiple(() =>
        {
            Assert.That(configuration[Jwt], Is.EqualTo("vlastni-tajny-klic-z-prostredi-0123456789abcdef"));
            Assert.That(configuration[Mail], Is.Not.Empty, "the missing one is made");
            Assert.That(stored.TryGetProperty("JwtSecret", out _), Is.False, "the key of the environment is not copied into the file");
        });
    }

    [Test]
    public void Apply_AKeyThatIsInTheFileAndNowComesFromTheEnvironment_TakesTheEnvironmentOnesAndLeavesTheFile()
    {
        InstanceSecrets.Apply(Configuration(), Environment("Production"));
        var written = File.ReadAllText(SecretsFile);

        var configuration = Configuration((Jwt, "vlastni-tajny-klic-z-prostredi-0123456789abcdef"), (Mail, "ZTJlLW9ubHktbWFpbC1zZWNyZXRzLWtleS0zMmJ5ISE="));
        InstanceSecrets.Apply(configuration, Environment("Production"));

        Assert.Multiple(() =>
        {
            Assert.That(configuration[Jwt], Is.EqualTo("vlastni-tajny-klic-z-prostredi-0123456789abcdef"));
            Assert.That(configuration[Mail], Is.EqualTo("ZTJlLW9ubHktbWFpbC1zZWNyZXRzLWtleS0zMmJ5ISE="));
            Assert.That(File.ReadAllText(SecretsFile), Is.EqualTo(written));
        });
    }

    [Test]
    public void Apply_WithBothKeysSet_DoesNotTouchTheFolder()
    {
        var configuration = Configuration((Jwt, "vlastni-tajny-klic-z-prostredi-0123456789abcdef"), (Mail, "ZTJlLW9ubHktbWFpbC1zZWNyZXRzLWtleS0zMmJ5ISE="));

        InstanceSecrets.Apply(configuration, Environment("Production"));

        Assert.That(Directory.Exists(_folder), Is.False);
    }

    [TestCase("Development")]
    [TestCase("E2E")]
    [TestCase("IntegrationTests")]
    public void Apply_InALocalEnvironment_MakesNothing(string environment)
    {
        var configuration = Configuration((Mail, ""));

        InstanceSecrets.Apply(configuration, Environment(environment));

        Assert.Multiple(() =>
        {
            Assert.That(configuration[Jwt], Is.Empty, "a blank key stays a configuration error there");
            Assert.That(configuration[Mail], Is.Empty, "and a blank mail key keeps the feature off");
            Assert.That(Directory.Exists(_folder), Is.False);
        });
    }

    [Test]
    public void Apply_AFileThatCannotBeRead_StopsTheStartAndStaysAsItIs()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(SecretsFile, "{ this is not json");

        var failure = Assert.Throws<InvalidOperationException>(() => InstanceSecrets.Apply(Configuration(), Environment("Production")));

        Assert.Multiple(() =>
        {
            Assert.That(failure!.Message, Does.Contain(SecretsFile).And.Contain("JWT_SECRET"));
            Assert.That(File.ReadAllText(SecretsFile), Is.EqualTo("{ this is not json"), "new keys would invalidate what the old ones protect");
        });
    }

    [Test]
    public void Apply_AFolderThatCannotBeWritten_StopsTheStart()
    {
        // The data path is an existing file: nothing can be created in it.
        File.WriteAllText(_folder, "not a folder");
        try
        {
            var failure = Assert.Throws<InvalidOperationException>(() => InstanceSecrets.Apply(Configuration(), Environment("Production")));

            Assert.That(failure!.Message, Does.Contain("Instance__DataPath").And.Contain("MAIL_SECRETS_KEY"));
        }
        finally
        {
            File.Delete(_folder);
        }
    }

    [Test]
    public void Apply_ARelativeDataPath_IsTakenFromTheContentRoot()
    {
        var contentRoot = Path.Combine(Path.GetTempPath(), $"tabormat-root-{Guid.NewGuid():N}");
        Directory.CreateDirectory(contentRoot);
        try
        {
            var configuration = Configuration(("Instance:DataPath", "data"));

            InstanceSecrets.Apply(configuration, new HostingEnvironment { EnvironmentName = "Production", ContentRootPath = contentRoot });

            Assert.That(File.Exists(Path.Combine(contentRoot, "data", InstanceSecrets.FileName)), Is.True);
        }
        finally
        {
            Directory.Delete(contentRoot, recursive: true);
        }
    }

    // The manifest of a backup says where the keys came from: from the file only when both are the file's.
    [Test]
    public void Apply_SaysWhereTheKeysComeFrom()
    {
        var made = InstanceSecrets.Apply(Configuration(), Environment("Production"));
        var oneFromTheEnvironment = InstanceSecrets.Apply(Configuration((Jwt, "vlastni-tajny-klic-z-prostredi-0123456789abcdef")), Environment("Production"));
        var bothFromTheEnvironment = InstanceSecrets.Apply(
            Configuration((Jwt, "vlastni-tajny-klic-z-prostredi-0123456789abcdef"), (Mail, "ZTJlLW9ubHktbWFpbC1zZWNyZXRzLWtleS0zMmJ5ISE=")), Environment("Production"));
        var local = InstanceSecrets.Apply(Configuration(), Environment("Development"));

        Assert.Multiple(() =>
        {
            Assert.That(made, Is.EqualTo(InstanceSecretsSource.File));
            Assert.That(oneFromTheEnvironment, Is.EqualTo(InstanceSecretsSource.Environment));
            Assert.That(bothFromTheEnvironment, Is.EqualTo(InstanceSecretsSource.Environment));
            Assert.That(local, Is.EqualTo(InstanceSecretsSource.Environment));
        });
    }

    // A restore writes the keys of the backup to secrets.json (InstanceSecretsFile); the next start of the instance must take exactly those.
    [Test]
    public void Apply_TakesTheKeysARestoreWrote()
    {
        const string restoredJwt = "obnoveny-jwt-klic-ze-zalohy-0123456789abcdef0123";
        const string restoredMail = "b2Jub3Zlbnkta2xpYy1wb3N0eS16ZS16YWxvaHktMzI=";
        Directory.CreateDirectory(_folder);
        InstanceSecretsFile.Write(SecretsFile, new StoredSecrets { JwtSecret = restoredJwt, MailSecretsKey = restoredMail });
        var configuration = Configuration();

        var source = InstanceSecrets.Apply(configuration, Environment("Production"));

        Assert.Multiple(() =>
        {
            Assert.That(source, Is.EqualTo(InstanceSecretsSource.File));
            Assert.That(configuration[Jwt], Is.EqualTo(restoredJwt));
            Assert.That(configuration[Mail], Is.EqualTo(restoredMail));
        });
    }

    [Test]
    public void TheEffectiveKeys_AreTheOptionsOfTheHost_ABlankOneIsNone()
    {
        var services = new ServiceCollection();
        services.AddSingleton(Options.Create(new JwtSettings { SecretKey = "ucinny-jwt-klic" }));
        services.AddSingleton(Options.Create(new MailSecretsSettings { Key = " " }));
        services.AddInstanceSecrets(InstanceSecretsSource.File);
        using var provider = services.BuildServiceProvider();

        var secrets = provider.GetRequiredService<IInstanceSecrets>();

        Assert.Multiple(() =>
        {
            Assert.That(secrets.Source, Is.EqualTo(InstanceSecretsSource.File));
            Assert.That(secrets.JwtSecret, Is.EqualTo("ucinny-jwt-klic"));
            Assert.That(secrets.MailSecretsKey, Is.Null);
        });
    }
}
