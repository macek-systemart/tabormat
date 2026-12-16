using Tabormat.Shared.DTOs;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;
using Microsoft.Extensions.Time.Testing;
using Moq;

using CampApplication = Tabormat.Domain.Entities.Application;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Application;

[TestFixture]
public class InvoiceGeneratorServiceTests
{
    private static readonly byte[] PdfBytes = [0x25, 0x50, 0x44, 0x46]; // %PDF header

    private Mock<IApplicationRepository> _mockApplicationRepo = null!;
    private Mock<IInvoiceRepository> _mockInvoiceRepo = null!;
    private Mock<IOrganizerBillingRepository> _mockBillingRepo = null!;
    private Mock<IPrimaryGuardianRepository> _mockGuardianRepo = null!;
    private Mock<IChildInfoRepository> _mockChildRepo = null!;
    private Mock<IPdfGeneratorService> _mockPdfGenerator = null!;
    private Mock<IFileStorageService> _mockFileStorage = null!;
    private FakeTimeProvider _clock = null!;
    private InvoiceGeneratorService _service = null!;

    private CampApplication _application = null!;
    private OrganizerBillingInfo _billingInfo = null!;
    private Invoice? _saved;
    private InvoicePdfData? _pdf;

    // 23:30 UTC on 31 December is already 1 January in Prague: the UTC and the Prague day (and year) differ.
    private static readonly DateTimeOffset Now = new(2026, 12, 31, 23, 30, 0, TimeSpan.Zero);
    private static readonly DateTime PragueToday = new(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private readonly Guid _applicationId = Guid.NewGuid();
    private readonly Guid _organizerUserId = Guid.NewGuid();
    private readonly Guid _organizerId = Guid.NewGuid();
    private readonly Guid _parentUserId = Guid.NewGuid();
    private readonly Guid _campId = Guid.NewGuid();

    [SetUp]
    public void SetUp()
    {
        _mockApplicationRepo = new Mock<IApplicationRepository>();
        _mockInvoiceRepo = new Mock<IInvoiceRepository>();
        _mockBillingRepo = new Mock<IOrganizerBillingRepository>();
        _mockGuardianRepo = new Mock<IPrimaryGuardianRepository>();
        _mockChildRepo = new Mock<IChildInfoRepository>();
        _mockPdfGenerator = new Mock<IPdfGeneratorService>();
        _mockFileStorage = new Mock<IFileStorageService>();
        _clock = new FakeTimeProvider(Now);
        _service = new InvoiceGeneratorService(
            _mockApplicationRepo.Object,
            _mockInvoiceRepo.Object,
            new InvoiceNumberAllocator(_mockInvoiceRepo.Object),
            _mockBillingRepo.Object,
            _mockGuardianRepo.Object,
            _mockChildRepo.Object,
            _mockPdfGenerator.Object,
            _mockFileStorage.Object,
            _clock);

        _saved = null;
        _pdf = null;
        _application = TestEntities.Application(_applicationId,
            TestEntities.Camp(_campId, TestEntities.Organizer(_organizerUserId, _organizerId), "Summer Camp 2026", price: 5000m),
            _parentUserId, ApplicationStatus.Approved, withParent: true);
        _billingInfo = TestEntities.BillingInfo(_organizerId);

        _mockApplicationRepo
            .Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _application);
        _mockBillingRepo
            .Setup(r => r.GetByOrganizerIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _billingInfo);
        _mockGuardianRepo
            .Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PrimaryGuardian
            {
                Id = Guid.NewGuid(),
                ApplicationId = _applicationId,
                FirstName = "Jan",
                LastName = "Novák",
                Email = "jan.novak@example.com",
                Phone = "+420123456789",
                Address = "Ulice 456, Praha 1"
            });
        _mockInvoiceRepo
            .Setup(r => r.ReserveCounterValueAsync(It.IsAny<string>(), It.IsAny<Func<CancellationToken, Task<int>>>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);
        _mockInvoiceRepo
            .Setup(r => r.GetInvoiceNumbersOfOrganizerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<string>());
        _mockInvoiceRepo
            .Setup(r => r.ReserveVariableSymbolSequenceAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);
        _mockPdfGenerator
            .Setup(p => p.GenerateInvoicePdf(It.IsAny<InvoicePdfData>()))
            .Callback<InvoicePdfData>(d => _pdf = d)
            .Returns(PdfBytes);
        _mockFileStorage
            .Setup(f => f.UploadInvoiceAsync(_applicationId, It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<long>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(("invoices/test/invoice.pdf", (string?)null, 200));
        _mockInvoiceRepo
            .Setup(r => r.AddAsync(It.IsAny<Invoice>(), It.IsAny<CancellationToken>()))
            .Callback<Invoice, CancellationToken>((i, _) => _saved = i)
            .ReturnsAsync((Invoice i, CancellationToken _) => i);
    }

    private void VerifyNothingGenerated()
    {
        _mockPdfGenerator.Verify(p => p.GenerateInvoicePdf(It.IsAny<InvoicePdfData>()), Times.Never);
        _mockInvoiceRepo.Verify(r => r.ReserveCounterValueAsync(It.IsAny<string>(), It.IsAny<Func<CancellationToken, Task<int>>>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
        _mockInvoiceRepo.Verify(r => r.AddAsync(It.IsAny<Invoice>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private string OrganizerSeriesKey(int year) => $"series:org:{_organizerId:N}:{year}";

    private void VerifyReservedFrom(string seriesKey) =>
        _mockInvoiceRepo.Verify(r => r.ReserveCounterValueAsync(seriesKey, It.IsAny<Func<CancellationToken, Task<int>>>(), 1, It.IsAny<CancellationToken>()), Times.Once);

    // --- Who the invoice is for ---

    // The event may not ask for the guardian, or the parent left an optional one out: the invoice is for the child and goes to the account. A guardian the application does have stays the recipient.
    [TestCase(null, null, null, "Eliška Malá", "parent@example.com")]
    [TestCase("", "", "jana@example.com", "Eliška Malá", "jana@example.com")]
    [TestCase("Jana", "", "", "Jana", "parent@example.com")]
    public async Task GenerateInvoiceAsync_WithoutTheNameOfTheGuardian_IsForTheChild(string? firstName, string? lastName, string? guardianEmail, string expectedName, string expectedEmail)
    {
        _application.Parent.Email = "parent@example.com";
        _mockGuardianRepo.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(guardianEmail is null ? null : new PrimaryGuardian { FirstName = firstName!, LastName = lastName!, Email = guardianEmail });
        _mockChildRepo.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChildInfo { FirstName = "Eliška", LastName = "Malá" });

        var (_, error, _) = await _service.GenerateInvoiceAsync(_applicationId);

        Assert.That(error, Is.Null);
        Assert.That((_pdf!.RecipientName, _pdf.RecipientEmail, _pdf.RecipientAddress), Is.EqualTo((expectedName, expectedEmail, (string?)null)));
    }

    // --- Successful generation ---

    // Default issue date = today in Prague (1. 1. 2027 at 23:30 UTC on 31. 12.), due 14 days later; the number series
    // and VS follow the Prague year of the issue date (2027), not the UTC year (2026). The organizer's default template
    // {RRRR}{NNNN} gives 20270001 and the VS is its digits (D-054). The PDF carries the supplier, the parent and the
    // item, is stored as "<number>.pdf" and the issued, generated invoice of the organizer is saved.
    [Test]
    public async Task GenerateInvoiceAsync_ApprovedApplication_IssuesStoresAndSavesTheInvoice()
    {
        var (response, error, statusCode) = await _service.GenerateInvoiceAsync(_applicationId);

        Assert.That(statusCode, Is.EqualTo(201));
        Assert.That(error, Is.Null);
        Assert.Multiple(() =>
        {
            Assert.That(_saved!.ApplicationId, Is.EqualTo(_applicationId));
            Assert.That(_saved.OrganizerId, Is.EqualTo(_organizerId));
            Assert.That(_saved.InvoiceNumber, Is.EqualTo("20270001"));
            Assert.That(_saved.VariableSymbol, Is.EqualTo("20270001"));
            Assert.That(_saved.Amount, Is.EqualTo(5000m));
            Assert.That(_saved.Currency, Is.EqualTo("CZK"));
            Assert.That(_saved.Status, Is.EqualTo(InvoiceStatus.Issued));
            Assert.That(_saved.IsGenerated, Is.True);
            Assert.That(_saved.FilePath, Is.EqualTo("invoices/test/invoice.pdf"));
            Assert.That(_saved.IssuedAt, Is.EqualTo(PragueToday));
            Assert.That(_saved.IssuedAt!.Value.Kind, Is.EqualTo(DateTimeKind.Utc));
            Assert.That(_saved.DueDate, Is.EqualTo(new DateTime(2027, 1, 15, 0, 0, 0, DateTimeKind.Utc)));
            Assert.That(_saved.CreatedAt, Is.EqualTo(Now.UtcDateTime));

            Assert.That(response!.InvoiceId, Is.EqualTo(_saved.Id));
            Assert.That(response.ApplicationId, Is.EqualTo(_applicationId));
            Assert.That(response.InvoiceNumber, Is.EqualTo("20270001"));
            Assert.That(response.VariableSymbol, Is.EqualTo("20270001"));
            Assert.That(response.Amount, Is.EqualTo(5000m));
            Assert.That(response.Currency, Is.EqualTo("CZK"));
            Assert.That(response.Status, Is.EqualTo(InvoiceStatus.Issued));
            Assert.That(response.IssuedAt, Is.EqualTo(PragueToday));
            Assert.That(response.DueDate, Is.EqualTo(new DateTime(2027, 1, 15, 0, 0, 0, DateTimeKind.Utc)));

            Assert.That(_pdf!.InvoiceNumber, Is.EqualTo("20270001"));
            Assert.That(_pdf.VariableSymbol, Is.EqualTo("20270001"));
            Assert.That(_pdf.IssuedAt, Is.EqualTo(PragueToday));
            Assert.That(_pdf.SupplierName, Is.EqualTo("Tábory s.r.o."));
            Assert.That(_pdf.SupplierICO, Is.EqualTo("12345678"));
            Assert.That(_pdf.SupplierDIC, Is.EqualTo("CZ12345678"));
            Assert.That(_pdf.SupplierStreet, Is.EqualTo("Hlavní 1"));
            Assert.That(_pdf.SupplierCity, Is.EqualTo("Praha"));
            Assert.That(_pdf.SupplierPostalCode, Is.EqualTo("110 00"));
            Assert.That(_pdf.SupplierCountry, Is.EqualTo("Česká republika"));
            Assert.That(_pdf.SupplierBankAccount, Is.EqualTo("123456/0100"));
            Assert.That(_pdf.BankAccountIBAN, Is.Null);
            Assert.That(_pdf.RecipientName, Is.EqualTo("Jan Novák"));
            Assert.That(_pdf.RecipientEmail, Is.EqualTo("jan.novak@example.com"));
            Assert.That(_pdf.RecipientAddress, Is.EqualTo("Ulice 456, Praha 1"));
            Assert.That(_pdf.ItemDescription, Is.EqualTo("Účastnický poplatek - Summer Camp 2026"));
            Assert.That(_pdf.Amount, Is.EqualTo(5000m));
            Assert.That(_pdf.Currency, Is.EqualTo("CZK"));
        });
        VerifyReservedFrom(OrganizerSeriesKey(2027));
        _mockInvoiceRepo.Verify(r => r.ReserveVariableSymbolSequenceAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
        _mockFileStorage.Verify(f => f.UploadInvoiceAsync(_applicationId, "20270001.pdf", It.IsAny<Stream>(), PdfBytes.Length, It.IsAny<CancellationToken>()), Times.Once);
        _mockInvoiceRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task GenerateInvoiceAsync_BillingInfoWithIban_PrintsTheIban()
    {
        _billingInfo.BankAccountIBAN = "CZ6508000000192000145399";

        await _service.GenerateInvoiceAsync(_applicationId);

        Assert.That(_pdf!.BankAccountIBAN, Is.EqualTo("CZ6508000000192000145399"));
    }

    // B-302: the invoice row keeps the supplier exactly as the PDF printed it (the same billing details, the same VAT flag), so the account of
    // "Jak zaplatit", the QR payment and the supplier of the invoice outlive a change of the organizer's profile and the deletion of the billing row.
    [TestCase(false)]
    [TestCase(true)]
    public async Task GenerateInvoiceAsync_KeepsTheSupplierAsThePdfPrintedIt(bool isVatPayer)
    {
        _billingInfo.BankAccountIBAN = "CZ6508000000192000145399";
        _application.Camp.Organizer!.IsVatPayer = isVatPayer;

        await _service.GenerateInvoiceAsync(_applicationId);

        Assert.Multiple(() =>
        {
            Assert.That(_saved!.SupplierName, Is.EqualTo("Tábory s.r.o."));
            Assert.That(_saved.SupplierName, Is.EqualTo(_pdf!.SupplierName), "the PDF printed the same");
            Assert.That(_saved.SupplierICO, Is.EqualTo("12345678"));
            Assert.That(_saved.SupplierICO, Is.EqualTo(_pdf.SupplierICO), "the PDF printed the same");
            Assert.That(_saved.SupplierDIC, Is.EqualTo("CZ12345678"));
            Assert.That(_saved.SupplierDIC, Is.EqualTo(_pdf.SupplierDIC), "the PDF printed the same");
            Assert.That(_saved.SupplierStreet, Is.EqualTo("Hlavní 1"));
            Assert.That(_saved.SupplierStreet, Is.EqualTo(_pdf.SupplierStreet), "the PDF printed the same");
            Assert.That(_saved.SupplierCity, Is.EqualTo("Praha"));
            Assert.That(_saved.SupplierCity, Is.EqualTo(_pdf.SupplierCity), "the PDF printed the same");
            Assert.That(_saved.SupplierPostalCode, Is.EqualTo("110 00"));
            Assert.That(_saved.SupplierPostalCode, Is.EqualTo(_pdf.SupplierPostalCode), "the PDF printed the same");
            Assert.That(_saved.SupplierCountry, Is.EqualTo("Česká republika"));
            Assert.That(_saved.SupplierCountry, Is.EqualTo(_pdf.SupplierCountry), "the PDF printed the same");
            Assert.That(_saved.SupplierBankAccount, Is.EqualTo("123456/0100"));
            Assert.That(_saved.SupplierBankAccount, Is.EqualTo(_pdf.SupplierBankAccount), "the PDF printed the same");
            Assert.That(_saved.SupplierBankAccountIBAN, Is.EqualTo("CZ6508000000192000145399"));
            Assert.That(_saved.SupplierBankAccountIBAN, Is.EqualTo(_pdf.BankAccountIBAN), "the PDF printed the same");
            Assert.That(_saved.SupplierIsVatPayer, Is.EqualTo(isVatPayer));
            Assert.That(_saved.SupplierIsVatPayer, Is.EqualTo(_pdf.IsVatPayer), "the PDF printed the same");
        });
    }

    // The copy is made of the values, not of the row: editing the live billing details afterwards (the same tracked object in the DbContext of this
    // request) leaves the saved invoice as it was issued.
    [Test]
    public async Task GenerateInvoiceAsync_ALaterChangeOfTheBillingDetailsDoesNotReachTheSavedCopy()
    {
        _billingInfo.BankAccountIBAN = "CZ6508000000192000145399";
        await _service.GenerateInvoiceAsync(_applicationId);

        _billingInfo.BillingName = "Jiný název z.s.";
        _billingInfo.BankAccount = "999/0300";
        _billingInfo.BankAccountIBAN = "CZ0303000000000000000999";

        Assert.Multiple(() =>
        {
            Assert.That(_saved!.SupplierName, Is.EqualTo("Tábory s.r.o."));
            Assert.That(_saved.SupplierBankAccount, Is.EqualTo("123456/0100"));
            Assert.That(_saved.SupplierBankAccountIBAN, Is.EqualTo("CZ6508000000192000145399"));
        });
    }

    // Regression (domain#8, payments#4): the VS was the first 10 hex characters of the application GUID, which a bank
    // transfer or an SPD QR payment cannot carry. The reserved sequence is zero-padded into the number and the VS is
    // the digits of the number (D-054 bod 5).
    [Test]
    public async Task GenerateInvoiceAsync_ReservedSequence_IsZeroPaddedIntoNumberAndNumericVariableSymbol()
    {
        _mockInvoiceRepo.Setup(r => r.ReserveCounterValueAsync(It.IsAny<string>(), It.IsAny<Func<CancellationToken, Task<int>>>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(43);

        var (response, _, _) = await _service.GenerateInvoiceAsync(_applicationId, issueDate: new DateTime(2026, 6, 15));

        Assert.That(response!.InvoiceNumber, Is.EqualTo("20260043"));
        Assert.That(response.VariableSymbol, Is.EqualTo("20260043"));
        Assert.That(VariableSymbol.IsValid(response.VariableSymbol), Is.True);
        Assert.That(_pdf!.VariableSymbol, Is.EqualTo("20260043"));
    }

    // D-054 bod 5: the digits of the number are the VS only when no active invoice of the organizer has them already (two
    // series can give the same digits); then the VS is YY + 8 digits from the counter of the year, as before.
    [Test]
    public async Task GenerateInvoiceAsync_DigitsOfNumberAlreadyAVariableSymbol_FallsBackToYearAndSequence()
    {
        _mockInvoiceRepo.Setup(r => r.FindActiveInvoiceNumberByVariableSymbolAsync(_organizerId, "20260001", null, It.IsAny<CancellationToken>()))
            .ReturnsAsync("LT-20260001");
        _mockInvoiceRepo.Setup(r => r.ReserveVariableSymbolSequenceAsync(2026, It.IsAny<CancellationToken>()))
            .ReturnsAsync(42);

        var (response, _, _) = await _service.GenerateInvoiceAsync(_applicationId, issueDate: new DateTime(2026, 6, 15));

        Assert.That(response!.InvoiceNumber, Is.EqualTo("20260001"));
        Assert.That(response.VariableSymbol, Is.EqualTo("2600000042"));
        Assert.That(_pdf!.VariableSymbol, Is.EqualTo("2600000042"));
    }

    // --- Issue date, due date, series ---

    // Regression (payments#23): the number year came from "today" and the stored IssuedAt was "now", while the PDF
    // showed the chosen issue date. The issue date is a calendar date (a time of day is dropped); due = issue + 14 days.
    [Test]
    public async Task GenerateInvoiceAsync_CustomIssueDateInPreviousYear_DrivesDatesNumberAndVariableSymbol()
    {
        var (response, _, statusCode) = await _service.GenerateInvoiceAsync(
            _applicationId, issueDate: new DateTime(2025, 12, 31, 10, 0, 0, DateTimeKind.Utc));

        var issueDay = new DateTime(2025, 12, 31, 0, 0, 0, DateTimeKind.Utc);
        Assert.That(statusCode, Is.EqualTo(201));
        Assert.Multiple(() =>
        {
            Assert.That(_saved!.IssuedAt, Is.EqualTo(issueDay));
            Assert.That(_saved.DueDate, Is.EqualTo(new DateTime(2026, 1, 14, 0, 0, 0, DateTimeKind.Utc)));
            Assert.That(response!.IssuedAt, Is.EqualTo(issueDay));
            Assert.That(_pdf!.IssuedAt, Is.EqualTo(issueDay));
            Assert.That(response.InvoiceNumber, Is.EqualTo("20250001"));
            Assert.That(response.VariableSymbol, Is.EqualTo("20250001"));
        });
        VerifyReservedFrom(OrganizerSeriesKey(2025));
    }

    [Test]
    public async Task GenerateInvoiceAsync_AllCustomParams_AppliesAll()
    {
        var issueDate = new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc);
        var dueDate = new DateTime(2026, 5, 31, 0, 0, 0, DateTimeKind.Utc);
        _mockInvoiceRepo
            .Setup(r => r.ReserveCounterValueAsync(OrganizerSeriesKey(2026), It.IsAny<Func<CancellationToken, Task<int>>>(), 1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(11);

        var (response, _, statusCode) = await _service.GenerateInvoiceAsync(_applicationId, issueDate: issueDate, dueDate: dueDate);

        Assert.Multiple(() =>
        {
            Assert.That(statusCode, Is.EqualTo(201));
            Assert.That(response!.InvoiceNumber, Is.EqualTo("20260011"));
            Assert.That(response.DueDate, Is.EqualTo(dueDate));
            Assert.That(response.IssuedAt, Is.EqualTo(issueDate));
            Assert.That(_saved!.InvoiceNumber, Is.EqualTo("20260011"));
            Assert.That(_saved.IssuedAt, Is.EqualTo(issueDate));
            Assert.That(_saved.DueDate, Is.EqualTo(dueDate));
            Assert.That(_pdf!.DueDate, Is.EqualTo(dueDate));
        });
    }

    // The organizer's template with a text prefix (D-054): the prefix stays, the sequence is padded to the token's width.
    [Test]
    public async Task GenerateInvoiceAsync_OrganizerTemplateWithText_RendersTheNumber()
    {
        _application.Camp.Organizer!.InvoiceNumberTemplate = "FV-{RR}.{NNN}";
        _mockInvoiceRepo
            .Setup(r => r.ReserveCounterValueAsync(It.IsAny<string>(), It.IsAny<Func<CancellationToken, Task<int>>>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(7);

        var (response, error, statusCode) = await _service.GenerateInvoiceAsync(_applicationId, issueDate: new DateTime(2026, 6, 15));

        Assert.That(statusCode, Is.EqualTo(201), error);
        Assert.That(response!.InvoiceNumber, Is.EqualTo("FV-26.007"));
        Assert.That(response.VariableSymbol, Is.EqualTo("26007"));
        VerifyReservedFrom(OrganizerSeriesKey(2026));
    }

    // A camp with its own series takes numbers from the camp's counter and template, {AKCE} renders its event code.
    [Test]
    public async Task GenerateInvoiceAsync_CampWithOwnSeries_UsesTheCampSeries()
    {
        _application.Camp.InvoiceSeriesEnabled = true;
        _application.Camp.InvoiceNumberTemplate = "{AKCE}-{RRRR}-{NN}";
        _application.Camp.InvoiceEventCode = "LT";

        var (response, error, statusCode) = await _service.GenerateInvoiceAsync(_applicationId, issueDate: new DateTime(2026, 6, 15));

        Assert.That(statusCode, Is.EqualTo(201), error);
        Assert.That(response!.InvoiceNumber, Is.EqualTo("LT-2026-01"));
        VerifyReservedFrom($"series:camp:{_campId:N}:2026");
    }

    // A template with {AKCE} for a camp without an event code is refused before a number is used up or a PDF printed.
    [Test]
    public async Task GenerateInvoiceAsync_TemplateWithEventCodeButCampWithout_Returns400AndGeneratesNothing()
    {
        _application.Camp.Organizer!.InvoiceNumberTemplate = "{AKCE}{RRRR}{NNN}";

        var (response, error, statusCode) = await _service.GenerateInvoiceAsync(_applicationId);

        Assert.That(response, Is.Null);
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(Tabormat.Shared.InvoiceNumberTemplate.EventCodeMissingError));
        VerifyNothingGenerated();
    }

    // D-054: another series of the organizer can render the same number at the same moment; the unique index refuses the
    // second insert and the generator takes the next number (new PDF), without a duplicate and without a 500.
    [Test]
    public async Task GenerateInvoiceAsync_NumberTakenConcurrently_RetriesWithTheNextNumber()
    {
        _mockInvoiceRepo
            .SetupSequence(r => r.ReserveCounterValueAsync(It.IsAny<string>(), It.IsAny<Func<CancellationToken, Task<int>>>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(1)
            .ReturnsAsync(2);
        _mockInvoiceRepo
            .SetupSequence(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvoiceNumberTakenException(new InvalidOperationException("unique")))
            .Returns(Task.CompletedTask);

        var (response, error, statusCode) = await _service.GenerateInvoiceAsync(_applicationId, issueDate: new DateTime(2026, 6, 15));

        Assert.That(statusCode, Is.EqualTo(201), error);
        Assert.That(response!.InvoiceNumber, Is.EqualTo("20260002"));
        Assert.That(_pdf!.InvoiceNumber, Is.EqualTo("20260002"), "the PDF is printed again with the new number");
        _mockFileStorage.Verify(f => f.DeleteFileAsync("invoices/test/invoice.pdf", It.IsAny<CancellationToken>()), Times.Once);
        _mockInvoiceRepo.Verify(r => r.Detach(It.Is<Invoice>(i => i.InvoiceNumber == "20260001")), Times.Once);
    }

    [Test]
    public async Task GenerateInvoiceAsync_NumberTakenOnEveryAttempt_Returns409()
    {
        _mockInvoiceRepo
            .Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvoiceNumberTakenException(new InvalidOperationException("unique")));

        var (response, error, statusCode) = await _service.GenerateInvoiceAsync(_applicationId);

        Assert.That(response, Is.Null);
        Assert.That(statusCode, Is.EqualTo(409));
        Assert.That(error, Is.EqualTo(InvoiceGeneratorService.NumberTakenError));
        _mockInvoiceRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Exactly(InvoiceGeneratorService.MaxNumberAttempts));
        _mockFileStorage.Verify(f => f.DeleteFileAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Exactly(InvoiceGeneratorService.MaxNumberAttempts));
    }

    // Regression (I2-invoicing#4, review frontend#4): an old cached frontend sent the browser's local midnight with its
    // offset (System.Text.Json makes it a Local value, the form binder a UTC one); the UTC server stored and printed the
    // previous day as issue date, DUZP and due date.
    [TestCase("2026-10-21T00:00:00+02:00", "2026-11-04T00:00:00+01:00", DateTimeKind.Local)]
    [TestCase("2026-10-21T00:00:00+02:00", "2026-11-04T00:00:00+01:00", DateTimeKind.Utc)]
    [TestCase("2026-10-21T23:30:00+02:00", "2026-11-04T23:30:00+01:00", DateTimeKind.Utc)]
    public async Task GenerateInvoiceAsync_DatesWithOffset_AreStoredAndPrintedAsPragueCalendarDates(
        string issue, string due, DateTimeKind kind)
    {
        _application.Camp.Organizer!.IsVatPayer = true;
        DateTime ToKind(string value)
        {
            var instant = DateTimeOffset.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
            return kind == DateTimeKind.Local ? instant.LocalDateTime : instant.UtcDateTime;
        }

        await _service.GenerateInvoiceAsync(_applicationId, issueDate: ToKind(issue), dueDate: ToKind(due));

        var issueDay = new DateTime(2026, 10, 21, 0, 0, 0, DateTimeKind.Utc);
        var dueDay = new DateTime(2026, 11, 4, 0, 0, 0, DateTimeKind.Utc);
        Assert.That(_saved!.IssuedAt, Is.EqualTo(issueDay));
        Assert.That(_saved.IssuedAt!.Value.Kind, Is.EqualTo(DateTimeKind.Utc));
        Assert.That(_saved.DueDate, Is.EqualTo(dueDay));
        Assert.That(_saved.DueDate.Kind, Is.EqualTo(DateTimeKind.Utc));
        Assert.That(_pdf!.IssuedAt, Is.EqualTo(issueDay));
        Assert.That(_pdf.TaxableSupplyDate, Is.EqualTo(issueDay));
        Assert.That(_pdf.DueDate, Is.EqualTo(dueDay));
    }

    // --- Rejections ---

    [TestCase("ApplicationNotFound", 404, "Přihláška nenalezena.")]
    [TestCase("NewApplication", 400, "Faktury lze generovat pouze pro schválené přihlášky.")]
    [TestCase("PendingCompletionApplication", 400, "Faktury lze generovat pouze pro schválené přihlášky.")]
    [TestCase("CancelledApplication", 400, "Faktury lze generovat pouze pro schválené přihlášky.")]
    [TestCase("NoBillingInfo", 422, "MISSING_BILLING_DETAILS: Fakturační údaje pořadatele nejsou nakonfigurovány. Vyplňte je v profilu organizátora.")]
    [TestCase("NoIco", 422, "MISSING_BILLING_DETAILS: Ve fakturačních údajích pořadatele chybí IČO. Doplňte ho v profilu organizátora.")]
    [TestCase("BlankIco", 422, "MISSING_BILLING_DETAILS: Ve fakturačních údajích pořadatele chybí IČO. Doplňte ho v profilu organizátora.")]
    // Regression (domain#22, payments#15): a VAT payer without DIČ got an invoice with 21 % VAT but without DIČ and
    // DUZP, i.e. not a valid tax document.
    [TestCase("VatPayerWithoutDic", 422, "MISSING_BILLING_DETAILS: Pořadatel je plátce DPH, ale ve fakturačních údajích chybí DIČ. Doplňte ho v profilu organizátora.")]
    [TestCase("VatPayerWithBlankDic", 422, "MISSING_BILLING_DETAILS: Pořadatel je plátce DPH, ale ve fakturačních údajích chybí DIČ. Doplňte ho v profilu organizátora.")]
    [TestCase("NoGuardianAndNoChild", 400, "V přihlášce chybí jméno zákonného zástupce i dítěte, fakturu není na koho vystavit.")]
    public async Task GenerateInvoiceAsync_Rejected_ReturnsExactErrorAndGeneratesNothing(string scenario, int expectedStatus, string expectedError)
    {
        switch (scenario)
        {
            case "ApplicationNotFound":
                _mockApplicationRepo.Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
                    .ReturnsAsync((CampApplication?)null);
                break;
            case "NewApplication": _application.Status = ApplicationStatus.New; break;
            case "PendingCompletionApplication": _application.Status = ApplicationStatus.PendingCompletion; break;
            case "CancelledApplication": _application.Status = ApplicationStatus.Cancelled; break;
            case "NoBillingInfo":
                _mockBillingRepo.Setup(r => r.GetByOrganizerIdAsync(_organizerId, It.IsAny<CancellationToken>()))
                    .ReturnsAsync((OrganizerBillingInfo?)null);
                break;
            case "NoIco": _billingInfo.ICO = null; break;
            case "BlankIco": _billingInfo.ICO = "   "; break;
            case "VatPayerWithoutDic":
                _application.Camp.Organizer!.IsVatPayer = true;
                _billingInfo.DIC = null;
                break;
            case "VatPayerWithBlankDic":
                _application.Camp.Organizer!.IsVatPayer = true;
                _billingInfo.DIC = "  ";
                break;
            case "NoGuardianAndNoChild":
                _mockGuardianRepo.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
                    .ReturnsAsync((PrimaryGuardian?)null);
                break;
        }

        var (response, error, statusCode) = await _service.GenerateInvoiceAsync(_applicationId);

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(expectedError));
        Assert.That(statusCode, Is.EqualTo(expectedStatus));
        VerifyNothingGenerated();
    }

    // A storage failure is propagated (its own message, or a fallback) and no invoice row is created.
    [TestCase("Úložiště je dočasně nedostupné.", 503, "Úložiště je dočasně nedostupné.")]
    [TestCase(null, 500, "Nepodařilo se uložit PDF faktury.")]
    public async Task GenerateInvoiceAsync_FileStorageFails_ReturnsTheErrorAndSavesNoInvoice(string? storageError, int storageStatus, string expectedError)
    {
        _mockFileStorage
            .Setup(f => f.UploadInvoiceAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<long>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(((string?)null, storageError, storageStatus));

        var (response, error, statusCode) = await _service.GenerateInvoiceAsync(_applicationId);

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(expectedError));
        Assert.That(statusCode, Is.EqualTo(storageStatus));
        _mockInvoiceRepo.Verify(r => r.AddAsync(It.IsAny<Invoice>(), It.IsAny<CancellationToken>()), Times.Never);
        _mockInvoiceRepo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // Regression (domain#20): when saving the invoice failed, the uploaded PDF stayed in storage as an orphan.
    [Test]
    public async Task GenerateInvoiceAsync_SaveFails_DeletesUploadedPdfAndRethrows()
    {
        _mockInvoiceRepo
            .Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("db down"));

        await Assert.ThrowsAsync<InvalidOperationException>(async () => await _service.GenerateInvoiceAsync(_applicationId));

        _mockFileStorage.Verify(f => f.DeleteFileAsync("invoices/test/invoice.pdf", It.IsAny<CancellationToken>()), Times.Once);
        _mockInvoiceRepo.Verify(r => r.Detach(_saved!), Times.Once);
    }

    // --- DUZP and VAT ---
    // DUZP and the VAT breakdown follow Organizer.IsVatPayer (domain#22, payments#15); a filled DIČ alone (e.g. an
    // "identified person" that is not a VAT payer) does not make the invoice a tax document.

    [Test]
    public async Task GenerateInvoiceAsync_VatPayer_PrintsDuzpAndVatBreakdownOfTheUnchangedAmount()
    {
        _application.Camp.Organizer!.IsVatPayer = true;
        var issueDate = new DateTime(2026, 6, 15, 0, 0, 0, DateTimeKind.Utc);

        var (response, _, statusCode) = await _service.GenerateInvoiceAsync(_applicationId, issueDate: issueDate);

        Assert.That(statusCode, Is.EqualTo(201));
        Assert.Multiple(() =>
        {
            Assert.That(response!.Amount, Is.EqualTo(5000m), "the price already includes VAT");
            Assert.That(_pdf!.IsVatPayer, Is.True);
            Assert.That(_pdf.TaxableSupplyDate, Is.EqualTo(issueDate));
            Assert.That(_pdf.VatRate, Is.EqualTo(21m));
            Assert.That(_pdf.BaseAmount, Is.EqualTo(4132.23m));
            Assert.That(_pdf.VatAmount, Is.EqualTo(867.77m));
        });
    }

    [Test]
    public async Task GenerateInvoiceAsync_VatPayerDefaultIssueDate_DuzpIsPragueToday()
    {
        _application.Camp.Organizer!.IsVatPayer = true;

        await _service.GenerateInvoiceAsync(_applicationId);

        Assert.That(_pdf!.TaxableSupplyDate, Is.EqualTo(PragueToday));
    }

    // 1000 / 1.21 = 826.446... → 826.45; the VAT is the rest, so base + VAT is exactly the price.
    [Test]
    public async Task GenerateInvoiceAsync_VatPayer_BaseAmountIsRoundedTo2DecimalsAndVatIsTheRest()
    {
        _application.Camp.Organizer!.IsVatPayer = true;
        _application.Camp.Price = 1000m;

        await _service.GenerateInvoiceAsync(_applicationId);

        Assert.That(_pdf!.BaseAmount, Is.EqualTo(826.45m));
        Assert.That(_pdf.VatAmount, Is.EqualTo(173.55m));
    }

    // Regression (domain#22, payments#15): a non-VAT payer with a DIČ got "Datum zdanitelného plnění" on the invoice.
    [Test]
    public async Task GenerateInvoiceAsync_NonVatPayerWithDic_HasNoVatBreakdownNorDuzp()
    {
        var (_, _, statusCode) = await _service.GenerateInvoiceAsync(_applicationId);

        Assert.That(statusCode, Is.EqualTo(201));
        Assert.Multiple(() =>
        {
            Assert.That(_pdf!.IsVatPayer, Is.False);
            Assert.That(_pdf.VatRate, Is.EqualTo(0m));
            Assert.That(_pdf.BaseAmount, Is.EqualTo(0m));
            Assert.That(_pdf.VatAmount, Is.EqualTo(0m));
            Assert.That(_pdf.SupplierDIC, Is.EqualTo("CZ12345678"), "non-payers may have a DIČ");
            Assert.That(_pdf.TaxableSupplyDate, Is.Null);
        });
    }

    // D-054: the number series is the organizer's (template, counter), so a camp loaded without its organizer cannot get a
    // number; it fails loudly before anything is reserved or printed instead of numbering by a guessed template. (It used
    // to be treated as a non-VAT payer's invoice.)
    [Test]
    public async Task GenerateInvoiceAsync_OrganizerNotLoaded_ThrowsBeforeAnythingIsGenerated()
    {
        _application.Camp.Organizer = null!;

        await Assert.ThrowsAsync<InvalidOperationException>(async () => await _service.GenerateInvoiceAsync(_applicationId));
        VerifyNothingGenerated();
    }
}
