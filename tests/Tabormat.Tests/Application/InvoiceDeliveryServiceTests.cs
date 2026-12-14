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

/// <summary>Doručení faktur rodičům: odeslání, hromadné odeslání a upomínka (e-mail, příloha PDF, historie e-mailů).</summary>
[TestFixture]
public class InvoiceDeliveryServiceTests
{
    private readonly PassThroughUnitOfWork _unitOfWork = new();
    private Mock<IInvoiceRepository> _mockInvoiceRepo = null!;
    private Mock<IFileStorageService> _mockFileStorage = null!;
    private Mock<IEmailQueueService> _mockEmailQueue = null!;
    private Mock<IEmailTemplateRenderer> _mockEmailTemplateRenderer = null!;
    private Mock<IChildInfoRepository> _mockChildInfoRepo = null!;
    private Mock<IApplicationEmailLogRepository> _mockApplicationEmailLogRepo = null!;
    private InvoiceDeliveryService _service = null!;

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
        _mockFileStorage = new Mock<IFileStorageService>();
        _mockEmailQueue = new Mock<IEmailQueueService>();
        _mockEmailTemplateRenderer = new Mock<IEmailTemplateRenderer>();
        _mockChildInfoRepo = new Mock<IChildInfoRepository>();
        _mockApplicationEmailLogRepo = new Mock<IApplicationEmailLogRepository>();
        _mockEmailTemplateRenderer.Setup(x => x.RenderAsync(It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<Dictionary<string, string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((null as Tabormat.Shared.DTOs.RenderedEmailResponse, "Template not found", 404));
        _service = CreateService(new FakeTimeProvider(new DateTimeOffset(Now)));
    }

    private InvoiceDeliveryService CreateService(TimeProvider clock) =>
        new(
            _mockInvoiceRepo.Object,
            _mockFileStorage.Object,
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

    private Camp CreateCampWithOrganizer() =>
        TestEntities.CampWithOrganizer(_campId, _organizerUserId, _organizerId, "Summer Camp 2026");

    // === SendInvoiceAsync Tests ===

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

    private Invoice SetupSendInvoiceScenario(InvoiceStatus status)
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

    /// <summary>Nothing was saved and no e-mail went out.</summary>
    private void AssertInvoiceUntouched()
    {
        _mockInvoiceRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        _mockEmailQueue.Verify(e => e.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestCase(InvoiceStatus.Draft)]
    [TestCase(InvoiceStatus.Issued)]
    [TestCase(InvoiceStatus.Sent, Description = "re-send of an already sent invoice")]
    public async Task SendInvoiceAsync_SendableInvoice_MarksSentAndEmailsParent(InvoiceStatus status)
    {
        // Arrange
        var invoice = SetupSendInvoiceScenario(status);
        var previousSentAt = Now.AddDays(-1);
        if (status == InvoiceStatus.Sent)
        {
            invoice.SentAt = previousSentAt;
        }
        EmailMessage? sent = null;
        _mockEmailQueue
            .Setup(e => e.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((m, _) => sent = m)
            .ReturnsAsync(true);

        // Act
        var (response, error, statusCode) = await _service.SendInvoiceAsync(_invoiceId, _organizerUserId, false);

        // Assert
        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(invoice.Status, Is.EqualTo(InvoiceStatus.Sent));
            Assert.That(invoice.SentAt, Is.EqualTo(Now));
            Assert.That(invoice.UpdatedAt, Is.EqualTo(Now));
            Assert.That(response!.InvoiceId, Is.EqualTo(_invoiceId));
            Assert.That(response.Status, Is.EqualTo(InvoiceStatus.Sent));
            Assert.That(response.SentAt, Is.EqualTo(invoice.SentAt));
            Assert.That(response.Amount, Is.EqualTo(1500m));
            Assert.That(response.Currency, Is.EqualTo("CZK"));
            Assert.That(sent!.TemplateCode, Is.EqualTo("invoice_sent"));
            Assert.That(sent.To, Is.EqualTo("parent@example.com"));
            Assert.That(sent.CorrelationId, Is.EqualTo(_invoiceId));
            Assert.That(sent.Body, Does.StartWith("K vaší přihlášce (Summer Camp 2026) byla odeslána faktura."));
        });
        _mockInvoiceRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task SendInvoiceAsync_InvoiceNotFound_Returns404AndSendsNothing()
    {
        // Arrange
        _mockInvoiceRepo
            .Setup(r => r.GetByIdWithApplicationAsync(_invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Invoice?)null);

        // Act
        var (response, error, statusCode) = await _service.SendInvoiceAsync(_invoiceId, _organizerUserId, false);

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Faktura nenalezena."));
        Assert.That(statusCode, Is.EqualTo(404));
        AssertInvoiceUntouched();
    }

    [TestCase(true, false, 200, Description = "organizer of the camp")]
    [TestCase(false, true, 403, Description = "the admin only reads (D-050)")]
    [TestCase(false, false, 403, Description = "another organizer")]
    public async Task SendInvoiceAsync_OnlyOwnerCanSend(bool isOwner, bool isAdmin, int expectedStatus)
    {
        // Arrange
        var invoice = SetupSendInvoiceScenario(InvoiceStatus.Draft);

        // Act
        var (response, error, statusCode) = await _service.SendInvoiceAsync(_invoiceId, isOwner ? _organizerUserId : Guid.NewGuid(), isAdmin);

        // Assert
        Assert.That(statusCode, Is.EqualTo(expectedStatus));
        if (expectedStatus == 200)
        {
            Assert.That(response!.Status, Is.EqualTo(InvoiceStatus.Sent));
            Assert.That(invoice.Status, Is.EqualTo(InvoiceStatus.Sent));
        }
        else
        {
            Assert.That(response, Is.Null);
            Assert.That(error, Is.EqualTo(isAdmin ? ResourceAccess.AdminCannotAct : "Nemáte oprávnění odeslat tuto fakturu."));
            Assert.That(invoice.Status, Is.EqualTo(InvoiceStatus.Draft));
            AssertInvoiceUntouched();
        }
    }

    [TestCase(InvoiceStatus.Paid, "Nelze odeslat uhrazenou fakturu.")]
    [TestCase(InvoiceStatus.Cancelled, "Nelze odeslat stornovanou fakturu.")]
    [TestCase(InvoiceStatus.Overdue, "Nelze odeslat fakturu po splatnosti.")]
    [TestCase(InvoiceStatus.PartiallyPaid, "Částečně uhrazenou fakturu nelze odeslat znovu. Pošlete upomínku na zbývající částku.",
        Description = "D-053: sending would make it Sent again and hide the payments")]
    public async Task SendInvoiceAsync_NotSendableStatus_Returns400AndSendsNothing(InvoiceStatus status, string expectedError)
    {
        // Arrange
        var invoice = SetupSendInvoiceScenario(status);

        // Act
        var (response, error, statusCode) = await _service.SendInvoiceAsync(_invoiceId, _organizerUserId, false);

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(expectedError));
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(invoice.Status, Is.EqualTo(status));
        AssertInvoiceUntouched();
    }

    // ===== Template Rendering Integration tests =====

    // D-052: an invoice of a free event (0 Kč, e.g. one issued before the rule) is not sent; it stays readable.
    // The admin is refused before this check (D-050, SendInvoiceAsync_OnlyOwner…).
    [Test]
    public async Task SendInvoiceAsync_FreeEvent_Returns400AndSendsNothing()
    {
        var invoice = SetupSendInvoiceScenario(InvoiceStatus.Issued);
        invoice.Application.Camp.Price = 0m;

        var (response, error, statusCode) = await _service.SendInvoiceAsync(_invoiceId, _organizerUserId, false);

        Assert.That(response, Is.Null);
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo("U akce zdarma se faktury nevystavují."));
        Assert.That(invoice.Status, Is.EqualTo(InvoiceStatus.Issued));
        AssertInvoiceUntouched();
    }

    // The refusal comes after the ownership check: another organizer still gets 403.
    [Test]
    public async Task SendInvoiceAsync_FreeEventOfAnotherOrganizer_Returns403()
    {
        var invoice = SetupSendInvoiceScenario(InvoiceStatus.Issued);
        invoice.Application.Camp.Price = 0m;

        var (_, _, statusCode) = await _service.SendInvoiceAsync(_invoiceId, Guid.NewGuid(), false);

        Assert.That(statusCode, Is.EqualTo(403));
        AssertInvoiceUntouched();
    }

    [Test]
    public async Task SendInvoiceAsync_TemplateRendererSucceeds_UsesRenderedContent()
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
            Status = InvoiceStatus.Issued,
            IsGenerated = false,
            CreatedAt = Now,
            UpdatedAt = Now,
            Application = CreateApprovedApplication()
        };

        _mockInvoiceRepo.Setup(r => r.GetByIdWithApplicationAsync(invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(invoice);

        EmailMessage? capturedEmail = null;
        _mockEmailQueue.Setup(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((m, _) => capturedEmail = m)
            .ReturnsAsync(true);

        _mockEmailTemplateRenderer.Setup(x => x.RenderAsync("invoice_sent", _campId, It.IsAny<Dictionary<string, string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new Tabormat.Shared.DTOs.RenderedEmailResponse { Subject = "Rendered Send", Body = "Rendered Send Body" }, null, 200));

        // Act
        await _service.SendInvoiceAsync(invoiceId, _organizerUserId, false);

        // Assert
        Assert.That(capturedEmail, Is.Not.Null);
        Assert.That(capturedEmail!.Subject, Is.EqualTo("Rendered Send"));
        Assert.That(capturedEmail.Body, Is.EqualTo("Rendered Send Body"));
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
    public async Task SendInvoiceAsync_AmountVariableIsTheCzechNumber()
    {
        var invoice = CreateInvoiceOf4500(InvoiceStatus.Issued);
        _mockInvoiceRepo.Setup(r => r.GetByIdWithApplicationAsync(invoice.Id, It.IsAny<CancellationToken>())).ReturnsAsync(invoice);

        var variables = await CaptureTemplateVariablesAsync("invoice_sent", _campId,
            () => _service.SendInvoiceAsync(invoice.Id, _organizerUserId, false), _mockEmailTemplateRenderer);

        Assert.That(variables["amount"], Is.EqualTo("4 500,00"));
    }

    // === Invoice Email Attachment Tests ===

    [Test]
    public async Task SendInvoiceAsync_InvoiceFileExists_AttachesPdfToEmail()
    {
        var invoiceId = Guid.NewGuid();
        var invoice = new Invoice
        {
            Id = invoiceId,
            ApplicationId = _applicationId,
            InvoiceNumber = "INV-2026-00001",
            Amount = 5000m,
            Currency = "CZK",
            DueDate = Now.AddDays(14),
            Status = InvoiceStatus.Draft,
            FilePath = "invoices/test/generated.pdf",
            Application = CreateApprovedApplication()
        };

        _mockInvoiceRepo
            .Setup(r => r.GetByIdWithApplicationAsync(invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(invoice);

        var pdfBytes = new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D };
        _mockFileStorage
            .Setup(f => f.GetFileAsync("invoices/test/generated.pdf", It.IsAny<CancellationToken>()))
            .ReturnsAsync((pdfBytes, (string?)null, 200));

        EmailMessage? capturedMessage = null;
        _mockEmailQueue
            .Setup(e => e.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((msg, _) => capturedMessage = msg)
            .ReturnsAsync(true);

        await _service.SendInvoiceAsync(invoiceId, _organizerUserId, false);

        Assert.That(capturedMessage, Is.Not.Null);
        Assert.That(capturedMessage!.Attachments, Has.Count.EqualTo(1));
        Assert.That(capturedMessage.Attachments[0].Base64Content, Is.EqualTo(Convert.ToBase64String(pdfBytes)));
        // Audit P10: the attachment was named by the stored GUID file name ("239688df-….pdf"), not by the invoice number.
        Assert.That(capturedMessage.Attachments[0].FileName, Is.EqualTo("INV-2026-00001.pdf"));
        Assert.That(capturedMessage.Attachments[0].ContentType, Is.EqualTo("application/pdf"));
    }

    [Test]
    public async Task SendInvoiceAsync_StoredUnderAGuidName_AttachmentIsNamedByTheInvoiceNumber()
    {
        var invoiceId = Guid.NewGuid();
        var storedPath = $"invoices/{_applicationId}/239688df-185f-4419-8c33-9fcc5ed8ed4c.pdf";
        var invoice = new Invoice
        {
            Id = invoiceId,
            ApplicationId = _applicationId,
            InvoiceNumber = "INV-2026-00037",
            Amount = 4500m,
            Currency = "CZK",
            DueDate = Now.AddDays(14),
            Status = InvoiceStatus.Issued,
            FilePath = storedPath,
            Application = CreateApprovedApplication()
        };
        _mockInvoiceRepo.Setup(r => r.GetByIdWithApplicationAsync(invoiceId, It.IsAny<CancellationToken>())).ReturnsAsync(invoice);
        _mockFileStorage.Setup(f => f.GetFileAsync(storedPath, It.IsAny<CancellationToken>()))
            .ReturnsAsync((new byte[] { 0x25, 0x50, 0x44, 0x46 }, (string?)null, 200));
        EmailMessage? captured = null;
        _mockEmailQueue.Setup(e => e.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((msg, _) => captured = msg)
            .ReturnsAsync(true);

        await _service.SendInvoiceAsync(invoiceId, _organizerUserId, false);

        Assert.That(captured!.Attachments.Select(a => a.FileName), Is.EqualTo(new[] { "INV-2026-00037.pdf" }));
    }

    [Test]
    public async Task SendReminderAsync_StoredUnderAGuidName_AttachmentIsNamedByTheInvoiceNumber()
    {
        var invoiceId = Guid.NewGuid();
        var storedPath = $"invoices/{_applicationId}/000d979a-0000-4000-8000-000000000001.pdf";
        var invoice = new Invoice
        {
            Id = invoiceId,
            ApplicationId = _applicationId,
            InvoiceNumber = "INV-2026-00046",
            Amount = 4500m,
            Currency = "CZK",
            DueDate = Now.AddDays(-3),
            Status = InvoiceStatus.Overdue,
            SentAt = Now.AddDays(-20),
            FilePath = storedPath,
            Application = CreateApprovedApplication()
        };
        _mockInvoiceRepo.Setup(r => r.GetByIdWithApplicationAsync(invoiceId, It.IsAny<CancellationToken>())).ReturnsAsync(invoice);
        _mockFileStorage.Setup(f => f.GetFileAsync(storedPath, It.IsAny<CancellationToken>()))
            .ReturnsAsync((new byte[] { 0x25, 0x50, 0x44, 0x46 }, (string?)null, 200));
        EmailMessage? captured = null;
        _mockEmailQueue.Setup(e => e.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((msg, _) => captured = msg)
            .ReturnsAsync(true);

        var (_, error, statusCode) = await _service.SendReminderAsync(invoiceId, _organizerUserId, false);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(captured!.Attachments.Select(a => a.FileName), Is.EqualTo(new[] { "INV-2026-00046.pdf" }));
    }

    // === BulkSendInvoicesAsync Tests ===

    private Invoice CreateInvoiceForBulkSend(Guid invoiceId, InvoiceStatus status, string invoiceNumber = "INV-001")
    {
        return new Invoice
        {
            Id = invoiceId,
            ApplicationId = _applicationId,
            InvoiceNumber = invoiceNumber,
            Amount = 1500m,
            Currency = "CZK",
            DueDate = Now.AddDays(14),
            Status = status,
            IsGenerated = true,
            FilePath = "invoices/path/invoice.pdf",
            CreatedAt = Now.AddHours(-1),
            UpdatedAt = Now.AddHours(-1),
            Application = new CampApplication
            {
                Id = _applicationId,
                CampId = _campId,
                ParentId = _parentUserId,
                Status = ApplicationStatus.Approved,
                SubmittedAt = Now.AddDays(-3),
                Camp = new Camp
                {
                    Id = _campId,
                    Name = "Summer Camp 2026",
                    Price = 1500m,
                    Organizer = new Organizer
                    {
                        Id = _organizerId,
                        UserId = _organizerUserId,
                        OrganizationName = "Test Org"
                    }
                },
                Parent = new User
                {
                    Id = _parentUserId,
                    Email = "parent@example.com",
                    PasswordHash = "hash"
                }
            }
        };
    }

    private void SetupBulkSendInvoice(Guid invoiceId, InvoiceStatus status, string invoiceNumber = "INV-001")
    {
        _mockInvoiceRepo
            .Setup(r => r.GetByIdWithApplicationAsync(invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateInvoiceForBulkSend(invoiceId, status, invoiceNumber));

        _mockEmailQueue
            .Setup(e => e.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
    }

    // D-050: the admin does not send invoices in the organizer's name. The items are authorized one by one, so without the
    // upfront refusal he would get 200 with every item failed instead of a 403.
    [Test]
    public async Task BulkSendInvoicesAsync_Admin_IsRefusedWhole()
    {
        var invId = Guid.NewGuid();
        SetupBulkSendInvoice(invId, InvoiceStatus.Issued, "INV-001");

        var (response, error, statusCode) = await _service.BulkSendInvoicesAsync(
            Guid.NewGuid(), true, new BulkSendInvoiceRequest { InvoiceIds = [invId] });

        Assert.That((response, error, statusCode),
            Is.EqualTo(((BulkSendInvoiceResponse?)null, (string?)"Administrátor nemůže jednat za rodiče ani pořadatele.", 403)));
        _mockEmailQueue.Verify(e => e.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // The camp owner sends (the admin is refused whole, above).
    [Test]
    public async Task BulkSendInvoicesAsync_SingleInvoice_ReturnsSuccess()
    {
        var invId = Guid.NewGuid();
        SetupBulkSendInvoice(invId, InvoiceStatus.Issued, "INV-001");

        var request = new BulkSendInvoiceRequest { InvoiceIds = [invId] };

        var (response, error, statusCode) = await _service.BulkSendInvoicesAsync(_organizerUserId, false, request);

        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Not.Null);
            Assert.That(error, Is.Null);
            Assert.That(statusCode, Is.EqualTo(200));
            Assert.That(response!.TotalRequested, Is.EqualTo(1));
            Assert.That(response.SuccessCount, Is.EqualTo(1));
            Assert.That(response.FailureCount, Is.EqualTo(0));
            Assert.That(response.Results[0].InvoiceId, Is.EqualTo(invId));
            Assert.That(response.Results[0].Success, Is.True);
            Assert.That(response.Results[0].InvoiceNumber, Is.EqualTo("INV-001"));
        });
    }

    [Test]
    public async Task BulkSendInvoicesAsync_MultipleInvoices_ReturnsAllResults()
    {
        var invId1 = Guid.NewGuid();
        var invId2 = Guid.NewGuid();
        SetupBulkSendInvoice(invId1, InvoiceStatus.Issued, "INV-001");
        SetupBulkSendInvoice(invId2, InvoiceStatus.Issued, "INV-002");

        var request = new BulkSendInvoiceRequest { InvoiceIds = [invId1, invId2] };

        var (response, _, statusCode) = await _service.BulkSendInvoicesAsync(
            _organizerUserId, false, request);

        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Not.Null);
            Assert.That(statusCode, Is.EqualTo(200));
            Assert.That(response!.TotalRequested, Is.EqualTo(2));
            Assert.That(response.SuccessCount, Is.EqualTo(2));
            Assert.That(response.FailureCount, Is.EqualTo(0));
            Assert.That(response.Results, Has.Count.EqualTo(2));
        });
    }

    [Test]
    public async Task BulkSendInvoicesAsync_InvoiceNotFound_ReportsFailure()
    {
        var missingId = Guid.NewGuid();
        _mockInvoiceRepo
            .Setup(r => r.GetByIdWithApplicationAsync(missingId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Invoice?)null);

        var request = new BulkSendInvoiceRequest { InvoiceIds = [missingId] };

        var (response, _, statusCode) = await _service.BulkSendInvoicesAsync(
            _organizerUserId, false, request);

        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Not.Null);
            Assert.That(statusCode, Is.EqualTo(200));
            Assert.That(response!.TotalRequested, Is.EqualTo(1));
            Assert.That(response.SuccessCount, Is.EqualTo(0));
            Assert.That(response.FailureCount, Is.EqualTo(1));
            Assert.That(response.Results[0].Success, Is.False);
            Assert.That(response.Results[0].Error, Is.EqualTo("Faktura nenalezena."));
        });
    }

    [Test]
    public async Task BulkSendInvoicesAsync_PaidInvoice_ReportsFailure()
    {
        var invId = Guid.NewGuid();
        SetupBulkSendInvoice(invId, InvoiceStatus.Paid);

        var request = new BulkSendInvoiceRequest { InvoiceIds = [invId] };

        var (response, _, statusCode) = await _service.BulkSendInvoicesAsync(
            _organizerUserId, false, request);

        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Not.Null);
            Assert.That(response!.FailureCount, Is.EqualTo(1));
            Assert.That(response.Results[0].Success, Is.False);
            Assert.That(response.Results[0].Error, Is.EqualTo("Nelze odeslat uhrazenou fakturu."));
        });
    }

    [Test]
    public async Task BulkSendInvoicesAsync_MixedResults_ReportsPartialSuccess()
    {
        var successId = Guid.NewGuid();
        var failId = Guid.NewGuid();
        SetupBulkSendInvoice(successId, InvoiceStatus.Issued, "INV-OK");

        _mockInvoiceRepo
            .Setup(r => r.GetByIdWithApplicationAsync(failId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Invoice?)null);

        var request = new BulkSendInvoiceRequest { InvoiceIds = [successId, failId] };

        var (response, _, statusCode) = await _service.BulkSendInvoicesAsync(
            _organizerUserId, false, request);

        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Not.Null);
            Assert.That(statusCode, Is.EqualTo(200));
            Assert.That(response!.TotalRequested, Is.EqualTo(2));
            Assert.That(response.SuccessCount, Is.EqualTo(1));
            Assert.That(response.FailureCount, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task BulkSendInvoicesAsync_SentInvoice_AllowsResend()
    {
        var invId = Guid.NewGuid();
        SetupBulkSendInvoice(invId, InvoiceStatus.Sent, "INV-RESEND");

        var request = new BulkSendInvoiceRequest { InvoiceIds = [invId] };

        var (response, _, _) = await _service.BulkSendInvoicesAsync(
            _organizerUserId, false, request);

        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Not.Null);
            Assert.That(response!.SuccessCount, Is.EqualTo(1));
            Assert.That(response.Results[0].Success, Is.True);
        });
    }

    [Test]
    public async Task BulkSendInvoicesAsync_SendsEmailForEachSuccessful()
    {
        var invId1 = Guid.NewGuid();
        var invId2 = Guid.NewGuid();
        SetupBulkSendInvoice(invId1, InvoiceStatus.Issued, "INV-001");
        SetupBulkSendInvoice(invId2, InvoiceStatus.Issued, "INV-002");

        var request = new BulkSendInvoiceRequest { InvoiceIds = [invId1, invId2] };

        await _service.BulkSendInvoicesAsync(_organizerUserId, false, request);

        _mockEmailQueue.Verify(
            e => e.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()),
            Times.Exactly(2));
    }

    [Test]
    public async Task BulkSendInvoicesAsync_CancelledInvoice_ReportsFailure()
    {
        var invId = Guid.NewGuid();
        SetupBulkSendInvoice(invId, InvoiceStatus.Cancelled);

        var request = new BulkSendInvoiceRequest { InvoiceIds = [invId] };

        var (response, _, _) = await _service.BulkSendInvoicesAsync(
            _organizerUserId, false, request);

        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Not.Null);
            Assert.That(response!.FailureCount, Is.EqualTo(1));
            Assert.That(response.Results[0].Success, Is.False);
            Assert.That(response.Results[0].Error, Is.EqualTo("Nelze odeslat stornovanou fakturu."));
        });
    }

    // D-052: a batch with an invoice of a free event is refused as a whole (400) before any invoice goes out.
    [Test]
    public async Task BulkSendInvoicesAsync_FreeEventInvoice_RefusesTheBatchAndSendsNothing()
    {
        var paidEventInvoiceId = Guid.NewGuid();
        var freeEventInvoiceId = Guid.NewGuid();
        SetupBulkSendInvoice(paidEventInvoiceId, InvoiceStatus.Issued, "INV-001");
        var freeEventInvoice = CreateInvoiceForBulkSend(freeEventInvoiceId, InvoiceStatus.Issued, "INV-002");
        freeEventInvoice.Application.Camp.Price = 0m;
        _mockInvoiceRepo
            .Setup(r => r.GetByIdWithApplicationAsync(freeEventInvoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(freeEventInvoice);

        var (response, error, statusCode) = await _service.BulkSendInvoicesAsync(
            _organizerUserId, false, new BulkSendInvoiceRequest { InvoiceIds = [paidEventInvoiceId, freeEventInvoiceId] });

        Assert.That(response, Is.Null);
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo("U akce zdarma se faktury nevystavují."));
        AssertInvoiceUntouched();
    }

    // Someone else's free-event invoice does not refuse the batch: it fails as an invoice the caller may not send, so the
    // answer says nothing about the other organizer's event.
    [Test]
    public async Task BulkSendInvoicesAsync_FreeEventInvoiceOfAnotherOrganizer_ReportsItAsNotAllowed()
    {
        var invoiceId = Guid.NewGuid();
        var invoice = CreateInvoiceForBulkSend(invoiceId, InvoiceStatus.Issued);
        invoice.Application.Camp.Price = 0m;
        _mockInvoiceRepo
            .Setup(r => r.GetByIdWithApplicationAsync(invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(invoice);

        var (response, _, statusCode) = await _service.BulkSendInvoicesAsync(
            Guid.NewGuid(), false, new BulkSendInvoiceRequest { InvoiceIds = [invoiceId] });

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Results.Single().Error, Is.EqualTo("Nemáte oprávnění odeslat tuto fakturu."));
        AssertInvoiceUntouched();
    }

    [Test]
    public async Task BulkSendInvoicesAsync_NonOwner_ReportsFailure()
    {
        var invId = Guid.NewGuid();
        SetupBulkSendInvoice(invId, InvoiceStatus.Issued);

        var request = new BulkSendInvoiceRequest { InvoiceIds = [invId] };

        var (response, _, _) = await _service.BulkSendInvoicesAsync(
            Guid.NewGuid(), false, request);

        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Not.Null);
            Assert.That(response!.FailureCount, Is.EqualTo(1));
            Assert.That(response.Results[0].Success, Is.False);
            Assert.That(response.Results[0].Error, Is.EqualTo("Nemáte oprávnění odeslat tuto fakturu."));
        });
    }

    // ===== ApplicationEmailLog tests =====

    [Test]
    public async Task SendInvoiceAsync_LogsInvoiceEmailWithInvoiceSentTemplate()
    {
        // Arrange
        SetupSendInvoiceScenario(InvoiceStatus.Draft);

        ApplicationEmailLog? capturedLog = null;
        _mockApplicationEmailLogRepo.Setup(x => x.AddAsync(It.IsAny<ApplicationEmailLog>(), It.IsAny<CancellationToken>()))
            .Callback<ApplicationEmailLog, CancellationToken>((log, _) => capturedLog = log)
            .ReturnsAsync((ApplicationEmailLog log, CancellationToken _) => log);

        // Act
        await _service.SendInvoiceAsync(_invoiceId, _organizerUserId, false);

        // Assert
        Assert.That(capturedLog, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(capturedLog!.ApplicationId, Is.EqualTo(_applicationId));
            Assert.That(capturedLog.EmailType, Is.EqualTo(ApplicationEmailType.Invoice));
            Assert.That(capturedLog.TemplateCode, Is.EqualTo("invoice_sent"));
            Assert.That(capturedLog.SentByUserId, Is.EqualTo(_organizerUserId));
            Assert.That(capturedLog.Subject, Is.Not.Empty);
        });
        _mockApplicationEmailLogRepo.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    // === SendReminderAsync Tests ===

    private Invoice SetupSendReminderScenario(InvoiceStatus status)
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

    [TestCase(InvoiceStatus.Sent)]
    [TestCase(InvoiceStatus.Overdue)]
    [TestCase(InvoiceStatus.PartiallyPaid, Description = "D-053: the parent paid a part, so the invoice reached them")]
    public async Task SendReminderAsync_SentOrOverdueInvoice_EmailsParentAndCountsTheReminder(InvoiceStatus status)
    {
        // Arrange
        var invoice = SetupSendReminderScenario(status);
        invoice.ReminderCount = 1;
        EmailMessage? sent = null;
        _mockEmailQueue
            .Setup(e => e.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((m, _) => sent = m)
            .ReturnsAsync(true);
        ApplicationEmailLog? log = null;
        _mockApplicationEmailLogRepo
            .Setup(r => r.AddAsync(It.IsAny<ApplicationEmailLog>(), It.IsAny<CancellationToken>()))
            .Callback<ApplicationEmailLog, CancellationToken>((l, _) => log = l)
            .ReturnsAsync((ApplicationEmailLog l, CancellationToken _) => l);

        // Act
        var (response, error, statusCode) = await _service.SendReminderAsync(_invoiceId, _organizerUserId, false);

        // Assert
        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(response!.InvoiceId, Is.EqualTo(_invoiceId));
            Assert.That(response.Status, Is.EqualTo(status), "a reminder does not change the invoice status");
            Assert.That(invoice.ReminderCount, Is.EqualTo(2));
            Assert.That(invoice.LastReminderSentAt, Is.EqualTo(Now));
            Assert.That(sent!.TemplateCode, Is.EqualTo("invoice_reminder"));
            Assert.That(sent.To, Is.EqualTo("parent@example.com"));
            Assert.That(log!.ApplicationId, Is.EqualTo(_applicationId));
            Assert.That(log.EmailType, Is.EqualTo(ApplicationEmailType.Invoice));
            Assert.That(log.TemplateCode, Is.EqualTo("invoice_reminder"));
            Assert.That(log.SentByUserId, Is.EqualTo(_organizerUserId));
        });
        _mockInvoiceRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        _mockApplicationEmailLogRepo.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    // D-053: the reminder asks for the rest after partial payments, not for the invoice amount.
    [TestCase(InvoiceStatus.PartiallyPaid)]
    [TestCase(InvoiceStatus.Overdue)]
    public async Task SendReminderAsync_AfterPartialPayments_AsksForTheAmountDue(InvoiceStatus status)
    {
        var invoice = SetupSendReminderScenario(status);
        invoice.PaidAmount = invoice.Amount - 700m;
        Dictionary<string, string>? variables = null;
        _mockEmailTemplateRenderer
            .Setup(x => x.RenderAsync("invoice_reminder", It.IsAny<Guid>(), It.IsAny<Dictionary<string, string>>(), It.IsAny<CancellationToken>()))
            .Callback<string, Guid, Dictionary<string, string>, CancellationToken>((_, _, v, _) => variables = v)
            .ReturnsAsync((null as RenderedEmailResponse, "Template not found", 404));

        var (_, error, statusCode) = await _service.SendReminderAsync(_invoiceId, _organizerUserId, false);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(variables!["amount"], Is.EqualTo("700,00"));
    }

    // D-052: no reminder for an invoice of a free event.
    [Test]
    public async Task SendReminderAsync_FreeEvent_Returns400AndSendsNothing()
    {
        var invoice = SetupSendReminderScenario(InvoiceStatus.Overdue);
        invoice.Application.Camp.Price = 0m;

        var (response, error, statusCode) = await _service.SendReminderAsync(_invoiceId, _organizerUserId, false);

        Assert.That(response, Is.Null);
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo("U akce zdarma se faktury nevystavují."));
        Assert.That(invoice.ReminderCount, Is.EqualTo(0));
        AssertInvoiceUntouched();
    }

    [Test]
    public async Task SendReminderAsync_InvoiceNotFound_Returns404AndSendsNothing()
    {
        _mockInvoiceRepo
            .Setup(r => r.GetByIdWithApplicationAsync(_invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Invoice?)null);

        var (response, error, statusCode) = await _service.SendReminderAsync(_invoiceId, _organizerUserId, false);

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Faktura nenalezena."));
        Assert.That(statusCode, Is.EqualTo(404));
        AssertInvoiceUntouched();
    }

    [TestCase(true, false, 200, Description = "organizer of the camp")]
    [TestCase(false, true, 403, Description = "the admin only reads (D-050)")]
    [TestCase(false, false, 403, Description = "another organizer")]
    public async Task SendReminderAsync_OnlyOwnerCanRemind(bool isOwner, bool isAdmin, int expectedStatus)
    {
        var invoice = SetupSendReminderScenario(InvoiceStatus.Overdue);

        var (response, error, statusCode) = await _service.SendReminderAsync(
            _invoiceId, isOwner ? _organizerUserId : Guid.NewGuid(), isAdmin);

        Assert.That(statusCode, Is.EqualTo(expectedStatus));
        if (expectedStatus == 200)
        {
            Assert.That(response!.InvoiceId, Is.EqualTo(_invoiceId));
            Assert.That(invoice.ReminderCount, Is.EqualTo(1));
        }
        else
        {
            Assert.That(response, Is.Null);
            Assert.That(error, Is.EqualTo(isAdmin ? ResourceAccess.AdminCannotAct : "Nemáte oprávnění odeslat upomínku k této faktuře."));
            Assert.That(invoice.ReminderCount, Is.EqualTo(0));
            AssertInvoiceUntouched();
        }
    }

    [TestCase(InvoiceStatus.Paid, "Nelze odeslat upomínku k uhrazené faktuře.")]
    [TestCase(InvoiceStatus.Cancelled, "Nelze odeslat upomínku ke stornované faktuře.")]
    [TestCase(InvoiceStatus.Draft, "Nelze odeslat upomínku k faktuře, která nebyla odeslána.")]
    [TestCase(InvoiceStatus.Issued, "Nelze odeslat upomínku k faktuře, která nebyla odeslána.")]
    public async Task SendReminderAsync_NotRemindableStatus_Returns400AndSendsNothing(InvoiceStatus status, string expectedError)
    {
        var invoice = SetupSendReminderScenario(status);

        var (response, error, statusCode) = await _service.SendReminderAsync(_invoiceId, _organizerUserId, false);

        Assert.That(response, Is.Null);
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(expectedError));
        Assert.That(invoice.ReminderCount, Is.EqualTo(0));
        Assert.That(invoice.LastReminderSentAt, Is.Null);
        AssertInvoiceUntouched();
    }

    // === PublishEmailAsync Failure → No Email Log ===

    [Test]
    public async Task SendInvoiceAsync_PublishEmailFails_DoesNotLogEmail()
    {
        _mockInvoiceRepo
            .Setup(r => r.GetByIdWithApplicationAsync(_invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateInvoiceWithStatus(InvoiceStatus.Issued));
        _mockEmailQueue
            .Setup(e => e.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Queue unavailable"));

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await _service.SendInvoiceAsync(_invoiceId, _organizerUserId, false));

        _mockApplicationEmailLogRepo.Verify(
            x => x.AddAsync(It.IsAny<ApplicationEmailLog>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task SendReminderAsync_PublishEmailFails_DoesNotLogEmail()
    {
        _mockInvoiceRepo
            .Setup(r => r.GetByIdWithApplicationAsync(_invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateInvoiceWithStatus(InvoiceStatus.Overdue));
        _mockEmailQueue
            .Setup(e => e.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Queue unavailable"));

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await _service.SendReminderAsync(_invoiceId, _organizerUserId, false));

        _mockApplicationEmailLogRepo.Verify(
            x => x.AddAsync(It.IsAny<ApplicationEmailLog>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // ===== domain#19: invoice flags and e-mail history only for queued e-mails =====

    private const string EmailNotQueuedError =
        "Rodiči nelze odeslat e-mail: jeho účet byl smazán nebo nemá platnou e-mailovou adresu.";

    private static readonly DateTime EarlierSendAt = new(2026, 10, 1, 8, 0, 0, DateTimeKind.Utc);

    private void SetupEmailNotQueued() =>
        _mockEmailQueue
            .Setup(e => e.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

    [TestCase(InvoiceStatus.Draft)]
    [TestCase(InvoiceStatus.Issued)]
    [TestCase(InvoiceStatus.Sent)]
    public async Task SendInvoiceAsync_EmailNotQueued_Returns400AndLeavesTheInvoiceUnsent(InvoiceStatus status)
    {
        var invoice = CreateInvoiceWithStatus(status);
        DateTime? previousSentAt = status == InvoiceStatus.Sent ? EarlierSendAt : null;
        invoice.SentAt = previousSentAt;
        var previousUpdatedAt = invoice.UpdatedAt;
        _mockInvoiceRepo
            .Setup(r => r.GetByIdWithApplicationAsync(_invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(invoice);
        SetupEmailNotQueued();

        var (response, error, statusCode) = await _service.SendInvoiceAsync(_invoiceId, _organizerUserId, false);

        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Null);
            Assert.That(error, Is.EqualTo(EmailNotQueuedError));
            Assert.That(statusCode, Is.EqualTo(400));
            Assert.That(invoice.Status, Is.EqualTo(status));
            Assert.That(invoice.SentAt, Is.EqualTo(previousSentAt));
            Assert.That(invoice.UpdatedAt, Is.EqualTo(previousUpdatedAt));
        });
        _mockInvoiceRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        _mockApplicationEmailLogRepo.Verify(
            x => x.AddAsync(It.IsAny<ApplicationEmailLog>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task SendInvoiceAsync_EmailQueued_MarksTheInvoiceSentOnlyAfterQueueing()
    {
        var invoice = CreateInvoiceWithStatus(InvoiceStatus.Issued);
        _mockInvoiceRepo
            .Setup(r => r.GetByIdWithApplicationAsync(_invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(invoice);
        // The outbox shares the request's DbContext: whatever is changed before queueing is saved with the e-mail,
        // so the invoice must not be marked Sent before the e-mail is known to be queued.
        InvoiceStatus? statusWhenQueued = null;
        _mockEmailQueue
            .Setup(e => e.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback(() => statusWhenQueued = invoice.Status)
            .ReturnsAsync(true);

        var (response, _, statusCode) = await _service.SendInvoiceAsync(_invoiceId, _organizerUserId, false);

        Assert.Multiple(() =>
        {
            Assert.That(statusCode, Is.EqualTo(200));
            Assert.That(response!.Status, Is.EqualTo(InvoiceStatus.Sent));
            Assert.That(statusWhenQueued, Is.EqualTo(InvoiceStatus.Issued));
            Assert.That(invoice.Status, Is.EqualTo(InvoiceStatus.Sent));
            Assert.That(invoice.SentAt, Is.EqualTo(Now));
        });
        _mockInvoiceRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        _mockApplicationEmailLogRepo.Verify(x => x.AddAsync(
            It.Is<ApplicationEmailLog>(l => l.TemplateCode == "invoice_sent"), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task BulkSendInvoicesAsync_EmailNotQueued_ReportsTheInvoiceAsFailed()
    {
        var invoiceId = Guid.NewGuid();
        SetupBulkSendInvoice(invoiceId, InvoiceStatus.Issued);
        SetupEmailNotQueued();

        var (response, _, statusCode) = await _service.BulkSendInvoicesAsync(
            _organizerUserId, false, new BulkSendInvoiceRequest { InvoiceIds = [invoiceId] });

        Assert.Multiple(() =>
        {
            Assert.That(statusCode, Is.EqualTo(200));
            Assert.That(response!.SuccessCount, Is.EqualTo(0));
            Assert.That(response.FailureCount, Is.EqualTo(1));
            Assert.That(response.Results.Single().Error, Is.EqualTo(EmailNotQueuedError));
        });
    }

    [Test]
    public async Task SendReminderAsync_EmailNotQueued_Returns400AndDoesNotCountTheReminder()
    {
        var invoice = CreateInvoiceWithStatus(InvoiceStatus.Overdue);
        invoice.ReminderCount = 1;
        invoice.LastReminderSentAt = EarlierSendAt;
        var previousUpdatedAt = invoice.UpdatedAt;
        _mockInvoiceRepo
            .Setup(r => r.GetByIdWithApplicationAsync(_invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(invoice);
        SetupEmailNotQueued();

        var (response, error, statusCode) = await _service.SendReminderAsync(_invoiceId, _organizerUserId, false);

        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Null);
            Assert.That(error, Is.EqualTo(EmailNotQueuedError));
            Assert.That(statusCode, Is.EqualTo(400));
            Assert.That(invoice.ReminderCount, Is.EqualTo(1));
            Assert.That(invoice.LastReminderSentAt, Is.EqualTo(EarlierSendAt));
            Assert.That(invoice.UpdatedAt, Is.EqualTo(previousUpdatedAt));
        });
        _mockInvoiceRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        _mockApplicationEmailLogRepo.Verify(
            x => x.AddAsync(It.IsAny<ApplicationEmailLog>(), It.IsAny<CancellationToken>()), Times.Never);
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
    public async Task SendInvoiceAsync_TemplateUnavailable_FallbackBodyEncodesTheCampName()
    {
        var sent = new List<EmailMessage>();
        SetupInvoiceWithMarkupCampName(InvoiceStatus.Issued, sent);

        await _service.SendInvoiceAsync(_invoiceId, _organizerUserId, false);

        Assert.That(sent.Single().Body, Is.EqualTo(
            $"K vaší přihlášce ({EncodedCampName}) byla odeslána faktura. Částka: 1 500,00 Kč, Splatnost: 15.11.2026."));
    }

    [Test]
    public async Task SendReminderAsync_TemplateUnavailable_FallbackBodyEncodesTheCampName()
    {
        var sent = new List<EmailMessage>();
        SetupInvoiceWithMarkupCampName(InvoiceStatus.Overdue, sent);

        await _service.SendReminderAsync(_invoiceId, _organizerUserId, false);

        Assert.That(sent.Single().Body, Is.EqualTo(
            $"Připomínáme, že faktura INV-2026-00001 ({EncodedCampName}) je po splatnosti. Částka: 1 500,00 Kč, " +
            "Splatnost: 15.11.2026. Prosíme o co nejrychlejší úhradu."));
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
    public async Task SendInvoiceAsync_TemplateUnavailable_FallbackBodyCarriesTheSignature()
    {
        var sent = new List<EmailMessage>();
        SetupInvoiceWithMarkupCampName(InvoiceStatus.Issued, sent);
        TheOrganizerHasASignature();

        await _service.SendInvoiceAsync(_invoiceId, _organizerUserId, false);

        AssertTheFallbackEndsWithTheSignatureOfTheCamp(sent.Single());
    }

    [Test]
    public async Task SendReminderAsync_TemplateUnavailable_FallbackBodyCarriesTheSignature()
    {
        var sent = new List<EmailMessage>();
        SetupInvoiceWithMarkupCampName(InvoiceStatus.Overdue, sent);
        TheOrganizerHasASignature();

        await _service.SendReminderAsync(_invoiceId, _organizerUserId, false);

        AssertTheFallbackEndsWithTheSignatureOfTheCamp(sent.Single());
    }
}
