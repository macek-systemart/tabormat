using Tabormat.Shared.DTOs;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Application.Services;

public class InvoiceGeneratorService : IInvoiceGeneratorService
{
    private readonly IApplicationRepository _applicationRepository;
    private readonly IInvoiceRepository _invoiceRepository;
    private readonly IInvoiceNumberAllocator _invoiceNumberAllocator;
    private readonly IOrganizerBillingRepository _billingRepository;
    private readonly IPrimaryGuardianRepository _primaryGuardianRepository;
    private readonly IChildInfoRepository _childInfoRepository;
    private readonly IPdfGeneratorService _pdfGeneratorService;
    private readonly IFileStorageService _fileStorageService;
    private readonly TimeProvider _timeProvider;

    private const int DueDateDays = 14;

    /// <summary>Numbers tried when a concurrent insert of another series takes the reserved one first (D-054).</summary>
    public const int MaxNumberAttempts = 3;

    public const string NumberTakenError = "Číslo faktury mezitím získala jiná faktura. Zkuste to prosím znovu.";

    public InvoiceGeneratorService(
        IApplicationRepository applicationRepository,
        IInvoiceRepository invoiceRepository,
        IInvoiceNumberAllocator invoiceNumberAllocator,
        IOrganizerBillingRepository billingRepository,
        IPrimaryGuardianRepository primaryGuardianRepository,
        IChildInfoRepository childInfoRepository,
        IPdfGeneratorService pdfGeneratorService,
        IFileStorageService fileStorageService,
        TimeProvider timeProvider)
    {
        _applicationRepository = applicationRepository;
        _invoiceRepository = invoiceRepository;
        _invoiceNumberAllocator = invoiceNumberAllocator;
        _billingRepository = billingRepository;
        _primaryGuardianRepository = primaryGuardianRepository;
        _childInfoRepository = childInfoRepository;
        _pdfGeneratorService = pdfGeneratorService;
        _fileStorageService = fileStorageService;
        _timeProvider = timeProvider;
    }

    public async Task<(GenerateInvoiceResponse? Response, string? Error, int StatusCode)> GenerateInvoiceAsync(
        Guid applicationId,
        DateTime? issueDate = null,
        DateTime? dueDate = null,
        CancellationToken cancellationToken = default)
    {
        // Load application with camp and organizer
        var application = await _applicationRepository.GetByIdWithCampAndOrganizerAsync(applicationId, cancellationToken);
        if (application is null)
        {
            return (null, "Přihláška nenalezena.", 404);
        }

        // Validate application is approved
        if (application.Status != ApplicationStatus.Approved)
        {
            return (null, "Faktury lze generovat pouze pro schválené přihlášky.", 400);
        }

        // Load organizer billing info
        var billingInfo = await _billingRepository.GetByOrganizerIdAsync(application.Camp.OrganizerId, cancellationToken);
        if (billingInfo is null)
        {
            return (null, "MISSING_BILLING_DETAILS: Fakturační údaje pořadatele nejsou nakonfigurovány. Vyplňte je v profilu organizátora.", 422);
        }

        // Validate ICO is present
        if (string.IsNullOrWhiteSpace(billingInfo.ICO))
        {
            return (null, "MISSING_BILLING_DETAILS: Ve fakturačních údajích pořadatele chybí IČO. Doplňte ho v profilu organizátora.", 422);
        }

        // A VAT payer's invoice is a tax document: it needs the supplier's DIČ (§ 29 ZDPH).
        var isVatPayer = application.Camp.Organizer?.IsVatPayer == true;
        if (isVatPayer && string.IsNullOrWhiteSpace(billingInfo.DIC))
        {
            return (null, "MISSING_BILLING_DETAILS: Pořadatel je plátce DPH, ale ve fakturačních údajích chybí DIČ. Doplňte ho v profilu organizátora.", 422);
        }

        // Who pays: the first guardian; without his name (the event may not ask for it) the child, with the e-mail of the account.
        var guardian = await _primaryGuardianRepository.GetByApplicationIdAsync(applicationId, cancellationToken);
        var child = ApplicationContact.NameOf(guardian) is null ? await _childInfoRepository.GetByApplicationIdAsync(applicationId, cancellationToken) : null;
        var recipientName = ApplicationContact.NameOf(guardian) ?? ApplicationContact.FullName(child?.FirstName, child?.LastName);
        if (recipientName is null)
        {
            return (null, "V přihlášce chybí jméno zákonného zástupce i dítěte, fakturu není na koho vystavit.", 400);
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        // Issue and due dates are Prague calendar dates whatever offset the client sent (the default is today in Prague);
        // they are stored and printed as such, and DUZP equals the issue date.
        var effectiveIssueDate = PragueTime.ToStoredCalendarDate(issueDate ?? now);
        var effectiveDueDate = dueDate is { } requestedDueDate
            ? PragueTime.ToStoredCalendarDate(requestedDueDate)
            : effectiveIssueDate.AddDays(DueDateDays);

        var amount = application.Camp.Price;
        var currency = application.Camp.Currency;

        // VAT breakdown: Amount is price with VAT, base = Amount / 1.21
        const decimal vatRate = 21m;
        var baseAmount = isVatPayer ? Math.Round(amount / 1.21m, 2) : 0m;
        var vatAmount = isVatPayer ? amount - baseAmount : 0m;

        for (var attempt = 1; ; attempt++)
        {
            // Number and VS come from the organizer's (or the camp's) series with atomic counters (D-054): concurrent
            // generation never gets the same number. Reserved before the PDF, which prints both.
            var (allocation, allocationError, allocationStatusCode) = await _invoiceNumberAllocator.AllocateGeneratedAsync(
                application.Camp, effectiveIssueDate, cancellationToken);
            if (allocation is null)
            {
                return (null, allocationError, allocationStatusCode);
            }

            var invoiceNumber = allocation.InvoiceNumber;
            var pdfData = new InvoicePdfData
            {
                InvoiceNumber = invoiceNumber,
                IssuedAt = effectiveIssueDate,
                DueDate = effectiveDueDate,
                VariableSymbol = allocation.VariableSymbol,
                SupplierName = billingInfo.BillingName,
                SupplierICO = billingInfo.ICO,
                SupplierDIC = billingInfo.DIC,
                SupplierStreet = billingInfo.Street,
                SupplierCity = billingInfo.City,
                SupplierPostalCode = billingInfo.PostalCode,
                SupplierCountry = billingInfo.Country,
                SupplierBankAccount = billingInfo.BankAccount,
                BankAccountIBAN = billingInfo.BankAccountIBAN,
                // DUZP and the VAT breakdown follow the same flag: only a VAT payer issues a tax document.
                TaxableSupplyDate = isVatPayer ? effectiveIssueDate : null,
                RecipientName = recipientName,
                RecipientEmail = ApplicationContact.EmailOf(guardian, application) ?? string.Empty,
                RecipientAddress = guardian?.Address,
                ItemDescription = $"Účastnický poplatek - {application.Camp.Name}",
                Amount = amount,
                Currency = currency,
                IsVatPayer = isVatPayer,
                VatRate = isVatPayer ? vatRate : 0m,
                BaseAmount = baseAmount,
                VatAmount = vatAmount
            };

            var pdfBytes = _pdfGeneratorService.GenerateInvoicePdf(pdfData);

            // Store PDF via file storage service
            using var pdfStream = new MemoryStream(pdfBytes);
            var fileName = $"{invoiceNumber}.pdf";
            var (filePath, storageError, storageStatusCode) = await _fileStorageService.UploadInvoiceAsync(
                applicationId, fileName, pdfStream, pdfBytes.Length, cancellationToken);

            if (filePath is null)
            {
                return (null, storageError ?? "Nepodařilo se uložit PDF faktury.", storageStatusCode);
            }

            var invoice = new Invoice
            {
                Id = Guid.NewGuid(),
                ApplicationId = applicationId,
                OrganizerId = application.Camp.OrganizerId,
                InvoiceNumber = invoiceNumber,
                Amount = amount,
                Currency = currency,
                DueDate = effectiveDueDate,
                VariableSymbol = allocation.VariableSymbol,
                Status = InvoiceStatus.Issued,
                IsGenerated = true,
                FilePath = filePath,
                IssuedAt = effectiveIssueDate,
                CreatedAt = now,
                UpdatedAt = now
            };
            // The supplier as the PDF just printed it (B-302): the same billingInfo and VAT flag, saved with the invoice row.
            BillingSnapshot.CopyToInvoice(invoice, billingInfo, isVatPayer);

            try
            {
                await _invoiceRepository.AddAsync(invoice, cancellationToken);
                await _invoiceRepository.SaveChangesAsync(cancellationToken);
            }
            catch (Exception ex)
            {
                // Do not leave an orphaned PDF in storage nor a pending row that a later save (next item of a bulk
                // generation) would insert without its file.
                _invoiceRepository.Detach(invoice);
                await _fileStorageService.DeleteFileAsync(filePath, CancellationToken.None);
                if (ex is not InvoiceNumberTakenException)
                {
                    throw;
                }

                // Another series of the organizer rendered the same number at the same moment (the unique index refused
                // it): take the next number and print the invoice again; never a duplicate, never a 500.
                if (attempt < MaxNumberAttempts)
                {
                    continue;
                }

                return (null, NumberTakenError, 409);
            }

            var response = new GenerateInvoiceResponse
            {
                InvoiceId = invoice.Id,
                ApplicationId = invoice.ApplicationId,
                InvoiceNumber = invoice.InvoiceNumber,
                Amount = invoice.Amount,
                Currency = invoice.Currency,
                DueDate = invoice.DueDate,
                VariableSymbol = invoice.VariableSymbol,
                Status = invoice.Status,
                IssuedAt = invoice.IssuedAt,
                CreatedAt = invoice.CreatedAt
            };

            return (response, null, 201);
        }
    }
}
