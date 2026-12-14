using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
using Serilog.Core;
using Tabormat.Api.Controllers;
using Tabormat.Api.Demo;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Api.IntegrationTests.Mcp;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Backups;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.IntegrationTests;

// The download of a backup by the owner of the instance on PostgreSQL 17 (pg_dump of the container of the tests): the password gives a one-time link,
// the link streams the ZIP (database, uploads, keys, manifest) or a dump made before an update, once and for five minutes; another backup in progress is a
// 409 before a byte; a switched-off download is a 403; the audit records the link, the end of the download and the wrong password; the token never reaches
// a log.
public class BackupDownloadTests
{
    private const string WrongPassword = "Spatne-Heslo-123!";
    private const string Logo = "logos/it-backup-logo.png";

    private static readonly byte[] LogoBytes = [0x89, 0x50, 0x4E, 0x47, 1, 2, 3, 4];
    private static readonly CultureInfo Czech = CultureInfo.GetCultureInfo("cs-CZ");

    private readonly FakeTimeProvider _time = new(DateTimeOffset.UtcNow);
    private readonly CapturingSink _sink = new();
    private readonly GatedTools _tools = new();
    private IsolatedDatabase _database = null!;
    private TabormatApiFactory _factory = null!;
    private int _network;

    [OneTimeSetUp]
    public void SetUp()
    {
        _database = new IsolatedDatabase("backup_download");
        _factory = Host(_database);
    }

    [OneTimeTearDown]
    public async Task TearDown()
    {
        _factory.Dispose();
        await _database.DisposeAsync();
    }

    private TabormatApiFactory Host(IsolatedDatabase database, bool downloadEnabled = true) => new(
        new Dictionary<string, string?>
        {
            [database.Setting.Key] = database.Setting.Value,
            ["Backups:DownloadEnabled"] = downloadEnabled ? "true" : "false",
        },
        services =>
        {
            services.Replace(ServiceDescriptor.Singleton<IPostgresClientTools>(_tools));
            services.AddSingleton<ILogEventSink>(_sink);
        },
        timeProvider: _time);

    // Every test from its own network: the lock of the sign-in and the limits count per network.
    private string NextNetwork() => $"203.0.113.{Interlocked.Increment(ref _network)}";

    private static async Task<HttpResponseMessage> RequestLinkAsync(ApiSession owner, string? password, string network, string? preMigrationFile = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/backups/download-link")
        {
            Content = JsonContent.Create(new CreateBackupDownloadLinkRequest { Password = password, PreMigrationFile = preMigrationFile }),
        };
        request.Headers.Add(TabormatApiFactory.ClientIpHeader, network);
        return await owner.Client.SendAsync(request);
    }

    private static async Task<string> LinkAsync(ApiSession owner, string network, string? preMigrationFile = null)
    {
        var response = await RequestLinkAsync(owner, Sessions.Password, network, preMigrationFile);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<BackupDownloadLinkResponse>())!.Url;
    }

    // The browser of the owner opens the link: no bearer token, its own network.
    private Task<HttpResponseMessage> OpenAsync(string url, string network, CancellationToken cancellationToken = default)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add(TabormatApiFactory.ClientIpHeader, network);
        return _factory.CreateClient().SendAsync(request, cancellationToken);
    }

    private Task<List<InstanceAuditEntry>> AuditAsync(Guid userId) =>
        _factory.WithDbAsync(db => db.InstanceAuditEntries.Where(e => e.UserId == userId).OrderBy(e => e.CreatedAt).ThenBy(e => e.Action).ToListAsync());

    private static async Task<string> ErrorAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<Dictionary<string, string>>())!["error"];

    [Test]
    public async Task AWrongPassword_IsA400WithoutALink_AndTheAuditRecordsIt()
    {
        var owner = await _factory.RegisterOrganizerAsync();
        var network = NextNetwork();

        var response = await RequestLinkAsync(owner, WrongPassword, network);

        var body = await response.Content.ReadAsStringAsync();
        var audit = await AuditAsync(owner.UserId);
        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(body, Does.Contain(BackupService.WrongPasswordError).And.Not.Contain(BackupDownloadTokenStore.Prefix));
            Assert.That(audit.Select(e => (e.Action, e.ClientNetwork)), Is.EqualTo(new[] { (InstanceAuditActions.BackupWrongPassword, (string?)network) }));
        });
    }

    // The checks of the password count in the counters of the sign-in (LoginLockout): after five failures the right password is refused too.
    [Test]
    public async Task TheLockOfTheSignIn_IsA429_EvenWithTheRightPassword()
    {
        var owner = await _factory.RegisterOrganizerAsync();
        var network = NextNetwork();
        for (var i = 0; i < 5; i++)
        {
            Assert.That((await RequestLinkAsync(owner, WrongPassword, network)).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), $"attempt {i + 1}");
        }

        var locked = await RequestLinkAsync(owner, Sessions.Password, network);

        Assert.Multiple(async () =>
        {
            Assert.That(locked.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
            Assert.That(await ErrorAsync(locked), Is.EqualTo(PasswordConfirmationService.LockedMessage));
        });
    }

    [Test]
    public async Task TheRightPassword_GivesALink_ThatDownloadsTheWholeInstance_Once()
    {
        var owner = await _factory.RegisterOrganizerAsync();
        var network = NextNetwork();
        var logo = Path.Combine(_factory.UploadsPath, Logo);
        Directory.CreateDirectory(Path.GetDirectoryName(logo)!);
        await File.WriteAllBytesAsync(logo, LogoBytes);

        var url = await LinkAsync(owner, network);
        var download = await OpenAsync(url, network);
        var zipBytes = await download.Content.ReadAsByteArrayAsync();
        var again = await OpenAsync(url, network);

        using var zip = new ZipArchive(new MemoryStream(zipBytes), ZipArchiveMode.Read);
        var names = zip.Entries.Select(e => e.FullName).ToList();
        var dump = await ReadAsync(zip.GetEntry("database.dump")!);
        var storedLogo = await ReadAsync(zip.GetEntry("uploads/" + Logo)!);
        var audit = await AuditAsync(owner.UserId);
        Assert.Multiple(async () =>
        {
            Assert.That(url, Does.StartWith("/api/backups/download/" + BackupDownloadTokenStore.Prefix));
            Assert.That(download.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(download.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/zip"));
            Assert.That(download.Content.Headers.ContentDisposition?.DispositionType, Is.EqualTo("attachment"));
            Assert.That(download.Content.Headers.ContentDisposition?.FileName, Does.Match("^tabormat-zaloha-\\d{8}-\\d{6}\\.zip$"));
            Assert.That(download.Headers.CacheControl?.NoStore, Is.True);
            Assert.That(download.Headers.GetValues("X-Content-Type-Options"), Is.EqualTo(new[] { "nosniff" }));
            Assert.That(download.Headers.GetValues("Referrer-Policy"), Is.EqualTo(new[] { "no-referrer" }));
            Assert.That(names, Is.SupersetOf(new[] { "manifest.json", "database.dump", "secrets.json", "uploads/" + Logo }));
            Assert.That(Encoding.ASCII.GetString(dump, 0, 5), Is.EqualTo("PGDMP"), "pg_dump -Fc of the server");
            Assert.That(storedLogo, Is.EqualTo(LogoBytes));
            Assert.That(again.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), "once");
            Assert.That(await ErrorAsync(again), Is.EqualTo(BackupsController.LinkNotFoundError));
            Assert.That(audit.Select(e => (e.Action, e.Detail)), Is.EquivalentTo(new[]
            {
                (InstanceAuditActions.BackupLink, (string?)"Celá záloha"),
                (InstanceAuditActions.BackupDownloaded, (string?)$"Celá záloha, {zipBytes.LongLength.ToString("N0", Czech)} B"),
            }));
            Assert.That(audit.Select(e => e.ClientNetwork), Is.All.EqualTo(network));
        });

        // The path with the token is logged redacted, and the token is in no log at all.
        var texts = _sink.Texts().ToList();
        Assert.Multiple(() =>
        {
            Assert.That(texts.Any(t => t.Contains("/api/backups/download/{redacted}", StringComparison.Ordinal)), Is.True, "the download is in the logs");
            Assert.That(texts.Where(t => t.Contains(url[("/api/backups/download/".Length)..], StringComparison.Ordinal)), Is.Empty);
        });
    }

    [Test]
    public async Task ALink_LivesFiveMinutes()
    {
        var owner = await _factory.RegisterOrganizerAsync();
        var network = NextNetwork();
        var url = await LinkAsync(owner, network);

        _time.Advance(BackupDownloadTokenStore.Lifetime + TimeSpan.FromSeconds(1));
        var late = await OpenAsync(url, network);

        Assert.Multiple(async () =>
        {
            Assert.That(late.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(await ErrorAsync(late), Is.EqualTo(BackupsController.LinkNotFoundError));
            Assert.That((await AuditAsync(owner.UserId)).Select(e => e.Action), Is.EqualTo(new[] { InstanceAuditActions.BackupLink }), "nothing was downloaded");
        });
    }

    [Test]
    public async Task ATokenNeverIssued_IsTheSame404()
    {
        var response = await OpenAsync("/api/backups/download/" + BackupDownloadTokenStore.Prefix + new string('A', 43), NextNetwork());

        Assert.Multiple(async () =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(await ErrorAsync(response), Is.EqualTo(BackupsController.LinkNotFoundError));
            Assert.That(response.Content.Headers.ContentDisposition, Is.Null, "an error is never a saved file");
        });
    }

    // One backup at a time: a second download while the first one dumps the database is a 409 before a byte (no saved file of JSON), and the first one
    // ends whole. The refused link sent nothing, so it is not used up (it opens once the first one ended, no new password) and the audit records no
    // download of it, not even a broken one.
    [Test]
    public async Task AnotherBackupInProgress_IsA409BeforeAByte_AndTheFirstEndsWhole_AndTheRefusedLinkStillOpens()
    {
        var owner = await _factory.RegisterOrganizerAsync();
        var network = NextNetwork();
        var firstUrl = await LinkAsync(owner, network);
        var secondUrl = await LinkAsync(owner, network);

        var gate = _tools.Hold();
        HttpResponseMessage first;
        HttpResponseMessage second;
        try
        {
            var firstTask = OpenAsync(firstUrl, network);
            await gate.Started.WaitAsync(TimeSpan.FromSeconds(60));
            second = await OpenAsync(secondUrl, network);
            gate.Release();
            first = await firstTask.WaitAsync(TimeSpan.FromSeconds(120));
        }
        finally
        {
            gate.Release();
            _tools.Free();
        }

        var zipBytes = await first.Content.ReadAsByteArrayAsync();
        using var zip = new ZipArchive(new MemoryStream(zipBytes), ZipArchiveMode.Read);
        Assert.Multiple(async () =>
        {
            Assert.That(second.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(await ErrorAsync(second), Is.EqualTo(new BackupInProgressException().Message));
            Assert.That(second.Content.Headers.ContentDisposition, Is.Null);
            Assert.That(first.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(zip.GetEntry("manifest.json"), Is.Not.Null);
        });

        // The end of the first download is written when its last byte was sent, maybe after the client read it.
        var deadline = DateTime.UtcNow.AddSeconds(30);
        List<InstanceAuditEntry> auditAfterConflict;
        do
        {
            auditAfterConflict = await AuditAsync(owner.UserId);
            if (auditAfterConflict.Any(e => e.Action == InstanceAuditActions.BackupDownloaded))
            {
                break;
            }

            await Task.Delay(100);
        }
        while (DateTime.UtcNow < deadline);

        var again = await OpenAsync(secondUrl, network);
        await again.Content.ReadAsByteArrayAsync();
        Assert.Multiple(() =>
        {
            Assert.That(auditAfterConflict.Select(e => e.Action), Has.None.EqualTo(InstanceAuditActions.BackupAborted), "the 409 is no broken download");
            Assert.That(auditAfterConflict.Count(e => e.Action == InstanceAuditActions.BackupDownloaded), Is.EqualTo(1), "only the first one was downloaded");
            Assert.That(again.StatusCode, Is.EqualTo(HttpStatusCode.OK), "the link the 409 refused opens once the other backup ended");
        });
    }

    // The browser that breaks the download off (closed, cancelled) gets nothing more, and the audit says the download was broken off and after how much.
    [Test]
    public async Task ADownloadBrokenOff_IsRecordedAsBrokenOff()
    {
        var owner = await _factory.RegisterOrganizerAsync();
        var network = NextNetwork();
        var url = await LinkAsync(owner, network);

        var gate = _tools.Hold();
        try
        {
            using var browser = new CancellationTokenSource();
            var download = OpenAsync(url, network, browser.Token);
            await gate.Started.WaitAsync(TimeSpan.FromSeconds(60));
            await browser.CancelAsync();
            await Assert.CatchAsync<OperationCanceledException>(async () => await download);
        }
        finally
        {
            gate.Release();
            _tools.Free();
        }

        // The audit is written when the server notices the break, after the client already gave up.
        var deadline = DateTime.UtcNow.AddSeconds(30);
        List<InstanceAuditEntry> audit;
        do
        {
            audit = await AuditAsync(owner.UserId);
            if (audit.Count == 2)
            {
                break;
            }

            await Task.Delay(100);
        }
        while (DateTime.UtcNow < deadline);

        Assert.That(audit.Select(e => (e.Action, e.Detail)), Is.EquivalentTo(new[]
        {
            (InstanceAuditActions.BackupLink, (string?)"Celá záloha"),
            (InstanceAuditActions.BackupAborted, (string?)"Celá záloha, přerušeno po 0 B"),
        }));
    }

    [Test]
    public async Task ADumpBeforeAnUpdate_DownloadsWithItsOwnLink()
    {
        var owner = await _factory.RegisterOrganizerAsync();
        var network = NextNetwork();
        var fileName = $"pre-migration-20261212T101500Z-20261211180525_It{Guid.NewGuid():N}.dump";
        var folder = Path.Combine(_factory.DataPath, "backups");
        Directory.CreateDirectory(folder);
        var content = Encoding.ASCII.GetBytes("PGDMP-dump-before-an-update");
        await File.WriteAllBytesAsync(Path.Combine(folder, fileName), content);

        var overview = await owner.Client.GetFromJsonAsync<BackupOverviewResponse>("/api/backups");
        var missing = await RequestLinkAsync(owner, Sessions.Password, network, "pre-migration-20261212T101500Z-Neni.dump");
        var url = await LinkAsync(owner, network, fileName);
        var download = await OpenAsync(url, network);

        var audit = await AuditAsync(owner.UserId);
        Assert.Multiple(async () =>
        {
            Assert.That(overview!.PreMigrationBackups.Select(f => f.FileName), Does.Contain(fileName));
            Assert.That(missing.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(await ErrorAsync(missing), Is.EqualTo(BackupService.PreMigrationBackupNotFoundError));
            Assert.That(download.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(download.Content.Headers.ContentDisposition?.FileName, Is.EqualTo(fileName));
            Assert.That(download.Content.Headers.ContentLength, Is.EqualTo(content.Length));
            Assert.That(await download.Content.ReadAsByteArrayAsync(), Is.EqualTo(content));
            Assert.That(audit.Select(e => (e.Action, e.Detail)), Is.EquivalentTo(new[]
            {
                (InstanceAuditActions.BackupLink, (string?)$"Záloha před aktualizací {fileName}"),
                (InstanceAuditActions.BackupDownloaded, (string?)$"Záloha před aktualizací {fileName}, {content.Length} B"),
            }));
        });
    }

    [Test]
    public async Task TheOverview_DescribesTheInstance_AndItsLatestActions()
    {
        var owner = await _factory.RegisterOrganizerAsync();
        // The clock of the tests stands still: a second later the wrong password is the newest action of the instance.
        _time.Advance(TimeSpan.FromSeconds(1));
        await RequestLinkAsync(owner, WrongPassword, NextNetwork());

        var overview = await owner.Client.GetFromJsonAsync<BackupOverviewResponse>("/api/backups");

        Assert.Multiple(() =>
        {
            Assert.That(overview!.DownloadEnabled, Is.True);
            Assert.That(overview.DatabaseBytes, Is.GreaterThan(0));
            Assert.That(overview.PostgresServerVersion, Does.StartWith("17"));
            Assert.That(overview.PostgresServerUnsupported, Is.False);
            Assert.That(overview.RecentActions.First().Label, Is.EqualTo("Špatné heslo u zálohy"));
            Assert.That(overview.RecentActions.First().Actor, Is.EqualTo(owner.Email), "the audit says who acted");
        });
    }

    [Test]
    public async Task ASwitchedOffDownload_IsA403WithItsReason_AndTheOverviewSaysSo()
    {
        await using var database = new IsolatedDatabase("backup_download_off");
        using var factory = Host(database, downloadEnabled: false);
        var owner = await factory.RegisterOrganizerAsync();

        var link = await RequestLinkAsync(owner, Sessions.Password, NextNetwork());
        var overview = await owner.Client.GetFromJsonAsync<BackupOverviewResponse>("/api/backups");

        Assert.Multiple(async () =>
        {
            Assert.That(link.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(await ErrorAsync(link), Is.EqualTo(BackupService.DownloadDisabledError));
            Assert.That(overview!.DownloadEnabled, Is.False);
        });
    }

    // The public demo hands out no backup: every endpoint of the backups carries [DemoBlocked] with its sentence (the filter itself: InstanceFeaturesTests).
    [Test]
    public void EveryEndpointOfTheBackups_IsRefusedOnTheDemo()
    {
        var endpoints = _factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText?.StartsWith("api/backups", StringComparison.Ordinal) == true)
            .ToList();

        Assert.Multiple(() =>
        {
            Assert.That(endpoints.Select(e => e.RoutePattern.RawText),
                Is.EquivalentTo(new[] { "api/backups", "api/backups/download-link", "api/backups/download/{token}" }));
            Assert.That(endpoints.Select(e => e.Metadata.GetMetadata<DemoBlockedAttribute>()?.Message), Has.All.EqualTo(BackupsController.DemoMessage));
        });
    }

    private static async Task<byte[]> ReadAsync(ZipArchiveEntry entry)
    {
        await using var stream = entry.Open();
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer);
        return buffer.ToArray();
    }

    /// <summary>
    /// <c>pg_dump</c> of the container that a test can hold at the start of a dump (<see cref="Hold"/>), so that a backup stays in progress while another
    /// one is asked for.
    /// </summary>
    private sealed class GatedTools : IPostgresClientTools
    {
        private static readonly ContainerPostgresClientTools Tools = new();
        private volatile Gate? _gate;

        public Gate Hold() => _gate = new Gate();

        public void Free() => _gate = null;

        public async Task DumpAsync(string connectionString, string outputPath, CancellationToken cancellationToken)
        {
            if (_gate is { } gate)
            {
                gate.Enter();
                await gate.Released.WaitAsync(cancellationToken);
            }

            await Tools.DumpAsync(connectionString, outputPath, cancellationToken);
        }

        public Task RestoreAsync(string connectionString, string dumpPath, CancellationToken cancellationToken) =>
            Tools.RestoreAsync(connectionString, dumpPath, cancellationToken);

        public Task<IReadOnlyList<string>> ListMigrationsAsync(string dumpPath, CancellationToken cancellationToken) =>
            Tools.ListMigrationsAsync(dumpPath, cancellationToken);

        public Task<string> DumpVersionAsync(CancellationToken cancellationToken) => Tools.DumpVersionAsync(cancellationToken);
    }

    private sealed class Gate
    {
        private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Started => _started.Task;

        public Task Released => _released.Task;

        public void Enter() => _started.TrySetResult();

        public void Release() => _released.TrySetResult();
    }
}
