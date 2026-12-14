using Microsoft.EntityFrameworkCore;
using Moq;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Repositories;
using Tabormat.Infrastructure.Services;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Infrastructure;

/// <summary>
/// Produkční kód otevírá transakce bez větve pro EF InMemory (A18): <see cref="InMemoryDb.Options"/> ignoruje varování
/// o transakcích, takže jsou Begin/Commit/Rollback no-op a akce se vždy spustí. Skutečné chování transakce (rollback,
/// zámky) ověřují integrační testy nad PostgreSQL.
/// </summary>
[TestFixture]
public class InMemoryTransactionTests
{
    private InMemoryDb _db = null!;

    [SetUp]
    public void SetUp() => _db = new InMemoryDb();

    [TearDown]
    public void TearDown() => _db.Dispose();

    [Test]
    public async Task InMemoryDb_BeginCommitAndRollback_AreNoOps()
    {
        var id = Guid.NewGuid();
        await using (var transaction = await _db.Context.Database.BeginTransactionAsync())
        {
            _db.Context.HealthInsuranceCompanies.Add(new HealthInsuranceCompany { Id = id, Code = "999", Name = "Testovací pojišťovna" });
            await _db.Context.SaveChangesAsync();
            await transaction.RollbackAsync();
        }
        await using (var transaction = await _db.Context.Database.BeginTransactionAsync())
        {
            await transaction.CommitAsync();
        }

        Assert.That(await _db.ReadAsync(c => c.HealthInsuranceCompanies.CountAsync(s => s.Id == id)), Is.EqualTo(1),
            "InMemory has no rollback: a test that depends on it belongs to the integration tests");
    }

    [Test]
    public async Task UnitOfWork_RunsTheActionAndWakesTheDispatcherAfterIt()
    {
        var order = new List<string>();
        var signal = new Mock<IEmailOutboxSignal>();
        signal.Setup(s => s.Notify()).Callback(() => order.Add("notify"));

        var result = await new UnitOfWork(_db.Context, signal.Object).ExecuteInTransactionAsync(_ =>
        {
            order.Add("action");
            return Task.FromResult(42);
        });

        Assert.That(result, Is.EqualTo(42));
        Assert.That(order, Is.EqualTo(new[] { "action", "notify" }));
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task RefreshTokenRepository_TryExecuteInTransactionAsync_ReturnsTheOutcomeOfTheAction(bool outcome)
    {
        var ran = false;

        var result = await new RefreshTokenRepository(_db.Context, TimeProvider.System).TryExecuteInTransactionAsync(_ =>
        {
            ran = true;
            return Task.FromResult(outcome);
        });

        Assert.That(ran, Is.True);
        Assert.That(result, Is.EqualTo(outcome));
    }
}
