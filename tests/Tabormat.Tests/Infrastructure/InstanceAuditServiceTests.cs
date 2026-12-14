using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Audit;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Infrastructure;

/// <summary>
/// The audit of the instance in its table (<see cref="InstanceAuditService"/>): one saved entry per call with the time of the clock, and a text longer than its
/// column is cut, never failing the action it records.
/// </summary>
[TestFixture]
public class InstanceAuditServiceTests
{
    [Test]
    public async Task AnAction_IsSavedAtOnce_WithTheTimeOfTheClock()
    {
        using var db = new InMemoryDb();
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero));
        var userId = Guid.NewGuid();

        await new InstanceAuditService(db.Context, time).RecordAsync(InstanceAuditActions.BackupLink, userId, "Celá záloha", "203.0.113.7");

        var entry = await db.ReadAsync(context => context.InstanceAuditEntries.SingleAsync());
        Assert.Multiple(() =>
        {
            Assert.That(entry.Action, Is.EqualTo(InstanceAuditActions.BackupLink));
            Assert.That(entry.UserId, Is.EqualTo(userId));
            Assert.That(entry.Detail, Is.EqualTo("Celá záloha"));
            Assert.That(entry.ClientNetwork, Is.EqualTo("203.0.113.7"));
            Assert.That(entry.CreatedAt, Is.EqualTo(time.GetUtcNow().UtcDateTime));
            Assert.That(entry.Id, Is.Not.EqualTo(Guid.Empty));
        });
    }

    [Test]
    public async Task ATextLongerThanItsColumn_IsCut_AndABlankOneIsNone()
    {
        using var db = new InMemoryDb();
        var audit = new InstanceAuditService(db.Context, TimeProvider.System);

        await audit.RecordAsync(new string('a', 60), null, new string('d', 250), new string('n', 70));
        await audit.RecordAsync(InstanceAuditActions.BackupWrongPassword, null, "  ", "");

        var entries = await db.ReadAsync(context => context.InstanceAuditEntries.OrderBy(e => e.Action).ToListAsync());
        Assert.Multiple(() =>
        {
            Assert.That(entries[0].Action, Has.Length.EqualTo(InstanceAuditEntry.ActionMaxLength));
            Assert.That(entries[0].Detail, Has.Length.EqualTo(InstanceAuditEntry.DetailMaxLength));
            Assert.That(entries[0].ClientNetwork, Has.Length.EqualTo(InstanceAuditEntry.ClientNetworkMaxLength));
            Assert.That(entries[1].Detail, Is.Null);
            Assert.That(entries[1].ClientNetwork, Is.Null);
        });
    }
}
