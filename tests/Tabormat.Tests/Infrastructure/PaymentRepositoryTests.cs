using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Repositories;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Infrastructure;

/// <summary>Platby faktury: faktura může mít víc plateb (zaplaceno, vráceno, znovu zaplaceno).</summary>
[TestFixture]
public class PaymentRepositoryTests
{
    private static readonly Guid InvoiceId = Guid.NewGuid();
    private InMemoryDb _db = null!;
    private PaymentRepository _repository = null!;

    [SetUp]
    public void SetUp()
    {
        _db = new InMemoryDb();
        _repository = new PaymentRepository(_db.Context);
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    // Regrese (payments#11): po zaplacení, vrácení a novém zaplacení vracelo hledání pro refundaci první řádek
    // (vrácenou platbu) a druhá refundace skončila 400. Zaplacená platba má přednost i před novější vrácenou.
    [Test]
    public async Task GetByInvoiceIdAsync_RefundedThenPaidAgain_ReturnsThePaidPayment()
    {
        var paid = Payment(InvoiceId, PaymentStatus.Paid, createdDay: 2);
        await _db.SeedAsync(Payment(InvoiceId, PaymentStatus.Refunded, createdDay: 1), paid,
            Payment(InvoiceId, PaymentStatus.Refunded, createdDay: 3));

        var result = await _repository.GetByInvoiceIdAsync(InvoiceId);

        Assert.That(result?.Id, Is.EqualTo(paid.Id));
    }

    [Test]
    public async Task GetByInvoiceIdAsync_OnlyRefundedPayments_ReturnsTheNewest()
    {
        var newer = Payment(InvoiceId, PaymentStatus.Refunded, createdDay: 3);
        await _db.SeedAsync(Payment(InvoiceId, PaymentStatus.Refunded, createdDay: 1), newer,
            Payment(Guid.NewGuid(), PaymentStatus.Refunded, createdDay: 4));

        var result = await _repository.GetByInvoiceIdAsync(InvoiceId);

        Assert.That(result?.Id, Is.EqualTo(newer.Id));
    }

    [Test]
    public async Task GetByInvoiceIdsAsync_ReturnsThePaymentsOfTheGivenInvoicesOnly()
    {
        var otherInvoiceId = Guid.NewGuid();
        var first = Payment(InvoiceId, PaymentStatus.Paid, createdDay: 1);
        var second = Payment(otherInvoiceId, PaymentStatus.Refunded, createdDay: 2);
        await _db.SeedAsync(first, second, Payment(Guid.NewGuid(), PaymentStatus.Paid, createdDay: 3));

        var result = await _repository.GetByInvoiceIdsAsync([InvoiceId, otherInvoiceId]);

        Assert.That(result.Select(p => p.Id), Is.EquivalentTo(new[] { first.Id, second.Id }));
    }

    private static Payment Payment(Guid invoiceId, PaymentStatus status, int createdDay)
    {
        var createdAt = new DateTime(2026, 5, createdDay, 9, 0, 0, DateTimeKind.Utc);
        return new Payment
        {
            Id = Guid.NewGuid(), InvoiceId = invoiceId, Amount = 2500m, Currency = "CZK", Status = status,
            PaymentMethod = PaymentMethod.Manual, CreatedAt = createdAt, UpdatedAt = createdAt
        };
    }
}
