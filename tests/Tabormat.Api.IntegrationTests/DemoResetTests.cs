using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Npgsql;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Demo;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Infrastructure.Demo;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

// The nightly reset of the demo (`dotnet Tabormat.Api.dll demo-reset`, DemoReset) over the services of a real host, the start of a demo over a
// database that is no demo, and the start of an ordinary instance over the database of a demo. Every test has a database of its own: the reset drops everything in it.
public class DemoResetTests
{
    private const string ForeignEmail = "x@example.org";

    private static async Task AddForeignUserAsync(TabormatApiFactory factory)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TabormatDbContext>();
        db.Users.Add(new User
        {
            Id = Guid.NewGuid(),
            Email = ForeignEmail,
            PasswordHash = "not-a-hash",
            Role = UserRole.Parent,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    private static async Task<bool> HasUserAsync(TabormatApiFactory factory, string email)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<TabormatDbContext>().Users.IgnoreQueryFilters().AnyAsync(u => u.Email == email);
    }

    private static List<string> FilesIn(string folder) =>
        Directory.Exists(folder) ? [.. Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)] : [];

    [Test]
    public async Task WithoutDemo_EndsWithCode2_AndChangesNothing()
    {
        await using var database = new IsolatedDatabase("demo_reset_off");
        using var ordinary = new TabormatApiFactory(new Dictionary<string, string?> { [database.Setting.Key] = database.Setting.Value });
        await AddForeignUserAsync(ordinary);

        var code = await DemoReset.RunAsync(ordinary.Services);

        Assert.That(code, Is.EqualTo(DemoReset.NotDemo));
        Assert.That(await HasUserAsync(ordinary, ForeignEmail), Is.True);
    }

    [Test]
    public async Task OverAnAccountOutsideTheDemoDomain_EndsWithCode3_AndChangesNothing()
    {
        await using var database = new IsolatedDatabase("demo_reset_foreign");
        using var demo = DemoSeederTests.DemoHost(database);
        await AddForeignUserAsync(demo);
        var before = await DemoSeederTests.CountAsync(demo);

        var code = await DemoReset.RunAsync(demo.Services);

        Assert.That(code, Is.EqualTo(DemoReset.ForeignData));
        Assert.That(await DemoSeederTests.CountAsync(demo), Is.EqualTo(before));
        Assert.That(await HasUserAsync(demo, ForeignEmail), Is.True);
    }

    [Test]
    public async Task WhenTheDatabaseDoesNotAnswer_EndsWithCode1_AndKeepsTheUploads()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"tabormat-it-demo-{Guid.NewGuid():N}");
        var upload = Path.Combine(folder, "uploads", "documents", "posudek.pdf");
        var setupToken = Path.Combine(folder, "data", "setup-token");
        Directory.CreateDirectory(Path.GetDirectoryName(upload)!);
        Directory.CreateDirectory(Path.GetDirectoryName(setupToken)!);
        await File.WriteAllTextAsync(upload, "an upload");
        await File.WriteAllTextAsync(setupToken, "a token");
        try
        {
            // What the command reads up to the database, and a database nobody listens for (port 1).
            var services = new ServiceCollection();
            services.AddLogging();
            services.Configure<DemoSettings>(o => o.Enabled = true);
            services.Configure<InstanceSettings>(o => o.DataPath = Path.Combine(folder, "data"));
            services.Configure<FileStorageSettings>(o => o.BasePath = Path.Combine(folder, "uploads"));
            services.AddSingleton<IHostEnvironment>(new HostingEnvironment { ContentRootPath = folder, EnvironmentName = "IntegrationTests" });
            services.AddDbContext<TabormatDbContext>(o => o.UseNpgsql("Host=127.0.0.1;Port=1;Database=demo;Username=demo;Timeout=5"));
            await using var provider = services.BuildServiceProvider();

            var code = await DemoReset.RunAsync(provider);

            Assert.That(code, Is.EqualTo(DemoReset.Failed));
            Assert.That(File.Exists(upload), Is.True);
            Assert.That(File.Exists(setupToken), Is.True);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Test]
    public async Task OverTablesWithoutTheMigrationsOfTabormat_EndsWithCode3_AndChangesNothing()
    {
        await using var database = new IsolatedDatabase("demo_reset_other_app");
        using var demo = DemoSeederTests.DemoHost(database);
        _ = demo.Services;
        // The database of something else: tables, and no history of the migrations of Tabormat.
        await using (var connection = new NpgsqlConnection(database.ConnectionString))
        {
            await connection.OpenAsync();
            await using var drop = new NpgsqlCommand("DROP TABLE \"__EFMigrationsHistory\"", connection);
            await drop.ExecuteNonQueryAsync();
        }

        var code = await DemoReset.RunAsync(demo.Services);

        Assert.That(code, Is.EqualTo(DemoReset.ForeignData));
        Assert.That(await DemoSeederTests.CountAsync(demo), Is.EqualTo(DemoSeederTests.Expected), "nothing was dropped");
    }

    [Test]
    public async Task OfADemo_DropsWhatVisitorsMade_AndSeedsAgain_KeepingTheKeys()
    {
        await using var database = new IsolatedDatabase("demo_reset");
        using var demo = DemoSeederTests.DemoHost(database);
        await using (var scope = demo.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TabormatDbContext>();
            var organizer = await db.Organizers.SingleAsync();
            db.Camps.Add(new Camp
            {
                Id = Guid.NewGuid(),
                OrganizerId = organizer.Id,
                Name = "Tábor návštěvníka",
                StartDate = DateTime.UtcNow.AddDays(100),
                EndDate = DateTime.UtcNow.AddDays(105),
                Capacity = 10,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        var seededFiles = FilesIn(demo.UploadsPath);
        var visitorFile = Path.Combine(demo.UploadsPath, "camp-photos", Guid.NewGuid().ToString(), "navstevnik.jpg");
        Directory.CreateDirectory(Path.GetDirectoryName(visitorFile)!);
        await File.WriteAllTextAsync(visitorFile, "a visitor's upload");
        Directory.CreateDirectory(demo.DataPath);
        var secrets = Path.Combine(demo.DataPath, "secrets.json");
        await File.WriteAllTextAsync(secrets, "{\"kept\":true}");
        var backup = Path.Combine(demo.DataPath, "backups", "pre-migration.dump");
        Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
        await File.WriteAllTextAsync(backup, "a backup");
        var setupToken = Path.Combine(demo.DataPath, "setup-token");
        await File.WriteAllTextAsync(setupToken, "an old token");

        var code = await DemoReset.RunAsync(demo.Services);

        Assert.That(code, Is.EqualTo(DemoReset.Done));
        Assert.That(await DemoSeederTests.CountAsync(demo), Is.EqualTo(DemoSeederTests.Expected), "the data of a fresh seed");
        await using (var scope = demo.Services.CreateAsyncScope())
        {
            Assert.That(await scope.ServiceProvider.GetRequiredService<TabormatDbContext>().Camps.AnyAsync(c => c.Name == "Tábor návštěvníka"), Is.False);
        }

        var files = FilesIn(demo.UploadsPath);
        Assert.Multiple(() =>
        {
            Assert.That(seededFiles, Is.Not.Empty, "the seed uploads documents");
            Assert.That(files, Has.Count.EqualTo(seededFiles.Count), "the uploads of the new seed");
            Assert.That(files, Has.None.AnyOf([.. seededFiles, visitorFile]), "nothing of the old data stays");
            Assert.That(File.ReadAllText(secrets), Is.EqualTo("{\"kept\":true}"));
            Assert.That(File.Exists(backup), Is.True);
            Assert.That(File.Exists(setupToken), Is.False);
        });
    }

    [Test]
    public async Task WhenTheUploadsHoldTheDataFolder_EndsWithCode1_BeforeDroppingAnything()
    {
        await using var database = new IsolatedDatabase("demo_reset_paths");
        var folder = Path.Combine(Path.GetTempPath(), $"tabormat-it-demo-{Guid.NewGuid():N}");
        try
        {
            using var demo = DemoSeederTests.DemoHost(database, overrides: new Dictionary<string, string?>
            {
                ["FileStorage:BasePath"] = folder,
                ["Instance:DataPath"] = Path.Combine(folder, "instance"),
            });
            var before = await DemoSeederTests.CountAsync(demo);
            var secrets = Path.Combine(folder, "instance", "secrets.json");
            Directory.CreateDirectory(Path.GetDirectoryName(secrets)!);
            await File.WriteAllTextAsync(secrets, "{}");

            var code = await DemoReset.RunAsync(demo.Services);

            Assert.That(code, Is.EqualTo(DemoReset.Failed));
            Assert.That(await DemoSeederTests.CountAsync(demo), Is.EqualTo(before));
            Assert.That(File.Exists(secrets), Is.True);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Test]
    public async Task DemoOverADatabaseWithAnAccountOutsideTheDemoDomain_DoesNotStart()
    {
        await using var database = new IsolatedDatabase("demo_start_foreign");
        using (var ordinary = new TabormatApiFactory(new Dictionary<string, string?> { [database.Setting.Key] = database.Setting.Value }))
        {
            await AddForeignUserAsync(ordinary);
        }

        using var demo = DemoSeederTests.DemoHost(database);
        var failure = Assert.Catch(() => demo.CreateClient());

        Assert.That(failure!.ToString(), Does.Contain(DemoStartup.ForeignDataError));
    }

    [Test]
    public async Task AnOrdinaryHostOverTheDatabaseOfADemo_DoesNotStart()
    {
        // A demo switched off over its own database would leave the published accounts signing in to an instance used for real (no [DemoBlocked], /setup closed).
        await using var database = new IsolatedDatabase("demo_start_off");
        using (var demo = DemoSeederTests.DemoHost(database))
        {
            Assert.That((await DemoSeederTests.CountAsync(demo)).Users, Is.EqualTo(DemoSeederTests.Expected.Users));
        }

        using var ordinary = new TabormatApiFactory(new Dictionary<string, string?>
        {
            [database.Setting.Key] = database.Setting.Value,
            ["Instance:AllowMultipleOrganizers"] = "false",
        });
        var failure = Assert.Catch(() => ordinary.CreateClient());

        Assert.That(failure!.ToString(), Does.Contain(DemoStartup.DemoDataError));
    }

    [Test]
    public async Task AnOrdinaryHostWithAnUnverifiedRegistrationOfTheDemoPassword_Starts()
    {
        // Anybody can register an address of the demo domain with the published password; nobody can verify it, so it is no sign-in and must not stop the instance.
        await using var database = new IsolatedDatabase("demo_start_registered");
        var settings = new Dictionary<string, string?> { [database.Setting.Key] = database.Setting.Value };
        using (var first = new TabormatApiFactory(settings))
        {
            var response = await first.CreateClient().PostAsJsonAsync("/api/auth/register", new RegisterRequest
            {
                Email = "poradatel@" + DemoAccounts.Domain,
                Password = DemoAccounts.Password,
                Role = UserRole.Parent,
            });
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Accepted));
        }

        using var again = new TabormatApiFactory(settings);
        Assert.That((await again.CreateClient().GetAsync("/health")).StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }
}
