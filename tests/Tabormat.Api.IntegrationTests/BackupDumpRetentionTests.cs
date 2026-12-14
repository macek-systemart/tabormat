using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Interfaces;
using Tabormat.Infrastructure.Backups;

namespace Tabormat.Api.IntegrationTests;

// The daily retention of the data of the host also deletes the dumps before migrations and before a restore once they are older than BackupDumpRetention.MaxAge
// (each is a whole copy of the database), in the data folder the host really uses; a younger dump and a file of the operator stay.
public class BackupDumpRetentionTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 12, 10, 15, 0, TimeSpan.Zero));
    private TabormatApiFactory _factory = null!;

    [SetUp]
    public void SetUp() => _factory = new TabormatApiFactory(timeProvider: _time);

    [TearDown]
    public void TearDown() => _factory.Dispose();

    private string Folder => Path.Combine(_factory.DataPath, BackupPaths.FolderName);

    private void Write(string fileName)
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(Path.Combine(Folder, fileName), "dump");
    }

    private async Task PurgeAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IDataRetentionService>().PurgeExpiredAsync();
    }

    [Test]
    public async Task TheRetention_DeletesTheDumpsOlderThanTheLimit_AndLeavesTheRest()
    {
        await PurgeAsync(); // the host is up (the folder is the host's data folder)
        Write("pre-migration-20260901T080000Z-20261211180525_Initial.dump");
        Write("pre-restore-20260910T080000Z.dump");
        Write("pre-migration-20261201T080000Z-20261212091946_InstanceAudit.dump");
        Write("pre-restore-20261210T080000Z.dump");
        Write("rucni-zaloha-20250101.dump");

        await PurgeAsync();

        Assert.That(Directory.EnumerateFiles(Folder).Select(Path.GetFileName), Is.EquivalentTo(new[]
        {
            "pre-migration-20261201T080000Z-20261212091946_InstanceAudit.dump", "pre-restore-20261210T080000Z.dump", "rucni-zaloha-20250101.dump",
        }), $"older than {BackupDumpRetention.MaxAge.Days} days before {_time.GetUtcNow():d} go, the newest dump before migrations included");
    }
}
