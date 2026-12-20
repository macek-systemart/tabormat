using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Infrastructure.MailboxPolling;
using Tabormat.Infrastructure.MailProcessing;
using Tabormat.Infrastructure.Services;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests.Infrastructure;

/// <summary>
/// Skutečná API pipeline nad PostgreSQL z <see cref="PostgresContainer"/>. Outbox e-mailů nahrazuje
/// <see cref="RecordingEmailQueue"/> (e-maily se neodesílají), plánovací background služby neběží (testy volají služby napřímo).
/// Klientskou IP lze v testu nastavit hlavičkou <see cref="ClientIpHeader"/> (TestServer žádnou nemá).
/// Volitelný <see cref="TimeProvider"/> nahradí systémové hodiny služeb, které ho berou z DI (např. job splatnosti).
/// </summary>
public class TabormatApiFactory : WebApplicationFactory<Program>
{
    public const string ClientIpHeader = "X-Test-Client-IP";
    public const string AdminEmail = "it-admin@tabormat.test";
    public const string AdminPassword = "It-Admin-Heslo-123!";

    /// <summary>The BCrypt work factor of the hosts of these tests (<c>Security:PasswordHashWorkFactor</c>), the lowest BCrypt accepts.</summary>
    public const int TestPasswordHashWorkFactor = PasswordHashingSettings.LowestWorkFactor;

    /// <summary>The key for the passwords of the organizers' own SMTP servers (D-095), base64 of 32 bytes. The keys of the repository (dev, e2e) are refused outside their environments.</summary>
    public const string MailSecretsKey = "aXQtb25seS1tYWlsLXNlY3JldHMta2V5LTMyYnl0ZSE=";

    private readonly Dictionary<string, string?> _overrides;
    private readonly Action<IServiceCollection>? _configureServices;
    private readonly TimeProvider? _timeProvider;
    private readonly string _environment;

    /// <summary>
    /// The data folder of the host (<c>Instance:DataPath</c>): a folder of its own in the temporary directory, so no host writes next to the code (the
    /// default is relative to the content root). It is created only when the host makes a key or a token, and deleted with the factory.
    /// </summary>
    /// <summary>The token of the first-run setup of every host of the tests.</summary>
    public const string SetupToken = "integration-tests-setup-token-0123456789";

    public string DataPath { get; } = Path.Combine(Path.GetTempPath(), $"tabormat-it-data-{Guid.NewGuid():N}");

    /// <summary>
    /// The file storage of the host (<c>FileStorage:BasePath</c>) unless a test sets its own: a folder of its own in the temporary directory, deleted with the factory. The default
    /// (<c>uploads</c>) is relative to the working directory, shared by every host of the process and by the shards that run side by side, and the retention job removes the raw
    /// message files that no row of ITS database points to once its (driven) clock is a day past them, so a host that moves the clock would remove the files of the others.
    /// </summary>
    public string UploadsPath { get; } = Path.Combine(Path.GetTempPath(), $"tabormat-it-uploads-{Guid.NewGuid():N}");

    /// <param name="configOverrides">Přepsané konfigurační klíče; hodnota null klíč z výchozí konfigurace testů odebere.</param>
    /// <param name="configureServices">Náhrady služeb pro konkrétní test (např. FakeTimeProvider), registrují se poslední.</param>
    /// <param name="timeProvider">Řízený čas pro testy plánovačů a splatnosti (nahradí TimeProvider.System).</param>
    /// <param name="environment">Prostředí hostu; výchozí IntegrationTests je „lokální“ (bez fail-fast kontrol konfigurace, C7).</param>
    public TabormatApiFactory(
        Dictionary<string, string?>? configOverrides = null,
        Action<IServiceCollection>? configureServices = null,
        TimeProvider? timeProvider = null,
        string environment = "IntegrationTests")
    {
        _overrides = configOverrides ?? new Dictionary<string, string?>();
        _configureServices = configureServices;
        _timeProvider = timeProvider;
        _environment = environment;
    }

    public RecordingEmailQueue EmailQueue { get; } = new();

    private static readonly SemaphoreSlim AdminSeedLock = new(1, 1);

    /// <summary>
    /// Creates the administrator of the tests (<see cref="AdminEmail"/>) in the database unless it is there. The application creates no
    /// administrator (the role stays without a user), so the tests that exercise the administration put one in directly. It is made on
    /// demand (<see cref="Sessions.LoginAdminAsync"/>), so a host that never asks for it has none.
    /// </summary>
    public async Task EnsureAdminAsync()
    {
        await AdminSeedLock.WaitAsync();
        try
        {
            await using var scope = Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<TabormatDbContext>();
            if (await db.Users.AnyAsync(u => u.Email == AdminEmail))
            {
                return;
            }

            var now = DateTime.UtcNow;
            db.Users.Add(new User
            {
                Id = Guid.NewGuid(),
                Email = AdminEmail,
                PasswordHash = scope.ServiceProvider.GetRequiredService<IPasswordHasher>().HashPassword(AdminPassword),
                Role = UserRole.Admin,
                EmailVerifiedAt = now,
                CreatedAt = now,
                UpdatedAt = now
            });
            await db.SaveChangesAsync();
        }
        finally
        {
            AdminSeedLock.Release();
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(_environment);

        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:tabormatdb"] = PostgresContainer.ConnectionString,
            ["JwtSettings:SecretKey"] = "integration-tests-only-jwt-secret-key-0123456789abcdef",
            ["RateLimiting:AuthPermitLimit"] = "1000",
            ["RateLimiting:PasswordCheckPermitLimit"] = "1000",
            ["RateLimiting:SmtpTestPermitLimit"] = "1000",
            ["RateLimiting:MailboxTestPermitLimit"] = "1000",
            ["RateLimiting:InboxReplyPermitLimit"] = "1000",
            ["RateLimiting:InboxDownloadConcurrency"] = "1000",
            ["RateLimiting:ApplicationFileUploadPermitLimit"] = "1000",
            ["RateLimiting:PasskeyRegisterPermitLimit"] = "1000",
            ["RateLimiting:GoogleLinkStartPermitLimit"] = "1000",
            ["RateLimiting:ApiKeyPermitLimit"] = "100000",
            ["Mcp:AuthorizePermitLimit"] = "1000",
            ["Mcp:TokenPermitLimit"] = "1000",
            ["Mcp:RegisterPermitLimit"] = "1000",
            ["Mcp:RevokePermitLimit"] = "1000",
            ["Mcp:ReadPermitLimit"] = "1000",
            ["Mcp:WritePermitLimit"] = "1000",
            // The budgets per network of the tests that register dozens of clients from one address (they are tested with small ones).
            ["Mcp:NewClientsPerNetworkPerHour"] = "100000",
            ["Mcp:OpenRequestsPerNetwork"] = "100000",
            ["Mcp:FailedAuthPerNetworkPerMinute"] = "100000",
            ["MailSecrets:Key"] = MailSecretsKey,
            ["Frontend:BaseUrl"] = "http://localhost:15081",
            ["PublicUrls:Api"] = "http://localhost:15269",
            ["Seq:Url"] = "http://127.0.0.1:1",
            ["Instance:DataPath"] = DataPath,
            ["FileStorage:BasePath"] = UploadsPath,
            // The first-run setup token, so that no host makes (and logs) one of its own; the tests of the generation blank it.
            ["Setup:Token"] = SetupToken,
            // No host of the tests asks the network for a new version or runs pg_dump before the migrations, whatever its environment (a strict one turns
            // both on by default); the tests of those features turn them on themselves.
            ["Updates:CheckEnabled"] = "false",
            ["Backups:DumpBeforeMigrations"] = "false",
        };
        if (!StrictConfiguration.Applies(_environment))
        {
            // The cheapest BCrypt: a hash at the production factor 12 costs 0.25 to 0.4 s and the tests sign thousands of accounts up and in (D-135).
            // A strict environment (Staging, Production, any stage) refuses anything below 12, so the hosts that test those keep the default.
            settings["Security:PasswordHashWorkFactor"] = TestPasswordHashWorkFactor.ToString();
            // One instance has one organization, and registering an organizer is refused. The hundreds of tests that start their own organizers
            // open it; a strict environment (Production, Staging, any stage) refuses the switch and the tests of the closed instance leave it off.
            settings["Instance:AllowMultipleOrganizers"] = "true";
        }
        foreach (var (key, value) in _overrides)
        {
            settings[key] = value;
        }
        foreach (var (key, value) in settings)
        {
            // A null override takes a default key away (UseSetting would store it as an empty string, which does not bind to a number).
            if (value is not null)
            {
                builder.UseSetting(key, value);
            }
        }

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IEmailQueueService>();
            services.AddSingleton<IEmailQueueService>(EmailQueue);

            var hosted = services
                .Where(d => d.ServiceType == typeof(IHostedService) &&
                            (d.ImplementationType == typeof(OverdueInvoiceBackgroundService) ||
                             d.ImplementationType == typeof(ChangeDigestBackgroundService) ||
                             d.ImplementationType == typeof(RegistrationScheduleBackgroundService) ||
                             d.ImplementationType == typeof(EmailOutboxBackgroundService) ||
                             d.ImplementationType == typeof(InboundMailBackgroundService) ||
                             d.ImplementationType == typeof(MailboxPollingBackgroundService) ||
                             d.ImplementationType == typeof(DataRetentionBackgroundService) ||
                             d.ImplementationType == typeof(WaitlistOfferBackgroundService)))
                .ToList();
            foreach (var descriptor in hosted)
            {
                services.Remove(descriptor);
            }

            services.AddSingleton<IStartupFilter, TestClientIpStartupFilter>();

            if (_timeProvider is not null)
            {
                services.Replace(ServiceDescriptor.Singleton(typeof(TimeProvider), _timeProvider));
            }

            _configureServices?.Invoke(services);
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing && Directory.Exists(DataPath))
        {
            Directory.Delete(DataPath, recursive: true);
        }

        if (disposing && Directory.Exists(UploadsPath))
        {
            Directory.Delete(UploadsPath, recursive: true);
        }
    }

    private sealed class TestClientIpStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, nextMiddleware) =>
            {
                if (context.Request.Headers.TryGetValue(ClientIpHeader, out var ip) &&
                    IPAddress.TryParse(ip.ToString(), out var address))
                {
                    context.Connection.RemoteIpAddress = address;
                }
                await nextMiddleware(context);
            });
            next(app);
        };
    }
}
