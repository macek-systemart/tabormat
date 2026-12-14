using Tabormat.Shared.DTOs;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;
using Moq;
using Tabormat.Tests.TestDoubles;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Tests.Application;

/// <summary>Čtení faktur rodičům: detail, soubor PDF, QR platba a seznam faktur tábora.</summary>
[TestFixture]
public class InvoiceQueryServiceTests
{
    private Mock<IInvoiceRepository> _mockInvoiceRepo = null!;
    private Mock<IFileStorageService> _mockFileStorage = null!;
    private Mock<ICampRepository> _mockCampRepo = null!;
    private Mock<IChildInfoRepository> _mockChildInfoRepo = null!;
    private Mock<ISpdQrCodeService> _mockSpdQrCodeService = null!;
    private Mock<IPaymentRepository> _mockPaymentRepo = null!;
    private InvoiceQueryService _service = null!;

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
        _mockCampRepo = new Mock<ICampRepository>();
        _mockChildInfoRepo = new Mock<IChildInfoRepository>();
        _mockSpdQrCodeService = new Mock<ISpdQrCodeService>();
        _mockPaymentRepo = new Mock<IPaymentRepository>();
        _mockPaymentRepo.Setup(r => r.GetAllByInvoiceIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => []);
        _mockPaymentRepo.Setup(r => r.GetByInvoiceIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => []);
        _mockChildInfoRepo.Setup(r => r.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => []);
        _service = CreateService();
    }

    private InvoiceQueryService CreateService() =>
        new(
            _mockInvoiceRepo.Object,
            _mockFileStorage.Object,
            _mockCampRepo.Object,
            _mockChildInfoRepo.Object,
            _mockSpdQrCodeService.Object,
            _mockPaymentRepo.Object);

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

    // === GetInvoiceFileAsync Tests ===

    private Invoice CreateInvoiceWithFile(string? filePath = "invoices/path/invoice.pdf")
    {
        var invoice = CreateInvoiceWithStatus(InvoiceStatus.Sent);
        invoice.FilePath = filePath;
        return invoice;
    }

    private static readonly byte[] StoredPdf = { 0x25, 0x50, 0x44, 0x46 };

    /// <summary>The storage holds the PDF only under the invoice's own path.</summary>
    private void SetupGetInvoiceFileScenario(string? filePath = "invoices/path/invoice.pdf")
    {
        _mockInvoiceRepo
            .Setup(r => r.GetByIdWithApplicationAsync(_invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateInvoiceWithFile(filePath));

        _mockFileStorage
            .Setup(f => f.GetFileAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(((byte[]?)null, "Soubor nenalezen.", 404));
        if (filePath is not null)
        {
            _mockFileStorage
                .Setup(f => f.GetFileAsync(filePath, It.IsAny<CancellationToken>()))
                .ReturnsAsync((StoredPdf, (string?)null, 200));
        }
    }

    [TestCase("organizer", false, 200)]
    [TestCase("parent", false, 200)]
    [TestCase("stranger", true, 200, Description = "admin")]
    [TestCase("stranger", false, 403)]
    public async Task GetInvoiceFileAsync_OrganizerParentOrAdminDownloadsStoredPdf(string viewer, bool isAdmin, int expectedStatus)
    {
        // Arrange
        SetupGetInvoiceFileScenario("invoices/custom/path.pdf");
        var userId = viewer switch { "organizer" => _organizerUserId, "parent" => _parentUserId, _ => Guid.NewGuid() };

        // Act
        var (fileBytes, fileName, error, statusCode) = await _service.GetInvoiceFileAsync(_invoiceId, userId, isAdmin);

        // Assert
        Assert.That(statusCode, Is.EqualTo(expectedStatus));
        if (expectedStatus == 200)
        {
            Assert.That(error, Is.Null);
            Assert.That(fileBytes, Is.EqualTo(StoredPdf));
            Assert.That(fileName, Is.EqualTo("INV-2026-00001.pdf"));
        }
        else
        {
            Assert.That(fileBytes, Is.Null);
            Assert.That(fileName, Is.Null);
            Assert.That(error, Is.EqualTo("Nemáte oprávnění stáhnout tuto fakturu."));
            _mockFileStorage.Verify(f => f.GetFileAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        }
    }

    [Test]
    public async Task GetInvoiceFileAsync_InvoiceNotFound_Returns404()
    {
        // Arrange
        _mockInvoiceRepo
            .Setup(r => r.GetByIdWithApplicationAsync(_invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Invoice?)null);

        // Act
        var (fileBytes, fileName, error, statusCode) = await _service.GetInvoiceFileAsync(
            _invoiceId, _organizerUserId, false);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(fileBytes, Is.Null);
            Assert.That(fileName, Is.Null);
            Assert.That(error, Is.EqualTo("Faktura nenalezena."));
            Assert.That(statusCode, Is.EqualTo(404));
        });
    }

    [Test]
    public async Task GetInvoiceFileAsync_NoFilePath_Returns404()
    {
        // Arrange
        SetupGetInvoiceFileScenario(filePath: null);

        // Act
        var (fileBytes, fileName, error, statusCode) = await _service.GetInvoiceFileAsync(
            _invoiceId, _organizerUserId, false);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(fileBytes, Is.Null);
            Assert.That(fileName, Is.Null);
            Assert.That(error, Is.EqualTo("Soubor faktury není k dispozici."));
            Assert.That(statusCode, Is.EqualTo(404));
        });
    }

    [Test]
    public async Task GetInvoiceFileAsync_EmptyFilePath_Returns404()
    {
        // Arrange
        SetupGetInvoiceFileScenario(filePath: "");

        // Act
        var (fileBytes, fileName, error, statusCode) = await _service.GetInvoiceFileAsync(
            _invoiceId, _organizerUserId, false);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(fileBytes, Is.Null);
            Assert.That(statusCode, Is.EqualTo(404));
        });
    }

    [Test]
    public async Task GetInvoiceFileAsync_FileStorageReturnsError_PropagatesError()
    {
        // Arrange
        _mockInvoiceRepo
            .Setup(r => r.GetByIdWithApplicationAsync(_invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateInvoiceWithFile());

        _mockFileStorage
            .Setup(f => f.GetFileAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(((byte[]?)null, "Úložiště souborů je nedostupné.", 503));

        // Act
        var (fileBytes, fileName, error, statusCode) = await _service.GetInvoiceFileAsync(
            _invoiceId, _organizerUserId, false);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(fileBytes, Is.Null);
            Assert.That(error, Is.EqualTo("Úložiště souborů je nedostupné."));
            Assert.That(statusCode, Is.EqualTo(503));
        });
    }

    // === GetInvoiceDetailAsync Tests ===

    private Invoice CreateFullInvoice()
    {
        return new Invoice
        {
            Id = _invoiceId,
            ApplicationId = _applicationId,
            InvoiceNumber = "INV-2026-00001",
            Amount = 1500m,
            Currency = "CZK",
            DueDate = new DateTime(2026, 7, 15, 0, 0, 0, DateTimeKind.Utc),
            VariableSymbol = "12345",
            Status = InvoiceStatus.Sent,
            IsGenerated = true,
            FilePath = "invoices/path/invoice.pdf",
            IssuedAt = new DateTime(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc),
            SentAt = new DateTime(2026, 6, 2, 10, 0, 0, DateTimeKind.Utc),
            PaidAt = null,
            CancelledAt = null,
            CancelReason = null,
            ReminderCount = 1,
            LastReminderSentAt = new DateTime(2026, 7, 10, 10, 0, 0, DateTimeKind.Utc),
            CreatedAt = new DateTime(2026, 6, 1, 9, 0, 0, DateTimeKind.Utc),
            UpdatedAt = new DateTime(2026, 7, 10, 10, 0, 0, DateTimeKind.Utc),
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

    private void SetupGetInvoiceDetailScenario(Invoice? invoice = null)
    {
        _mockInvoiceRepo
            .Setup(r => r.GetByIdWithApplicationAsync(_invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(invoice ?? CreateFullInvoice());
    }

    [Test]
    public async Task GetInvoiceDetailAsync_OrganizerOwner_Returns200WithDetail()
    {
        // Arrange
        SetupGetInvoiceDetailScenario();

        // Act
        var (response, error, statusCode) = await _service.GetInvoiceDetailAsync(
            _invoiceId, _organizerUserId, false);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(statusCode, Is.EqualTo(200));
            Assert.That(error, Is.Null);
            Assert.That(response, Is.Not.Null);
            Assert.That(response!.Id, Is.EqualTo(_invoiceId));
            Assert.That(response.ApplicationId, Is.EqualTo(_applicationId));
            Assert.That(response.InvoiceNumber, Is.EqualTo("INV-2026-00001"));
            Assert.That(response.Amount, Is.EqualTo(1500m));
            Assert.That(response.Currency, Is.EqualTo("CZK"));
            Assert.That(response.DueDate, Is.EqualTo(new DateTime(2026, 7, 15, 0, 0, 0, DateTimeKind.Utc)));
            Assert.That(response.VariableSymbol, Is.EqualTo("12345"));
            Assert.That(response.Status, Is.EqualTo(InvoiceStatus.Sent));
            Assert.That(response.IsGenerated, Is.True);
            Assert.That(response.FileUrl, Is.EqualTo($"/api/invoices/{_invoiceId}/file"));
            Assert.That(response.IssuedAt, Is.EqualTo(new DateTime(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc)));
            Assert.That(response.SentAt, Is.EqualTo(new DateTime(2026, 6, 2, 10, 0, 0, DateTimeKind.Utc)));
            Assert.That(response.PaidAt, Is.Null);
            Assert.That(response.CancelledAt, Is.Null);
            Assert.That(response.CancelReason, Is.Null);
            Assert.That(response.ReminderCount, Is.EqualTo(1));
            Assert.That(response.LastReminderSentAt, Is.EqualTo(new DateTime(2026, 7, 10, 10, 0, 0, DateTimeKind.Utc)));
            Assert.That(response.CreatedAt, Is.EqualTo(new DateTime(2026, 6, 1, 9, 0, 0, DateTimeKind.Utc)));
            Assert.That(response.UpdatedAt, Is.EqualTo(new DateTime(2026, 7, 10, 10, 0, 0, DateTimeKind.Utc)));
        });
    }

    [TestCase("parent", false, 200)]
    [TestCase("stranger", true, 200, Description = "admin")]
    [TestCase("stranger", false, 403)]
    public async Task GetInvoiceDetailAsync_ParentAndAdminSeeInvoiceStrangerDoesNot(string viewer, bool isAdmin, int expectedStatus)
    {
        // Arrange (the organizer's full view is covered by _OrganizerOwner_Returns200WithDetail)
        SetupGetInvoiceDetailScenario();
        var userId = viewer == "parent" ? _parentUserId : Guid.NewGuid();

        // Act
        var (response, error, statusCode) = await _service.GetInvoiceDetailAsync(_invoiceId, userId, isAdmin);

        // Assert
        Assert.That(statusCode, Is.EqualTo(expectedStatus));
        if (expectedStatus == 200)
        {
            Assert.That(response!.Id, Is.EqualTo(_invoiceId));
            Assert.That(response.InvoiceNumber, Is.EqualTo("INV-2026-00001"));
        }
        else
        {
            Assert.That(response, Is.Null);
            Assert.That(error, Is.EqualTo("Nemáte oprávnění zobrazit tuto fakturu."));
        }
    }

    [Test]
    public async Task GetInvoiceDetailAsync_InvoiceNotFound_Returns404()
    {
        // Arrange
        _mockInvoiceRepo
            .Setup(r => r.GetByIdWithApplicationAsync(_invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Invoice?)null);

        // Act
        var (response, error, statusCode) = await _service.GetInvoiceDetailAsync(
            _invoiceId, _organizerUserId, false);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Null);
            Assert.That(error, Is.EqualTo("Faktura nenalezena."));
            Assert.That(statusCode, Is.EqualTo(404));
        });
    }

    [Test]
    public async Task GetInvoiceDetailAsync_NoFilePath_ReturnsNullFileUrl()
    {
        // Arrange
        var invoice = CreateFullInvoice();
        invoice.FilePath = null;
        SetupGetInvoiceDetailScenario(invoice);

        // Act
        var (response, error, statusCode) = await _service.GetInvoiceDetailAsync(
            _invoiceId, _organizerUserId, false);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(statusCode, Is.EqualTo(200));
            Assert.That(response, Is.Not.Null);
            Assert.That(response!.FileUrl, Is.Null);
        });
    }

    [Test]
    public async Task GetInvoiceDetailAsync_PaidInvoice_ReturnsPaidAtField()
    {
        // Arrange
        var invoice = CreateFullInvoice();
        invoice.Status = InvoiceStatus.Paid;
        invoice.PaidAt = new DateTime(2026, 7, 1, 12, 0, 0, DateTimeKind.Utc);
        SetupGetInvoiceDetailScenario(invoice);

        // Act
        var (response, error, statusCode) = await _service.GetInvoiceDetailAsync(
            _invoiceId, _organizerUserId, false);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(statusCode, Is.EqualTo(200));
            Assert.That(response!.Status, Is.EqualTo(InvoiceStatus.Paid));
            Assert.That(response.PaidAt, Is.EqualTo(new DateTime(2026, 7, 1, 12, 0, 0, DateTimeKind.Utc)));
        });
    }

    [Test]
    public async Task GetInvoiceDetailAsync_CancelledInvoice_ReturnsCancelFields()
    {
        // Arrange
        var invoice = CreateFullInvoice();
        invoice.Status = InvoiceStatus.Cancelled;
        invoice.CancelledAt = new DateTime(2026, 7, 5, 10, 0, 0, DateTimeKind.Utc);
        invoice.CancelReason = "Duplicate invoice";
        SetupGetInvoiceDetailScenario(invoice);

        // Act
        var (response, error, statusCode) = await _service.GetInvoiceDetailAsync(
            _invoiceId, _organizerUserId, false);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(statusCode, Is.EqualTo(200));
            Assert.That(response!.Status, Is.EqualTo(InvoiceStatus.Cancelled));
            Assert.That(response.CancelledAt, Is.EqualTo(new DateTime(2026, 7, 5, 10, 0, 0, DateTimeKind.Utc)));
            Assert.That(response.CancelReason, Is.EqualTo("Duplicate invoice"));
        });
    }

    // --- GetInvoicesByCampIdAsync Tests ---

    private Camp CreateCampWithOrganizer() =>
        TestEntities.CampWithOrganizer(_campId, _organizerUserId, _organizerId, "Summer Camp 2026");

    private List<Invoice> CreateSampleInvoices()
    {
        var app1Id = Guid.NewGuid();
        var app2Id = Guid.NewGuid();
        return new List<Invoice>
        {
            new Invoice
            {
                Id = Guid.NewGuid(),
                ApplicationId = app1Id,
                InvoiceNumber = "INV-2026-001",
                Amount = 5000m,
                Currency = "CZK",
                DueDate = new DateTime(2026, 6, 1),
                Status = InvoiceStatus.Sent,
                IsGenerated = true,
                SentAt = new DateTime(2026, 5, 10),
                PaidAt = null,
                Application = new CampApplication { Id = app1Id, CampId = _campId }
            },
            new Invoice
            {
                Id = Guid.NewGuid(),
                ApplicationId = app2Id,
                InvoiceNumber = "INV-2026-002",
                Amount = 5000m,
                Currency = "CZK",
                DueDate = new DateTime(2026, 6, 15),
                Status = InvoiceStatus.Paid,
                IsGenerated = false,
                SentAt = new DateTime(2026, 5, 12),
                PaidAt = new DateTime(2026, 5, 20),
                Application = new CampApplication { Id = app2Id, CampId = _campId }
            }
        };
    }

    [Test]
    public async Task GetInvoicesByCampIdAsync_OrganizerOwner_Returns200WithInvoices()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        var invoices = CreateSampleInvoices();
        _mockCampRepo.Setup(r => r.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        _mockInvoiceRepo.Setup(r => r.GetByCampIdAsync(_campId, null, null, false, 1, 10, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync((invoices, 2));
        _mockChildInfoRepo.Setup(r => r.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            [
                new ChildInfo { FirstName = "Jan", LastName = "Novák", ApplicationId = invoices[0].ApplicationId },
                new ChildInfo { FirstName = "Eva", LastName = "Svobodová", ApplicationId = invoices[1].ApplicationId },
            ]);

        // Act
        var (response, error, statusCode) = await _service.GetInvoicesByCampIdAsync(
            _campId, _organizerUserId, false, null, null, false, 1, 10, "createdAt");

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.Items, Has.Count.EqualTo(2));
        Assert.That(response.TotalCount, Is.EqualTo(2));
        Assert.That(response.Page, Is.EqualTo(1));
        Assert.That(response.PageSize, Is.EqualTo(10));
        Assert.That(response.Items[0].InvoiceNumber, Is.EqualTo("INV-2026-001"));
        Assert.That(response.Items[0].ChildFirstName, Is.EqualTo("Jan"));
        Assert.That(response.Items[0].ChildLastName, Is.EqualTo("Novák"));
        Assert.That(response.Items[0].Amount, Is.EqualTo(5000m));
        Assert.That(response.Items[0].Currency, Is.EqualTo("CZK"));
        Assert.That(response.Items[0].Status, Is.EqualTo(InvoiceStatus.Sent));
        Assert.That(response.Items[0].IsGenerated, Is.True);
        Assert.That(response.Items[0].SentAt, Is.EqualTo(new DateTime(2026, 5, 10)));
        Assert.That(response.Items[0].PaidAt, Is.Null);
        Assert.That(response.Items[1].InvoiceNumber, Is.EqualTo("INV-2026-002"));
        Assert.That(response.Items[1].ChildFirstName, Is.EqualTo("Eva"));
        Assert.That(response.Items[1].ChildLastName, Is.EqualTo("Svobodová"));
        Assert.That(response.Items[1].Status, Is.EqualTo(InvoiceStatus.Paid));
        Assert.That(response.Items[1].IsGenerated, Is.False);
        Assert.That(response.Items[1].SentAt, Is.EqualTo(new DateTime(2026, 5, 12)));
        Assert.That(response.Items[1].PaidAt, Is.EqualTo(new DateTime(2026, 5, 20)));
    }

    [Test]
    public async Task GetInvoicesByCampIdAsync_Admin_Returns200()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        var invoices = CreateSampleInvoices();
        var adminUserId = Guid.NewGuid();
        _mockCampRepo.Setup(r => r.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        _mockInvoiceRepo.Setup(r => r.GetByCampIdAsync(_campId, null, null, false, 1, 10, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync((invoices, 2));

        // Act
        var (response, error, statusCode) = await _service.GetInvoicesByCampIdAsync(
            _campId, adminUserId, true, null, null, false, 1, 10, "createdAt");

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.Items, Has.Count.EqualTo(2));
    }

    [Test]
    public async Task GetInvoicesByCampIdAsync_CampNotFound_Returns404()
    {
        // Arrange
        _mockCampRepo.Setup(r => r.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Camp?)null);

        // Act
        var (response, error, statusCode) = await _service.GetInvoicesByCampIdAsync(
            _campId, _organizerUserId, false, null, null, false, 1, 10, "createdAt");

        // Assert
        Assert.That(statusCode, Is.EqualTo(404));
        Assert.That(error, Is.EqualTo("Akce nenalezena."));
        Assert.That(response, Is.Null);
    }

    [Test]
    public async Task GetInvoicesByCampIdAsync_UnauthorizedUser_Returns403()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        var otherUserId = Guid.NewGuid();
        _mockCampRepo.Setup(r => r.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        // Act
        var (response, error, statusCode) = await _service.GetInvoicesByCampIdAsync(
            _campId, otherUserId, false, null, null, false, 1, 10, "createdAt");

        // Assert
        Assert.That(statusCode, Is.EqualTo(403));
        Assert.That(error, Is.EqualTo("Přístup odepřen."));
        Assert.That(response, Is.Null);
    }

    [Test]
    public async Task GetInvoicesByCampIdAsync_EmptyResult_ReturnsEmptyList()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _mockCampRepo.Setup(r => r.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        _mockInvoiceRepo.Setup(r => r.GetByCampIdAsync(_campId, null, null, false, 1, 10, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<Invoice>(), 0));

        // Act
        var (response, error, statusCode) = await _service.GetInvoicesByCampIdAsync(
            _campId, _organizerUserId, false, null, null, false, 1, 10, "createdAt");

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.Items, Is.Empty);
        Assert.That(response.TotalCount, Is.EqualTo(0));
    }

    [Test]
    public async Task GetInvoicesByCampIdAsync_PassesFiltersToRepository()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _mockCampRepo.Setup(r => r.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        _mockInvoiceRepo.Setup(r => r.GetByCampIdAsync(_campId, "Sent", true, true, 2, 5, "duedate", It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<Invoice>(), 0));

        // Act
        await _service.GetInvoicesByCampIdAsync(
            _campId, _organizerUserId, false, "Sent", true, true, 2, 5, "duedate");

        // Assert
        _mockInvoiceRepo.Verify(r => r.GetByCampIdAsync(
            _campId, "Sent", true, true, 2, 5, "duedate", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task GetInvoicesByCampIdAsync_NoChildInfo_ReturnsNullChildFields()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        var invoices = new List<Invoice>
        {
            new Invoice
            {
                Id = Guid.NewGuid(),
                ApplicationId = Guid.NewGuid(),
                InvoiceNumber = "INV-2026-010",
                Amount = 3000m,
                Currency = "CZK",
                DueDate = new DateTime(2026, 7, 1),
                Status = InvoiceStatus.Draft,
                Application = new CampApplication { Id = Guid.NewGuid(), CampId = _campId }
            }
        };
        _mockCampRepo.Setup(r => r.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        _mockInvoiceRepo.Setup(r => r.GetByCampIdAsync(_campId, null, null, false, 1, 10, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync((invoices, 1));
        _mockChildInfoRepo.Setup(r => r.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => []);

        // Act
        var (response, error, statusCode) = await _service.GetInvoicesByCampIdAsync(
            _campId, _organizerUserId, false, null, null, false, 1, 10, "createdAt");

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Items[0].ChildFirstName, Is.Null);
        Assert.That(response.Items[0].ChildLastName, Is.Null);
    }

    [Test]
    public async Task GetInvoicesByCampIdAsync_ReadsTheChildrenOfThePageInOneQuery_NotOnePerInvoice()
    {
        var camp = CreateCampWithOrganizer();
        var invoices = CreateSampleInvoices();
        _mockCampRepo.Setup(r => r.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(camp);
        _mockInvoiceRepo.Setup(r => r.GetByCampIdAsync(_campId, null, null, false, 1, 10, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync((invoices, 2));

        await _service.GetInvoicesByCampIdAsync(_campId, _organizerUserId, false, null, null, false, 1, 10, "createdAt");

        _mockChildInfoRepo.Verify(r => r.GetByApplicationIdsAsync(
            It.Is<List<Guid>>(ids => ids.Count == 2 && ids.Contains(invoices[0].ApplicationId) && ids.Contains(invoices[1].ApplicationId)), It.IsAny<CancellationToken>()), Times.Once);
        _mockChildInfoRepo.Verify(r => r.GetByApplicationIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestCase("banana")]
    [TestCase("3")]
    [TestCase("99")]
    [TestCase("Sent,Paid")]
    public async Task GetInvoicesByCampIdAsync_AStatusThatIsNoStatusName_Is400WithTheAllowedValues_AndNothingIsRead(string status)
    {
        var camp = CreateCampWithOrganizer();
        _mockCampRepo.Setup(r => r.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(camp);

        var (response, error, statusCode) = await _service.GetInvoicesByCampIdAsync(_campId, _organizerUserId, false, status, null, false, 1, 10, "createdAt");

        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(InvoiceQueryService.InvalidStatusFilter));
        Assert.That(error, Does.Contain("PartiallyPaid").And.Contain("Overdue").And.Contain("Draft"), "the allowed values are in the text for the caller");
        _mockInvoiceRepo.Verify(r => r.GetByCampIdAsync(
            It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<bool?>(), It.IsAny<bool>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestCase("Draft")]
    [TestCase("partiallypaid")]
    [TestCase("OVERDUE")]
    [TestCase(" Paid ")]
    public async Task GetInvoicesByCampIdAsync_AStatusNameInAnyCase_IsPassedOn(string status)
    {
        var camp = CreateCampWithOrganizer();
        _mockCampRepo.Setup(r => r.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(camp);
        _mockInvoiceRepo.Setup(r => r.GetByCampIdAsync(_campId, status, null, false, 1, 10, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<Invoice>(), 0));

        var (_, _, statusCode) = await _service.GetInvoicesByCampIdAsync(_campId, _organizerUserId, false, status, null, false, 1, 10, "createdAt");

        Assert.That(statusCode, Is.EqualTo(200));
    }

    [Test]
    public async Task GetInvoicesByCampIdAsync_AnEmptyStatus_IsNoFilter()
    {
        var camp = CreateCampWithOrganizer();
        _mockCampRepo.Setup(r => r.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(camp);
        _mockInvoiceRepo.Setup(r => r.GetByCampIdAsync(_campId, "", null, false, 1, 10, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<Invoice>(), 0));

        var (_, _, statusCode) = await _service.GetInvoicesByCampIdAsync(_campId, _organizerUserId, false, "", null, false, 1, 10, "createdAt");

        Assert.That(statusCode, Is.EqualTo(200));
    }

    [Test]
    public async Task GetInvoicesByCampIdAsync_PaginationWorks()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        var invoice = new Invoice
        {
            Id = Guid.NewGuid(),
            ApplicationId = Guid.NewGuid(),
            InvoiceNumber = "INV-2026-003",
            Amount = 4000m,
            Currency = "CZK",
            DueDate = new DateTime(2026, 8, 1),
            Status = InvoiceStatus.Sent,
            Application = new CampApplication { Id = Guid.NewGuid(), CampId = _campId }
        };
        _mockCampRepo.Setup(r => r.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        _mockInvoiceRepo.Setup(r => r.GetByCampIdAsync(_campId, null, null, false, 2, 5, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<Invoice> { invoice }, 12));

        // Act
        var (response, error, statusCode) = await _service.GetInvoicesByCampIdAsync(
            _campId, _organizerUserId, false, null, null, false, 2, 5, "createdAt");

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Page, Is.EqualTo(2));
        Assert.That(response.PageSize, Is.EqualTo(5));
        Assert.That(response.TotalCount, Is.EqualTo(12));
        Assert.That(response.TotalPages, Is.EqualTo(3));
        Assert.That(response.Items, Has.Count.EqualTo(1));
    }

    // === GetInvoiceQrCodeAsync Tests ===

    private static readonly byte[] QrPng = { 0x89, 0x50, 0x4E, 0x47 };

    private Invoice CreateQrCodeInvoice(InvoiceStatus status = InvoiceStatus.Sent, bool isGenerated = true)
    {
        var invoice = CreateInvoiceWithStatus(status);
        invoice.IsGenerated = isGenerated;
        return invoice;
    }

    // B-302: the QR and the account of "Jak zaplatit" are the ones the invoice was issued with (its supplier copy); the service has no access to the
    // organizer's live billing details at all.
    private static void GiveSupplierCopy(Invoice invoice, string? iban, string? bankAccount = null)
    {
        invoice.SupplierName = "Tábory s.r.o.";
        invoice.SupplierICO = "12345678";
        invoice.SupplierBankAccount = bankAccount;
        invoice.SupplierBankAccountIBAN = iban;
    }

    private Invoice SetupQrCodeScenario(InvoiceStatus status = InvoiceStatus.Sent, bool isGenerated = true, string? iban = "CZ6508000000000123456789")
    {
        var invoice = CreateQrCodeInvoice(status, isGenerated);
        GiveSupplierCopy(invoice, iban);
        _mockInvoiceRepo
            .Setup(r => r.GetByIdWithApplicationAsync(_invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(invoice);
        _mockSpdQrCodeService
            .Setup(s => s.GenerateQrCode(It.IsAny<SpdPaymentRequest>()))
            .Returns(QrPng);
        return invoice;
    }

    [TestCase(InvoiceStatus.Issued)]
    [TestCase(InvoiceStatus.Sent)]
    [TestCase(InvoiceStatus.Overdue)]
    [TestCase(InvoiceStatus.PartiallyPaid)]
    public async Task GetInvoiceQrCodeAsync_PayableGeneratedInvoice_ReturnsSpdQrForTheIbanOfTheInvoiceItsAmountAndVs(InvoiceStatus status)
    {
        // Arrange
        SetupQrCodeScenario(status);
        SpdPaymentRequest? request = null;
        _mockSpdQrCodeService
            .Setup(s => s.GenerateQrCode(It.IsAny<SpdPaymentRequest>()))
            .Callback<SpdPaymentRequest>(r => request = r)
            .Returns(QrPng);

        // Act
        var (qrBytes, error, statusCode) = await _service.GetInvoiceQrCodeAsync(_invoiceId, _parentUserId, false);

        // Assert
        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(qrBytes, Is.EqualTo(QrPng));
            Assert.That(request!.Iban, Is.EqualTo("CZ6508000000000123456789"));
            Assert.That(request.Amount, Is.EqualTo(1500m));
            Assert.That(request.Currency, Is.EqualTo("CZK"));
            Assert.That(request.VariableSymbol, Is.EqualTo("12345"));
            Assert.That(request.Message, Is.EqualTo("Faktura INV-2026-00001"));
        });
    }

    // D-053: after partial payments the QR payment asks for the rest, not the invoice amount.
    [TestCase(InvoiceStatus.PartiallyPaid, 400, 1100)]
    [TestCase(InvoiceStatus.Overdue, 1000, 500)]
    [TestCase(InvoiceStatus.Overdue, 1499.5, 0.5)]
    public async Task GetInvoiceQrCodeAsync_AfterPartialPayments_AsksForTheAmountDue(InvoiceStatus status, decimal paid, decimal due)
    {
        // Arrange
        var invoice = SetupQrCodeScenario(status);
        invoice.PaidAmount = paid;
        SpdPaymentRequest? request = null;
        _mockSpdQrCodeService
            .Setup(s => s.GenerateQrCode(It.IsAny<SpdPaymentRequest>()))
            .Callback<SpdPaymentRequest>(r => request = r)
            .Returns(QrPng);

        // Act
        var (_, error, statusCode) = await _service.GetInvoiceQrCodeAsync(_invoiceId, _parentUserId, false);

        // Assert
        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(request!.Amount, Is.EqualTo(due));
    }

    [TestCase("parent", false, 200)]
    [TestCase("organizer", false, 200)]
    [TestCase("stranger", true, 200, Description = "admin")]
    [TestCase("stranger", false, 403)]
    public async Task GetInvoiceQrCodeAsync_ParentOrganizerAndAdminOnly(string viewer, bool isAdmin, int expectedStatus)
    {
        // Arrange
        SetupQrCodeScenario();
        var userId = viewer switch { "parent" => _parentUserId, "organizer" => _organizerUserId, _ => Guid.NewGuid() };

        // Act
        var (qrBytes, error, statusCode) = await _service.GetInvoiceQrCodeAsync(_invoiceId, userId, isAdmin);

        // Assert
        Assert.That(statusCode, Is.EqualTo(expectedStatus));
        if (expectedStatus == 200)
        {
            Assert.That(qrBytes, Is.EqualTo(QrPng));
        }
        else
        {
            Assert.That(qrBytes, Is.Null);
            Assert.That(error, Is.EqualTo("Nemáte oprávnění zobrazit QR kód této faktury."));
            _mockSpdQrCodeService.Verify(s => s.GenerateQrCode(It.IsAny<SpdPaymentRequest>()), Times.Never);
        }
    }

    [Test]
    public async Task GetInvoiceQrCodeAsync_InvoiceNotFound_Returns404()
    {
        _mockInvoiceRepo
            .Setup(r => r.GetByIdWithApplicationAsync(_invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Invoice?)null);

        var (qrBytes, error, statusCode) = await _service.GetInvoiceQrCodeAsync(_invoiceId, _parentUserId, false);

        Assert.That(statusCode, Is.EqualTo(404));
        Assert.That(qrBytes, Is.Null);
        Assert.That(error, Is.EqualTo("Faktura nenalezena."));
    }

    private static IEnumerable<TestCaseData> QrRejections()
    {
        const string onlyPayable = "QR kód je dostupný pouze pro vystavené, odeslané, částečně uhrazené nebo po splatnosti faktury.";
        // B-080 (D-053): no IBAN means no QR code to return - 404, not a bad request; the invoice detail says
        // QrAvailable = false so the parent's page does not ask.
        const string noIban = "QR kód pro platbu není k dispozici: pořadatel nemá vyplněný IBAN.";
        yield return new TestCaseData(InvoiceStatus.Sent, false, 1500m, true, "CZ6508000000000123456789",
            "QR kód je dostupný pouze pro systémem generované faktury.", 400).SetName("GetInvoiceQrCodeAsync_Rejected(uploaded invoice)");
        yield return new TestCaseData(InvoiceStatus.Draft, true, 1500m, true, "CZ6508000000000123456789", onlyPayable, 400)
            .SetName("GetInvoiceQrCodeAsync_Rejected(draft)");
        yield return new TestCaseData(InvoiceStatus.Paid, true, 1500m, true, "CZ6508000000000123456789", onlyPayable, 400)
            .SetName("GetInvoiceQrCodeAsync_Rejected(paid)");
        yield return new TestCaseData(InvoiceStatus.Cancelled, true, 1500m, true, "CZ6508000000000123456789", onlyPayable, 400)
            .SetName("GetInvoiceQrCodeAsync_Rejected(cancelled)");
        // Regression (domain#21): a 0 Kč invoice (free event) made the SPD QR service throw -> HTTP 500
        yield return new TestCaseData(InvoiceStatus.Sent, true, 0m, true, "CZ6508000000000123456789",
            "QR kód nelze vytvořit pro fakturu s nulovou částkou.", 400).SetName("GetInvoiceQrCodeAsync_Rejected(zero amount)");
        yield return new TestCaseData(InvoiceStatus.Sent, true, 1500m, true, null, noIban, 404)
            .SetName("GetInvoiceQrCodeAsync_Rejected(organizer without IBAN)");
        yield return new TestCaseData(InvoiceStatus.Sent, true, 1500m, false, null, noIban, 404)
            .SetName("GetInvoiceQrCodeAsync_Rejected(invoice issued without billing details)");
    }

    [TestCaseSource(nameof(QrRejections))]
    public async Task GetInvoiceQrCodeAsync_Rejected(InvoiceStatus status, bool isGenerated, decimal amount, bool hasSupplierCopy,
        string? iban, string expectedError, int expectedStatus)
    {
        // Arrange
        var invoice = SetupQrCodeScenario(status, isGenerated, iban);
        invoice.Amount = amount;
        if (!hasSupplierCopy)
        {
            invoice.SupplierName = null;
            invoice.SupplierICO = null;
        }

        // Act
        var (qrBytes, error, statusCode) = await _service.GetInvoiceQrCodeAsync(_invoiceId, _parentUserId, false);

        // Assert
        Assert.That(statusCode, Is.EqualTo(expectedStatus));
        Assert.That(qrBytes, Is.Null);
        Assert.That(error, Is.EqualTo(expectedError));
        _mockSpdQrCodeService.Verify(s => s.GenerateQrCode(It.IsAny<SpdPaymentRequest>()), Times.Never);
    }

    // === Payments and "Jak zaplatit" in the detail (D-053, B-022) ===

    private Invoice SetupPaymentDetailScenario(InvoiceStatus status, decimal paidAmount, bool isGenerated = true,
        string? iban = "CZ6508000000000123456789", string? bankAccount = "19-2000145399/0800", decimal campPrice = 1500m)
    {
        var invoice = CreateInvoiceWithStatus(status);
        invoice.IsGenerated = isGenerated;
        invoice.PaidAmount = paidAmount;
        invoice.Application.Camp.Price = campPrice;
        GiveSupplierCopy(invoice, iban, bankAccount);
        _mockInvoiceRepo
            .Setup(r => r.GetByIdWithApplicationAsync(_invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(invoice);
        return invoice;
    }

    [Test]
    public async Task GetInvoiceDetailAsync_PartiallyPaid_ReturnsPaidSumAmountDuePaymentsAndHowToPay()
    {
        // Arrange
        SetupPaymentDetailScenario(InvoiceStatus.PartiallyPaid, 500m);
        var first = new Payment
        {
            Id = Guid.NewGuid(), InvoiceId = _invoiceId, Amount = 200m, Currency = "CZK", Status = PaymentStatus.Refunded,
            PaidAt = Now.AddDays(-5), RefundedAt = Now.AddDays(-4), RefundReason = "omyl", CreatedAt = Now.AddDays(-5)
        };
        var second = new Payment
        {
            Id = Guid.NewGuid(), InvoiceId = _invoiceId, Amount = 500m, Currency = "CZK", Status = PaymentStatus.Paid,
            PaidAt = Now.AddDays(-2), CreatedAt = Now.AddDays(-2)
        };
        _mockPaymentRepo.Setup(r => r.GetAllByInvoiceIdAsync(_invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync([second, first]);

        // Act
        var (response, error, statusCode) = await _service.GetInvoiceDetailAsync(_invoiceId, _parentUserId, false);

        // Assert
        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(response!.PaidAmount, Is.EqualTo(500m));
            Assert.That(response.AmountDue, Is.EqualTo(1000m));
            Assert.That(response.Payments.Select(p => p.Id), Is.EqualTo(new[] { first.Id, second.Id }), "oldest first");
            Assert.That(response.Payments[0].Status, Is.EqualTo(PaymentStatus.Refunded));
            Assert.That(response.Payments[0].RefundReason, Is.EqualTo("omyl"));
            Assert.That(response.Payments[1].Amount, Is.EqualTo(500m));
            Assert.That(response.PaymentInstructions!.BankAccount, Is.EqualTo("19-2000145399/0800"));
            Assert.That(response.PaymentInstructions.Iban, Is.EqualTo("CZ6508000000000123456789"));
            Assert.That(response.PaymentInstructions.QrAvailable, Is.True);
        });
    }

    // Nothing to pay, nothing to show: a paid or cancelled invoice, or any invoice of a free event (D-052).
    [TestCase(InvoiceStatus.Paid, 1500, 1500)]
    [TestCase(InvoiceStatus.Cancelled, 0, 1500)]
    [TestCase(InvoiceStatus.Sent, 0, 0)]
    public async Task GetInvoiceDetailAsync_NothingDueOrFreeEvent_HasNoPaymentInstructions(InvoiceStatus status, decimal paid, decimal campPrice)
    {
        SetupPaymentDetailScenario(status, paid, campPrice: campPrice);

        var (response, error, statusCode) = await _service.GetInvoiceDetailAsync(_invoiceId, _parentUserId, false);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(response!.PaymentInstructions, Is.Null);
        if (status != InvoiceStatus.Sent)
        {
            Assert.That(response.AmountDue, Is.EqualTo(0m));
        }
    }

    // The QR code is offered exactly when GET …/qr returns it (B-080): an uploaded invoice or an organizer without IBAN
    // still gets the account block, without the QR code.
    [TestCase(true, "CZ6508000000000123456789", true)]
    [TestCase(false, "CZ6508000000000123456789", false)]
    [TestCase(true, null, false)]
    public async Task GetInvoiceDetailAsync_QrAvailableMatchesTheQrEndpoint(bool isGenerated, string? iban, bool expected)
    {
        SetupPaymentDetailScenario(InvoiceStatus.Sent, 0m, isGenerated, iban, bankAccount: null);
        _mockSpdQrCodeService.Setup(s => s.GenerateQrCode(It.IsAny<SpdPaymentRequest>())).Returns(QrPng);

        var (detail, _, _) = await _service.GetInvoiceDetailAsync(_invoiceId, _parentUserId, false);
        var (_, _, qrStatus) = await _service.GetInvoiceQrCodeAsync(_invoiceId, _parentUserId, false);

        Assert.That(detail!.PaymentInstructions, Is.Not.Null);
        Assert.That(detail.PaymentInstructions!.QrAvailable, Is.EqualTo(expected));
        Assert.That(qrStatus == 200, Is.EqualTo(expected));
        Assert.That(detail.PaymentInstructions.BankAccount, Is.Null);
        Assert.That(detail.PaymentInstructions.Iban, Is.EqualTo(iban));
    }

    [Test]
    public async Task GetInvoicesByCampIdAsync_ListsPaidSumAmountDueAndPaymentsOfEachInvoice()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        var partial = new Invoice
        {
            Id = Guid.NewGuid(), ApplicationId = Guid.NewGuid(), InvoiceNumber = "INV-2026-010", Amount = 3000m, PaidAmount = 1000m,
            Currency = "CZK", DueDate = new DateTime(2026, 8, 1), Status = InvoiceStatus.PartiallyPaid,
            Application = new CampApplication { Id = Guid.NewGuid(), CampId = _campId }
        };
        var unpaid = new Invoice
        {
            Id = Guid.NewGuid(), ApplicationId = Guid.NewGuid(), InvoiceNumber = "INV-2026-011", Amount = 3000m,
            Currency = "CZK", DueDate = new DateTime(2026, 8, 1), Status = InvoiceStatus.Sent,
            Application = new CampApplication { Id = Guid.NewGuid(), CampId = _campId }
        };
        _mockCampRepo.Setup(r => r.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(camp);
        _mockInvoiceRepo.Setup(r => r.GetByCampIdAsync(_campId, null, null, false, 1, 50, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<Invoice> { partial, unpaid }, 2));
        var payment = new Payment
        {
            Id = Guid.NewGuid(), InvoiceId = partial.Id, Amount = 1000m, Currency = "CZK", Status = PaymentStatus.Paid,
            PaidAt = Now, CreatedAt = Now
        };
        _mockPaymentRepo.Setup(r => r.GetByInvoiceIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([payment]);

        // Act
        var (response, _, statusCode) = await _service.GetInvoicesByCampIdAsync(
            _campId, _organizerUserId, false, null, null, false, 1, 50, "createdAt");

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        var partialItem = response!.Items.Single(i => i.Id == partial.Id);
        var unpaidItem = response.Items.Single(i => i.Id == unpaid.Id);
        Assert.Multiple(() =>
        {
            Assert.That(partialItem.Status, Is.EqualTo(InvoiceStatus.PartiallyPaid));
            Assert.That(partialItem.PaidAmount, Is.EqualTo(1000m));
            Assert.That(partialItem.AmountDue, Is.EqualTo(2000m));
            Assert.That(partialItem.Payments.Single().Id, Is.EqualTo(payment.Id));
            Assert.That(unpaidItem.PaidAmount, Is.EqualTo(0m));
            Assert.That(unpaidItem.AmountDue, Is.EqualTo(3000m));
            Assert.That(unpaidItem.Payments, Is.Empty);
        });
    }
}
