using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;
using Microsoft.Extensions.Logging;

namespace Tabormat.Application.Services;

public class InvoiceIssuingService : IInvoiceIssuingService
{
    private readonly IApplicationRepository _applicationRepository;
    private readonly IInvoiceRepository _invoiceRepository;
    private readonly IFileStorageService _fileStorageService;
    private readonly IInvoiceGeneratorService _invoiceGeneratorService;
    private readonly IInvoiceNumberAllocator _invoiceNumberAllocator;
    private readonly IOrganizerBillingRepository _billingRepository;
    private readonly ICampRepository _campRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ILogger<InvoiceIssuingService> _logger;
    private readonly TimeProvider _timeProvider;

    private const long MaxInvoiceFileSizeBytes = 10L * 1024 * 1024; // 10 MB
    private const string ReplacedCancelReason = "Nahrazena novou fakturou";
    private const string PaidInvoiceCannotBeReplaced =
        "Uhrazenou fakturu nelze nahradit. Pokud ji potřebujete opravit, nejprve vraťte platbu.";
    private const string PartiallyPaidInvoiceCannotBeReplaced =
        "Fakturu, ke které je zaznamenaná platba, nelze nahradit. Pokud ji potřebujete opravit, nejprve vraťte platby.";

    // D-053: an invoice with any payment (also a partial one) stays; the organizer refunds the payments first.
    private static string InvoiceWithPaymentCannotBeReplaced(Invoice invoice) =>
        invoice.Status == InvoiceStatus.Paid ? PaidInvoiceCannotBeReplaced : PartiallyPaidInvoiceCannotBeReplaced;

    private static string VariableSymbolInUse(string variableSymbol, string invoiceNumber) =>
        $"Variabilní symbol {variableSymbol} už používá faktura {invoiceNumber}. Zadejte jiný, aby šlo platby od rodičů rozlišit.";

    public InvoiceIssuingService(
        IApplicationRepository applicationRepository,
        IInvoiceRepository invoiceRepository,
        IFileStorageService fileStorageService,
        IInvoiceGeneratorService invoiceGeneratorService,
        IInvoiceNumberAllocator invoiceNumberAllocator,
        IOrganizerBillingRepository billingRepository,
        ICampRepository campRepository,
        IUnitOfWork unitOfWork,
        ILogger<InvoiceIssuingService> logger,
        TimeProvider timeProvider)
    {
        _applicationRepository = applicationRepository;
        _invoiceRepository = invoiceRepository;
        _fileStorageService = fileStorageService;
        _invoiceGeneratorService = invoiceGeneratorService;
        _invoiceNumberAllocator = invoiceNumberAllocator;
        _billingRepository = billingRepository;
        _campRepository = campRepository;
        _unitOfWork = unitOfWork;
        _logger = logger;
        _timeProvider = timeProvider;
    }

    private static void MarkReplaced(Invoice invoice, DateTime now)
    {
        invoice.Status = InvoiceStatus.Cancelled;
        invoice.CancelledAt = now;
        invoice.CancelReason = ReplacedCancelReason;
        invoice.UpdatedAt = now;
    }

    private sealed record ReplacedInvoiceState(InvoiceStatus Status, DateTime? CancelledAt, string? CancelReason, DateTime UpdatedAt)
    {
        public static ReplacedInvoiceState Capture(Invoice invoice) =>
            new(invoice.Status, invoice.CancelledAt, invoice.CancelReason, invoice.UpdatedAt);

        public void Restore(Invoice invoice)
        {
            invoice.Status = Status;
            invoice.CancelledAt = CancelledAt;
            invoice.CancelReason = CancelReason;
            invoice.UpdatedAt = UpdatedAt;
        }
    }

    public Task<(UploadExternalInvoiceResponse? Response, string? Error, int StatusCode)> UploadExternalInvoiceAsync(
        Guid applicationId,
        Guid organizerUserId,
        string fileName,
        Stream fileStream,
        long fileSizeBytes,
        decimal amount,
        DateTime dueDate,
        string? variableSymbol,
        bool isAdmin,
        bool replace = false,
        CancellationToken cancellationToken = default) =>
        _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            await _applicationRepository.LockForInvoiceChangesAsync([applicationId], cancellationToken: ct);
            return await UploadExternalInvoiceCoreAsync(applicationId, organizerUserId, fileName, fileStream, fileSizeBytes,
                amount, dueDate, variableSymbol, isAdmin, replace, ct);
        }, cancellationToken);

    private async Task<(UploadExternalInvoiceResponse? Response, string? Error, int StatusCode)> UploadExternalInvoiceCoreAsync(
        Guid applicationId, Guid organizerUserId, string fileName, Stream fileStream, long fileSizeBytes,
        decimal amount, DateTime dueDate, string? variableSymbol, bool isAdmin, bool replace, CancellationToken cancellationToken)
    {
        // Validate amount
        if (amount <= 0)
        {
            return (null, "Částka musí být větší než nula.", 400);
        }

        // Validate file is PDF
        var extension = Path.GetExtension(fileName)?.ToLowerInvariant();
        if (extension != ".pdf")
        {
            return (null, "Pro faktury jsou povoleny pouze soubory PDF.", 400);
        }

        // Validate file size (max 10 MB)
        if (fileSizeBytes > MaxInvoiceFileSizeBytes)
        {
            return (null, "Soubor překračuje maximální povolenou velikost 10 MB.", 400);
        }

        // The parent downloads this as application/pdf, so the content has to be a PDF (magic bytes), not just the name.
        // Checked before anything is stored or an invoice being replaced is cancelled.
        if (!await DocumentFileTypes.HasMatchingSignatureAsync(fileStream, extension, cancellationToken))
        {
            return (null, "Soubor není platné PDF: obsah neodpovídá příponě 'pdf'.", 400);
        }

        // The due date is a Prague calendar date whatever offset the client sent (an old frontend sent its local midnight).
        dueDate = PragueTime.ToStoredCalendarDate(dueDate);

        // A variable symbol is optional, but when given it must be usable in a Czech bank transfer.
        variableSymbol = string.IsNullOrWhiteSpace(variableSymbol) ? null : variableSymbol.Trim();
        if (variableSymbol is not null && !VariableSymbol.IsValid(variableSymbol))
        {
            return (null, "Variabilní symbol smí obsahovat jen číslice (nejvýše 10).", 400);
        }

        // Load application with camp and organizer
        var application = await _applicationRepository.GetByIdWithCampAndOrganizerAsync(applicationId, cancellationToken);
        if (application is null)
        {
            return (null, "Přihláška nenalezena.", 404);
        }

        // Authorization: check organizer ownership or admin bypass
        // Neodeslaný draft pořadateli neexistuje (jen admin)
        var access = ResourceAccess.ForApplicationAsOrganizer(application, new Caller(organizerUserId, isAdmin), AccessIntent.Write, "Nemáte oprávnění nahrávat faktury pro tuto přihlášku.");
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        if (FreeEventInvoices.AreRefused(application.Camp))
        {
            return (null, FreeEventInvoices.Error, 400);
        }

        // Validate application status is Approved
        if (application.Status != ApplicationStatus.Approved ||
            await _applicationRepository.GetCurrentStatusAsync(applicationId, cancellationToken) != ApplicationStatus.Approved)
        {
            return (null, "Faktury lze nahrávat pouze pro schválené přihlášky.", 400);
        }

        // Check for existing active invoice
        var existingInvoice = await _invoiceRepository.GetActiveByApplicationIdAsync(applicationId, cancellationToken);
        if (existingInvoice is not null)
        {
            if (!replace)
            {
                return (null, "Pro tuto přihlášku již faktura existuje.", 409);
            }

            if (InvoicePaymentState.HasPayment(existingInvoice))
            {
                return (null, InvoiceWithPaymentCannotBeReplaced(existingInvoice), 409);
            }
        }

        // Parents pay to the organizer's account, so the VS must tell its invoices apart. Generated symbols never repeat
        // (VariableSymbol.ForInvoice); an uploaded one must not repeat an active invoice of the organizer. The invoice
        // being replaced is still active here and may keep its VS.
        if (variableSymbol is not null)
        {
            var conflictingInvoiceNumber = await _invoiceRepository.FindActiveInvoiceNumberByVariableSymbolAsync(
                application.Camp.OrganizerId, variableSymbol, existingInvoice?.Id, cancellationToken);
            if (conflictingInvoiceNumber is not null)
            {
                return (null, VariableSymbolInUse(variableSymbol, conflictingInvoiceNumber), 409);
            }
        }

        // The organizer's account of "Jak zaplatit" is the one the invoice was issued with (B-302). An upload needs no billing
        // details, so an organizer without them leaves the copy empty. Read before the file is stored, so a failure leaves no orphan.
        var billingInfo = await _billingRepository.GetByOrganizerIdAsync(application.Camp.OrganizerId, cancellationToken);

        // Upload file via storage service
        var (storagePath, storageError, storageStatusCode) = await _fileStorageService.UploadInvoiceAsync(
            applicationId, fileName, fileStream, fileSizeBytes, cancellationToken);

        if (storagePath is null)
        {
            return (null, storageError, storageStatusCode);
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        // Same shape as a generated invoice: the Prague calendar date at 00:00 labelled UTC (an instant late in the
        // evening would otherwise show the previous UTC day). Upload sets no TaxableSupplyDate.
        var issuedAt = PragueTime.ToStoredCalendarDate(now);

        // Create Invoice entity (its internal number is reserved below)
        var invoice = new Invoice
        {
            Id = Guid.NewGuid(),
            ApplicationId = applicationId,
            OrganizerId = application.Camp.OrganizerId,
            Amount = amount,
            Currency = "CZK",
            DueDate = dueDate,
            VariableSymbol = variableSymbol,
            Status = InvoiceStatus.Issued,
            IsGenerated = false,
            FilePath = storagePath,
            IssuedAt = issuedAt,
            CreatedAt = now,
            UpdatedAt = now
        };

        if (billingInfo is not null)
        {
            BillingSnapshot.CopyToInvoice(invoice, billingInfo, application.Camp.Organizer?.IsVatPayer == true);
        }

        // The replaced invoice is cancelled in the same SaveChanges that inserts the new one, so a failed upload
        // or save never leaves the application without a valid invoice.
        if (existingInvoice is not null)
        {
            MarkReplaced(existingInvoice, now);
        }

        for (var attempt = 1; ; attempt++)
        {
            var (invoiceNumber, numberError, numberStatusCode) =
                await _invoiceNumberAllocator.AllocateUploadedAsync(application.Camp, issuedAt, cancellationToken);
            if (invoiceNumber is null)
            {
                await _fileStorageService.DeleteFileAsync(storagePath, CancellationToken.None);
                return (null, numberError, numberStatusCode);
            }

            invoice.InvoiceNumber = invoiceNumber;
            try
            {
                await _invoiceRepository.AddAsync(invoice, cancellationToken);
                await _invoiceRepository.SaveChangesAsync(cancellationToken);
                break;
            }
            catch (Exception ex)
            {
                _invoiceRepository.Detach(invoice);
                // Another series of the organizer took the number at the same moment (unique index, D-054): the
                // uploaded PDF carries its own number, so only the internal one is taken again.
                if (ex is InvoiceNumberTakenException && attempt < InvoiceGeneratorService.MaxNumberAttempts)
                {
                    continue;
                }

                // Do not leave an orphaned PDF in storage when the invoice row could not be saved.
                await _fileStorageService.DeleteFileAsync(storagePath, CancellationToken.None);
                if (ex is InvoiceNumberTakenException)
                {
                    return (null, InvoiceGeneratorService.NumberTakenError, 409);
                }

                throw;
            }
        }

        var response = new UploadExternalInvoiceResponse
        {
            InvoiceId = invoice.Id,
            ApplicationId = invoice.ApplicationId,
            InvoiceNumber = invoice.InvoiceNumber,
            Amount = invoice.Amount,
            Currency = invoice.Currency,
            DueDate = invoice.DueDate,
            VariableSymbol = invoice.VariableSymbol,
            Status = invoice.Status,
            SentAt = invoice.SentAt,
            CreatedAt = invoice.CreatedAt
        };

        return (response, null, 201);
    }

    public Task<(GenerateInvoiceResponse? Response, string? Error, int StatusCode)> GenerateInvoiceForApplicationAsync(
        Guid applicationId,
        Guid organizerUserId,
        bool isAdmin,
        DateTime? issueDate = null,
        DateTime? dueDate = null,
        bool replace = false,
        CancellationToken cancellationToken = default) =>
        _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            await _applicationRepository.LockForInvoiceChangesAsync([applicationId], cancellationToken: ct);
            return await GenerateInvoiceForApplicationCoreAsync(applicationId, organizerUserId, isAdmin, issueDate, dueDate, replace, ct);
        }, cancellationToken);

    private async Task<(GenerateInvoiceResponse? Response, string? Error, int StatusCode)> GenerateInvoiceForApplicationCoreAsync(
        Guid applicationId, Guid organizerUserId, bool isAdmin, DateTime? issueDate, DateTime? dueDate, bool replace, CancellationToken cancellationToken)
    {
        // Load application with camp and organizer
        var application = await _applicationRepository.GetByIdWithCampAndOrganizerAsync(applicationId, cancellationToken);
        if (application is null)
        {
            return (null, "Přihláška nenalezena.", 404);
        }

        // Authorization: check organizer ownership or admin bypass
        // Neodeslaný draft pořadateli neexistuje, hromadné generování ho tím přeskočí (jen admin)
        var access = ResourceAccess.ForApplicationAsOrganizer(application, new Caller(organizerUserId, isAdmin), AccessIntent.Write, "Nemáte oprávnění generovat faktury pro tuto přihlášku.");
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        if (FreeEventInvoices.AreRefused(application.Camp))
        {
            return (null, FreeEventInvoices.Error, 400);
        }

        // Validate application status is Approved
        if (application.Status != ApplicationStatus.Approved ||
            await _applicationRepository.GetCurrentStatusAsync(applicationId, cancellationToken) != ApplicationStatus.Approved)
        {
            return (null, "Faktury lze generovat pouze pro schválené přihlášky.", 400);
        }

        // Validate organizer billing info
        var billingInfo = await _billingRepository.GetByOrganizerIdAsync(application.Camp.OrganizerId, cancellationToken);
        if (billingInfo is null)
        {
            return (null, "MISSING_BILLING_DETAILS: Fakturační údaje pořadatele nejsou nakonfigurovány. Vyplňte je v profilu organizátora.", 422);
        }

        if (string.IsNullOrWhiteSpace(billingInfo.ICO))
        {
            return (null, "MISSING_BILLING_DETAILS: Ve fakturačních údajích pořadatele chybí IČO. Doplňte ho v profilu organizátora.", 422);
        }

        // Check for existing active invoice
        var existingInvoice = await _invoiceRepository.GetActiveByApplicationIdAsync(applicationId, cancellationToken);
        ReplacedInvoiceState? replacedState = null;
        if (existingInvoice is not null)
        {
            if (!replace)
            {
                return (null, "Pro tuto přihlášku již faktura existuje.", 409);
            }

            if (InvoicePaymentState.HasPayment(existingInvoice))
            {
                return (null, InvoiceWithPaymentCannotBeReplaced(existingInvoice), 409);
            }

            // Cancel the replaced invoice only in memory: the generator shares this scoped DbContext, so its single
            // SaveChanges commits the cancellation together with the new invoice. Do not call SaveChanges here,
            // otherwise a failed generation would leave the application without a valid invoice.
            replacedState = ReplacedInvoiceState.Capture(existingInvoice);
            MarkReplaced(existingInvoice, _timeProvider.GetUtcNow().UtcDateTime);
        }

        // Generate invoice via IInvoiceGeneratorService
        var (generateResponse, generateError, generateStatusCode) =
            await _invoiceGeneratorService.GenerateInvoiceAsync(applicationId, issueDate, dueDate, cancellationToken);

        if (generateResponse is null)
        {
            // Nothing was saved; undo the pending cancellation so no later SaveChanges in this scope persists it.
            replacedState?.Restore(existingInvoice!);
            return (null, generateError, generateStatusCode);
        }

        return (generateResponse, null, 201);
    }

    public async Task<(BulkGenerateInvoiceResponse? Response, string? Error, int StatusCode)> GenerateBulkInvoicesAsync(
        Guid campId,
        Guid organizerUserId,
        bool isAdmin,
        BulkGenerateInvoiceRequest request,
        CancellationToken cancellationToken = default)
    {
        // Validate camp exists and check ownership
        var camp = await _campRepository.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null)
        {
            return (null, "Akce nenalezena.", 404);
        }

        var access = ResourceAccess.ForCamp(camp, new Caller(organizerUserId, isAdmin), AccessIntent.Write, $"Nemáte oprávnění generovat faktury pro {EventTypeLabelService.GetDemonstrativeName(camp.EventType, CzechCase.Accusative)}.");
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        // The whole batch is refused for a free event, not item by item (D-052).
        if (FreeEventInvoices.AreRefused(camp))
        {
            return (null, FreeEventInvoices.Error, 400);
        }

        // A template with {AKCE} and a camp without an event code would refuse every item the same way (D-054): one
        // answer for the batch instead of one failure per application.
        if (InvoiceSeries.ForGenerated(camp, PragueTime.ToPragueDate(_timeProvider.GetUtcNow().UtcDateTime).Year).MissesEventCode)
        {
            return (null, InvoiceNumberTemplate.EventCodeMissingError, 400);
        }

        var results = new List<BulkGenerateInvoiceItemResult>();

        foreach (var applicationId in request.ApplicationIds)
        {
            GenerateInvoiceResponse? response;
            string? error;
            try
            {
                (response, error, _) = await GenerateInvoiceForApplicationAsync(
                    applicationId, organizerUserId, isAdmin,
                    request.IssueDate, request.DueDate,
                    replace: false, cancellationToken: cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // One failing application must not abort the batch: invoices generated so far are already saved.
                _logger.LogError(ex, "Bulk invoice generation failed for application {ApplicationId}.", applicationId);
                response = null;
                error = "Fakturu se nepodařilo vygenerovat. Zkuste to prosím znovu.";
            }

            if (response is not null)
            {
                results.Add(new BulkGenerateInvoiceItemResult
                {
                    ApplicationId = applicationId,
                    Success = true,
                    InvoiceId = response.InvoiceId,
                    InvoiceNumber = response.InvoiceNumber
                });
            }
            else
            {
                results.Add(new BulkGenerateInvoiceItemResult
                {
                    ApplicationId = applicationId,
                    Success = false,
                    Error = error
                });
            }
        }

        var bulkResponse = new BulkGenerateInvoiceResponse
        {
            TotalRequested = request.ApplicationIds.Count,
            SuccessCount = results.Count(r => r.Success),
            FailureCount = results.Count(r => !r.Success),
            Results = results
        };

        return (bulkResponse, null, 200);
    }
}
