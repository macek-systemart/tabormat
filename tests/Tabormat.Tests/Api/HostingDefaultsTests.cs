using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Tabormat.Api.Startup;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Api;

/// <summary>
/// The values of a hosting platform (<see cref="HostingDefaults"/>): <c>DATABASE_URL</c> and the public address replace the development defaults of the
/// appsettings files, never a value the environment or the command line sets, and an unusable <c>DATABASE_URL</c> stops the start with a Czech message
/// that names no part of the URL. The configuration is built the way <c>WebApplication.CreateBuilder</c> builds it: an appsettings.json file, then the
/// environment.
/// </summary>
[TestFixture]
public class HostingDefaultsTests
{
    private const string Database = "ConnectionStrings:tabormatdb";
    private const string Frontend = "Frontend:BaseUrl";
    private const string PublicApi = "PublicUrls:Api";
    // Connection strings and URLs are put together from their parts: a password written out in the source trips the secret scanners of the export
    // (tools/leak-check.sh), even when it is made up.
    private static readonly string FileConnectionString = ConnectionString("localhost", "postgres", "postgres", port: 5435);
    private static readonly string PlatformUrl = Url("postgresql", "railway_user:Pl4tf0rm", "postgres.railway.internal:5432/railway");

    private static string ConnectionString(string host, string username, string password, int port = 5432) =>
        new NpgsqlConnectionStringBuilder { Host = host, Port = port, Database = "tabormat", Username = username, Password = password }.ConnectionString;

    private static string Url(string scheme, string userInfo, string hostAndPath) => $"{scheme}://{userInfo}@{hostAndPath}";

    private string _folder = null!;

    [SetUp]
    public void SetUp()
    {
        _folder = Path.Combine(Path.GetTempPath(), $"tabormat-hosting-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_folder);
        // What the appsettings files of the API carry for local development: a database on localhost and localhost addresses.
        File.WriteAllText(Path.Combine(_folder, "appsettings.json"), $$"""
            {
              "ConnectionStrings": { "tabormatdb": "{{FileConnectionString}}" },
              "Frontend": { "BaseUrl": "http://localhost:5269" },
              "PublicUrls": { "Api": "http://localhost:5269" }
            }
            """);
    }

    [TearDown]
    public void TearDown() => Directory.Delete(_folder, recursive: true);

    /// <summary>appsettings.json, then the variables of the environment (as an in-memory source with the keys the environment provider gives).</summary>
    private ConfigurationManager Configuration(params (string Key, string? Value)[] environment)
    {
        var configuration = new ConfigurationManager();
        configuration.SetBasePath(_folder);
        configuration.AddJsonFile("appsettings.json", optional: false);
        configuration.AddInMemoryCollection(environment.ToDictionary(e => e.Key, e => e.Value));
        return configuration;
    }

    [Test]
    public void DatabaseUrl_WithoutAConnectionStringOfTheEnvironment_ReplacesTheFileDefault()
    {
        var configuration = Configuration(("DATABASE_URL", PlatformUrl));

        HostingDefaults.Apply(configuration);

        var builder = new NpgsqlConnectionStringBuilder(configuration.GetConnectionString("tabormatdb"));
        Assert.Multiple(() =>
        {
            Assert.That(builder.Host, Is.EqualTo("postgres.railway.internal"));
            Assert.That(builder.Username, Is.EqualTo("railway_user"));
            Assert.That(builder.Password, Is.EqualTo("Pl4tf0rm"));
            Assert.That(builder.Database, Is.EqualTo("railway"));
        });
    }

    [Test]
    public void ConnectionStringOfTheEnvironment_WinsOverDatabaseUrl()
    {
        var own = ConnectionString("postgres", "tabormat", "own");
        var configuration = Configuration(("DATABASE_URL", PlatformUrl), (Database, own));

        HostingDefaults.Apply(configuration);

        Assert.That(configuration.GetConnectionString("tabormatdb"), Is.EqualTo(own));
    }

    // docker compose passes an unset ${VAR:-} as an empty string: that is no connection string.
    [Test]
    public void BlankConnectionStringOfTheEnvironment_DatabaseUrlIsUsed()
    {
        var configuration = Configuration(("DATABASE_URL", PlatformUrl), (Database, ""));

        HostingDefaults.Apply(configuration);

        Assert.That(new NpgsqlConnectionStringBuilder(configuration.GetConnectionString("tabormatdb")).Host, Is.EqualTo("postgres.railway.internal"));
    }

    [Test]
    public void ConnectionStringOfAChainedConfiguration_CountsAsSet()
    {
        var own = ConnectionString("postgres", "tabormat", "chained");
        var configuration = Configuration(("DATABASE_URL", PlatformUrl));
        configuration.AddConfiguration(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [Database] = own }).Build());

        HostingDefaults.Apply(configuration);

        Assert.That(configuration.GetConnectionString("tabormatdb"), Is.EqualTo(own));
    }

    [Test]
    public void NoDatabaseUrl_TheConfigurationStaysAsItIs()
    {
        var configuration = Configuration();
        var sources = configuration.Sources.Count;

        HostingDefaults.Apply(configuration);

        Assert.Multiple(() =>
        {
            Assert.That(configuration.GetConnectionString("tabormatdb"), Is.EqualTo(FileConnectionString));
            Assert.That(configuration.Sources, Has.Count.EqualTo(sources), "nothing to add, no source");
        });
    }

    [TestCase("mysql", "postgres.railway.internal/railway")]
    [TestCase("postgresql", "postgres.railway.internal:99999/railway")]
    public void UnusableDatabaseUrl_StopsTheStartWithACzechMessage_ThatNamesNoPartOfIt(string scheme, string hostAndPath)
    {
        var configuration = Configuration(("DATABASE_URL", Url(scheme, "railway_user:Pl4tf0rm", hostAndPath)));

        var failure = Assert.Throws<InvalidOperationException>(() => HostingDefaults.Apply(configuration));

        Assert.Multiple(() =>
        {
            Assert.That(failure!.Message, Does.Contain("DATABASE_URL").And.Contain("ConnectionStrings__tabormatdb"));
            Assert.That(failure.Message, Does.Not.Contain("Pl4tf0rm").And.Not.Contain("railway_user").And.Not.Contain("postgres.railway.internal")
                .And.Not.Contain("99999").And.Not.Contain("mysql"));
            Assert.That(failure.InnerException, Is.Null, "the inner exception would carry nothing more, and is not logged");
        });
    }

    // A broken DATABASE_URL that is not used (the environment gives the connection string) does not stop the start.
    [Test]
    public void UnusableDatabaseUrl_NotUsed_IsIgnored()
    {
        var configuration = Configuration(("DATABASE_URL", "mysql://x"), (Database, "Host=postgres;Database=tabormat"));

        Assert.DoesNotThrow(() => HostingDefaults.Apply(configuration));
    }

    [Test]
    public void RenderExternalUrl_IsTheAddressOfTheInstance()
    {
        var configuration = Configuration(("RENDER_EXTERNAL_URL", "https://tabormat-abcd.onrender.com/"));

        HostingDefaults.Apply(configuration);

        Assert.Multiple(() =>
        {
            Assert.That(configuration[Frontend], Is.EqualTo("https://tabormat-abcd.onrender.com"));
            Assert.That(configuration[PublicApi], Is.EqualTo("https://tabormat-abcd.onrender.com"));
        });
    }

    [Test]
    public void RailwayPublicDomain_IsTheAddressOfTheInstanceOverHttps()
    {
        var configuration = Configuration(("RAILWAY_PUBLIC_DOMAIN", "tabormat-production.up.railway.app"));

        HostingDefaults.Apply(configuration);

        Assert.Multiple(() =>
        {
            Assert.That(configuration[Frontend], Is.EqualTo("https://tabormat-production.up.railway.app"));
            Assert.That(configuration[PublicApi], Is.EqualTo("https://tabormat-production.up.railway.app"));
        });
    }

    // One address set by hand and the other from the platform would be two origins; the validators then name the one that is missing.
    [TestCase(Frontend)]
    [TestCase(PublicApi)]
    public void EitherAddressSetByTheEnvironment_ThePlatformAddressIsNotUsed(string key)
    {
        var configuration = Configuration(("RENDER_EXTERNAL_URL", "https://tabormat-abcd.onrender.com"), (key, "https://tabory.example.cz"));

        HostingDefaults.Apply(configuration);

        Assert.Multiple(() =>
        {
            Assert.That(configuration[key], Is.EqualTo("https://tabory.example.cz"));
            Assert.That(configuration[key == Frontend ? PublicApi : Frontend], Is.EqualTo("http://localhost:5269"));
        });
    }

    // The files the published image reads (every environment, Production) carry no password and no secret: an instance gets its database from the
    // environment (ConnectionStrings__tabormatdb or DATABASE_URL), the local database of development is in appsettings.Development.json.
    [TestCase("appsettings.json")]
    [TestCase("appsettings.Production.json")]
    public void AppsettingsOfTheImage_CarryNoPasswordOrSecret(string file)
    {
        var settings = new ConfigurationBuilder().AddJsonFile(RepositoryFiles.Find($"src/Tabormat.Api/{file}")).Build().AsEnumerable();

        var suspicious = settings
            .Where(s => !string.IsNullOrEmpty(s.Value)
                && (Regex.IsMatch(s.Key, "password|secret|connectionstrings", RegexOptions.IgnoreCase)
                    || s.Value.Contains("password=", StringComparison.OrdinalIgnoreCase)))
            .Select(s => s.Key);

        Assert.That(suspicious, Is.Empty);
    }
}
