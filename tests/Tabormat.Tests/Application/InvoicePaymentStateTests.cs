using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;

namespace Tabormat.Tests.Application;

/// <summary>
/// Payment rules of an invoice to a parent (D-053, D-017): which statuses take a payment, the amount due after partial
/// payments, which amount fits, and the status after a payment or a refund. Invoice of 1500 Kč.
/// </summary>
[TestFixture]
public class InvoicePaymentStateTests
{
    private static readonly DateTime Now = new(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime PaidAt = new(2026, 11, 20, 8, 0, 0, DateTimeKind.Utc);

    private static Invoice InvoiceOf(InvoiceStatus status, decimal paidAmount = 0m, DateTime? paidAt = null) => new()
    {
        Id = Guid.NewGuid(),
        Amount = 1500m,
        PaidAmount = paidAmount,
        Status = status,
        PaidAt = paidAt,
        UpdatedAt = Now.AddDays(-30)
    };

    [TestCase(InvoiceStatus.Draft, false)]
    [TestCase(InvoiceStatus.Issued, true)]
    [TestCase(InvoiceStatus.Sent, true)]
    [TestCase(InvoiceStatus.PartiallyPaid, true)]
    [TestCase(InvoiceStatus.Overdue, true)]
    [TestCase(InvoiceStatus.Paid, false)]
    [TestCase(InvoiceStatus.Cancelled, false)]
    public void AcceptsPayment_IssuedSentPartiallyPaidAndOverdue(InvoiceStatus status, bool expected) =>
        Assert.That(InvoicePaymentState.AcceptsPayment(status), Is.EqualTo(expected));

    // The paid sum decides, not only the status: an overdue invoice keeps its partial payments (D-053), and a paid
    // invoice without payment rows (data from before D-053) has a payment too.
    [TestCase(InvoiceStatus.Sent, 0, false)]
    [TestCase(InvoiceStatus.Issued, 0, false)]
    [TestCase(InvoiceStatus.Overdue, 0, false)]
    [TestCase(InvoiceStatus.Cancelled, 0, false)]
    [TestCase(InvoiceStatus.Overdue, 500, true)]
    [TestCase(InvoiceStatus.PartiallyPaid, 500, true)]
    [TestCase(InvoiceStatus.Paid, 1500, true)]
    [TestCase(InvoiceStatus.Paid, 0, true)]
    public void HasPayment_AnyPaymentOrPaidStatus(InvoiceStatus status, decimal paid, bool expected) =>
        Assert.That(InvoicePaymentState.HasPayment(InvoiceOf(status, paid)), Is.EqualTo(expected));

    [TestCase(InvoiceStatus.Issued, 0, 1500)]
    [TestCase(InvoiceStatus.Sent, 0, 1500)]
    [TestCase(InvoiceStatus.PartiallyPaid, 400, 1100)]
    [TestCase(InvoiceStatus.Overdue, 1000, 500)]
    [TestCase(InvoiceStatus.Paid, 1499, 0, Description = "settled within 1 Kč: nothing more is due")]
    [TestCase(InvoiceStatus.Cancelled, 0, 0)]
    [TestCase(InvoiceStatus.Draft, 0, 0)]
    public void AmountDue_TheRestWhileTheInvoiceTakesPayments(InvoiceStatus status, decimal paid, decimal expected) =>
        Assert.That(InvoicePaymentState.AmountDue(InvoiceOf(status, paid)), Is.EqualTo(expected));

    // Positive and at most the amount due + 1 Kč: an overpayment is refused.
    [TestCase(0, 0.01, true)]
    [TestCase(0, 1500, true)]
    [TestCase(0, 1501, true)]
    [TestCase(0, 1501.01, false)]
    [TestCase(0, 0, false)]
    [TestCase(0, -1, false)]
    [TestCase(1000, 500, true)]
    [TestCase(1000, 501, true)]
    [TestCase(1000, 502, false)]
    public void FitsAmountDue_PositiveAndAtMostTheRestPlusTolerance(decimal paid, decimal amount, bool expected) =>
        Assert.That(InvoicePaymentState.FitsAmountDue(InvoiceOf(InvoiceStatus.PartiallyPaid, paid), amount), Is.EqualTo(expected));

    // Each case: status and paid sum before, the payment, the status, the paid sum and PaidAt after.
    private static IEnumerable<TestCaseData> Payments()
    {
        yield return new TestCaseData(InvoiceStatus.Sent, 0m, 1500m, InvoiceStatus.Paid, 1500m, true).SetName("full payment settles");
        yield return new TestCaseData(InvoiceStatus.Issued, 0m, 1499m, InvoiceStatus.Paid, 1499m, true).SetName("1 Kč short settles (D-017)");
        yield return new TestCaseData(InvoiceStatus.Sent, 0m, 1501m, InvoiceStatus.Paid, 1501m, true).SetName("1 Kč over settles (D-017)");
        yield return new TestCaseData(InvoiceStatus.Sent, 0m, 500m, InvoiceStatus.PartiallyPaid, 500m, false).SetName("advance");
        yield return new TestCaseData(InvoiceStatus.Issued, 0m, 500m, InvoiceStatus.PartiallyPaid, 500m, false).SetName("advance on an issued invoice");
        yield return new TestCaseData(InvoiceStatus.PartiallyPaid, 500m, 500m, InvoiceStatus.PartiallyPaid, 1000m, false).SetName("instalment");
        yield return new TestCaseData(InvoiceStatus.PartiallyPaid, 1000m, 500m, InvoiceStatus.Paid, 1500m, true).SetName("the rest settles");
        yield return new TestCaseData(InvoiceStatus.PartiallyPaid, 1000m, 499m, InvoiceStatus.Paid, 1499m, true).SetName("the rest 1 Kč short settles");
        yield return new TestCaseData(InvoiceStatus.Overdue, 0m, 500m, InvoiceStatus.Overdue, 500m, false).SetName("overdue stays overdue after an advance");
        yield return new TestCaseData(InvoiceStatus.Overdue, 500m, 1000m, InvoiceStatus.Paid, 1500m, true).SetName("overdue settled");
    }

    [TestCaseSource(nameof(Payments))]
    public void ApplyPayment_PaidSumDecidesTheStatus(InvoiceStatus before, decimal paidBefore, decimal payment,
        InvoiceStatus after, decimal paidAfter, bool settled)
    {
        var invoice = InvoiceOf(before, paidBefore);

        InvoicePaymentState.ApplyPayment(invoice, payment, PaidAt, Now);

        Assert.Multiple(() =>
        {
            Assert.That(invoice.Status, Is.EqualTo(after));
            Assert.That(invoice.PaidAmount, Is.EqualTo(paidAfter));
            Assert.That(invoice.PaidAt, settled ? Is.EqualTo(PaidAt) : Is.Null, "PaidAt only once the invoice is settled");
            Assert.That(invoice.UpdatedAt, Is.EqualTo(Now));
        });
    }

    // Each case: status and paid sum before, the refunded payment, the status and paid sum after.
    private static IEnumerable<TestCaseData> Refunds()
    {
        yield return new TestCaseData(InvoiceStatus.Paid, 1500m, 1500m, InvoiceStatus.Sent, 0m).SetName("the only payment: payable again");
        yield return new TestCaseData(InvoiceStatus.Paid, 1500m, 500m, InvoiceStatus.PartiallyPaid, 1000m).SetName("one of two payments");
        yield return new TestCaseData(InvoiceStatus.PartiallyPaid, 500m, 500m, InvoiceStatus.Sent, 0m).SetName("the advance");
        yield return new TestCaseData(InvoiceStatus.PartiallyPaid, 1000m, 400m, InvoiceStatus.PartiallyPaid, 600m).SetName("one instalment");
        yield return new TestCaseData(InvoiceStatus.Overdue, 500m, 500m, InvoiceStatus.Overdue, 0m).SetName("overdue stays overdue");
        yield return new TestCaseData(InvoiceStatus.Paid, 0m, 1500m, InvoiceStatus.Sent, 0m).SetName("legacy paid invoice without a paid sum");
    }

    [TestCaseSource(nameof(Refunds))]
    public void ApplyRefund_PaidSumDecidesTheStatusAgain(InvoiceStatus before, decimal paidBefore, decimal refund,
        InvoiceStatus after, decimal paidAfter)
    {
        var invoice = InvoiceOf(before, paidBefore, before == InvoiceStatus.Paid ? PaidAt : null);

        InvoicePaymentState.ApplyRefund(invoice, refund, Now);

        Assert.Multiple(() =>
        {
            Assert.That(invoice.Status, Is.EqualTo(after));
            Assert.That(invoice.PaidAmount, Is.EqualTo(paidAfter));
            Assert.That(invoice.PaidAt, Is.Null);
            Assert.That(invoice.UpdatedAt, Is.EqualTo(Now));
        });
    }

    // Payments of 1000 + 500.5 settled 1500 Kč; refunding a payment within the tolerance would keep it settled.
    [Test]
    public void ApplyRefund_StillSettledWithinTolerance_StaysPaid()
    {
        var invoice = InvoiceOf(InvoiceStatus.Paid, 1500.5m, PaidAt);

        InvoicePaymentState.ApplyRefund(invoice, 0.5m, Now);

        Assert.That((invoice.Status, invoice.PaidAmount, invoice.PaidAt), Is.EqualTo((InvoiceStatus.Paid, 1500m, (DateTime?)PaidAt)));
    }
}
