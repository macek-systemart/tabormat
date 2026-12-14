using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Interfaces;
using Tabormat.Infrastructure.Services;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.IntegrationTests;

// The audit of the instance in PostgreSQL (InstanceAuditService, migration InstanceAudit): the retention removes an entry a year after it was written and
// keeps the newer ones; the deletion of an account leaves its entries to the instance.
public class InstanceAuditTests
{
    private readonly FakeTimeProvider _time = new(DateTimeOffset.UtcNow);
    private TabormatApiFactory _factory = null!;

    [SetUp]
    public void SetUp() => _factory = new TabormatApiFactory(timeProvider: _time);

    [TearDown]
    public void TearDown() => _factory.Dispose();

    private async Task RecordAsync(Guid? userId, string detail)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IInstanceAuditService>()
            .RecordAsync(InstanceAuditActions.BackupLink, userId, detail, "203.0.113.90");
    }

    private Task<List<string?>> DetailsAsync(params string[] details) =>
        _factory.WithDbAsync(db => db.InstanceAuditEntries.Where(e => details.Contains(e.Detail!)).Select(e => e.Detail).ToListAsync());

    private async Task PurgeAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IDataRetentionService>().PurgeExpiredAsync();
    }

    [Test]
    public async Task TheRetention_RemovesAnEntryAYearOld_AndKeepsTheNewerOnes()
    {
        var old = $"stará {Guid.NewGuid():N}";
        var newer = $"novější {Guid.NewGuid():N}";
        await RecordAsync(null, old);
        _time.Advance(TimeSpan.FromDays(2));
        await RecordAsync(null, newer);

        _time.Advance(DataRetentionService.InstanceAuditRetention - TimeSpan.FromDays(2) - TimeSpan.FromMinutes(1));
        await PurgeAsync();
        var beforeTheYear = await DetailsAsync(old, newer);
        _time.Advance(TimeSpan.FromMinutes(2));
        await PurgeAsync();
        var afterTheYear = await DetailsAsync(old, newer);

        Assert.Multiple(() =>
        {
            Assert.That(beforeTheYear, Is.EquivalentTo(new[] { old, newer }));
            Assert.That(afterTheYear, Is.EqualTo(new[] { newer }));
        });
    }

    // The entries belong to the instance (who downloaded its data): the account that deletes itself leaves them, with the anonymized user.
    [Test]
    public async Task TheDeletionOfAnAccount_LeavesItsEntries()
    {
        var parent = await _factory.RegisterParentAsync();
        var detail = $"účet {Guid.NewGuid():N}";
        await RecordAsync(parent.UserId, detail);

        using var request = new HttpRequestMessage(HttpMethod.Delete, "/api/account")
        {
            Content = JsonContent.Create(new DeleteAccountRequest { Password = Sessions.Password }),
        };
        var deleted = await parent.Client.SendAsync(request);

        var entries = await _factory.WithDbAsync(db => db.InstanceAuditEntries.Where(e => e.Detail == detail).Select(e => e.UserId).ToListAsync());
        Assert.Multiple(() =>
        {
            Assert.That(deleted.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            Assert.That(entries, Has.Count.EqualTo(1));
        });
    }
}
