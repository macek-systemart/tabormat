using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Services;

public class InvoiceQueryService : IInvoiceQueryService
{
    /// <summary>A status filter that is not the name of a status (the repository would ignore it and answer every invoice, which a caller takes for the answer to its filter).</summary>
    public static readonly string InvalidStatusFilter = $"Neplatná hodnota filtru stavu. Povolené hodnoty: {string.Join(", ", Enum.GetNames<InvoiceStatus>())}.";

    private readonly IInvoiceRepository _invoiceRepository;
    private readonly IFileStorageService _fileStorageService;
    private readonly ICampRepository _campRepository;
    private readonly IChildInfoRepository _childInfoRepository;
    private readonly ISpdQrCodeService _spdQrCodeService;
    private readonly IPaymentRepository _paymentRepository;

    public InvoiceQueryService(
        IInvoiceRepository invoiceRepository,
        IFileStorageService fileStorageService,
        ICampRepository campRepository,
        IChildInfoRepository childInfoRepository,
        ISpdQrCodeService spdQrCodeService,
        IPaymentRepository paymentRepository)
    {
        _invoiceRepository = invoiceRepository;
        _fileStorageService = fileStorageService;
        _campRepository = campRepository;
        _childInfoRepository = childInfoRepository;
        _spdQrCodeService = spdQrCodeService;
        _paymentRepository = paymentRepository;
    }

    /// <summary>
    /// GET api/invoices/{id}/qr has a QR payment: a generated invoice with an amount still due and the IBAN the invoice was
    /// issued with (B-302: the supplier copy of the invoice, not the organizer's live billing details). The same rule decides
    /// <see cref="InvoicePaymentInstructionsResponse.QrAvailable"/>, so the parent's page asks for the code only when it
    /// exists (B-080).
    /// </summary>
    private static bool HasQrPayment(Invoice invoice) =>
        invoice.IsGenerated
        && InvoicePaymentState.AmountDue(invoice) > 0m
        && !string.IsNullOrWhiteSpace(invoice.SupplierBankAccountIBAN);

    /// <summary>
    /// "Jak zaplatit" (B-022, D-053): the account for the amount still due, the one the invoice was issued with (B-302);
    /// nothing for a paid or cancelled invoice and nothing for a free event (D-052).
    /// </summary>
    private static InvoicePaymentInstructionsResponse? GetPaymentInstructions(Invoice invoice)
    {
        if (InvoicePaymentState.AmountDue(invoice) <= 0m || FreeEvent.IsFree(invoice.Application.Camp.Price))
        {
            return null;
        }

        return new InvoicePaymentInstructionsResponse
        {
            BankAccount = string.IsNullOrWhiteSpace(invoice.SupplierBankAccount) ? null : invoice.SupplierBankAccount,
            Iban = string.IsNullOrWhiteSpace(invoice.SupplierBankAccountIBAN) ? null : invoice.SupplierBankAccountIBAN,
            QrAvailable = HasQrPayment(invoice)
        };
    }

    public async Task<(InvoiceDetailResponse? Response, string? Error, int StatusCode)> GetInvoiceDetailAsync(
        Guid invoiceId,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        var invoice = await _invoiceRepository.GetByIdWithApplicationAsync(invoiceId, cancellationToken);
        if (invoice is null)
        {
            return (null, "Faktura nenalezena.", 404);
        }

        // Authorization: admin, organizer owner, or parent owner
        var access = ResourceAccess.ForInvoiceRead(invoice, new Caller(userId, isAdmin), "Nemáte oprávnění zobrazit tuto fakturu.");
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        var payments = await _paymentRepository.GetAllByInvoiceIdAsync(invoice.Id, cancellationToken);
        var response = new InvoiceDetailResponse
        {
            Id = invoice.Id,
            ApplicationId = invoice.ApplicationId,
            InvoiceNumber = invoice.InvoiceNumber,
            Amount = invoice.Amount,
            PaidAmount = invoice.PaidAmount,
            AmountDue = InvoicePaymentState.AmountDue(invoice),
            Currency = invoice.Currency,
            DueDate = invoice.DueDate,
            VariableSymbol = invoice.VariableSymbol,
            Status = invoice.Status,
            IsGenerated = invoice.IsGenerated,
            FileUrl = invoice.FilePath != null ? $"/api/invoices/{invoice.Id}/file" : null,
            IssuedAt = invoice.IssuedAt,
            SentAt = invoice.SentAt,
            PaidAt = invoice.PaidAt,
            CancelledAt = invoice.CancelledAt,
            CancelReason = invoice.CancelReason,
            ReminderCount = invoice.ReminderCount,
            LastReminderSentAt = invoice.LastReminderSentAt,
            CreatedAt = invoice.CreatedAt,
            UpdatedAt = invoice.UpdatedAt,
            Payments = InvoicePaymentResponses.From(payments),
            PaymentInstructions = GetPaymentInstructions(invoice),
            IsFreeEvent = FreeEvent.IsFree(invoice.Application.Camp.Price)
        };

        return (response, null, 200);
    }

    public async Task<(byte[]? FileBytes, string? FileName, string? Error, int StatusCode)> GetInvoiceFileAsync(
        Guid invoiceId,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        // Load invoice with application, camp, organizer, and parent
        var invoice = await _invoiceRepository.GetByIdWithApplicationAsync(invoiceId, cancellationToken);
        if (invoice is null)
        {
            return (null, null, "Faktura nenalezena.", 404);
        }

        // Authorization: admin, organizer owner, or parent owner
        var access = ResourceAccess.ForInvoiceRead(invoice, new Caller(userId, isAdmin), "Nemáte oprávnění stáhnout tuto fakturu.");
        if (access.IsDenied)
        {
            return (null, null, access.Error, access.StatusCode);
        }

        // Validate file exists
        if (string.IsNullOrWhiteSpace(invoice.FilePath))
        {
            return (null, null, "Soubor faktury není k dispozici.", 404);
        }

        // Read file from storage
        var (fileBytes, fileError, fileStatusCode) = await _fileStorageService.GetFileAsync(
            invoice.FilePath, cancellationToken);

        if (fileBytes is null)
        {
            return (null, null, fileError ?? "Soubor faktury nenalezen.", fileStatusCode);
        }

        var fileName = $"{invoice.InvoiceNumber}.pdf";
        return (fileBytes, fileName, null, 200);
    }

    public async Task<(byte[]? QrBytes, string? Error, int StatusCode)> GetInvoiceQrCodeAsync(
        Guid invoiceId,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        var invoice = await _invoiceRepository.GetByIdWithApplicationAsync(invoiceId, cancellationToken);
        if (invoice is null)
        {
            return (null, "Faktura nenalezena.", 404);
        }

        // Authorization: admin, organizer owner, or parent owner
        var access = ResourceAccess.ForInvoiceRead(invoice, new Caller(userId, isAdmin), "Nemáte oprávnění zobrazit QR kód této faktury.");
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        // QR code only for system-generated invoices
        if (!invoice.IsGenerated)
        {
            return (null, "QR kód je dostupný pouze pro systémem generované faktury.", 400);
        }

        // QR code only for invoices that take a payment (Issued, Sent, PartiallyPaid or Overdue)
        if (!InvoicePaymentState.AcceptsPayment(invoice.Status))
        {
            return (null, "QR kód je dostupný pouze pro vystavené, odeslané, částečně uhrazené nebo po splatnosti faktury.", 400);
        }

        // The QR payment asks for what is still due (InvoicePaymentState, D-053: the rest after partial payments).
        var amountDue = InvoicePaymentState.AmountDue(invoice);
        if (amountDue <= 0)
        {
            return (null, "QR kód nelze vytvořit pro fakturu s nulovou částkou.", 400);
        }

        // Without an IBAN on the invoice there is no QR code to return (B-080: 404, not a bad request); the invoice detail
        // says so in PaymentInstructions.QrAvailable, so the parent's page does not ask. The IBAN is the one the invoice was
        // issued with (B-302), so the QR pays the account the PDF printed even after the organizer changed it.
        if (!HasQrPayment(invoice))
        {
            return (null, "QR kód pro platbu není k dispozici: pořadatel nemá vyplněný IBAN.", 404);
        }

        var qrBytes = _spdQrCodeService.GenerateQrCode(new SpdPaymentRequest
        {
            Iban = invoice.SupplierBankAccountIBAN!,
            Amount = amountDue,
            Currency = invoice.Currency,
            VariableSymbol = invoice.VariableSymbol,
            Message = $"Faktura {invoice.InvoiceNumber}"
        });

        return (qrBytes, null, 200);
    }

    public async Task<(PaginatedResponse<CampInvoiceListItemResponse>? Response, string? Error, int StatusCode)> GetInvoicesByCampIdAsync(
        Guid campId,
        Guid userId,
        bool isAdmin,
        string? status,
        bool? isPaid,
        bool overdueOnly,
        int page,
        int pageSize,
        string sortBy,
        CancellationToken cancellationToken = default)
    {
        var camp = await _campRepository.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null)
        {
            return (null, "Akce nenalezena.", 404);
        }

        var access = ResourceAccess.ForCamp(camp, new Caller(userId, isAdmin), AccessIntent.Read);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        if (!string.IsNullOrWhiteSpace(status) && !Enum.GetNames<InvoiceStatus>().Contains(status.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            return (null, InvalidStatusFilter, 400);
        }

        var (invoices, totalCount) = await _invoiceRepository.GetByCampIdAsync(
            campId, status, isPaid, overdueOnly, page, pageSize, sortBy, cancellationToken);

        // One query for the payments of the page (D-053: the list shows what is paid and what is still due).
        var paymentsByInvoiceId = invoices.Count == 0
            ? new Dictionary<Guid, List<Payment>>()
            : (await _paymentRepository.GetByInvoiceIdsAsync(invoices.Select(i => i.Id).ToList(), cancellationToken))
                .GroupBy(p => p.InvoiceId)
                .ToDictionary(g => g.Key, g => g.ToList());

        // And one for the children of the page, not one per invoice.
        var childrenByApplicationId = invoices.Count == 0
            ? new Dictionary<Guid, ChildInfo>()
            : (await _childInfoRepository.GetByApplicationIdsAsync(invoices.Select(i => i.ApplicationId).Distinct().ToList(), cancellationToken))
                .GroupBy(c => c.ApplicationId)
                .ToDictionary(g => g.Key, g => g.First());

        var items = new List<CampInvoiceListItemResponse>();
        foreach (var invoice in invoices)
        {
            var childInfo = childrenByApplicationId.GetValueOrDefault(invoice.ApplicationId);
            items.Add(new CampInvoiceListItemResponse
            {
                Id = invoice.Id,
                InvoiceNumber = invoice.InvoiceNumber,
                ApplicationId = invoice.ApplicationId,
                ChildFirstName = childInfo?.FirstName,
                ChildLastName = childInfo?.LastName,
                Amount = invoice.Amount,
                PaidAmount = invoice.PaidAmount,
                AmountDue = InvoicePaymentState.AmountDue(invoice),
                Currency = invoice.Currency,
                DueDate = invoice.DueDate,
                Status = invoice.Status,
                IsGenerated = invoice.IsGenerated,
                SentAt = invoice.SentAt,
                PaidAt = invoice.PaidAt,
                Payments = InvoicePaymentResponses.From(paymentsByInvoiceId.GetValueOrDefault(invoice.Id) ?? [])
            });
        }

        var response = new PaginatedResponse<CampInvoiceListItemResponse>
        {
            Items = items,
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount
        };

        return (response, null, 200);
    }
}
