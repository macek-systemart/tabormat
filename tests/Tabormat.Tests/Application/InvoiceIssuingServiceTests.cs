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

/// <summary>Vystavení faktur rodičům: nahrání vlastního PDF, generování, nahrazení a hromadné generování.</summary>
[TestFixture]
public class InvoiceIssuingServiceTests
{
    private Mock<IApplicationRepository> _mockApplicationRepo = null!;
    private Mock<IInvoiceRepository> _mockInvoiceRepo = null!;
    private Mock<IFileStorageService> _mockFileStorage = null!;
    // InvoiceIssuingService has no e-mail queue, so issuing cannot send anything (the invoice goes out only through
    // InvoiceDeliveryService). The mock stays for the "no e-mail" checks of the tests moved from InvoiceServiceTests.
    private Mock<IEmailQueueService> _mockEmailQueue = null!;
    private Mock<IInvoiceGeneratorService> _mockInvoiceGenerator = null!;
    private Mock<IOrganizerBillingRepository> _mockBillingRepo = null!;
    private Mock<ICampRepository> _mockCampRepo = null!;
    private InvoiceIssuingService _service = null!;

    // 23:30 UTC on 31 December is already 1 January 2027 in Prague: the UTC and the Prague year differ.
    private static readonly DateTime Now = new(2026, 12, 31, 23, 30, 0, DateTimeKind.Utc);

    /// <summary>The first bytes of a PDF: the upload checks the content, not only the name.</summary>
    private static readonly byte[] PdfBytes = "%PDF-1.4\n%unit test\n%%EOF\n"u8.ToArray();

    private readonly Guid _applicationId = Guid.NewGuid();
    private readonly Guid _organizerUserId = Guid.NewGuid();
    private readonly Guid _organizerId = Guid.NewGuid();
    private readonly Guid _parentUserId = Guid.NewGuid();
    private readonly Guid _campId = Guid.NewGuid();

    [SetUp]
    public void SetUp()
    {
        _mockApplicationRepo = new Mock<IApplicationRepository>();
        _mockApplicationRepo.Setup(r => r.GetCurrentStatusAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApplicationStatus.Approved);
        _mockInvoiceRepo = new Mock<IInvoiceRepository>();
        _mockFileStorage = new Mock<IFileStorageService>();
        _mockEmailQueue = new Mock<IEmailQueueService>();
        _mockInvoiceGenerator = new Mock<IInvoiceGeneratorService>();
        _mockBillingRepo = new Mock<IOrganizerBillingRepository>();
        _mockCampRepo = new Mock<ICampRepository>();
        _service = CreateService(new FakeTimeProvider(new DateTimeOffset(Now)));
    }

    private InvoiceIssuingService CreateService(TimeProvider clock) =>
        new(
            _mockApplicationRepo.Object,
            _mockInvoiceRepo.Object,
            _mockFileStorage.Object,
            _mockInvoiceGenerator.Object,
            new InvoiceNumberAllocator(_mockInvoiceRepo.Object),
            _mockBillingRepo.Object,
            _mockCampRepo.Object,
            new PassThroughUnitOfWork(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<InvoiceIssuingService>.Instance,
            clock);

    private CampApplication CreateApprovedApplication() =>
        TestEntities.Application(_applicationId, CreateCampWithOrganizer(), _parentUserId, ApplicationStatus.Approved,
            submittedAt: Now.AddDays(-3), withParent: true);

    private void SetupValidUploadScenario()
    {
        _mockApplicationRepo
            .Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateApprovedApplication());

        _mockFileStorage
            .Setup(f => f.UploadInvoiceAsync(
                _applicationId, "invoice.pdf", It.IsAny<Stream>(), It.IsAny<long>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(("invoices/path/invoice.pdf", (string?)null, 200));

        _mockInvoiceRepo
            .Setup(r => r.ReserveCounterValueAsync(It.IsAny<string>(), It.IsAny<Func<CancellationToken, Task<int>>>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);
        _mockInvoiceRepo
            .Setup(r => r.GetInvoiceNumbersOfOrganizerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<string>());

        _mockInvoiceRepo
            .Setup(r => r.AddAsync(It.IsAny<Invoice>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Invoice i, CancellationToken _) => i);

        _mockEmailQueue
            .Setup(e => e.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
    }

    // ===== Shared arrangement helpers =====

    private Camp CreateCampWithOrganizer() =>
        TestEntities.CampWithOrganizer(_campId, _organizerUserId, _organizerId, "Summer Camp 2026");

    // === UploadExternalInvoiceAsync Tests ===

    private Task<(UploadExternalInvoiceResponse? Response, string? Error, int StatusCode)> UploadAsync(
        string fileName = "invoice.pdf", long fileSize = 1024, decimal amount = 1500m, DateTime? dueDate = null,
        string? variableSymbol = null, bool isAdmin = false, Guid? userId = null, Stream? stream = null) =>
        _service.UploadExternalInvoiceAsync(
            _applicationId, userId ?? _organizerUserId, fileName, stream ?? new MemoryStream(PdfBytes), fileSize,
            amount, dueDate ?? Now.AddDays(14), variableSymbol, isAdmin);

    /// <summary>The rejected upload stored no PDF and created no invoice.</summary>
    private void AssertNothingUploaded()
    {
        _mockFileStorage.Verify(
            f => f.UploadInvoiceAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<long>(), It.IsAny<CancellationToken>()),
            Times.Never);
        _mockInvoiceRepo.Verify(r => r.AddAsync(It.IsAny<Invoice>(), It.IsAny<CancellationToken>()), Times.Never);
        _mockInvoiceRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task UploadExternalInvoiceAsync_ValidRequest_StoresPdfAndPersistsIssuedExternalInvoice()
    {
        // Arrange
        SetupValidUploadScenario();
        Invoice? invoice = null;
        _mockInvoiceRepo
            .Setup(r => r.AddAsync(It.IsAny<Invoice>(), It.IsAny<CancellationToken>()))
            .Callback<Invoice, CancellationToken>((i, _) => invoice = i)
            .ReturnsAsync((Invoice i, CancellationToken _) => i);
        var dueDate = new DateTime(2027, 1, 15, 0, 0, 0, DateTimeKind.Utc);
        using var stream = new MemoryStream(PdfBytes);

        // Act
        var (response, error, statusCode) = await UploadAsync(dueDate: dueDate, variableSymbol: "12345", stream: stream);

        // Assert
        Assert.That(statusCode, Is.EqualTo(201), error);
        Assert.Multiple(() =>
        {
            Assert.That(response!.InvoiceId, Is.EqualTo(invoice!.Id));
            Assert.That(response.ApplicationId, Is.EqualTo(_applicationId));
            Assert.That(response.Amount, Is.EqualTo(1500m));
            Assert.That(response.Currency, Is.EqualTo("CZK"));
            Assert.That(response.Status, Is.EqualTo(InvoiceStatus.Issued));
            Assert.That(response.SentAt, Is.Null);
            Assert.That(response.VariableSymbol, Is.EqualTo("12345"));
            Assert.That(invoice.IsGenerated, Is.False, "an uploaded invoice is not generated by the platform");
            Assert.That(invoice.Status, Is.EqualTo(InvoiceStatus.Issued));
            Assert.That(invoice.SentAt, Is.Null, "upload does not send the invoice");
            Assert.That(invoice.VariableSymbol, Is.EqualTo("12345"));
            Assert.That(invoice.DueDate, Is.EqualTo(dueDate));
            Assert.That(invoice.FilePath, Is.EqualTo("invoices/path/invoice.pdf"));
            Assert.That(invoice.CreatedAt, Is.EqualTo(Now));
            Assert.That(invoice.UpdatedAt, Is.EqualTo(Now));
        });
        _mockFileStorage.Verify(f => f.UploadInvoiceAsync(_applicationId, "invoice.pdf", stream, 1024, It.IsAny<CancellationToken>()), Times.Once);
        _mockInvoiceRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        // The e-mail goes out only on an explicit Send (and the upload does not read the file back for it)
        _mockEmailQueue.Verify(e => e.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task UploadExternalInvoiceAsync_WithoutVariableSymbol_CreatesInvoiceWithoutVs()
    {
        SetupValidUploadScenario();
        Invoice? invoice = null;
        _mockInvoiceRepo
            .Setup(r => r.AddAsync(It.IsAny<Invoice>(), It.IsAny<CancellationToken>()))
            .Callback<Invoice, CancellationToken>((i, _) => invoice = i)
            .ReturnsAsync((Invoice i, CancellationToken _) => i);

        var (response, error, statusCode) = await UploadAsync(variableSymbol: null);

        Assert.That(statusCode, Is.EqualTo(201), error);
        Assert.That(invoice!.VariableSymbol, Is.Null);
        Assert.That(response!.VariableSymbol, Is.Null);
    }

    // B-302: an uploaded invoice keeps the organizer's account as it was when it was uploaded ("Jak zaplatit" shows it to the parent);
    // an organizer without billing details (an upload needs none) leaves the copy empty and the upload still works.
    [Test]
    public async Task UploadExternalInvoiceAsync_CopiesTheOrganizersBillingDetailsToTheInvoice()
    {
        SetupValidUploadScenario();
        var billing = TestEntities.BillingInfo(_organizerId);
        billing.BankAccountIBAN = "CZ6508000000192000145399";
        _mockBillingRepo.Setup(r => r.GetByOrganizerIdAsync(_organizerId, It.IsAny<CancellationToken>())).ReturnsAsync(billing);
        Invoice? invoice = null;
        _mockInvoiceRepo
            .Setup(r => r.AddAsync(It.IsAny<Invoice>(), It.IsAny<CancellationToken>()))
            .Callback<Invoice, CancellationToken>((i, _) => invoice = i)
            .ReturnsAsync((Invoice i, CancellationToken _) => i);

        var (_, error, statusCode) = await UploadAsync();
        billing.BankAccount = "999/0300";

        Assert.That(statusCode, Is.EqualTo(201), error);
        Assert.Multiple(() =>
        {
            Assert.That(invoice!.SupplierName, Is.EqualTo("Tábory s.r.o."));
            Assert.That(invoice.SupplierICO, Is.EqualTo("12345678"));
            Assert.That(invoice.SupplierDIC, Is.EqualTo("CZ12345678"));
            Assert.That(invoice.SupplierStreet, Is.EqualTo("Hlavní 1"));
            Assert.That(invoice.SupplierCity, Is.EqualTo("Praha"));
            Assert.That(invoice.SupplierPostalCode, Is.EqualTo("110 00"));
            Assert.That(invoice.SupplierCountry, Is.EqualTo("Česká republika"));
            Assert.That(invoice.SupplierBankAccount, Is.EqualTo("123456/0100"), "the copy, not the row changed afterwards");
            Assert.That(invoice.SupplierBankAccountIBAN, Is.EqualTo("CZ6508000000192000145399"));
            Assert.That(invoice.SupplierIsVatPayer, Is.False);
        });
    }

    [Test]
    public async Task UploadExternalInvoiceAsync_OrganizerWithoutBillingDetails_StoresTheInvoiceWithoutASupplierCopy()
    {
        SetupValidUploadScenario();
        Invoice? invoice = null;
        _mockInvoiceRepo
            .Setup(r => r.AddAsync(It.IsAny<Invoice>(), It.IsAny<CancellationToken>()))
            .Callback<Invoice, CancellationToken>((i, _) => invoice = i)
            .ReturnsAsync((Invoice i, CancellationToken _) => i);

        var (_, error, statusCode) = await UploadAsync();

        Assert.That(statusCode, Is.EqualTo(201), error);
        Assert.Multiple(() =>
        {
            Assert.That(invoice!.SupplierName, Is.Null);
            Assert.That(invoice.SupplierBankAccountIBAN, Is.Null);
            Assert.That(invoice.SupplierIsVatPayer, Is.Null);
        });
    }

    // Regression (domain#8, payments#4): an uploaded invoice accepted any VS (letters, dashes), which then went into
    // the QR payment and bank transfer instructions.
    [TestCase("3fa85f6457")]
    [TestCase("VS-2026-1")]
    [TestCase("12345678901")]
    public async Task UploadExternalInvoiceAsync_NonNumericVariableSymbol_Returns400(string variableSymbol)
    {
        SetupValidUploadScenario();

        var (response, error, statusCode) = await UploadAsync(variableSymbol: variableSymbol);

        Assert.That(response, Is.Null);
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo("Variabilní symbol smí obsahovat jen číslice (nejvýše 10)."));
        AssertNothingUploaded();
    }

    // Regression (I2-invoicing#1, review domain#8): an uploaded VS could repeat the VS of another active invoice of the
    // organizer (e.g. a generated one), so the parents' payments could not be told apart. A rejected upload stores no PDF.
    [Test]
    public async Task UploadExternalInvoiceAsync_VariableSymbolOfAnotherActiveInvoice_Returns409WithoutStoringFile()
    {
        SetupValidUploadScenario();
        _mockInvoiceRepo
            .Setup(r => r.FindActiveInvoiceNumberByVariableSymbolAsync(_organizerId, "2600000042", null, It.IsAny<CancellationToken>()))
            .ReturnsAsync("INV-2026-00042");

        var (response, error, statusCode) = await UploadAsync(dueDate: new DateTime(2026, 11, 18), variableSymbol: "2600000042");

        Assert.That(response, Is.Null);
        Assert.That(statusCode, Is.EqualTo(409));
        Assert.That(error, Is.EqualTo(
            "Variabilní symbol 2600000042 už používá faktura INV-2026-00042. Zadejte jiný, aby šlo platby od rodičů rozlišit."));
        AssertNothingUploaded();
    }

    [Test]
    public async Task UploadExternalInvoiceAsync_VariableSymbolWithSpaces_IsTrimmed()
    {
        SetupValidUploadScenario();

        var (response, _, _) = await UploadAsync(variableSymbol: " 2026123 ");

        Assert.That(response!.VariableSymbol, Is.EqualTo("2026123"));
    }

    // D-054: an uploaded invoice gets an internal number of the organizer's series of uploads (INV-{RRRR}-{NNNNN}, per
    // organizer, not global), apart from the template series, so the PDF with its own number leaves no gap there.
    [TestCase(1, "INV-2027-00001", Description = "first invoice of the year")]
    [TestCase(6, "INV-2027-00006")]
    public async Task UploadExternalInvoiceAsync_NumbersInvoiceInSeriesOfPragueYear(int reservedSequence, string expectedNumber)
    {
        // Now = 31 Dec 2026 23:30 UTC, already 1 January 2027 in Prague: the series is the Prague year's
        SetupValidUploadScenario();
        _mockInvoiceRepo
            .Setup(r => r.ReserveCounterValueAsync(UploadSeriesKey(2027), It.IsAny<Func<CancellationToken, Task<int>>>(), 1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(reservedSequence);

        var (response, error, statusCode) = await UploadAsync();

        Assert.That(statusCode, Is.EqualTo(201), error);
        Assert.That(response!.InvoiceNumber, Is.EqualTo(expectedNumber));
        _mockInvoiceRepo.Verify(r => r.ReserveCounterValueAsync(UploadSeriesKey(2027), It.IsAny<Func<CancellationToken, Task<int>>>(), 1, It.IsAny<CancellationToken>()), Times.Once);
        _mockInvoiceRepo.Verify(r => r.AddAsync(It.Is<Invoice>(i => i.OrganizerId == _organizerId), It.IsAny<CancellationToken>()), Times.Once);
    }

    private string UploadSeriesKey(int year) => $"upload:{_organizerId:N}:{year}";

    [Test]
    public async Task UploadExternalInvoiceAsync_LastHourOfYearInPrague_StaysInThatYearsSeries()
    {
        // 22:30 UTC on 31 December is 23:30 in Prague — still 2026, unlike the 23:30 UTC instant used elsewhere
        _service = CreateService(new FakeTimeProvider(new DateTimeOffset(2026, 12, 31, 22, 30, 0, TimeSpan.Zero)));
        SetupValidUploadScenario();

        var (response, error, statusCode) = await UploadAsync();

        Assert.That(statusCode, Is.EqualTo(201), error);
        Assert.That(response!.InvoiceNumber, Is.EqualTo("INV-2026-00001"));
        _mockInvoiceRepo.Verify(r => r.ReserveCounterValueAsync(UploadSeriesKey(2026), It.IsAny<Func<CancellationToken, Task<int>>>(), 1, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task UploadExternalInvoiceAsync_ApplicationNotFound_Returns404AndStoresNothing()
    {
        // Arrange
        _mockApplicationRepo
            .Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((CampApplication?)null);

        // Act
        var (response, error, statusCode) = await UploadAsync();

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Přihláška nenalezena."));
        Assert.That(statusCode, Is.EqualTo(404));
        AssertNothingUploaded();
    }

    [TestCase(true, false, 201, Description = "organizer of the camp")]
    [TestCase(false, true, 403, Description = "the admin only reads (D-050)")]
    [TestCase(false, false, 403, Description = "another organizer")]
    public async Task UploadExternalInvoiceAsync_OnlyOwnerCanUpload(bool isOwner, bool isAdmin, int expectedStatus)
    {
        // Arrange
        SetupValidUploadScenario();

        // Act
        var (response, error, statusCode) = await UploadAsync(isAdmin: isAdmin, userId: isOwner ? _organizerUserId : Guid.NewGuid());

        // Assert
        Assert.That(statusCode, Is.EqualTo(expectedStatus));
        if (expectedStatus == 201)
        {
            _mockInvoiceRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            Assert.That(response, Is.Null);
            Assert.That(error, Is.EqualTo(isAdmin ? ResourceAccess.AdminCannotAct : "Nemáte oprávnění nahrávat faktury pro tuto přihlášku."));
            AssertNothingUploaded();
        }
    }

    [TestCase(false, 404, Description = "I7a-backend#1: an unsubmitted draft does not exist for the organizer")]
    [TestCase(true, 403, Description = "the admin sees the draft but only reads (D-050)")]
    public async Task UploadExternalInvoiceAsync_UnsubmittedDraft_NobodyUploads(bool isAdmin, int expectedStatus)
    {
        SetupValidUploadScenario();
        var draft = CreateApprovedApplication();
        draft.SubmittedAt = null;
        _mockApplicationRepo
            .Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(draft);

        var (_, error, statusCode) = await UploadAsync(isAdmin: isAdmin, userId: isAdmin ? Guid.NewGuid() : _organizerUserId);

        Assert.That(statusCode, Is.EqualTo(expectedStatus));
        Assert.That(error, Is.EqualTo(isAdmin ? ResourceAccess.AdminCannotAct : "Přihláška nenalezena."));
        AssertNothingUploaded();
    }

    [TestCase(ApplicationStatus.New)]
    [TestCase(ApplicationStatus.PendingCompletion)]
    [TestCase(ApplicationStatus.Rejected)]
    [TestCase(ApplicationStatus.Cancelled)]
    public async Task UploadExternalInvoiceAsync_ApplicationNotApproved_Returns400AndStoresNothing(ApplicationStatus status)
    {
        // Arrange
        var application = CreateApprovedApplication();
        application.Status = status;
        _mockApplicationRepo
            .Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);

        // Act
        var (response, error, statusCode) = await UploadAsync();

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Faktury lze nahrávat pouze pro schválené přihlášky."));
        Assert.That(statusCode, Is.EqualTo(400));
        AssertNothingUploaded();
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task Issuing_ApplicationCancelledAfterItWasTracked_StoresNothing(bool upload)
    {
        SetupValidUploadScenario();
        _mockApplicationRepo.Setup(r => r.GetCurrentStatusAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApplicationStatus.Cancelled);

        var status = upload
            ? (await UploadAsync()).StatusCode
            : (await _service.GenerateInvoiceForApplicationAsync(_applicationId, _organizerUserId, false)).StatusCode;

        Assert.That(status, Is.EqualTo(400));
        AssertNothingUploaded();
        _mockInvoiceGenerator.Verify(g => g.GenerateInvoiceAsync(It.IsAny<Guid>(), It.IsAny<DateTime?>(),
            It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestCase("invoice.docx")]
    [TestCase("invoice.jpg")]
    [TestCase("invoice.pdf.exe")]
    public async Task UploadExternalInvoiceAsync_NonPdfFile_Returns400(string fileName)
    {
        var (response, error, statusCode) = await UploadAsync(fileName: fileName);

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Pro faktury jsou povoleny pouze soubory PDF."));
        Assert.That(statusCode, Is.EqualTo(400));
        AssertNothingUploaded();
    }

    // Audit O13: faktura.pdf with HTML or text inside was stored and then served to the parent as application/pdf.
    [TestCase("<html><body>not a pdf</body></html>")]
    [TestCase("not a pdf at all")]
    [TestCase("")]
    public async Task UploadExternalInvoiceAsync_PdfNamedFileWithoutPdfContent_Returns400AndStoresNothing(string content)
    {
        SetupValidUploadScenario();
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(content));

        var (response, error, statusCode) = await UploadAsync(stream: stream);

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Soubor není platné PDF: obsah neodpovídá příponě 'pdf'."));
        Assert.That(statusCode, Is.EqualTo(400));
        AssertNothingUploaded();
    }

    [Test]
    public async Task UploadExternalInvoiceAsync_ReplaceWithFakePdf_KeepsTheExistingInvoice()
    {
        var existingInvoice = new Invoice
        {
            Id = Guid.NewGuid(),
            ApplicationId = _applicationId,
            Status = InvoiceStatus.Sent,
            InvoiceNumber = "INV-2026-00001"
        };
        SetupValidUploadScenario();
        _mockInvoiceRepo
            .Setup(r => r.GetActiveByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(existingInvoice);
        using var stream = new MemoryStream("<html></html>"u8.ToArray());

        var (_, _, statusCode) = await _service.UploadExternalInvoiceAsync(
            _applicationId, _organizerUserId, "invoice.pdf", stream, 1024, 1500m, Now.AddDays(14), null, false, replace: true);

        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(existingInvoice.Status, Is.EqualTo(InvoiceStatus.Sent), "a refused upload must not cancel the invoice it would replace");
        AssertNothingUploaded();
    }

    [Test]
    public async Task UploadExternalInvoiceAsync_PdfExtensionIsCaseInsensitive()
    {
        SetupValidUploadScenario();
        _mockFileStorage
            .Setup(f => f.UploadInvoiceAsync(
                _applicationId, "invoice.PDF", It.IsAny<Stream>(), It.IsAny<long>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(("invoices/path/invoice.pdf", (string?)null, 200));

        var (_, error, statusCode) = await UploadAsync(fileName: "invoice.PDF");

        Assert.That(statusCode, Is.EqualTo(201), error);
        _mockFileStorage.Verify(f => f.UploadInvoiceAsync(_applicationId, "invoice.PDF", It.IsAny<Stream>(), It.IsAny<long>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestCase(10L * 1024 * 1024, 201, null, Description = "exactly 10 MB is allowed")]
    [TestCase(10L * 1024 * 1024 + 1, 400, "Soubor překračuje maximální povolenou velikost 10 MB.")]
    [TestCase(11L * 1024 * 1024, 400, "Soubor překračuje maximální povolenou velikost 10 MB.")]
    public async Task UploadExternalInvoiceAsync_FileSizeLimitIsTenMegabytes(long fileSize, int expectedStatus, string? expectedError)
    {
        SetupValidUploadScenario();

        var (_, error, statusCode) = await UploadAsync(fileSize: fileSize);

        Assert.That(statusCode, Is.EqualTo(expectedStatus));
        Assert.That(error, Is.EqualTo(expectedError));
    }

    [TestCase(0)]
    [TestCase(-100)]
    public async Task UploadExternalInvoiceAsync_NonPositiveAmount_Returns400(decimal amount)
    {
        var (response, error, statusCode) = await UploadAsync(amount: amount);

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Částka musí být větší než nula."));
        Assert.That(statusCode, Is.EqualTo(400));
        AssertNothingUploaded();
    }

    [Test]
    public async Task UploadExternalInvoiceAsync_SetsIssuedAtToPragueCalendarDate()
    {
        // Regression (I7a-backend#3): an uploaded invoice stored the current instant as IssuedAt, a generated one the
        // Prague calendar date at 00:00 (UTC). Now (31 Dec 23:30 UTC) is already 1 January 2027 in Prague.
        SetupValidUploadScenario();
        Invoice? invoice = null;
        _mockInvoiceRepo
            .Setup(r => r.AddAsync(It.IsAny<Invoice>(), It.IsAny<CancellationToken>()))
            .Callback<Invoice, CancellationToken>((i, _) => invoice = i)
            .ReturnsAsync((Invoice i, CancellationToken _) => i);

        await UploadAsync();

        Assert.That(invoice!.IssuedAt, Is.EqualTo(new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc)));
        Assert.That(invoice.IssuedAt!.Value.Kind, Is.EqualTo(DateTimeKind.Utc));
        Assert.That(invoice.CreatedAt, Is.EqualTo(Now));
    }

    [Test]
    public async Task UploadExternalInvoiceAsync_FileStorageError_PropagatesErrorAndCreatesNoInvoice()
    {
        // Arrange
        _mockApplicationRepo
            .Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateApprovedApplication());
        _mockFileStorage
            .Setup(f => f.UploadInvoiceAsync(
                _applicationId, "invoice.pdf", It.IsAny<Stream>(), It.IsAny<long>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(((string?)null, "Storage error.", 500));

        // Act
        var (response, error, statusCode) = await UploadAsync();

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Storage error."));
        Assert.That(statusCode, Is.EqualTo(500));
        _mockInvoiceRepo.Verify(r => r.AddAsync(It.IsAny<Invoice>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // D-052: a free event (0 Kč) has no invoices; the upload is refused before anything is stored.
    [Test]
    public async Task UploadExternalInvoiceAsync_FreeEvent_Returns400AndStoresNothing()
    {
        SetupValidUploadScenario();
        var application = CreateApprovedApplication();
        application.Camp.Price = 0m;
        _mockApplicationRepo
            .Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);

        var (response, error, statusCode) = await UploadAsync();

        Assert.That(response, Is.Null);
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo("U akce zdarma se faktury nevystavují."));
        AssertNothingUploaded();
    }

    // The refusal comes after the ownership check: another organizer still gets 403, not a hint about the price.
    [Test]
    public async Task UploadExternalInvoiceAsync_FreeEventOfAnotherOrganizer_Returns403()
    {
        SetupValidUploadScenario();
        var application = CreateApprovedApplication();
        application.Camp.Price = 0m;
        _mockApplicationRepo
            .Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);

        var (_, _, statusCode) = await UploadAsync(userId: Guid.NewGuid());

        Assert.That(statusCode, Is.EqualTo(403));
        AssertNothingUploaded();
    }

    // === GenerateInvoiceForApplicationAsync Tests ===

    private CampApplication CreateApprovedApplicationWithOrganizerId()
    {
        var app = CreateApprovedApplication();
        app.Camp.OrganizerId = _organizerId;
        return app;
    }

    private OrganizerBillingInfo CreateValidBillingInfo() => TestEntities.BillingInfo(_organizerId);

    private GenerateInvoiceResponse CreateGenerateInvoiceResponse(Guid invoiceId)
    {
        return new GenerateInvoiceResponse
        {
            InvoiceId = invoiceId,
            ApplicationId = _applicationId,
            InvoiceNumber = $"INV-{Now.Year}-00001",
            Amount = 5000m,
            Currency = "CZK",
            DueDate = Now.AddDays(14),
            VariableSymbol = "1234567890",
            Status = InvoiceStatus.Issued,
            IssuedAt = Now,
            CreatedAt = Now
        };
    }

    private Invoice CreateGeneratedInvoice(Guid invoiceId)
    {
        var app = CreateApprovedApplicationWithOrganizerId();
        return new Invoice
        {
            Id = invoiceId,
            ApplicationId = _applicationId,
            InvoiceNumber = $"INV-{Now.Year}-00001",
            Amount = 5000m,
            Currency = "CZK",
            DueDate = Now.AddDays(14),
            VariableSymbol = "1234567890",
            Status = InvoiceStatus.Issued,
            IsGenerated = true,
            FilePath = "invoices/test.pdf",
            IssuedAt = Now,
            CreatedAt = Now,
            UpdatedAt = Now,
            Application = app
        };
    }

    private void SetupValidGenerateScenario(out Guid invoiceId)
    {
        invoiceId = Guid.NewGuid();
        var genInvoiceId = invoiceId;

        _mockApplicationRepo
            .Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateApprovedApplicationWithOrganizerId());

        _mockBillingRepo
            .Setup(r => r.GetByOrganizerIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateValidBillingInfo());

        _mockInvoiceRepo
            .Setup(r => r.GetActiveByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Invoice?)null);

        _mockInvoiceGenerator
            .Setup(s => s.GenerateInvoiceAsync(_applicationId, It.IsAny<DateTime?>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((CreateGenerateInvoiceResponse(genInvoiceId), (string?)null, 201));

        _mockInvoiceRepo
            .Setup(r => r.GetByIdWithApplicationAsync(genInvoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateGeneratedInvoice(genInvoiceId));

        _mockEmailQueue
            .Setup(e => e.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
    }

    [Test]
    public async Task GenerateInvoiceForApplicationAsync_ValidRequest_GeneratesIssuedInvoiceWithoutSendingIt()
    {
        // Arrange
        SetupValidGenerateScenario(out var invoiceId);
        var invoice = CreateGeneratedInvoice(invoiceId);
        _mockInvoiceRepo
            .Setup(r => r.GetByIdWithApplicationAsync(invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(invoice);

        // Act
        var (response, error, statusCode) = await _service.GenerateInvoiceForApplicationAsync(
            _applicationId, _organizerUserId, false);

        // Assert
        Assert.That(statusCode, Is.EqualTo(201), error);
        Assert.Multiple(() =>
        {
            Assert.That(response!.InvoiceId, Is.EqualTo(invoiceId));
            Assert.That(response.ApplicationId, Is.EqualTo(_applicationId));
            Assert.That(response.Status, Is.EqualTo(InvoiceStatus.Issued));
            Assert.That(invoice.FilePath, Is.Not.Null);
            Assert.That(invoice.Status, Is.EqualTo(InvoiceStatus.Issued));
            Assert.That(invoice.SentAt, Is.Null, "generating does not send the invoice");
        });
        _mockInvoiceGenerator.Verify(
            s => s.GenerateInvoiceAsync(_applicationId, It.IsAny<DateTime?>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()),
            Times.Once);
        _mockInvoiceRepo.Verify(r => r.GetByIdWithApplicationAsync(invoiceId, It.IsAny<CancellationToken>()), Times.Never);
        _mockInvoiceRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        _mockEmailQueue.Verify(e => e.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private void AssertNothingGenerated() =>
        _mockInvoiceGenerator.Verify(
            s => s.GenerateInvoiceAsync(It.IsAny<Guid>(), It.IsAny<DateTime?>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()),
            Times.Never);

    // D-052: a free event (0 Kč) has no invoices; generating is refused before the billing check. The admin is refused
    // even earlier (D-050, GenerateInvoiceForApplicationAsync_OnlyOwner…).
    [Test]
    public async Task GenerateInvoiceForApplicationAsync_FreeEvent_Returns400AndGeneratesNothing()
    {
        SetupValidGenerateScenario(out _);
        var application = CreateApprovedApplicationWithOrganizerId();
        application.Camp.Price = 0m;
        _mockApplicationRepo
            .Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);

        var (response, error, statusCode) = await _service.GenerateInvoiceForApplicationAsync(
            _applicationId, _organizerUserId, false);

        Assert.That(response, Is.Null);
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo("U akce zdarma se faktury nevystavují."));
        AssertNothingGenerated();
        _mockInvoiceRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task GenerateInvoiceForApplicationAsync_UnsubmittedDraft_Returns404ForOrganizerWithoutGenerating()
    {
        // Regression (I7a-backend#1): an unsubmitted draft does not exist for the organizer on mutating paths either
        var draft = CreateApprovedApplicationWithOrganizerId();
        draft.SubmittedAt = null;
        _mockApplicationRepo
            .Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(draft);

        var (response, error, statusCode) = await _service.GenerateInvoiceForApplicationAsync(
            _applicationId, _organizerUserId, false);

        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Null);
            Assert.That(error, Is.EqualTo("Přihláška nenalezena."));
            Assert.That(statusCode, Is.EqualTo(404));
        });
        _mockInvoiceGenerator.Verify(g => g.GenerateInvoiceAsync(
            It.IsAny<Guid>(), It.IsAny<DateTime?>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task GenerateInvoiceForApplicationAsync_ApplicationNotFound_Returns404AndGeneratesNothing()
    {
        // Arrange
        _mockApplicationRepo
            .Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((CampApplication?)null);

        // Act
        var (response, error, statusCode) = await _service.GenerateInvoiceForApplicationAsync(
            _applicationId, _organizerUserId, false);

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Přihláška nenalezena."));
        Assert.That(statusCode, Is.EqualTo(404));
        AssertNothingGenerated();
    }

    [TestCase(true, false, 201, Description = "organizer of the camp")]
    [TestCase(false, true, 403, Description = "the admin only reads (D-050)")]
    [TestCase(false, false, 403, Description = "another organizer")]
    public async Task GenerateInvoiceForApplicationAsync_OnlyOwnerCanGenerate(bool isOwner, bool isAdmin, int expectedStatus)
    {
        // Arrange
        SetupValidGenerateScenario(out var invoiceId);

        // Act
        var (response, error, statusCode) = await _service.GenerateInvoiceForApplicationAsync(
            _applicationId, isOwner ? _organizerUserId : Guid.NewGuid(), isAdmin);

        // Assert
        Assert.That(statusCode, Is.EqualTo(expectedStatus));
        if (expectedStatus == 201)
        {
            Assert.That(response!.InvoiceId, Is.EqualTo(invoiceId));
        }
        else
        {
            Assert.That(response, Is.Null);
            Assert.That(error, Is.EqualTo(isAdmin ? ResourceAccess.AdminCannotAct : "Nemáte oprávnění generovat faktury pro tuto přihlášku."));
            AssertNothingGenerated();
        }
    }

    [Test]
    public async Task GenerateInvoiceForApplicationAsync_ApplicationNotApproved_Returns400()
    {
        // Arrange
        var application = CreateApprovedApplication();
        application.Status = ApplicationStatus.New;

        _mockApplicationRepo
            .Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);

        // Act
        var (response, error, statusCode) = await _service.GenerateInvoiceForApplicationAsync(
            _applicationId, _organizerUserId, false);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Null);
            Assert.That(error, Is.EqualTo("Faktury lze generovat pouze pro schválené přihlášky."));
            Assert.That(statusCode, Is.EqualTo(400));
        });
    }

    [Test]
    public async Task GenerateInvoiceForApplicationAsync_NoBillingInfo_Returns422()
    {
        // Arrange
        _mockApplicationRepo
            .Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateApprovedApplicationWithOrganizerId());

        _mockBillingRepo
            .Setup(r => r.GetByOrganizerIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((OrganizerBillingInfo?)null);

        // Act
        var (response, error, statusCode) = await _service.GenerateInvoiceForApplicationAsync(
            _applicationId, _organizerUserId, false);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Null);
            Assert.That(error, Is.EqualTo("MISSING_BILLING_DETAILS: Fakturační údaje pořadatele nejsou nakonfigurovány. Vyplňte je v profilu organizátora."));
            Assert.That(statusCode, Is.EqualTo(422));
        });
    }

    [Test]
    public async Task GenerateInvoiceForApplicationAsync_MissingICO_Returns422()
    {
        // Arrange
        _mockApplicationRepo
            .Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateApprovedApplicationWithOrganizerId());

        var billingInfo = CreateValidBillingInfo();
        billingInfo.ICO = null;

        _mockBillingRepo
            .Setup(r => r.GetByOrganizerIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(billingInfo);

        // Act
        var (response, error, statusCode) = await _service.GenerateInvoiceForApplicationAsync(
            _applicationId, _organizerUserId, false);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Null);
            Assert.That(error, Is.EqualTo("MISSING_BILLING_DETAILS: Ve fakturačních údajích pořadatele chybí IČO. Doplňte ho v profilu organizátora."));
            Assert.That(statusCode, Is.EqualTo(422));
        });
    }

    [Test]
    public async Task GenerateInvoiceForApplicationAsync_EmptyICO_Returns422()
    {
        // Arrange
        _mockApplicationRepo
            .Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateApprovedApplicationWithOrganizerId());

        var billingInfo = CreateValidBillingInfo();
        billingInfo.ICO = "   ";

        _mockBillingRepo
            .Setup(r => r.GetByOrganizerIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(billingInfo);

        // Act
        var (response, error, statusCode) = await _service.GenerateInvoiceForApplicationAsync(
            _applicationId, _organizerUserId, false);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Null);
            Assert.That(error, Is.EqualTo("MISSING_BILLING_DETAILS: Ve fakturačních údajích pořadatele chybí IČO. Doplňte ho v profilu organizátora."));
            Assert.That(statusCode, Is.EqualTo(422));
        });
    }

    [Test]
    public async Task GenerateInvoiceForApplicationAsync_DuplicateInvoice_Returns409AndGeneratesNothing()
    {
        // Arrange
        _mockApplicationRepo
            .Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateApprovedApplicationWithOrganizerId());
        _mockBillingRepo
            .Setup(r => r.GetByOrganizerIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateValidBillingInfo());
        _mockInvoiceRepo
            .Setup(r => r.GetActiveByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Invoice { Id = Guid.NewGuid(), ApplicationId = _applicationId, Status = InvoiceStatus.Issued });

        // Act
        var (response, error, statusCode) = await _service.GenerateInvoiceForApplicationAsync(
            _applicationId, _organizerUserId, false);

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Pro tuto přihlášku již faktura existuje."));
        Assert.That(statusCode, Is.EqualTo(409));
        AssertNothingGenerated();
    }

    [Test]
    public async Task GenerateInvoiceForApplicationAsync_GeneratorFails_PropagatesError()
    {
        // Arrange
        _mockApplicationRepo
            .Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateApprovedApplicationWithOrganizerId());

        _mockBillingRepo
            .Setup(r => r.GetByOrganizerIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateValidBillingInfo());

        _mockInvoiceRepo
            .Setup(r => r.GetActiveByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Invoice?)null);

        _mockInvoiceGenerator
            .Setup(s => s.GenerateInvoiceAsync(_applicationId, It.IsAny<DateTime?>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(((GenerateInvoiceResponse?)null, "Generator failed.", 500));

        // Act
        var (response, error, statusCode) = await _service.GenerateInvoiceForApplicationAsync(
            _applicationId, _organizerUserId, false);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Null);
            Assert.That(error, Is.EqualTo("Generator failed."));
            Assert.That(statusCode, Is.EqualTo(500));
        });
    }

    [Test]
    public async Task GenerateInvoiceForApplicationAsync_ReplaceTrue_CancelsExistingAndGeneratesNew()
    {
        // Arrange
        var existingInvoiceId = Guid.NewGuid();
        var existingInvoice = new Invoice
        {
            Id = existingInvoiceId,
            ApplicationId = _applicationId,
            Status = InvoiceStatus.Issued,
            InvoiceNumber = "INV-2026-00001"
        };

        SetupValidGenerateScenario(out var newInvoiceId);

        // Override the mock to return an existing invoice
        _mockInvoiceRepo
            .Setup(r => r.GetActiveByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(existingInvoice);

        // Act
        var (response, error, statusCode) = await _service.GenerateInvoiceForApplicationAsync(
            _applicationId, _organizerUserId, false,
            replace: true);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Not.Null);
            Assert.That(error, Is.Null);
            Assert.That(statusCode, Is.EqualTo(201));
            Assert.That(existingInvoice.Status, Is.EqualTo(InvoiceStatus.Cancelled));
            Assert.That(existingInvoice.CancelReason, Is.EqualTo("Nahrazena novou fakturou"));
            Assert.That(existingInvoice.CancelledAt, Is.EqualTo(Now));
        });
    }

    [Test]
    public async Task GenerateInvoiceForApplicationAsync_ReplaceFalse_ExistingInvoice_Returns409()
    {
        // Arrange
        _mockApplicationRepo
            .Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateApprovedApplicationWithOrganizerId());

        _mockBillingRepo
            .Setup(r => r.GetByOrganizerIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateValidBillingInfo());

        _mockInvoiceRepo
            .Setup(r => r.GetActiveByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Invoice { Id = Guid.NewGuid(), ApplicationId = _applicationId, Status = InvoiceStatus.Issued });

        // Act
        var (response, error, statusCode) = await _service.GenerateInvoiceForApplicationAsync(
            _applicationId, _organizerUserId, false,
            replace: false);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Null);
            Assert.That(error, Is.EqualTo("Pro tuto přihlášku již faktura existuje."));
            Assert.That(statusCode, Is.EqualTo(409));
        });
    }

    [Test]
    public async Task GenerateInvoiceForApplicationAsync_ReplaceTrue_NoExistingInvoice_GeneratesNormally()
    {
        // Arrange
        SetupValidGenerateScenario(out var invoiceId);

        // Act - replace=true but no existing invoice
        var (response, error, statusCode) = await _service.GenerateInvoiceForApplicationAsync(
            _applicationId, _organizerUserId, false,
            replace: true);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Not.Null);
            Assert.That(error, Is.Null);
            Assert.That(statusCode, Is.EqualTo(201));
        });
    }

    [Test]
    public async Task UploadExternalInvoiceAsync_ReplaceTrue_CancelsExistingAndUploadsNew()
    {
        // Arrange
        var existingInvoice = new Invoice
        {
            Id = Guid.NewGuid(),
            ApplicationId = _applicationId,
            Status = InvoiceStatus.Sent,
            InvoiceNumber = "INV-2026-00001"
        };

        SetupValidUploadScenario();

        _mockInvoiceRepo
            .Setup(r => r.GetActiveByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(existingInvoice);

        using var stream = new MemoryStream(PdfBytes);

        // Act
        var (response, error, statusCode) = await _service.UploadExternalInvoiceAsync(
            _applicationId, _organizerUserId, "invoice.pdf", stream, 1024,
            1500m, Now.AddDays(14), "12345", false,
            replace: true);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Not.Null);
            Assert.That(error, Is.Null);
            Assert.That(statusCode, Is.EqualTo(201));
            Assert.That(existingInvoice.Status, Is.EqualTo(InvoiceStatus.Cancelled));
            Assert.That(existingInvoice.CancelReason, Is.EqualTo("Nahrazena novou fakturou"));
            Assert.That(existingInvoice.CancelledAt, Is.EqualTo(Now));
        });
    }

    [Test]
    public async Task UploadExternalInvoiceAsync_ReplaceFalse_ExistingInvoice_Returns409()
    {
        // Arrange
        SetupValidUploadScenario();

        _mockInvoiceRepo
            .Setup(r => r.GetActiveByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Invoice { Id = Guid.NewGuid(), ApplicationId = _applicationId, Status = InvoiceStatus.Issued });

        using var stream = new MemoryStream(PdfBytes);

        // Act
        var (response, error, statusCode) = await _service.UploadExternalInvoiceAsync(
            _applicationId, _organizerUserId, "invoice.pdf", stream, 1024,
            1500m, Now.AddDays(14), null, false,
            replace: false);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Null);
            Assert.That(error, Is.EqualTo("Pro tuto přihlášku již faktura existuje."));
            Assert.That(statusCode, Is.EqualTo(409));
        });
    }

    // Regression (domain#6, payments#5): replace cancelled even a paid invoice; the payment stayed on a cancelled
    // invoice and the parent got a new unpaid one.
    [Test]
    public async Task GenerateInvoiceForApplicationAsync_ReplacePaidInvoice_Returns409AndKeepsItPaid()
    {
        SetupValidGenerateScenario(out _);
        var paid = new Invoice { Id = Guid.NewGuid(), ApplicationId = _applicationId, Status = InvoiceStatus.Paid, InvoiceNumber = "INV-2026-00001" };
        _mockInvoiceRepo
            .Setup(r => r.GetActiveByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(paid);

        var (response, error, statusCode) = await _service.GenerateInvoiceForApplicationAsync(
            _applicationId, _organizerUserId, false, replace: true);

        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Null);
            Assert.That(statusCode, Is.EqualTo(409));
            Assert.That(error, Is.EqualTo("Uhrazenou fakturu nelze nahradit. Pokud ji potřebujete opravit, nejprve vraťte platbu."));
            Assert.That(paid.Status, Is.EqualTo(InvoiceStatus.Paid));
        });
        _mockInvoiceGenerator.Verify(
            s => s.GenerateInvoiceAsync(It.IsAny<Guid>(), It.IsAny<DateTime?>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()),
            Times.Never);
        _mockInvoiceRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // D-053: an invoice with any payment stays - also a partially paid one and an overdue one with a partial payment.
    [TestCase(InvoiceStatus.PartiallyPaid)]
    [TestCase(InvoiceStatus.Overdue)]
    public async Task GenerateAndUpload_ReplaceInvoiceWithAPartialPayment_Returns409AndKeepsIt(InvoiceStatus status)
    {
        SetupValidGenerateScenario(out _);
        SetupValidUploadScenario();
        var partiallyPaid = new Invoice
        {
            Id = Guid.NewGuid(), ApplicationId = _applicationId, Status = status, PaidAmount = 500m, InvoiceNumber = "INV-2026-00001"
        };
        _mockInvoiceRepo
            .Setup(r => r.GetActiveByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(partiallyPaid);
        using var stream = new MemoryStream(PdfBytes);

        var generated = await _service.GenerateInvoiceForApplicationAsync(_applicationId, _organizerUserId, false, replace: true);
        var uploaded = await _service.UploadExternalInvoiceAsync(
            _applicationId, _organizerUserId, "invoice.pdf", stream, 1024, 1500m, Now.AddDays(14), null, false, replace: true);

        const string expected = "Fakturu, ke které je zaznamenaná platba, nelze nahradit. Pokud ji potřebujete opravit, nejprve vraťte platby.";
        Assert.Multiple(() =>
        {
            Assert.That((generated.StatusCode, generated.Error), Is.EqualTo((409, expected)));
            Assert.That((uploaded.StatusCode, uploaded.Error), Is.EqualTo((409, expected)));
            Assert.That(partiallyPaid.Status, Is.EqualTo(status));
        });
        _mockInvoiceRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task UploadExternalInvoiceAsync_ReplacePaidInvoice_Returns409AndKeepsItPaid()
    {
        SetupValidUploadScenario();
        var paid = new Invoice { Id = Guid.NewGuid(), ApplicationId = _applicationId, Status = InvoiceStatus.Paid, InvoiceNumber = "INV-2026-00001" };
        _mockInvoiceRepo
            .Setup(r => r.GetActiveByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(paid);
        using var stream = new MemoryStream(PdfBytes);

        var (response, error, statusCode) = await _service.UploadExternalInvoiceAsync(
            _applicationId, _organizerUserId, "invoice.pdf", stream, 1024,
            1500m, Now.AddDays(14), null, false, replace: true);

        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Null);
            Assert.That(statusCode, Is.EqualTo(409));
            Assert.That(error, Is.EqualTo("Uhrazenou fakturu nelze nahradit. Pokud ji potřebujete opravit, nejprve vraťte platbu."));
            Assert.That(paid.Status, Is.EqualTo(InvoiceStatus.Paid));
        });
        _mockFileStorage.Verify(
            f => f.UploadInvoiceAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<long>(), It.IsAny<CancellationToken>()),
            Times.Never);
        _mockInvoiceRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // Regression (domain#7): the old invoice was cancelled and saved before the new one was generated, so a failed
    // generation left the application without any valid invoice.
    [Test]
    public async Task GenerateInvoiceForApplicationAsync_ReplaceAndGenerationFails_KeepsExistingInvoice()
    {
        SetupValidGenerateScenario(out _);
        var existing = new Invoice { Id = Guid.NewGuid(), ApplicationId = _applicationId, Status = InvoiceStatus.Sent, InvoiceNumber = "INV-2026-00001" };
        _mockInvoiceRepo
            .Setup(r => r.GetActiveByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(existing);
        _mockInvoiceGenerator
            .Setup(s => s.GenerateInvoiceAsync(_applicationId, It.IsAny<DateTime?>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(((GenerateInvoiceResponse?)null, "Informace o primárním zákonném zástupci nejsou k dispozici pro tuto přihlášku.", 400));

        var (response, _, statusCode) = await _service.GenerateInvoiceForApplicationAsync(
            _applicationId, _organizerUserId, false, replace: true);

        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Null);
            Assert.That(statusCode, Is.EqualTo(400));
            Assert.That(existing.Status, Is.EqualTo(InvoiceStatus.Sent));
            Assert.That(existing.CancelledAt, Is.Null);
            Assert.That(existing.CancelReason, Is.Null);
        });
        _mockInvoiceRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task UploadExternalInvoiceAsync_ReplaceAndStorageFails_KeepsExistingInvoice()
    {
        SetupValidUploadScenario();
        var existing = new Invoice { Id = Guid.NewGuid(), ApplicationId = _applicationId, Status = InvoiceStatus.Sent, InvoiceNumber = "INV-2026-00001" };
        _mockInvoiceRepo
            .Setup(r => r.GetActiveByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(existing);
        _mockFileStorage
            .Setup(f => f.UploadInvoiceAsync(
                _applicationId, "invoice.pdf", It.IsAny<Stream>(), It.IsAny<long>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(((string?)null, "Soubor se nepodařilo uložit.", 500));
        using var stream = new MemoryStream(PdfBytes);

        var (response, _, statusCode) = await _service.UploadExternalInvoiceAsync(
            _applicationId, _organizerUserId, "invoice.pdf", stream, 1024,
            1500m, Now.AddDays(14), null, false, replace: true);

        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Null);
            Assert.That(statusCode, Is.EqualTo(500));
            Assert.That(existing.Status, Is.EqualTo(InvoiceStatus.Sent));
            Assert.That(existing.CancelledAt, Is.Null);
        });
        _mockInvoiceRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // === GenerateInvoiceForApplicationAsync Extended Params Tests ===

    [Test]
    public async Task GenerateInvoiceForApplicationAsync_AllExtendedParams_PassesThroughAll()
    {
        // Arrange
        SetupValidGenerateScenario(out _);
        var issueDate = new DateTime(2026, 5, 1);
        var dueDate = new DateTime(2026, 5, 31);

        // Act
        await _service.GenerateInvoiceForApplicationAsync(
            _applicationId, _organizerUserId, false,
            issueDate: issueDate, dueDate: dueDate);

        // Assert
        _mockInvoiceGenerator.Verify(
            s => s.GenerateInvoiceAsync(
                _applicationId,
                issueDate,
                dueDate,
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Test]
    public async Task GenerateInvoiceForApplicationAsync_NullParams_PassesThroughNulls()
    {
        // Arrange
        SetupValidGenerateScenario(out _);

        // Act
        await _service.GenerateInvoiceForApplicationAsync(
            _applicationId, _organizerUserId, false);

        // Assert
        _mockInvoiceGenerator.Verify(
            s => s.GenerateInvoiceAsync(
                _applicationId,
                null,
                null,
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    // === GenerateBulkInvoicesAsync Tests ===

    private void SetupBulkGenerateScenario(Guid applicationId, Guid invoiceId)
    {
        var app = new CampApplication
        {
            Id = applicationId,
            CampId = _campId,
            ParentId = _parentUserId,
            Status = ApplicationStatus.Approved,
            SubmittedAt = Now.AddDays(-3),
            Camp = new Camp
            {
                Id = _campId,
                Name = "Summer Camp 2026",
                OrganizerId = _organizerId,
                Price = 5000m,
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
        };

        _mockApplicationRepo
            .Setup(r => r.GetByIdWithCampAndOrganizerAsync(applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(app);

        _mockBillingRepo
            .Setup(r => r.GetByOrganizerIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateValidBillingInfo());

        _mockInvoiceRepo
            .Setup(r => r.GetActiveByApplicationIdAsync(applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Invoice?)null);

        var genResponse = new GenerateInvoiceResponse
        {
            InvoiceId = invoiceId,
            ApplicationId = applicationId,
            InvoiceNumber = $"INV-2027-{invoiceId.ToString()[..5]}",
            Amount = 5000m,
            Currency = "CZK",
            DueDate = Now.AddDays(14),
            Status = InvoiceStatus.Issued,
            IssuedAt = Now,
            CreatedAt = Now
        };

        _mockInvoiceGenerator
            .Setup(s => s.GenerateInvoiceAsync(applicationId, It.IsAny<DateTime?>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((genResponse, (string?)null, 201));

        var invoice = new Invoice
        {
            Id = invoiceId,
            ApplicationId = applicationId,
            InvoiceNumber = genResponse.InvoiceNumber,
            Amount = 5000m,
            Currency = "CZK",
            DueDate = Now.AddDays(14),
            Status = InvoiceStatus.Issued,
            IsGenerated = true,
            FilePath = "invoices/test.pdf",
            IssuedAt = Now,
            CreatedAt = Now,
            UpdatedAt = Now,
            Application = app
        };

        _mockInvoiceRepo
            .Setup(r => r.GetByIdWithApplicationAsync(invoiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(invoice);
    }

    [Test]
    public async Task GenerateBulkInvoicesAsync_CampNotFound_Returns404()
    {
        // Arrange
        _mockCampRepo
            .Setup(r => r.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Camp?)null);

        var request = new BulkGenerateInvoiceRequest { ApplicationIds = [Guid.NewGuid()] };

        // Act
        var (response, error, statusCode) = await _service.GenerateBulkInvoicesAsync(
            _campId, _organizerUserId, false, request);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Null);
            Assert.That(error, Is.EqualTo("Akce nenalezena."));
            Assert.That(statusCode, Is.EqualTo(404));
        });
    }

    // B-233, D-092: the refusal names the type of the event ("tento tábor" / "toto soustředění" / "tuto akci").
    [TestCase(EventType.Camp, "Nemáte oprávnění generovat faktury pro tento tábor.")]
    [TestCase(EventType.Training, "Nemáte oprávnění generovat faktury pro toto soustředění.")]
    [TestCase(EventType.Other, "Nemáte oprávnění generovat faktury pro tuto akci.")]
    public async Task GenerateBulkInvoicesAsync_NotOwner_Returns403(EventType eventType, string expectedError)
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        camp.EventType = eventType;
        _mockCampRepo
            .Setup(r => r.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var request = new BulkGenerateInvoiceRequest { ApplicationIds = [Guid.NewGuid()] };
        var otherUserId = Guid.NewGuid();

        // Act
        var (response, error, statusCode) = await _service.GenerateBulkInvoicesAsync(
            _campId, otherUserId, false, request);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Null);
            Assert.That(error, Is.EqualTo(expectedError));
            Assert.That(statusCode, Is.EqualTo(403));
        });
    }

    [Test]
    public async Task GenerateBulkInvoicesAsync_Admin_IsRefusedWhole()
    {
        _mockCampRepo
            .Setup(r => r.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateCampWithOrganizer());
        var appId = Guid.NewGuid();
        SetupBulkGenerateScenario(appId, Guid.NewGuid());

        var (response, error, statusCode) = await _service.GenerateBulkInvoicesAsync(
            _campId, Guid.NewGuid(), true, new BulkGenerateInvoiceRequest { ApplicationIds = [appId] });

        Assert.That((response, error, statusCode), Is.EqualTo(((BulkGenerateInvoiceResponse?)null, (string?)ResourceAccess.AdminCannotAct, 403)));
        AssertNothingGenerated();
    }

    // D-052: the bulk generation of a free event is refused as a whole (400), not item by item, and generates nothing.
    [Test]
    public async Task GenerateBulkInvoicesAsync_FreeEvent_Returns400AndGeneratesNothing()
    {
        var camp = CreateCampWithOrganizer();
        camp.Price = 0m;
        _mockCampRepo
            .Setup(r => r.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        var appId = Guid.NewGuid();
        SetupBulkGenerateScenario(appId, Guid.NewGuid());

        var (response, error, statusCode) = await _service.GenerateBulkInvoicesAsync(
            _campId, _organizerUserId, false, new BulkGenerateInvoiceRequest { ApplicationIds = [appId] });

        Assert.That(response, Is.Null);
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo("U akce zdarma se faktury nevystavují."));
        AssertNothingGenerated();
    }

    // D-054: the organizer's template uses {AKCE} and the camp has no event code: every item would fail the same way, so
    // the batch gets one answer and nothing is generated.
    [Test]
    public async Task GenerateBulkInvoicesAsync_TemplateWithEventCodeButCampWithout_Returns400AndGeneratesNothing()
    {
        var camp = CreateCampWithOrganizer();
        camp.Organizer.InvoiceNumberTemplate = "{AKCE}-{RRRR}{NNN}";
        _mockCampRepo
            .Setup(r => r.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        var appId = Guid.NewGuid();
        SetupBulkGenerateScenario(appId, Guid.NewGuid());

        var (response, error, statusCode) = await _service.GenerateBulkInvoicesAsync(
            _campId, _organizerUserId, false, new BulkGenerateInvoiceRequest { ApplicationIds = [appId] });

        Assert.That(response, Is.Null);
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(Tabormat.Shared.InvoiceNumberTemplate.EventCodeMissingError));
        AssertNothingGenerated();
    }

    [Test]
    public async Task GenerateBulkInvoicesAsync_FreeEventOfAnotherOrganizer_Returns403()
    {
        var camp = CreateCampWithOrganizer();
        camp.Price = 0m;
        _mockCampRepo
            .Setup(r => r.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var (_, _, statusCode) = await _service.GenerateBulkInvoicesAsync(
            _campId, Guid.NewGuid(), false, new BulkGenerateInvoiceRequest { ApplicationIds = [Guid.NewGuid()] });

        Assert.That(statusCode, Is.EqualTo(403));
        AssertNothingGenerated();
    }

    // The camp owner generates (the admin only reads, D-050: GenerateBulkInvoicesAsync_Admin_IsRefusedWhole).
    [Test]
    public async Task GenerateBulkInvoicesAsync_SingleApplication_ReturnsSuccess()
    {
        // Arrange
        _mockCampRepo
            .Setup(r => r.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateCampWithOrganizer());

        var appId = Guid.NewGuid();
        var invId = Guid.NewGuid();
        SetupBulkGenerateScenario(appId, invId);

        var request = new BulkGenerateInvoiceRequest { ApplicationIds = [appId] };

        // Act
        var (response, error, statusCode) = await _service.GenerateBulkInvoicesAsync(
            _campId, _organizerUserId, false, request);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Not.Null);
            Assert.That(error, Is.Null);
            Assert.That(statusCode, Is.EqualTo(200));
            Assert.That(response!.TotalRequested, Is.EqualTo(1));
            Assert.That(response.SuccessCount, Is.EqualTo(1));
            Assert.That(response.FailureCount, Is.EqualTo(0));
            Assert.That(response.Results, Has.Count.EqualTo(1));
            Assert.That(response.Results[0].Success, Is.True);
            Assert.That(response.Results[0].ApplicationId, Is.EqualTo(appId));
            Assert.That(response.Results[0].InvoiceId, Is.EqualTo(invId));
            Assert.That(response.Results[0].InvoiceNumber, Is.EqualTo($"INV-2027-{invId.ToString()[..5]}"));
        });
    }

    [Test]
    public async Task GenerateBulkInvoicesAsync_MultipleApplications_ReturnsAllResults()
    {
        // Arrange
        _mockCampRepo
            .Setup(r => r.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateCampWithOrganizer());

        var appId1 = Guid.NewGuid();
        var invId1 = Guid.NewGuid();
        var appId2 = Guid.NewGuid();
        var invId2 = Guid.NewGuid();
        SetupBulkGenerateScenario(appId1, invId1);
        SetupBulkGenerateScenario(appId2, invId2);

        var request = new BulkGenerateInvoiceRequest { ApplicationIds = [appId1, appId2] };

        // Act
        var (response, error, statusCode) = await _service.GenerateBulkInvoicesAsync(
            _campId, _organizerUserId, false, request);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Not.Null);
            Assert.That(response!.TotalRequested, Is.EqualTo(2));
            Assert.That(response.SuccessCount, Is.EqualTo(2));
            Assert.That(response.FailureCount, Is.EqualTo(0));
            Assert.That(response.Results, Has.Count.EqualTo(2));
        });
    }

    // Regression (domain#20): an exception for one application (e.g. a failed save) aborted the whole bulk request
    // with HTTP 500 although the invoices generated before it were already saved.
    [Test]
    public async Task GenerateBulkInvoicesAsync_OneApplicationThrows_ReportsItAndContinues()
    {
        _mockCampRepo
            .Setup(r => r.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateCampWithOrganizer());
        var appId1 = Guid.NewGuid();
        var appId2 = Guid.NewGuid();
        var appId3 = Guid.NewGuid();
        SetupBulkGenerateScenario(appId1, Guid.NewGuid());
        SetupBulkGenerateScenario(appId2, Guid.NewGuid());
        SetupBulkGenerateScenario(appId3, Guid.NewGuid());
        _mockInvoiceGenerator
            .Setup(s => s.GenerateInvoiceAsync(appId2, It.IsAny<DateTime?>(), It.IsAny<DateTime?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("db timeout"));

        var (response, error, statusCode) = await _service.GenerateBulkInvoicesAsync(
            _campId, _organizerUserId, false, new BulkGenerateInvoiceRequest { ApplicationIds = [appId1, appId2, appId3] });

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(response!.SuccessCount, Is.EqualTo(2));
        Assert.That(response.FailureCount, Is.EqualTo(1));
        var failed = response.Results.Single(r => !r.Success);
        Assert.That(failed.ApplicationId, Is.EqualTo(appId2));
        Assert.That(failed.Error, Is.EqualTo("Fakturu se nepodařilo vygenerovat. Zkuste to prosím znovu."));
    }

    [Test]
    public async Task GenerateBulkInvoicesAsync_ApplicationNotFound_ReportsFailure()
    {
        // Arrange
        _mockCampRepo
            .Setup(r => r.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateCampWithOrganizer());

        var missingAppId = Guid.NewGuid();
        _mockApplicationRepo
            .Setup(r => r.GetByIdWithCampAndOrganizerAsync(missingAppId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((CampApplication?)null);

        var request = new BulkGenerateInvoiceRequest { ApplicationIds = [missingAppId] };

        // Act
        var (response, error, statusCode) = await _service.GenerateBulkInvoicesAsync(
            _campId, _organizerUserId, false, request);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Not.Null);
            Assert.That(response!.TotalRequested, Is.EqualTo(1));
            Assert.That(response.SuccessCount, Is.EqualTo(0));
            Assert.That(response.FailureCount, Is.EqualTo(1));
            Assert.That(response.Results[0].Success, Is.False);
            Assert.That(response.Results[0].Error, Is.EqualTo("Přihláška nenalezena."));
        });
    }

    [Test]
    public async Task GenerateBulkInvoicesAsync_ExistingInvoice_ReportsConflict()
    {
        // Arrange
        _mockCampRepo
            .Setup(r => r.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateCampWithOrganizer());

        var appId = Guid.NewGuid();
        var app = new CampApplication
        {
            Id = appId,
            CampId = _campId,
            ParentId = _parentUserId,
            Status = ApplicationStatus.Approved,
            SubmittedAt = Now.AddDays(-3),
            Camp = new Camp
            {
                Id = _campId,
                Name = "Summer Camp 2026",
                OrganizerId = _organizerId,
                Price = 5000m,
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
        };

        _mockApplicationRepo
            .Setup(r => r.GetByIdWithCampAndOrganizerAsync(appId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(app);

        _mockBillingRepo
            .Setup(r => r.GetByOrganizerIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateValidBillingInfo());

        _mockInvoiceRepo
            .Setup(r => r.GetActiveByApplicationIdAsync(appId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Invoice { Id = Guid.NewGuid(), ApplicationId = appId, Status = InvoiceStatus.Issued });

        var request = new BulkGenerateInvoiceRequest { ApplicationIds = [appId] };

        // Act
        var (response, error, statusCode) = await _service.GenerateBulkInvoicesAsync(
            _campId, _organizerUserId, false, request);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Not.Null);
            Assert.That(response!.FailureCount, Is.EqualTo(1));
            Assert.That(response.Results[0].Success, Is.False);
            Assert.That(response.Results[0].Error, Is.EqualTo("Pro tuto přihlášku již faktura existuje."));
        });
    }

    [Test]
    public async Task GenerateBulkInvoicesAsync_MixedResults_ReportsPartialSuccess()
    {
        // Arrange
        _mockCampRepo
            .Setup(r => r.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateCampWithOrganizer());

        var successAppId = Guid.NewGuid();
        var successInvId = Guid.NewGuid();
        SetupBulkGenerateScenario(successAppId, successInvId);

        var failAppId = Guid.NewGuid();
        _mockApplicationRepo
            .Setup(r => r.GetByIdWithCampAndOrganizerAsync(failAppId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((CampApplication?)null);

        var request = new BulkGenerateInvoiceRequest { ApplicationIds = [successAppId, failAppId] };

        // Act
        var (response, error, statusCode) = await _service.GenerateBulkInvoicesAsync(
            _campId, _organizerUserId, false, request);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Not.Null);
            Assert.That(response!.TotalRequested, Is.EqualTo(2));
            Assert.That(response.SuccessCount, Is.EqualTo(1));
            Assert.That(response.FailureCount, Is.EqualTo(1));
            var successResult = response.Results.First(r => r.ApplicationId == successAppId);
            var failResult = response.Results.First(r => r.ApplicationId == failAppId);
            Assert.That(successResult.Success, Is.True);
            Assert.That(failResult.Success, Is.False);
        });
    }

    [Test]
    public async Task GenerateBulkInvoicesAsync_PassesIssueDateAndDueDate()
    {
        // Arrange
        _mockCampRepo
            .Setup(r => r.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateCampWithOrganizer());

        var appId = Guid.NewGuid();
        var invId = Guid.NewGuid();
        SetupBulkGenerateScenario(appId, invId);

        var issueDate = new DateTime(2026, 3, 1);
        var dueDate = new DateTime(2026, 3, 15);

        var request = new BulkGenerateInvoiceRequest
        {
            ApplicationIds = [appId],
            IssueDate = issueDate,
            DueDate = dueDate,
        };

        // Act
        await _service.GenerateBulkInvoicesAsync(
            _campId, _organizerUserId, false, request);

        // Assert
        _mockInvoiceGenerator.Verify(
            s => s.GenerateInvoiceAsync(appId, issueDate, dueDate, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Test]
    public async Task GenerateBulkInvoicesAsync_DoesNotSendEmail()
    {
        // Arrange
        _mockCampRepo
            .Setup(r => r.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateCampWithOrganizer());

        var appId = Guid.NewGuid();
        var invId = Guid.NewGuid();
        SetupBulkGenerateScenario(appId, invId);

        var request = new BulkGenerateInvoiceRequest { ApplicationIds = [appId] };

        // Act
        await _service.GenerateBulkInvoicesAsync(
            _campId, _organizerUserId, false, request);

        // Assert
        _mockEmailQueue.Verify(
            e => e.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Test]
    public async Task GenerateBulkInvoicesAsync_ReturnsTheIssuedInvoiceWithoutSavingItAgain()
    {
        // Arrange
        _mockCampRepo
            .Setup(r => r.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateCampWithOrganizer());

        var appId = Guid.NewGuid();
        var invId = Guid.NewGuid();
        SetupBulkGenerateScenario(appId, invId);

        var request = new BulkGenerateInvoiceRequest { ApplicationIds = [appId] };

        // Act
        var (response, _, _) = await _service.GenerateBulkInvoicesAsync(
            _campId, _organizerUserId, false, request);

        // Assert
        Assert.That(response!.SuccessCount, Is.EqualTo(1));
        Assert.That(response.Results.Single().InvoiceId, Is.EqualTo(invId));
        _mockInvoiceRepo.Verify(r => r.GetByIdWithApplicationAsync(invId, It.IsAny<CancellationToken>()), Times.Never);
        _mockInvoiceRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task GenerateBulkInvoicesAsync_MissingBillingInfo_ReportsFailure()
    {
        // Arrange
        _mockCampRepo
            .Setup(r => r.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateCampWithOrganizer());

        var appId = Guid.NewGuid();
        var app = new CampApplication
        {
            Id = appId,
            CampId = _campId,
            ParentId = _parentUserId,
            Status = ApplicationStatus.Approved,
            SubmittedAt = Now.AddDays(-3),
            Camp = new Camp
            {
                Id = _campId,
                Name = "Summer Camp 2026",
                OrganizerId = _organizerId,
                Price = 5000m,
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
        };

        _mockApplicationRepo
            .Setup(r => r.GetByIdWithCampAndOrganizerAsync(appId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(app);

        _mockBillingRepo
            .Setup(r => r.GetByOrganizerIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((OrganizerBillingInfo?)null);

        var request = new BulkGenerateInvoiceRequest { ApplicationIds = [appId] };

        // Act
        var (response, _, _) = await _service.GenerateBulkInvoicesAsync(
            _campId, _organizerUserId, false, request);

        // Assert
        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Not.Null);
            Assert.That(response!.FailureCount, Is.EqualTo(1));
            Assert.That(response.Results[0].Success, Is.False);
            Assert.That(response.Results[0].Error, Is.EqualTo("MISSING_BILLING_DETAILS: Fakturační údaje pořadatele nejsou nakonfigurovány. Vyplňte je v profilu organizátora."));
        });
    }
}
