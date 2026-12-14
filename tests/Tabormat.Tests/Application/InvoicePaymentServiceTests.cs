using Tabormat.Application.Authorization;
using Tabormat.Shared.DTOs;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Tabormat.Tests.TestDoubles;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Tests.Application;

/// <summary>Platby faktur rodičům: zaznamenání platby, vrácení platby a storno faktury.</summary>
[TestFixture]
public class InvoicePaymentServiceTests
{
    private readonly PassThroughUnitOfWork _unitOfWork = new();
    private Mock<IInvoiceRepository> _mockInvoiceRepo = null!;
    private Mock<IPaymentRepository> _mockPaymentRepo = null!;
    private Mock<IEmailQueueService> _mockEmailQueue = null!;
    private Mock<IEmailTemplateRenderer> _mockEmailTemplateRenderer = null!;
    private Mock<IChildInfoRepository> _mockChildInfoRepo = null!;
    private Mock<IApplicationEmailLogRepository> _mockApplicationEmailLogRepo = null!;
    private InvoicePaymentService _service = null!;

    // 23:30 UTC on 31 December is already 1 January 2027 in Prague: the UTC and the Prague year differ.
    private static readonly DateTime Now = new(2026, 12, 31, 23, 30, 0, DateTimeKind.Utc);

    private readonly Guid _applicationId = Guid.NewGuid();
    private readonly Guid _organizerUserId = Guid.NewGuid();
    private readonly Guid _organizerId = Guid.NewGuid();
    private readonly Guid _parentUserId = Guid.NewGuid();
    private readonly Guid _campId = Guid.NewGuid();

    [SetUp]
    public void SetUp()
    {
        _mockInvoiceRepo = new Mock<IInvoiceRepository>();
        _mockPaymentRepo = new Mock<IPaymentRepository>();
        _mockEmailQueue = new Mock<IEmailQueueService>();
        _mockEmailTemplateRenderer = new Mock<IEmailTemplateRenderer>();
        _mockChildInfoRepo = new Mock<IChildInfoRepository>();
        _mockApplicationEmailLogRepo = new Mock<IApplicationEmailLogRepository>();
        _mockEmailTemplateRenderer.Setup(x => x.RenderAsync(It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<Dictionary<string, string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((null as Tabormat.Shared.DTOs.RenderedEmailResponse, "Template not found", 404));
        _service = CreateService(new FakeTimeProvider(new DateTimeOffset(Now)));
    }

    private InvoicePaymentService CreateService(TimeProvider clock) =>
        new(
            _mockInvoiceRepo.Object,
            _mockPaymentRepo.Object,
            _mockEmailQueue.Object,
            _mockEmailTemplateRenderer.Object,
            _mockChildInfoRepo.Object,
            _mockApplicationEmailLogRepo.Object,
            MailIdentityDefaults.ContactEmail(),
            clock,
            _unitOfWork);

    private CampApplication CreateApprovedApplication() =>
        TestEntities.Application(_applicationId, CreateCampWithOrganizer(), _parentUserId, ApplicationStatus.Approved,
            submittedAt: Now.AddDays(-3), withParent: true);

    // ===== Shared arrangement helpers =====

    private readonly Guid _invoiceId = Guid.NewGuid();

    private Invoice CreateInvoiceWithStatus(InvoiceStatus status)
    {
        return new Invoice
        {
            Id = _invoiceId,
            ApplicationId = _applicationId,
            InvoiceNumber = "INV-2026-00001",
            Amount = 1500m,
            Currency = "CZK",
            DueDate = Now.AddDays(14),
            VariableSymbol = "12345",
            Status = status,
            IsGenerated = false,
            FilePath = "invoices/path/invoice.pdf",
            CreatedAt = Now.AddHours(-1),
            UpdatedAt = Now.AddHours(-1),
            Application = TestEntities.Application(_applicationId, CreateCampWithOrganizer(), _parentUserId, ApplicationStatus.Approved,
                submittedAt: Now.AddDays(-3), withParent: true)
        };
    }

    /// <summary>Nothing was saved and no e-mail went out.</summary>
    private void AssertInvoiceUntouched()
    {
        _mockInvoiceRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        _mockEmailQueue.Verify(e => e.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private Camp CreateCampWithOrganizer() =>
        TestEntities.CampWithOrganizer(_campId, _organizerUserId, _organizerId, "Summer Camp 2026");

    // === RecordManualPaymentAsync Tests ===

    private Invoice SetupRecordPaymentScenario(InvoiceStatus status)
    {
        var invoice = CreateInvoiceWithStatus(status);
        _mockInvoiceRepo
            .Setup(r => r.GetByIdWithApplicationAsync(_invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(invoice);

        _mockPaymentRepo
            .Setup(r => r.AddAsync(It.IsAny<Payment>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Payment p, CancellationToken _) => p);

        _mockEmailQueue
            .Setup(e => e.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        return invoice;
    }

    /// <summary>No payment was recorded, nothing saved, no confirmation sent.</summary>
    private void AssertNoPaymentRecorded()
    {
        _mockPaymentRepo.Verify(r => r.AddAsync(It.IsAny<Payment>(), It.IsAny<CancellationToken>()), Times.Never);
        AssertInvoiceUntouched();
    }

    // Issued: regression (payments#16) — an invoice handed to the parent outside the system (downloaded PDF) could not
    // be marked paid without e-mailing it to the parent first.
    [TestCase(InvoiceStatus.Issued)]
    [TestCase(InvoiceStatus.Sent)]
    [TestCase(InvoiceStatus.Overdue)]
    public async Task RecordManualPaymentAsync_PayableInvoice_RecordsPaymentMarksPaidAndConfirms(InvoiceStatus status)
    {
        // Arrange
        var invoice = SetupRecordPaymentScenario(status);
        Payment? payment = null;
        _mockPaymentRepo
            .Setup(r => r.AddAsync(It.IsAny<Payment>(), It.IsAny<CancellationToken>()))
            .Callback<Payment, CancellationToken>((p, _) => payment = p)
            .ReturnsAsync((Payment p, CancellationToken _) => p);
        EmailMessage? sent = null;
        _mockEmailQueue
            .Setup(e => e.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((m, _) => sent = m)
            .ReturnsAsync(true);

        // Act
        var (response, error, statusCode) = await _service.RecordManualPaymentAsync(_invoiceId, _organizerUserId, 1500m, null, false);

        // Assert
        Assert.That(statusCode, Is.EqualTo(201), error);
        Assert.Multiple(() =>
        {
            Assert.That(payment!.InvoiceId, Is.EqualTo(_invoiceId));
            Assert.That(payment.Amount, Is.EqualTo(1500m));
            Assert.That(payment.Status, Is.EqualTo(PaymentStatus.Paid));
            Assert.That(payment.PaymentMethod, Is.EqualTo(PaymentMethod.Manual));
            Assert.That(payment.RecordedByUserId, Is.EqualTo(_organizerUserId));
            Assert.That(response!.PaymentId, Is.EqualTo(payment.Id));
            Assert.That(response.InvoiceId, Is.EqualTo(_invoiceId));
            Assert.That(response.Amount, Is.EqualTo(1500m));
            Assert.That(response.Currency, Is.EqualTo("CZK"));
            Assert.That(response.Status, Is.EqualTo(PaymentStatus.Paid));
            Assert.That(response.PaymentMethod, Is.EqualTo(PaymentMethod.Manual));
            Assert.That(response.RecordedByUserId, Is.EqualTo(_organizerUserId));
            Assert.That(response.PaidAt, Is.EqualTo(Now), "without paidAt the payment is dated now");
            Assert.That(invoice.Status, Is.EqualTo(InvoiceStatus.Paid));
            Assert.That(invoice.PaidAt, Is.EqualTo(Now));
            Assert.That(invoice.UpdatedAt, Is.EqualTo(Now));
            Assert.That(sent!.TemplateCode, Is.EqualTo("payment_confirmed"));
            Assert.That(sent.To, Is.EqualTo("parent@example.com"));
            Assert.That(sent.Subject, Does.Contain("Summer Camp 2026"));
            Assert.That(sent.Body, Is.EqualTo("Vaše platba ve výši 1 500,00 Kč (Summer Camp 2026) byla potvrzena."));
        });
        _mockInvoiceRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task RecordManualPaymentAsync_WithCustomPaidAt_UsesProvidedDate()
    {
        // Arrange
        SetupRecordPaymentScenario(InvoiceStatus.Sent);
        var customPaidAt = new DateTime(2026, 1, 15, 10, 0, 0, DateTimeKind.Utc);

        // Act
        var (response, error, statusCode) = await _service.RecordManualPaymentAsync(
            _invoiceId, _organizerUserId, 1500m, customPaidAt, false);

        // Assert
        Assert.That(statusCode, Is.EqualTo(201), error);
        Assert.That(response!.PaidAt, Is.EqualTo(customPaidAt));
    }

    // D-122: the tool of an assistant records what is still due, so the amount is read from the invoice inside the transaction and the caller names neither the amount nor the day.
    [TestCase(InvoiceStatus.Issued, 0, 1500)]
    [TestCase(InvoiceStatus.Sent, 0, 1500)]
    [TestCase(InvoiceStatus.PartiallyPaid, 400, 1100)]
    [TestCase(InvoiceStatus.Overdue, 1000, 500)]
    public async Task RecordPaymentOfAmountDueAsync_RecordsTheWholeOfWhatIsStillDue_AsReceivedNow(InvoiceStatus status, int alreadyPaid, int expectedAmount)
    {
        var invoice = SetupRecordPaymentScenario(status);
        invoice.PaidAmount = alreadyPaid;
        Payment? payment = null;
        _mockPaymentRepo
            .Setup(r => r.AddAsync(It.IsAny<Payment>(), It.IsAny<CancellationToken>()))
            .Callback<Payment, CancellationToken>((p, _) => payment = p)
            .ReturnsAsync((Payment p, CancellationToken _) => p);

        var (response, error, statusCode) = await _service.RecordPaymentOfAmountDueAsync(_invoiceId, _organizerUserId, false);

        Assert.That(statusCode, Is.EqualTo(201), error);
        Assert.Multiple(() =>
        {
            Assert.That(payment!.Amount, Is.EqualTo(expectedAmount));
            Assert.That(response!.Amount, Is.EqualTo(expectedAmount));
            Assert.That(response.PaidAt, Is.EqualTo(Now), "the payment is dated now");
            Assert.That((invoice.Status, invoice.PaidAmount), Is.EqualTo((InvoiceStatus.Paid, 1500m)), "the whole sum is paid");
        });
    }

    [TestCase(InvoiceStatus.Paid)]
    [TestCase(InvoiceStatus.Cancelled)]
    [TestCase(InvoiceStatus.Draft)]
    public async Task RecordPaymentOfAmountDueAsync_InvoiceThatTakesNoPayment_IsRefusedWithTheMessageOfItsStatus_AndRecordsNothing(InvoiceStatus status)
    {
        SetupRecordPaymentScenario(status);

        var (response, error, statusCode) = await _service.RecordPaymentOfAmountDueAsync(_invoiceId, _organizerUserId, false);

        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Null);
            Assert.That(statusCode, Is.EqualTo(400));
            Assert.That(error, Does.StartWith("Platby lze zaznamenat pouze pro faktury se stavem"));
        });
        AssertNoPaymentRecorded();
    }

    [TestCase(InvoiceStatus.Sent, 1500, 1500)]
    [TestCase(InvoiceStatus.Overdue, 0, 0)]
    public async Task RecordPaymentOfAmountDueAsync_PayableInvoiceWithNothingStillDue_IsRefused_AndRecordsNothing(InvoiceStatus status, int alreadyPaid, int amount)
    {
        var invoice = SetupRecordPaymentScenario(status);
        invoice.Amount = amount;
        invoice.PaidAmount = alreadyPaid;

        var (response, error, statusCode) = await _service.RecordPaymentOfAmountDueAsync(_invoiceId, _organizerUserId, false);

        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Null);
            Assert.That((statusCode, error), Is.EqualTo((400, "Na faktuře nezbývá nic k úhradě.")));
        });
        AssertNoPaymentRecorded();
    }

    [Test]
    public async Task RecordPaymentOfAmountDueAsync_OnlyTheOwnerOfTheEventRecords()
    {
        SetupRecordPaymentScenario(InvoiceStatus.Sent);

        var (response, _, statusCode) = await _service.RecordPaymentOfAmountDueAsync(_invoiceId, Guid.NewGuid(), false);

        Assert.That((response, statusCode), Is.EqualTo(((RecordPaymentResponse?)null, 403)));
        AssertNoPaymentRecorded();
    }

    [Test]
    public async Task RecordManualPaymentAsync_InvoiceNotFound_Returns404AndRecordsNothing()
    {
        // Arrange
        _mockInvoiceRepo
            .Setup(r => r.GetByIdWithApplicationAsync(_invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Invoice?)null);

        // Act
        var (response, error, statusCode) = await _service.RecordManualPaymentAsync(_invoiceId, _organizerUserId, 1500m, null, false);

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Faktura nenalezena."));
        Assert.That(statusCode, Is.EqualTo(404));
        AssertNoPaymentRecorded();
    }

    [TestCase(true, false, 201, Description = "organizer of the camp")]
    [TestCase(false, true, 403, Description = "the admin only reads (D-050)")]
    [TestCase(false, false, 403, Description = "another organizer")]
    public async Task RecordManualPaymentAsync_OnlyOwnerCanRecord(bool isOwner, bool isAdmin, int expectedStatus)
    {
        // Arrange
        var invoice = SetupRecordPaymentScenario(InvoiceStatus.Sent);
        var userId = isOwner ? _organizerUserId : Guid.NewGuid();

        // Act
        var (response, error, statusCode) = await _service.RecordManualPaymentAsync(_invoiceId, userId, 1500m, null, isAdmin);

        // Assert
        Assert.That(statusCode, Is.EqualTo(expectedStatus));
        if (expectedStatus == 201)
        {
            Assert.That(response!.RecordedByUserId, Is.EqualTo(userId));
            Assert.That(invoice.Status, Is.EqualTo(InvoiceStatus.Paid));
        }
        else
        {
            Assert.That(response, Is.Null);
            Assert.That(error, Is.EqualTo(isAdmin ? ResourceAccess.AdminCannotAct : "Nemáte oprávnění zaznamenávat platby pro tuto fakturu."));
            Assert.That(invoice.Status, Is.EqualTo(InvoiceStatus.Sent));
            AssertNoPaymentRecorded();
        }
    }

    [TestCase(InvoiceStatus.Draft)]
    [TestCase(InvoiceStatus.Paid)]
    [TestCase(InvoiceStatus.Cancelled)]
    public async Task RecordManualPaymentAsync_NotPayableStatus_Returns400AndRecordsNothing(InvoiceStatus status)
    {
        // Arrange
        var invoice = SetupRecordPaymentScenario(status);

        // Act
        var (response, error, statusCode) = await _service.RecordManualPaymentAsync(_invoiceId, _organizerUserId, 1500m, null, false);

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Platby lze zaznamenat pouze pro faktury se stavem 'Vystaveno', 'Odesláno', 'Částečně uhrazeno' nebo 'Po splatnosti'."));
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(invoice.Status, Is.EqualTo(status));
        AssertNoPaymentRecorded();
    }

    // Invoice amount 1500 Kč, tolerance ±1 Kč (rounding on the parent's side). D-053 replaced "the full amount only"
    // (D-017): a smaller payment is a partial one, a larger one than the amount due (+1 Kč) is refused.
    [TestCase(1499, 201, null, InvoiceStatus.Paid)]
    [TestCase(1500, 201, null, InvoiceStatus.Paid)]
    [TestCase(1501, 201, null, InvoiceStatus.Paid)]
    [TestCase(1498, 201, null, InvoiceStatus.PartiallyPaid)]
    [TestCase(0.01, 201, null, InvoiceStatus.PartiallyPaid)]
    [TestCase(1502, 400, "Částka platby 1 502,00 Kč převyšuje zbývající částku k úhradě 1 500,00 Kč (tolerance ±1 Kč).", InvoiceStatus.Sent)]
    [TestCase(2000, 400, "Částka platby 2 000,00 Kč převyšuje zbývající částku k úhradě 1 500,00 Kč (tolerance ±1 Kč).", InvoiceStatus.Sent)]
    [TestCase(0, 400, "Částka platby musí být větší než nula.", InvoiceStatus.Sent)]
    [TestCase(-10, 400, "Částka platby musí být větší než nula.", InvoiceStatus.Sent)]
    public async Task RecordManualPaymentAsync_AmountUpToTheAmountDueWithinOneCrown(decimal amount, int expectedStatus, string? expectedError,
        InvoiceStatus expectedInvoiceStatus)
    {
        // Arrange
        var invoice = SetupRecordPaymentScenario(InvoiceStatus.Sent);

        // Act
        var (response, error, statusCode) = await _service.RecordManualPaymentAsync(_invoiceId, _organizerUserId, amount, null, false);

        // Assert
        Assert.That(statusCode, Is.EqualTo(expectedStatus));
        Assert.That(error, Is.EqualTo(expectedError));
        Assert.That(invoice.Status, Is.EqualTo(expectedInvoiceStatus));
        if (expectedStatus == 201)
        {
            Assert.That(response!.Amount, Is.EqualTo(amount));
            Assert.That(response.InvoiceStatus, Is.EqualTo(expectedInvoiceStatus));
            Assert.That(invoice.PaidAmount, Is.EqualTo(amount));
        }
        else
        {
            Assert.That(invoice.PaidAmount, Is.EqualTo(0m));
            AssertNoPaymentRecorded();
        }
    }

    // D-053: an advance and the rest - two payments, the first leaves PartiallyPaid, the second settles the invoice.
    [Test]
    public async Task RecordManualPaymentAsync_AdvanceThenTheRest_PartiallyPaidThenPaid()
    {
        // Arrange
        var invoice = SetupRecordPaymentScenario(InvoiceStatus.Sent);
        var advanceDate = new DateTime(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc);
        var sent = new List<EmailMessage>();
        _mockEmailQueue
            .Setup(e => e.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((m, _) => sent.Add(m))
            .ReturnsAsync(true);

        // Act
        var (advance, advanceError, advanceStatus) = await _service.RecordManualPaymentAsync(_invoiceId, _organizerUserId, 500m, advanceDate, false);
        var afterAdvance = (invoice.Status, invoice.PaidAmount, invoice.PaidAt);
        var (rest, restError, restStatus) = await _service.RecordManualPaymentAsync(_invoiceId, _organizerUserId, 1000m, null, false);

        // Assert
        Assert.That(advanceStatus, Is.EqualTo(201), advanceError);
        Assert.That(restStatus, Is.EqualTo(201), restError);
        Assert.Multiple(() =>
        {
            Assert.That(afterAdvance, Is.EqualTo((InvoiceStatus.PartiallyPaid, 500m, (DateTime?)null)), "a partial payment does not settle the invoice");
            Assert.That(advance!.InvoiceStatus, Is.EqualTo(InvoiceStatus.PartiallyPaid));
            Assert.That(advance.InvoicePaidAmount, Is.EqualTo(500m));
            Assert.That(advance.InvoiceAmountDue, Is.EqualTo(1000m));
            Assert.That(advance.InvoicePaidAt, Is.Null);
            Assert.That(invoice.Status, Is.EqualTo(InvoiceStatus.Paid));
            Assert.That(invoice.PaidAmount, Is.EqualTo(1500m));
            Assert.That(invoice.PaidAt, Is.EqualTo(Now), "the date of the payment that settled it");
            Assert.That(rest!.InvoiceStatus, Is.EqualTo(InvoiceStatus.Paid));
            Assert.That(rest.InvoiceAmountDue, Is.EqualTo(0m));
            Assert.That(rest.InvoicePaidAt, Is.EqualTo(Now));
            Assert.That(sent[0].Body, Is.EqualTo("Vaše platba ve výši 500,00 Kč (Summer Camp 2026) byla potvrzena. Zbývá uhradit 1 000,00 Kč."));
            Assert.That(sent[1].Body, Is.EqualTo("Vaše platba ve výši 1 000,00 Kč (Summer Camp 2026) byla potvrzena."));
        });
        _mockPaymentRepo.Verify(r => r.AddAsync(It.IsAny<Payment>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    // D-053: after an advance only the rest (+1 Kč) can be paid; a larger amount is refused and nothing changes.
    [Test]
    public async Task RecordManualPaymentAsync_MoreThanTheRest_Returns400AndKeepsTheInvoice()
    {
        var invoice = SetupRecordPaymentScenario(InvoiceStatus.PartiallyPaid);
        invoice.PaidAmount = 1000m;

        var (response, error, statusCode) = await _service.RecordManualPaymentAsync(_invoiceId, _organizerUserId, 502m, null, false);

        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Částka platby 502,00 Kč převyšuje zbývající částku k úhradě 500,00 Kč (tolerance ±1 Kč)."));
        Assert.That((invoice.Status, invoice.PaidAmount), Is.EqualTo((InvoiceStatus.PartiallyPaid, 1000m)));
        AssertNoPaymentRecorded();
    }

    // D-053: "po splatnosti" holds for a partially paid invoice too - a partial payment leaves it Overdue.
    [TestCase(400, InvoiceStatus.Overdue)]
    [TestCase(1000, InvoiceStatus.Paid)]
    public async Task RecordManualPaymentAsync_OverdueInvoice_StaysOverdueUntilSettled(decimal amount, InvoiceStatus expected)
    {
        var invoice = SetupRecordPaymentScenario(InvoiceStatus.Overdue);
        invoice.PaidAmount = 500m;

        var (_, error, statusCode) = await _service.RecordManualPaymentAsync(_invoiceId, _organizerUserId, amount, null, false);

        Assert.That(statusCode, Is.EqualTo(201), error);
        Assert.That(invoice.Status, Is.EqualTo(expected));
        Assert.That(invoice.PaidAmount, Is.EqualTo(500m + amount));
    }

    // === CancelInvoiceAsync Tests ===

    private Invoice SetupCancelInvoiceScenario(InvoiceStatus status)
    {
        var invoice = CreateInvoiceWithStatus(status);
        _mockInvoiceRepo
            .Setup(r => r.GetByIdWithApplicationAsync(_invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(invoice);

        _mockEmailQueue
            .Setup(e => e.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        return invoice;
    }

    [TestCase(InvoiceStatus.Draft)]
    [TestCase(InvoiceStatus.Issued)]
    public async Task CancelInvoiceAsync_InvoiceNotYetSent_CancelsWithoutNotifyingParent(InvoiceStatus status)
    {
        // Arrange — the parent never received this invoice, so no cancellation e-mail (and no e-mail history)
        var invoice = SetupCancelInvoiceScenario(status);

        // Act
        var (response, error, statusCode) = await _service.CancelInvoiceAsync(
            _invoiceId, _organizerUserId, "No longer needed", false);

        // Assert
        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(invoice.Status, Is.EqualTo(InvoiceStatus.Cancelled));
            Assert.That(invoice.CancelledAt, Is.EqualTo(Now));
            Assert.That(invoice.UpdatedAt, Is.EqualTo(invoice.CancelledAt));
            Assert.That(response!.InvoiceId, Is.EqualTo(_invoiceId));
            Assert.That(response.Status, Is.EqualTo(InvoiceStatus.Cancelled));
            Assert.That(response.CancelledAt, Is.EqualTo(invoice.CancelledAt));
            Assert.That(response.CancelReason, Is.EqualTo("No longer needed"));
            Assert.That(response.Amount, Is.EqualTo(1500m));
            Assert.That(response.Currency, Is.EqualTo("CZK"));
        });
        _mockInvoiceRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        _mockEmailQueue.Verify(e => e.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Never);
        _mockApplicationEmailLogRepo.Verify(x => x.AddAsync(It.IsAny<ApplicationEmailLog>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task CancelInvoiceAsync_SentInvoice_Returns200AndSendsEmail()
    {
        // Arrange
        SetupCancelInvoiceScenario(InvoiceStatus.Sent);

        // Act
        var (response, error, statusCode) = await _service.CancelInvoiceAsync(
            _invoiceId, _organizerUserId, "Cancelled by organizer", false);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Not.Null);
            Assert.That(statusCode, Is.EqualTo(200));
            Assert.That(response!.Status, Is.EqualTo(InvoiceStatus.Cancelled));
        });

        _mockEmailQueue.Verify(
            e => e.PublishEmailAsync(
                It.Is<EmailMessage>(m =>
                    m.TemplateCode == "invoice_cancelled" &&
                    m.To == "parent@example.com" &&
                    m.Subject.Contains("stornována")),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Test]
    public async Task CancelInvoiceAsync_OverdueInvoice_Returns200AndSendsEmail()
    {
        // Arrange
        SetupCancelInvoiceScenario(InvoiceStatus.Overdue);

        // Act
        var (response, error, statusCode) = await _service.CancelInvoiceAsync(
            _invoiceId, _organizerUserId, null, false);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Not.Null);
            Assert.That(statusCode, Is.EqualTo(200));
            Assert.That(response!.Status, Is.EqualTo(InvoiceStatus.Cancelled));
        });

        _mockEmailQueue.Verify(
            e => e.PublishEmailAsync(
                It.Is<EmailMessage>(m => m.TemplateCode == "invoice_cancelled"),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Test]
    public async Task CancelInvoiceAsync_InvoiceNotFound_Returns404AndChangesNothing()
    {
        // Arrange
        _mockInvoiceRepo
            .Setup(r => r.GetByIdWithApplicationAsync(_invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Invoice?)null);

        // Act
        var (response, error, statusCode) = await _service.CancelInvoiceAsync(_invoiceId, _organizerUserId, null, false);

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Faktura nenalezena."));
        Assert.That(statusCode, Is.EqualTo(404));
        AssertInvoiceUntouched();
    }

    [TestCase(true, false, 200, Description = "organizer of the camp")]
    [TestCase(false, true, 403, Description = "the admin only reads (D-050)")]
    [TestCase(false, false, 403, Description = "another organizer")]
    public async Task CancelInvoiceAsync_OnlyOwnerCanCancel(bool isOwner, bool isAdmin, int expectedStatus)
    {
        // Arrange
        var invoice = SetupCancelInvoiceScenario(InvoiceStatus.Draft);

        // Act
        var (response, error, statusCode) = await _service.CancelInvoiceAsync(
            _invoiceId, isOwner ? _organizerUserId : Guid.NewGuid(), null, isAdmin);

        // Assert
        Assert.That(statusCode, Is.EqualTo(expectedStatus));
        if (expectedStatus == 200)
        {
            Assert.That(response!.Status, Is.EqualTo(InvoiceStatus.Cancelled));
            Assert.That(invoice.Status, Is.EqualTo(InvoiceStatus.Cancelled));
        }
        else
        {
            Assert.That(response, Is.Null);
            Assert.That(error, Is.EqualTo(isAdmin ? ResourceAccess.AdminCannotAct : "Nemáte oprávnění stornovat tuto fakturu."));
            Assert.That(invoice.Status, Is.EqualTo(InvoiceStatus.Draft));
            AssertInvoiceUntouched();
        }
    }

    [TestCase(InvoiceStatus.Paid, 0, "Nelze stornovat uhrazenou fakturu.")]
    [TestCase(InvoiceStatus.Cancelled, 0, "Faktura je již stornována.")]
    [TestCase(InvoiceStatus.PartiallyPaid, 500, "Nelze stornovat fakturu, ke které je zaznamenaná platba. Nejdřív platby vraťte.")]
    [TestCase(InvoiceStatus.Overdue, 500, "Nelze stornovat fakturu, ke které je zaznamenaná platba. Nejdřív platby vraťte.",
        Description = "D-053: an overdue invoice with a partial payment")]
    public async Task CancelInvoiceAsync_PaidOrCancelledInvoice_Returns400AndKeepsIt(InvoiceStatus status, decimal paidAmount, string expectedError)
    {
        // Arrange
        var invoice = SetupCancelInvoiceScenario(status);
        invoice.PaidAmount = paidAmount;

        // Act
        var (response, error, statusCode) = await _service.CancelInvoiceAsync(_invoiceId, _organizerUserId, null, false);

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(expectedError));
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(invoice.Status, Is.EqualTo(status));
        AssertInvoiceUntouched();
    }

    [Test]
    public async Task CancelInvoiceAsync_NullCancelReason_ReturnsNullCancelReason()
    {
        // Arrange
        SetupCancelInvoiceScenario(InvoiceStatus.Draft);

        // Act
        var (response, error, statusCode) = await _service.CancelInvoiceAsync(
            _invoiceId, _organizerUserId, null, false);

        // Assert
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.CancelReason, Is.Null);
    }

    [Test]
    public async Task CancelInvoiceAsync_SentInvoice_EmailContainsCancelReason()
    {
        // Arrange
        SetupCancelInvoiceScenario(InvoiceStatus.Sent);
        EmailMessage? capturedEmail = null;
        _mockEmailQueue
            .Setup(e => e.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((msg, _) => capturedEmail = msg)
            .ReturnsAsync(true);

        // Act
        await _service.CancelInvoiceAsync(
            _invoiceId, _organizerUserId, "Duplicate invoice", false);

        // Assert
        Assert.That(capturedEmail, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(capturedEmail!.Body, Does.Contain("Duplicate invoice"));
            Assert.That(capturedEmail.CorrelationId, Is.EqualTo(_invoiceId));
            Assert.That(capturedEmail.Subject, Does.Contain("Summer Camp 2026"));
        });
    }

    [Test]
    public async Task CancelInvoiceAsync_SentInvoice_EmailBodyWithoutReasonWhenNull()
    {
        // Arrange
        SetupCancelInvoiceScenario(InvoiceStatus.Sent);
        EmailMessage? capturedEmail = null;
        _mockEmailQueue
            .Setup(e => e.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((msg, _) => capturedEmail = msg)
            .ReturnsAsync(true);

        // Act
        await _service.CancelInvoiceAsync(
            _invoiceId, _organizerUserId, null, false);

        // Assert
        Assert.That(capturedEmail, Is.Not.Null);
        Assert.That(capturedEmail!.Body, Does.Not.Contain("Reason:"));
    }

    [Test]
    public async Task CancelInvoiceAsync_ResponseContainsCorrectFields()
    {
        // Arrange
        SetupCancelInvoiceScenario(InvoiceStatus.Issued);

        // Act
        var (response, error, statusCode) = await _service.CancelInvoiceAsync(
            _invoiceId, _organizerUserId, "Test reason", false);

        // Assert
        Assert.That(response, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(response!.InvoiceId, Is.EqualTo(_invoiceId));
            Assert.That(response.ApplicationId, Is.EqualTo(_applicationId));
            Assert.That(response.InvoiceNumber, Is.EqualTo("INV-2026-00001"));
            Assert.That(response.Amount, Is.EqualTo(1500m));
            Assert.That(response.Currency, Is.EqualTo("CZK"));
            Assert.That(response.VariableSymbol, Is.EqualTo("12345"));
            Assert.That(response.Status, Is.EqualTo(InvoiceStatus.Cancelled));
            Assert.That(response.CancelReason, Is.EqualTo("Test reason"));
        });
    }

    // === RefundPaymentAsync Tests ===

    private Payment CreatePaidPayment()
    {
        return new Payment
        {
            Id = Guid.NewGuid(),
            InvoiceId = _invoiceId,
            Amount = 1500m,
            Currency = "CZK",
            Status = PaymentStatus.Paid,
            PaymentMethod = PaymentMethod.Manual,
            PaidAt = Now.AddDays(-1),
            RecordedByUserId = _organizerUserId,
            CreatedAt = Now.AddDays(-1),
            UpdatedAt = Now.AddDays(-1)
        };
    }

    private (Invoice Invoice, Payment? Payment) SetupRefundScenario(InvoiceStatus invoiceStatus, PaymentStatus? paymentStatus = PaymentStatus.Paid)
    {
        var invoice = CreateInvoiceWithStatus(invoiceStatus);
        _mockInvoiceRepo
            .Setup(r => r.GetByIdWithApplicationAsync(_invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(invoice);
        Payment? payment = null;
        if (paymentStatus.HasValue)
        {
            payment = CreatePaidPayment();
            payment.Status = paymentStatus.Value;
        }
        _mockPaymentRepo
            .Setup(r => r.GetAllByInvoiceIdAsync(_invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(payment is null ? [] : [payment]);
        _mockEmailQueue
            .Setup(e => e.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        return (invoice, payment);
    }

    /// <summary>The payment stays as it was: nothing saved, nobody notified.</summary>
    private void AssertNothingRefunded()
    {
        _mockPaymentRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        _mockEmailQueue.Verify(e => e.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task RefundPaymentAsync_PaidInvoice_RefundsPaymentReopensInvoiceAndNotifiesParent()
    {
        // Arrange
        var (invoice, payment) = SetupRefundScenario(InvoiceStatus.Paid);
        EmailMessage? sent = null;
        _mockEmailQueue
            .Setup(e => e.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((m, _) => sent = m)
            .ReturnsAsync(true);

        // Act
        var (response, error, statusCode) = await _service.RefundPaymentAsync(
            _invoiceId, _organizerUserId, "Customer requested refund", false);

        // Assert
        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(payment!.Status, Is.EqualTo(PaymentStatus.Refunded));
            Assert.That(payment.RefundedAt, Is.EqualTo(Now));
            Assert.That(payment.RefundReason, Is.EqualTo("Customer requested refund"));
            Assert.That(invoice.Status, Is.EqualTo(InvoiceStatus.Sent), "the refunded invoice is open again");
            Assert.That(invoice.PaidAt, Is.Null);
            Assert.That(response!.InvoiceId, Is.EqualTo(_invoiceId));
            Assert.That(response.Status, Is.EqualTo(PaymentStatus.Refunded));
            Assert.That(response.RefundedAt, Is.EqualTo(payment.RefundedAt));
            Assert.That(response.RefundReason, Is.EqualTo("Customer requested refund"));
            Assert.That(response.Amount, Is.EqualTo(1500m));
            Assert.That(response.Currency, Is.EqualTo("CZK"));
            Assert.That(response.PaymentMethod, Is.EqualTo(PaymentMethod.Manual));
            Assert.That(response.PaidAt, Is.EqualTo(payment.PaidAt));
            Assert.That(response.RecordedByUserId, Is.EqualTo(_organizerUserId));
            Assert.That(sent!.TemplateCode, Is.EqualTo("payment_refunded"));
            Assert.That(sent.To, Is.EqualTo("parent@example.com"));
            Assert.That(sent.Subject, Does.Contain("Summer Camp 2026"));
        });
        _mockPaymentRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    private Payment PaymentOf(decimal amount, DateTime createdAt, PaymentStatus status = PaymentStatus.Paid) => new()
    {
        Id = Guid.NewGuid(),
        InvoiceId = _invoiceId,
        Amount = amount,
        Currency = "CZK",
        Status = status,
        PaymentMethod = PaymentMethod.Manual,
        PaidAt = createdAt,
        RecordedByUserId = _organizerUserId,
        CreatedAt = createdAt,
        UpdatedAt = createdAt
    };

    /// <summary>An invoice of 1500 Kč with an advance of 500 Kč and the rest of 1000 Kč (D-053).</summary>
    private (Invoice Invoice, Payment Advance, Payment Balance) SetupTwoPaymentsScenario(InvoiceStatus status = InvoiceStatus.Paid)
    {
        var (invoice, _) = SetupRefundScenario(status, paymentStatus: null);
        invoice.PaidAmount = 1500m;
        invoice.PaidAt = Now.AddDays(-1);
        var advance = PaymentOf(500m, Now.AddDays(-10));
        var rest = PaymentOf(1000m, Now.AddDays(-1));
        _mockPaymentRepo
            .Setup(r => r.GetAllByInvoiceIdAsync(_invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync([advance, rest]);
        return (invoice, advance, rest);
    }

    // D-053: the organizer chooses which payment was returned; the paid sum decides the invoice's state again.
    [Test]
    public async Task RefundPaymentAsync_ChosenPaymentOfSeveral_RefundsItAndLeavesTheInvoicePartiallyPaid()
    {
        var (invoice, advance, rest) = SetupTwoPaymentsScenario();
        EmailMessage? sent = null;
        _mockEmailQueue
            .Setup(e => e.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((m, _) => sent = m)
            .ReturnsAsync(true);

        var (response, error, statusCode) = await _service.RefundPaymentAsync(_invoiceId, _organizerUserId, null, false, advance.Id);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(advance.Status, Is.EqualTo(PaymentStatus.Refunded));
            Assert.That(rest.Status, Is.EqualTo(PaymentStatus.Paid));
            Assert.That(response!.PaymentId, Is.EqualTo(advance.Id));
            Assert.That(response.Amount, Is.EqualTo(500m));
            Assert.That(response.InvoiceStatus, Is.EqualTo(InvoiceStatus.PartiallyPaid));
            Assert.That(response.InvoicePaidAmount, Is.EqualTo(1000m));
            Assert.That(response.InvoiceAmountDue, Is.EqualTo(500m));
            Assert.That(invoice.Status, Is.EqualTo(InvoiceStatus.PartiallyPaid));
            Assert.That(invoice.PaidAmount, Is.EqualTo(1000m));
            Assert.That(invoice.PaidAt, Is.Null);
            Assert.That(sent!.Body, Does.Contain("500,00 Kč"), "the e-mail names the refunded payment, not the invoice");
        });
    }

    // Without a chosen payment the newest paid one is refunded (the API before D-053 sent none).
    [Test]
    public async Task RefundPaymentAsync_NoPaymentChosen_RefundsTheNewestPaidPayment()
    {
        var (invoice, advance, rest) = SetupTwoPaymentsScenario();

        var (response, error, statusCode) = await _service.RefundPaymentAsync(_invoiceId, _organizerUserId, null, false);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(response!.PaymentId, Is.EqualTo(rest.Id));
        Assert.That(advance.Status, Is.EqualTo(PaymentStatus.Paid));
        Assert.That((invoice.Status, invoice.PaidAmount), Is.EqualTo((InvoiceStatus.PartiallyPaid, 500m)));
    }

    // An overdue invoice stays overdue after a refund (D-053); nothing paid any more on a Paid one makes it Sent again.
    [TestCase(InvoiceStatus.Overdue, InvoiceStatus.Overdue)]
    [TestCase(InvoiceStatus.Paid, InvoiceStatus.Sent)]
    public async Task RefundPaymentAsync_LastPaidPayment_StatusFollowsThePaidSum(InvoiceStatus before, InvoiceStatus after)
    {
        var (invoice, payment) = SetupRefundScenario(before);
        invoice.PaidAmount = payment!.Amount;

        var (_, error, statusCode) = await _service.RefundPaymentAsync(_invoiceId, _organizerUserId, null, false, payment.Id);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That((invoice.Status, invoice.PaidAmount), Is.EqualTo((after, 0m)));
    }

    // The chosen payment must be a paid payment of this invoice: another invoice's payment is not found here.
    [Test]
    public async Task RefundPaymentAsync_PaymentOfAnotherInvoice_Returns404AndRefundsNothing()
    {
        var (invoice, advance, rest) = SetupTwoPaymentsScenario();

        var (response, error, statusCode) = await _service.RefundPaymentAsync(_invoiceId, _organizerUserId, null, false, Guid.NewGuid());

        Assert.That(statusCode, Is.EqualTo(404));
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Platba u této faktury nenalezena."));
        Assert.That((advance.Status, rest.Status, invoice.PaidAmount), Is.EqualTo((PaymentStatus.Paid, PaymentStatus.Paid, 1500m)));
        AssertNothingRefunded();
    }

    [Test]
    public async Task RefundPaymentAsync_ChosenPaymentAlreadyRefunded_Returns400AndRefundsNothing()
    {
        var (invoice, advance, _) = SetupTwoPaymentsScenario(InvoiceStatus.PartiallyPaid);
        advance.Status = PaymentStatus.Refunded;
        invoice.PaidAmount = 1000m;

        var (response, error, statusCode) = await _service.RefundPaymentAsync(_invoiceId, _organizerUserId, null, false, advance.Id);

        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Tato platba už byla vrácena."));
        Assert.That(invoice.PaidAmount, Is.EqualTo(1000m));
        AssertNothingRefunded();
    }

    [Test]
    public async Task RefundPaymentAsync_InvoiceNotFound_Returns404AndRefundsNothing()
    {
        // Arrange
        _mockInvoiceRepo
            .Setup(r => r.GetByIdWithApplicationAsync(_invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Invoice?)null);

        // Act
        var (response, error, statusCode) = await _service.RefundPaymentAsync(_invoiceId, _organizerUserId, null, false);

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Faktura nenalezena."));
        Assert.That(statusCode, Is.EqualTo(404));
        AssertNothingRefunded();
    }

    [TestCase(true, false, 200, Description = "organizer of the camp")]
    [TestCase(false, true, 403, Description = "the admin only reads (D-050)")]
    [TestCase(false, false, 403, Description = "another organizer")]
    public async Task RefundPaymentAsync_OnlyOwnerCanRefund(bool isOwner, bool isAdmin, int expectedStatus)
    {
        // Arrange
        var (_, payment) = SetupRefundScenario(InvoiceStatus.Paid);

        // Act
        var (response, error, statusCode) = await _service.RefundPaymentAsync(
            _invoiceId, isOwner ? _organizerUserId : Guid.NewGuid(), null, isAdmin);

        // Assert
        Assert.That(statusCode, Is.EqualTo(expectedStatus));
        if (expectedStatus == 200)
        {
            Assert.That(response!.Status, Is.EqualTo(PaymentStatus.Refunded));
            Assert.That(payment!.Status, Is.EqualTo(PaymentStatus.Refunded));
        }
        else
        {
            Assert.That(response, Is.Null);
            Assert.That(error, Is.EqualTo(isAdmin ? ResourceAccess.AdminCannotAct : "Nemáte oprávnění vracet platby za tuto fakturu."));
            Assert.That(payment!.Status, Is.EqualTo(PaymentStatus.Paid));
            AssertNothingRefunded();
        }
    }

    [TestCase(InvoiceStatus.Paid, null, Description = "no payment recorded")]
    [TestCase(InvoiceStatus.Sent, PaymentStatus.Unpaid)]
    [TestCase(InvoiceStatus.Sent, PaymentStatus.Refunded, Description = "a refund is never repeated")]
    public async Task RefundPaymentAsync_NoPaidPayment_Returns400AndRefundsNothing(InvoiceStatus invoiceStatus, PaymentStatus? paymentStatus)
    {
        // Arrange
        var (invoice, payment) = SetupRefundScenario(invoiceStatus, paymentStatus);

        // Act
        var (response, error, statusCode) = await _service.RefundPaymentAsync(_invoiceId, _organizerUserId, null, false);

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("K této faktuře nebyla nalezena uhrazená platba."));
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(invoice.Status, Is.EqualTo(invoiceStatus));
        Assert.That(payment?.Status, Is.EqualTo(paymentStatus));
        AssertNothingRefunded();
    }

    [Test]
    public async Task RefundPaymentAsync_NullRefundReason_ReturnsNullRefundReason()
    {
        // Arrange
        SetupRefundScenario(InvoiceStatus.Paid);

        // Act
        var (response, error, statusCode) = await _service.RefundPaymentAsync(
            _invoiceId, _organizerUserId, null, false);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Not.Null);
            Assert.That(response!.RefundReason, Is.Null);
        });
    }

    [Test]
    public async Task RefundPaymentAsync_EmailContainsRefundReason()
    {
        // Arrange
        SetupRefundScenario(InvoiceStatus.Paid);
        EmailMessage? capturedEmail = null;
        _mockEmailQueue
            .Setup(e => e.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((msg, _) => capturedEmail = msg)
            .ReturnsAsync(true);

        // Act
        await _service.RefundPaymentAsync(
            _invoiceId, _organizerUserId, "Duplicate payment", false);

        // Assert
        Assert.That(capturedEmail, Is.Not.Null);
        Assert.That(capturedEmail!.Body, Does.Contain("Duplicate payment"));
    }

    [Test]
    public async Task RefundPaymentAsync_EmailBodyWithoutReasonWhenNull()
    {
        // Arrange
        SetupRefundScenario(InvoiceStatus.Paid);
        EmailMessage? capturedEmail = null;
        _mockEmailQueue
            .Setup(e => e.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((msg, _) => capturedEmail = msg)
            .ReturnsAsync(true);

        // Act
        await _service.RefundPaymentAsync(
            _invoiceId, _organizerUserId, null, false);

        // Assert
        Assert.That(capturedEmail, Is.Not.Null);
        Assert.That(capturedEmail!.Body, Does.Not.Contain("Reason:"));
    }

    // ===== Template Rendering Integration tests =====

    [Test]
    public async Task RecordManualPaymentAsync_TemplateRendererSucceeds_UsesRenderedContent()
    {
        // Arrange
        var invoiceId = Guid.NewGuid();
        var invoice = new Invoice
        {
            Id = invoiceId,
            ApplicationId = _applicationId,
            InvoiceNumber = "INV-2026-00001",
            Amount = 3000m,
            Currency = "CZK",
            DueDate = Now.AddDays(14),
            Status = InvoiceStatus.Sent,
            IsGenerated = false,
            CreatedAt = Now,
            UpdatedAt = Now,
            Application = CreateApprovedApplication()
        };

        _mockInvoiceRepo.Setup(r => r.GetByIdWithApplicationAsync(invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(invoice);
        _mockPaymentRepo.Setup(r => r.AddAsync(It.IsAny<Payment>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Payment p, CancellationToken _) => p);

        EmailMessage? capturedEmail = null;
        _mockEmailQueue.Setup(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((m, _) => capturedEmail = m)
            .ReturnsAsync(true);

        _mockEmailTemplateRenderer.Setup(x => x.RenderAsync("payment_confirmed", _campId, It.IsAny<Dictionary<string, string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new Tabormat.Shared.DTOs.RenderedEmailResponse { Subject = "Rendered Payment", Body = "Rendered Payment Body" }, null, 200));

        // Act
        await _service.RecordManualPaymentAsync(invoiceId, _organizerUserId, 3000m, null, false);

        // Assert
        Assert.That(capturedEmail, Is.Not.Null);
        Assert.That(capturedEmail!.Subject, Is.EqualTo("Rendered Payment"));
        Assert.That(capturedEmail.Body, Is.EqualTo("Rendered Payment Body"));
    }

    [Test]
    public async Task RefundPaymentAsync_TemplateRendererSucceeds_UsesRenderedContent()
    {
        // Arrange
        var invoiceId = Guid.NewGuid();
        var paymentId = Guid.NewGuid();
        var invoice = new Invoice
        {
            Id = invoiceId,
            ApplicationId = _applicationId,
            InvoiceNumber = "INV-2026-00001",
            Amount = 3000m,
            Currency = "CZK",
            DueDate = Now.AddDays(14),
            Status = InvoiceStatus.Paid,
            PaidAt = Now,
            IsGenerated = false,
            CreatedAt = Now,
            UpdatedAt = Now,
            Application = CreateApprovedApplication()
        };
        var payment = new Payment
        {
            Id = paymentId,
            InvoiceId = invoiceId,
            Amount = 3000m,
            Currency = "CZK",
            Status = PaymentStatus.Paid,
            PaymentMethod = PaymentMethod.Manual,
            PaidAt = Now,
            RecordedByUserId = _organizerUserId,
            CreatedAt = Now,
            UpdatedAt = Now
        };

        _mockInvoiceRepo.Setup(r => r.GetByIdWithApplicationAsync(invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(invoice);
        _mockPaymentRepo.Setup(r => r.GetAllByInvoiceIdAsync(invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync([payment]);

        EmailMessage? capturedEmail = null;
        _mockEmailQueue.Setup(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((m, _) => capturedEmail = m)
            .ReturnsAsync(true);

        _mockEmailTemplateRenderer.Setup(x => x.RenderAsync("payment_refunded", _campId, It.IsAny<Dictionary<string, string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new Tabormat.Shared.DTOs.RenderedEmailResponse { Subject = "Rendered Refund", Body = "Rendered Refund Body" }, null, 200));

        // Act
        await _service.RefundPaymentAsync(invoiceId, _organizerUserId, "Test reason", false);

        // Assert
        Assert.That(capturedEmail, Is.Not.Null);
        Assert.That(capturedEmail!.Subject, Is.EqualTo("Rendered Refund"));
        Assert.That(capturedEmail.Body, Is.EqualTo("Rendered Refund Body"));
    }

    // Audit P9: the e-mails showed "4500.00" / "4500" (the culture of the container). The templates append „Kč“ or the
    // {{currency}} themselves, so the variables carry the cs-CZ number and the symbol. Run under the invariant culture,
    // the way the production container runs.
    private static async Task<Dictionary<string, string>> CaptureTemplateVariablesAsync(string templateCode, Guid campId, Func<Task> act, Mock<IEmailTemplateRenderer> renderer)
    {
        Dictionary<string, string>? captured = null;
        renderer.Setup(x => x.RenderAsync(templateCode, campId, It.IsAny<Dictionary<string, string>>(), It.IsAny<CancellationToken>()))
            .Callback<string, Guid, Dictionary<string, string>, CancellationToken>((_, _, variables, _) => captured = variables)
            .ReturnsAsync((null as Tabormat.Shared.DTOs.RenderedEmailResponse, "Template not found", 404));

        var previous = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        try
        {
            await act();
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = previous;
        }

        Assert.That(captured, Is.Not.Null, $"template {templateCode} was rendered");
        return captured!;
    }

    private Invoice CreateInvoiceOf4500(InvoiceStatus status) => new()
    {
        Id = Guid.NewGuid(),
        ApplicationId = _applicationId,
        InvoiceNumber = "INV-2026-00001",
        Amount = 4500m,
        Currency = "CZK",
        DueDate = Now.AddDays(14),
        Status = status,
        PaidAt = status == InvoiceStatus.Paid ? Now : null,
        CreatedAt = Now,
        UpdatedAt = Now,
        Application = CreateApprovedApplication()
    };

    [Test]
    public async Task RecordManualPaymentAsync_AmountVariableIsTheCzechNumberAndTheCurrencyKc()
    {
        var invoice = CreateInvoiceOf4500(InvoiceStatus.Sent);
        _mockInvoiceRepo.Setup(r => r.GetByIdWithApplicationAsync(invoice.Id, It.IsAny<CancellationToken>())).ReturnsAsync(invoice);
        _mockPaymentRepo.Setup(r => r.AddAsync(It.IsAny<Payment>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Payment p, CancellationToken _) => p);

        var variables = await CaptureTemplateVariablesAsync("payment_confirmed", _campId,
            () => _service.RecordManualPaymentAsync(invoice.Id, _organizerUserId, 4500m, null, false), _mockEmailTemplateRenderer);

        Assert.That(variables["amount"], Is.EqualTo("4 500,00"));
        Assert.That(variables["currency"], Is.EqualTo("Kč"));
    }

    [Test]
    public async Task RefundPaymentAsync_AmountVariableIsTheCzechNumberAndTheCurrencyKc()
    {
        var invoice = CreateInvoiceOf4500(InvoiceStatus.Paid);
        var payment = new Payment
        {
            Id = Guid.NewGuid(), InvoiceId = invoice.Id, Amount = 4500m, Currency = "CZK", Status = PaymentStatus.Paid,
            PaymentMethod = PaymentMethod.Manual, PaidAt = Now, RecordedByUserId = _organizerUserId, CreatedAt = Now, UpdatedAt = Now
        };
        _mockInvoiceRepo.Setup(r => r.GetByIdWithApplicationAsync(invoice.Id, It.IsAny<CancellationToken>())).ReturnsAsync(invoice);
        _mockPaymentRepo.Setup(r => r.GetAllByInvoiceIdAsync(invoice.Id, It.IsAny<CancellationToken>())).ReturnsAsync([payment]);

        var variables = await CaptureTemplateVariablesAsync("payment_refunded", _campId,
            () => _service.RefundPaymentAsync(invoice.Id, _organizerUserId, "Test reason", false), _mockEmailTemplateRenderer);

        Assert.That(variables["amount"], Is.EqualTo("4 500,00"));
        Assert.That(variables["currency"], Is.EqualTo("Kč"));
    }

    // ===== ApplicationEmailLog tests =====

    [Test]
    public async Task RecordManualPaymentAsync_LogsInvoiceEmailWithPaymentConfirmedTemplate()
    {
        // Arrange
        SetupRecordPaymentScenario(InvoiceStatus.Sent);

        ApplicationEmailLog? capturedLog = null;
        _mockApplicationEmailLogRepo.Setup(x => x.AddAsync(It.IsAny<ApplicationEmailLog>(), It.IsAny<CancellationToken>()))
            .Callback<ApplicationEmailLog, CancellationToken>((log, _) => capturedLog = log)
            .ReturnsAsync((ApplicationEmailLog log, CancellationToken _) => log);

        // Act
        await _service.RecordManualPaymentAsync(_invoiceId, _organizerUserId, 1500m, null, false);

        // Assert
        Assert.That(capturedLog, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(capturedLog!.ApplicationId, Is.EqualTo(_applicationId));
            Assert.That(capturedLog.EmailType, Is.EqualTo(ApplicationEmailType.Invoice));
            Assert.That(capturedLog.TemplateCode, Is.EqualTo("payment_confirmed"));
            Assert.That(capturedLog.SentByUserId, Is.EqualTo(_organizerUserId));
        });
        _mockApplicationEmailLogRepo.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task CancelInvoiceAsync_SentInvoice_LogsInvoiceEmailWithInvoiceCancelledTemplate()
    {
        // Arrange
        SetupCancelInvoiceScenario(InvoiceStatus.Sent);

        ApplicationEmailLog? capturedLog = null;
        _mockApplicationEmailLogRepo.Setup(x => x.AddAsync(It.IsAny<ApplicationEmailLog>(), It.IsAny<CancellationToken>()))
            .Callback<ApplicationEmailLog, CancellationToken>((log, _) => capturedLog = log)
            .ReturnsAsync((ApplicationEmailLog log, CancellationToken _) => log);

        // Act
        await _service.CancelInvoiceAsync(_invoiceId, _organizerUserId, "Test reason", false);

        // Assert
        Assert.That(capturedLog, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(capturedLog!.ApplicationId, Is.EqualTo(_applicationId));
            Assert.That(capturedLog.EmailType, Is.EqualTo(ApplicationEmailType.Invoice));
            Assert.That(capturedLog.TemplateCode, Is.EqualTo("invoice_cancelled"));
            Assert.That(capturedLog.SentByUserId, Is.EqualTo(_organizerUserId));
        });
        _mockApplicationEmailLogRepo.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task RefundPaymentAsync_LogsInvoiceEmailWithPaymentRefundedTemplate()
    {
        // Arrange
        SetupRefundScenario(InvoiceStatus.Paid);

        ApplicationEmailLog? capturedLog = null;
        _mockApplicationEmailLogRepo.Setup(x => x.AddAsync(It.IsAny<ApplicationEmailLog>(), It.IsAny<CancellationToken>()))
            .Callback<ApplicationEmailLog, CancellationToken>((log, _) => capturedLog = log)
            .ReturnsAsync((ApplicationEmailLog log, CancellationToken _) => log);

        // Act
        await _service.RefundPaymentAsync(_invoiceId, _organizerUserId, "Refund reason", false);

        // Assert
        Assert.That(capturedLog, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(capturedLog!.ApplicationId, Is.EqualTo(_applicationId));
            Assert.That(capturedLog.EmailType, Is.EqualTo(ApplicationEmailType.Invoice));
            Assert.That(capturedLog.TemplateCode, Is.EqualTo("payment_refunded"));
            Assert.That(capturedLog.SentByUserId, Is.EqualTo(_organizerUserId));
        });
        _mockApplicationEmailLogRepo.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    // === PublishEmailAsync Failure → No Email Log ===

    [Test]
    public async Task RecordManualPaymentAsync_PublishEmailFails_DoesNotLogEmail()
    {
        _mockInvoiceRepo
            .Setup(r => r.GetByIdWithApplicationAsync(_invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateInvoiceWithStatus(InvoiceStatus.Sent));
        _mockPaymentRepo
            .Setup(r => r.AddAsync(It.IsAny<Payment>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Payment p, CancellationToken _) => p);
        _mockEmailQueue
            .Setup(e => e.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Queue unavailable"));

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await _service.RecordManualPaymentAsync(_invoiceId, _organizerUserId, 1500m, null, false));

        _mockApplicationEmailLogRepo.Verify(
            x => x.AddAsync(It.IsAny<ApplicationEmailLog>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task CancelInvoiceAsync_PublishEmailFails_DoesNotLogEmail()
    {
        _mockInvoiceRepo
            .Setup(r => r.GetByIdWithApplicationAsync(_invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateInvoiceWithStatus(InvoiceStatus.Sent));
        _mockEmailQueue
            .Setup(e => e.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Queue unavailable"));

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await _service.CancelInvoiceAsync(_invoiceId, _organizerUserId, "Reason", false));

        _mockApplicationEmailLogRepo.Verify(
            x => x.AddAsync(It.IsAny<ApplicationEmailLog>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task RefundPaymentAsync_PublishEmailFails_DoesNotLogEmail()
    {
        SetupRefundScenario(InvoiceStatus.Paid);
        _mockEmailQueue
            .Setup(e => e.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Queue unavailable"));

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await _service.RefundPaymentAsync(_invoiceId, _organizerUserId, "Refund reason", false));

        _mockApplicationEmailLogRepo.Verify(
            x => x.AddAsync(It.IsAny<ApplicationEmailLog>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // ===== domain#19: invoice flags and e-mail history only for queued e-mails =====

    private void SetupEmailNotQueued() =>
        _mockEmailQueue
            .Setup(e => e.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

    [Test]
    public async Task RecordManualPaymentAsync_ConfirmationNotQueued_RecordsThePaymentWithoutEmailHistory()
    {
        var invoice = SetupRecordPaymentScenario(InvoiceStatus.Sent);
        SetupEmailNotQueued();

        var (response, error, statusCode) = await _service.RecordManualPaymentAsync(_invoiceId, _organizerUserId, 1500m, null, false);

        Assert.Multiple(() =>
        {
            Assert.That(error, Is.Null);
            Assert.That(statusCode, Is.EqualTo(201));
            Assert.That(response, Is.Not.Null);
            Assert.That(invoice.Status, Is.EqualTo(InvoiceStatus.Paid));
        });
        _mockApplicationEmailLogRepo.Verify(
            x => x.AddAsync(It.IsAny<ApplicationEmailLog>(), It.IsAny<CancellationToken>()), Times.Never);
        _mockApplicationEmailLogRepo.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task CancelInvoiceAsync_NotificationNotQueued_CancelsWithoutEmailHistory()
    {
        SetupCancelInvoiceScenario(InvoiceStatus.Sent);
        SetupEmailNotQueued();

        var (response, error, statusCode) = await _service.CancelInvoiceAsync(_invoiceId, _organizerUserId, "Test reason", false);

        Assert.Multiple(() =>
        {
            Assert.That(error, Is.Null);
            Assert.That(statusCode, Is.EqualTo(200));
            Assert.That(response!.Status, Is.EqualTo(InvoiceStatus.Cancelled));
        });
        _mockEmailQueue.Verify(e => e.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Once);
        _mockApplicationEmailLogRepo.Verify(
            x => x.AddAsync(It.IsAny<ApplicationEmailLog>(), It.IsAny<CancellationToken>()), Times.Never);
        _mockApplicationEmailLogRepo.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task RefundPaymentAsync_NotificationNotQueued_RefundsWithoutEmailHistory()
    {
        SetupRefundScenario(InvoiceStatus.Paid);
        SetupEmailNotQueued();

        var (response, error, statusCode) = await _service.RefundPaymentAsync(_invoiceId, _organizerUserId, "Refund reason", false);

        Assert.Multiple(() =>
        {
            Assert.That(error, Is.Null);
            Assert.That(statusCode, Is.EqualTo(200));
            Assert.That(response!.Status, Is.EqualTo(PaymentStatus.Refunded));
        });
        _mockEmailQueue.Verify(e => e.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Once);
        _mockApplicationEmailLogRepo.Verify(
            x => x.AddAsync(It.IsAny<ApplicationEmailLog>(), It.IsAny<CancellationToken>()), Times.Never);
        _mockApplicationEmailLogRepo.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // ===== B-002: fallback bodies (renderer mock returns 404) are HTML - their values are encoded =====

    private const string MarkupCampName = "<b>Tábor</b> & spol.";
    private const string EncodedCampName = "&lt;b&gt;Tábor&lt;/b&gt; &amp; spol.";
    private static readonly DateTime FixedDueDate = new(2026, 11, 15, 0, 0, 0, DateTimeKind.Utc);

    private Invoice SetupInvoiceWithMarkupCampName(InvoiceStatus status, List<EmailMessage> sent)
    {
        var invoice = CreateInvoiceWithStatus(status);
        invoice.Application.Camp.Name = MarkupCampName;
        invoice.DueDate = FixedDueDate;
        _mockInvoiceRepo
            .Setup(r => r.GetByIdWithApplicationAsync(_invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(invoice);
        _mockEmailQueue
            .Setup(e => e.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((m, _) => sent.Add(m))
            .ReturnsAsync(true);
        return invoice;
    }

    [Test]
    public async Task RecordManualPaymentAsync_TemplateUnavailable_FallbackBodyEncodesTheCampName()
    {
        var sent = new List<EmailMessage>();
        SetupInvoiceWithMarkupCampName(InvoiceStatus.Sent, sent);
        _mockPaymentRepo
            .Setup(r => r.AddAsync(It.IsAny<Payment>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Payment p, CancellationToken _) => p);

        await _service.RecordManualPaymentAsync(_invoiceId, _organizerUserId, 1500m, null, false);

        Assert.That(sent.Single().Body, Is.EqualTo($"Vaše platba ve výši 1 500,00 Kč ({EncodedCampName}) byla potvrzena."));
    }

    [Test]
    public async Task CancelInvoiceAsync_TemplateUnavailable_FallbackBodyEncodesTheReason()
    {
        var sent = new List<EmailMessage>();
        SetupInvoiceWithMarkupCampName(InvoiceStatus.Sent, sent);

        await _service.CancelInvoiceAsync(_invoiceId, _organizerUserId, "<script>alert(1)</script>", false);

        Assert.That(sent.Single().Body, Is.EqualTo(
            $"Faktura k vaší přihlášce ({EncodedCampName}) byla stornována. Důvod: &lt;script&gt;alert(1)&lt;/script&gt;"));
    }

    [Test]
    public async Task RefundPaymentAsync_TemplateUnavailable_FallbackBodyEncodesTheReason()
    {
        var sent = new List<EmailMessage>();
        SetupInvoiceWithMarkupCampName(InvoiceStatus.Paid, sent);
        _mockPaymentRepo
            .Setup(r => r.GetAllByInvoiceIdAsync(_invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync([CreatePaidPayment()]);

        await _service.RefundPaymentAsync(_invoiceId, _organizerUserId, "<a href=\"javascript:alert(1)\">x</a>", false);

        Assert.That(sent.Single().Body, Is.EqualTo(
            $"Vaše platba ve výši 1 500,00 Kč ({EncodedCampName}) byla vrácena. " +
            "Důvod: &lt;a href=&quot;javascript:alert(1)&quot;&gt;x&lt;/a&gt;"));
    }

    // ===== D-107: the fallback bodies end with the signature of the organizer of the camp the invoice belongs to =====

    private const string SignatureHtml = "<div>PODPIS</div>";

    private void TheOrganizerHasASignature() =>
        _mockEmailTemplateRenderer
            .Setup(r => r.GetSignatureHtmlAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(SignatureHtml);

    private void AssertTheFallbackEndsWithTheSignatureOfTheCamp(EmailMessage message)
    {
        Assert.That(message.Body, Does.EndWith("<br>\n<br>\n" + SignatureHtml), "the signature follows the text of the fallback after a blank line");
        _mockEmailTemplateRenderer.Verify(r => r.GetSignatureHtmlAsync(_campId, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task RecordManualPaymentAsync_TemplateUnavailable_FallbackBodyCarriesTheSignature()
    {
        var sent = new List<EmailMessage>();
        SetupInvoiceWithMarkupCampName(InvoiceStatus.Sent, sent);
        _mockPaymentRepo
            .Setup(r => r.AddAsync(It.IsAny<Payment>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Payment p, CancellationToken _) => p);
        TheOrganizerHasASignature();

        await _service.RecordManualPaymentAsync(_invoiceId, _organizerUserId, 1500m, null, false);

        AssertTheFallbackEndsWithTheSignatureOfTheCamp(sent.Single());
    }

    [Test]
    public async Task CancelInvoiceAsync_TemplateUnavailable_FallbackBodyCarriesTheSignature()
    {
        var sent = new List<EmailMessage>();
        SetupInvoiceWithMarkupCampName(InvoiceStatus.Sent, sent);
        TheOrganizerHasASignature();

        await _service.CancelInvoiceAsync(_invoiceId, _organizerUserId, "Duplicita", false);

        AssertTheFallbackEndsWithTheSignatureOfTheCamp(sent.Single());
    }

    [Test]
    public async Task RefundPaymentAsync_TemplateUnavailable_FallbackBodyCarriesTheSignature()
    {
        var sent = new List<EmailMessage>();
        SetupInvoiceWithMarkupCampName(InvoiceStatus.Paid, sent);
        _mockPaymentRepo
            .Setup(r => r.GetAllByInvoiceIdAsync(_invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync([CreatePaidPayment()]);
        TheOrganizerHasASignature();

        await _service.RefundPaymentAsync(_invoiceId, _organizerUserId, "Storno", false);

        AssertTheFallbackEndsWithTheSignatureOfTheCamp(sent.Single());
    }

    [Test]
    public async Task RecordManualPaymentAsync_TemplateAvailable_DoesNotAppendTheSignatureAgain()
    {
        var sent = new List<EmailMessage>();
        SetupInvoiceWithMarkupCampName(InvoiceStatus.Sent, sent);
        _mockPaymentRepo
            .Setup(r => r.AddAsync(It.IsAny<Payment>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Payment p, CancellationToken _) => p);
        _mockEmailTemplateRenderer
            .Setup(x => x.RenderAsync("payment_confirmed", _campId, It.IsAny<Dictionary<string, string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new RenderedEmailResponse { Subject = "S", Body = "<p>Z šablony</p>" }, null as string, 200));
        TheOrganizerHasASignature();

        await _service.RecordManualPaymentAsync(_invoiceId, _organizerUserId, 1500m, null, false);

        Assert.That(sent.Single().Body, Is.EqualTo("<p>Z šablony</p>"), "the template carries the signature itself (the {{signature}} placeholder)");
        _mockEmailTemplateRenderer.Verify(r => r.GetSignatureHtmlAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
