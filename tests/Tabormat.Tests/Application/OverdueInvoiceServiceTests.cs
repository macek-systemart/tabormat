using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Tabormat.Tests.Application;

[TestFixture]
public class OverdueInvoiceServiceTests
{
    private Mock<IInvoiceRepository> _mockInvoiceRepo = null!;
    private Mock<ILogger<OverdueInvoiceService>> _mockLogger = null!;
    private FakeTimeProvider _timeProvider = null!;
    private OverdueInvoiceService _service = null!;

    private static readonly DateTime Now = new(2026, 11, 4, 9, 15, 0, DateTimeKind.Utc);

    [SetUp]
    public void SetUp()
    {
        _mockInvoiceRepo = new Mock<IInvoiceRepository>();
        _mockLogger = new Mock<ILogger<OverdueInvoiceService>>();
        _timeProvider = new FakeTimeProvider(new DateTimeOffset(Now));
        _service = new OverdueInvoiceService(_mockInvoiceRepo.Object, _mockLogger.Object, _timeProvider);
    }

    #region ProcessOverdueInvoicesAsync Tests

    [Test]
    public async Task ProcessOverdueInvoicesAsync_WithOverdueInvoices_MarksAsOverdue()
    {
        var invoice1 = new Invoice
        {
            Id = Guid.NewGuid(),
            Status = InvoiceStatus.Sent,
            DueDate = Now.AddDays(-5),
            InvoiceNumber = "INV-2026-001"
        };
        var invoice2 = new Invoice
        {
            Id = Guid.NewGuid(),
            Status = InvoiceStatus.Sent,
            DueDate = Now.AddDays(-1),
            InvoiceNumber = "INV-2026-002"
        };

        _mockInvoiceRepo
            .Setup(r => r.GetSentInvoicesBeforeDueDateAsync(It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Invoice> { invoice1, invoice2 });

        var count = await _service.ProcessOverdueInvoicesAsync();

        Assert.That(count, Is.EqualTo(2));
        Assert.That(invoice1.Status, Is.EqualTo(InvoiceStatus.Overdue));
        Assert.That(invoice2.Status, Is.EqualTo(InvoiceStatus.Overdue));
        _mockInvoiceRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task ProcessOverdueInvoicesAsync_WithNoOverdueInvoices_ReturnsZero()
    {
        _mockInvoiceRepo
            .Setup(r => r.GetSentInvoicesBeforeDueDateAsync(It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Invoice>());

        var count = await _service.ProcessOverdueInvoicesAsync();

        Assert.That(count, Is.EqualTo(0));
        _mockInvoiceRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task ProcessOverdueInvoicesAsync_SetsUpdatedAt()
    {
        var invoice = new Invoice
        {
            Id = Guid.NewGuid(),
            Status = InvoiceStatus.Sent,
            DueDate = Now.AddDays(-3),
            InvoiceNumber = "INV-2026-003",
            UpdatedAt = Now.AddDays(-10)
        };

        _mockInvoiceRepo
            .Setup(r => r.GetSentInvoicesBeforeDueDateAsync(It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Invoice> { invoice });

        await _service.ProcessOverdueInvoicesAsync();

        Assert.That(invoice.UpdatedAt, Is.EqualTo(_timeProvider.GetUtcNow().UtcDateTime));
    }

    [Test]
    public async Task ProcessOverdueInvoicesAsync_OnException_ReturnsZeroAndDoesNotThrow()
    {
        _mockInvoiceRepo
            .Setup(r => r.GetSentInvoicesBeforeDueDateAsync(It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("Database connection failed"));

        var count = await _service.ProcessOverdueInvoicesAsync();

        Assert.That(count, Is.EqualTo(0));
    }

    [Test]
    public async Task ProcessOverdueInvoicesAsync_OnSaveException_ReturnsZeroAndDoesNotThrow()
    {
        var invoice = new Invoice
        {
            Id = Guid.NewGuid(),
            Status = InvoiceStatus.Sent,
            DueDate = Now.AddDays(-1),
            InvoiceNumber = "INV-2026-004"
        };

        _mockInvoiceRepo
            .Setup(r => r.GetSentInvoicesBeforeDueDateAsync(It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Invoice> { invoice });
        _mockInvoiceRepo
            .Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("Save failed"));

        var count = await _service.ProcessOverdueInvoicesAsync();

        Assert.That(count, Is.EqualTo(0));
    }

    // Regression (domain#13): the job compared the due date with "now", so an invoice due today (stored as 00:00 UTC or
    // 23:00 UTC of the previous day) became Overdue in the early morning of its due date.
    [TestCase("2026-11-04T01:30:00Z", "2026-11-03T23:00:00Z")] // winter (CET): job on 4. 11. -> due before 4. 11.
    [TestCase("2026-07-10T02:00:00Z", "2026-07-09T22:00:00Z")] // summer (CEST): job on 10. 7. -> due before 10. 7.
    [TestCase("2026-11-04T23:30:00Z", "2026-11-04T23:00:00Z")] // 00:30 CET on 5. 11. is already the next Prague day
    public async Task ProcessOverdueInvoicesAsync_PassesStartOfTodayInPrague(string nowUtc, string expectedCutoffUtc)
    {
        var service = new OverdueInvoiceService(_mockInvoiceRepo.Object, _mockLogger.Object,
            new FakeTimeProvider(DateTimeOffset.Parse(nowUtc, System.Globalization.CultureInfo.InvariantCulture)));
        DateTime capturedDate = default;
        _mockInvoiceRepo
            .Setup(r => r.GetSentInvoicesBeforeDueDateAsync(It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .Callback<DateTime, CancellationToken>((date, _) => capturedDate = date)
            .ReturnsAsync(new List<Invoice>());

        await service.ProcessOverdueInvoicesAsync();

        Assert.That(capturedDate, Is.EqualTo(DateTimeOffset.Parse(expectedCutoffUtc, System.Globalization.CultureInfo.InvariantCulture).UtcDateTime));
        Assert.That(capturedDate.Kind, Is.EqualTo(DateTimeKind.Utc));
    }

    #endregion
}
