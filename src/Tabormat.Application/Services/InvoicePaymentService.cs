using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Services;

public class InvoicePaymentService : IInvoicePaymentService
{
    private readonly IInvoiceRepository _invoiceRepository;
    private readonly IPaymentRepository _paymentRepository;
    private readonly IEmailQueueService _emailQueueService;
    private readonly IEmailTemplateRenderer _emailTemplateRenderer;
    private readonly IChildInfoRepository _childInfoRepository;
    private readonly IApplicationEmailLogRepository _applicationEmailLogRepository;
    private readonly IOrganizerMailIdentityService _mailIdentityService;
    private readonly TimeProvider _timeProvider;
    private readonly IUnitOfWork _unitOfWork;

    public InvoicePaymentService(
        IInvoiceRepository invoiceRepository,
        IPaymentRepository paymentRepository,
        IEmailQueueService emailQueueService,
        IEmailTemplateRenderer emailTemplateRenderer,
        IChildInfoRepository childInfoRepository,
        IApplicationEmailLogRepository applicationEmailLogRepository,
        IOrganizerMailIdentityService mailIdentityService,
        TimeProvider timeProvider,
        IUnitOfWork unitOfWork)
    {
        _invoiceRepository = invoiceRepository;
        _paymentRepository = paymentRepository;
        _emailQueueService = emailQueueService;
        _emailTemplateRenderer = emailTemplateRenderer;
        _childInfoRepository = childInfoRepository;
        _applicationEmailLogRepository = applicationEmailLogRepository;
        _mailIdentityService = mailIdentityService;
        _timeProvider = timeProvider;
        _unitOfWork = unitOfWork;
    }

    // D-023: the business change and the e-mails it queues in the outbox (same DbContext) are committed in one
    // transaction - a failure in between leaves neither.
    public Task<(RecordPaymentResponse? Response, string? Error, int StatusCode)> RecordManualPaymentAsync(
        Guid invoiceId,
        Guid organizerUserId,
        decimal amount,
        DateTime? paidAt,
        bool isAdmin,
        CancellationToken cancellationToken = default) =>
        _unitOfWork.ExecuteInTransactionAsync(ct => RecordManualPaymentCoreAsync(invoiceId, organizerUserId, amount, paidAt, isAdmin, ct), cancellationToken);

    // D-122: the amount is read inside the transaction, from the invoice as it stands, and the invoice carries a concurrency token (xmin, Invoice.Version), so of two concurrent calls the second ends
    // 409 instead of recording the same debt again; a repeat after the first one finds the invoice paid.
    public Task<(RecordPaymentResponse? Response, string? Error, int StatusCode)> RecordPaymentOfAmountDueAsync(
        Guid invoiceId,
        Guid organizerUserId,
        bool isAdmin,
        CancellationToken cancellationToken = default) =>
        _unitOfWork.ExecuteInTransactionAsync(ct => RecordManualPaymentCoreAsync(invoiceId, organizerUserId, null, null, isAdmin, ct), cancellationToken);

    // A null amount is the whole of what is still due (RecordPaymentOfAmountDueAsync).
    private async Task<(RecordPaymentResponse? Response, string? Error, int StatusCode)> RecordManualPaymentCoreAsync(
        Guid invoiceId,
        Guid organizerUserId,
        decimal? requestedAmount,
        DateTime? paidAt,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        // Load invoice with application, camp, organizer, and parent
        var invoice = await _invoiceRepository.GetByIdWithApplicationAsync(invoiceId, cancellationToken);
        if (invoice is null)
        {
            return (null, "Faktura nenalezena.", 404);
        }

        // Authorization: check organizer ownership or admin bypass
        var access = ResourceAccess.ForCamp(invoice.Application.Camp, new Caller(organizerUserId, isAdmin), AccessIntent.Write, "Nemáte oprávnění zaznamenávat platby pro tuto fakturu.");
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        // Validate invoice status - Issued (handed over outside the system), Sent, PartiallyPaid or Overdue
        if (!InvoicePaymentState.AcceptsPayment(invoice.Status))
        {
            return (null, "Platby lze zaznamenat pouze pro faktury se stavem 'Vystaveno', 'Odesláno', 'Částečně uhrazeno' nebo 'Po splatnosti'.", 400);
        }

        // D-053: any positive amount up to what is still due (tolerance ±1 Kč, D-017); several payments settle the invoice.
        var due = InvoicePaymentState.AmountDue(invoice);
        if (requestedAmount is null && due <= 0m)
        {
            return (null, "Na faktuře nezbývá nic k úhradě.", 400);
        }

        var amount = requestedAmount ?? due;
        if (amount <= 0m)
        {
            return (null, "Částka platby musí být větší než nula.", 400);
        }

        if (!InvoicePaymentState.FitsAmountDue(invoice, amount))
        {
            return (null, $"Částka platby {CzechFormat.Money(amount, invoice.Currency)} převyšuje zbývající částku k úhradě {CzechFormat.Money(InvoicePaymentState.AmountDue(invoice), invoice.Currency)} (tolerance ±1 Kč).", 400);
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var paymentTime = paidAt ?? now;

        // Create Payment entity
        var payment = new Payment
        {
            Id = Guid.NewGuid(),
            InvoiceId = invoiceId,
            Amount = amount,
            Currency = invoice.Currency,
            Status = PaymentStatus.Paid,
            PaymentMethod = PaymentMethod.Manual,
            PaidAt = paymentTime,
            RecordedByUserId = organizerUserId,
            CreatedAt = now,
            UpdatedAt = now
        };

        await _paymentRepository.AddAsync(payment, cancellationToken);

        InvoicePaymentState.ApplyPayment(invoice, amount, paymentTime, now);

        await _invoiceRepository.SaveChangesAsync(cancellationToken);

        // Send payment confirmation email to parent via template renderer
        var parentEmail = invoice.Application.Parent.Email;
        var campName = invoice.Application.Camp.Name;

        var payFallbackSubject = $"Platba potvrzena – {campName}";
        var remaining = InvoicePaymentState.AmountDue(invoice);
        var payFallbackBody = $"Vaše platba ve výši {CzechFormat.Money(amount, invoice.Currency)} ({EmailHtml.Encode(campName)}) byla potvrzena." +
            (remaining > 0m ? $" Zbývá uhradit {CzechFormat.Money(remaining, invoice.Currency)}." : "");

        var payChildInfo = await _childInfoRepository.GetByApplicationIdAsync(invoice.ApplicationId, cancellationToken);
        var payVariables = new Dictionary<string, string>
        {
            ["campName"] = campName,
            ["childName"] = payChildInfo?.FirstName ?? string.Empty,
            ["childSurname"] = payChildInfo?.LastName ?? string.Empty,
            ["amount"] = CzechFormat.Amount(amount),
            ["currency"] = CzechFormat.CurrencySymbol(invoice.Currency),
            ["organizerName"] = invoice.Application.Camp.Organizer?.OrganizationName ?? string.Empty,
            ["organizerEmail"] = invoice.Application.Camp.Organizer?.ContactEmail ?? string.Empty,
            ["organizerPhone"] = invoice.Application.Camp.Organizer?.ContactPhone ?? string.Empty,
            ["applicationUrl"] = _emailTemplateRenderer.BuildOrganizerApplicationUrl(invoice.Application.CampId, invoice.ApplicationId),
            ["parentApplicationUrl"] = _emailTemplateRenderer.BuildParentApplicationUrl(invoice.ApplicationId)
        };

        var (payRendered, _, payRenderCode) = await _emailTemplateRenderer.RenderAsync(
            "payment_confirmed", invoice.Application.CampId, payVariables, cancellationToken);

        var payEmailSubject = payRenderCode == 200 && payRendered != null ? payRendered.Subject : payFallbackSubject;
        var payIdentity = await _mailIdentityService.GetAsync(invoice.Application.Camp, cancellationToken);
        var payEmail = new EmailMessage
        {
            TemplateCode = "payment_confirmed",
            To = parentEmail,
            Subject = payEmailSubject,
            Body = payRenderCode == 200 && payRendered != null ? payRendered.Body : await _emailTemplateRenderer.AppendSignatureAsync(payFallbackBody, invoice.Application.CampId, cancellationToken),
            ReplyTo = payIdentity.ReplyTo,
            ReplyToName = payIdentity.ReplyToName,
            OrganizerId = payIdentity.OrganizerId,
            CorrelationId = payment.Id
        };
        var payQueued = await _emailQueueService.PublishEmailAsync(payEmail, cancellationToken);

        // History entry only for an e-mail that was actually queued (domain#19).
        if (payQueued)
        {
            await _applicationEmailLogRepository.AddAsync(new ApplicationEmailLog
            {
                Id = Guid.NewGuid(),
                ApplicationId = invoice.ApplicationId,
                Subject = payEmailSubject,
                BodyPreview = EmailLogPreview.Truncate(payEmailSubject),
                EmailType = ApplicationEmailType.Invoice,
                SentAt = _timeProvider.GetUtcNow().UtcDateTime,
                SentByUserId = organizerUserId,
                TemplateCode = "payment_confirmed",
                EmailMessageId = payEmail.MessageId
            }, cancellationToken);
            await _applicationEmailLogRepository.SaveChangesAsync(cancellationToken);
        }

        var response = new RecordPaymentResponse
        {
            PaymentId = payment.Id,
            InvoiceId = payment.InvoiceId,
            Amount = payment.Amount,
            Currency = payment.Currency,
            Status = payment.Status,
            PaymentMethod = payment.PaymentMethod,
            PaidAt = payment.PaidAt,
            RecordedByUserId = payment.RecordedByUserId,
            CreatedAt = payment.CreatedAt,
            InvoiceStatus = invoice.Status,
            InvoicePaidAmount = invoice.PaidAmount,
            InvoiceAmountDue = InvoicePaymentState.AmountDue(invoice),
            InvoicePaidAt = invoice.PaidAt
        };

        return (response, null, 201);
    }

    // D-023: the business change and the e-mails it queues in the outbox (same DbContext) are committed in one
    // transaction - a failure in between leaves neither.
    public Task<(RefundPaymentResponse? Response, string? Error, int StatusCode)> RefundPaymentAsync(
        Guid invoiceId,
        Guid organizerUserId,
        string? refundReason,
        bool isAdmin,
        Guid? paymentId = null,
        CancellationToken cancellationToken = default) =>
        _unitOfWork.ExecuteInTransactionAsync(ct => RefundPaymentCoreAsync(invoiceId, organizerUserId, refundReason, isAdmin, paymentId, ct), cancellationToken);

    private async Task<(RefundPaymentResponse? Response, string? Error, int StatusCode)> RefundPaymentCoreAsync(
        Guid invoiceId,
        Guid organizerUserId,
        string? refundReason,
        bool isAdmin,
        Guid? paymentId,
        CancellationToken cancellationToken = default)
    {
        // Load invoice with application, camp, organizer, and parent
        var invoice = await _invoiceRepository.GetByIdWithApplicationAsync(invoiceId, cancellationToken);
        if (invoice is null)
        {
            return (null, "Faktura nenalezena.", 404);
        }

        // Authorization: check organizer ownership or admin bypass
        var access = ResourceAccess.ForCamp(invoice.Application.Camp, new Caller(organizerUserId, isAdmin), AccessIntent.Write, "Nemáte oprávnění vracet platby za tuto fakturu.");
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        // D-053: the chosen payment of this invoice (a payment of another invoice is not found here), otherwise the newest
        // paid one.
        var payments = await _paymentRepository.GetAllByInvoiceIdAsync(invoiceId, cancellationToken);
        Payment? payment;
        if (paymentId is { } chosenId)
        {
            payment = payments.FirstOrDefault(p => p.Id == chosenId);
            if (payment is null)
            {
                return (null, "Platba u této faktury nenalezena.", 404);
            }

            if (payment.Status != PaymentStatus.Paid)
            {
                return (null, "Tato platba už byla vrácena.", 400);
            }
        }
        else
        {
            payment = payments
                .Where(p => p.Status == PaymentStatus.Paid)
                .OrderByDescending(p => p.CreatedAt)
                .FirstOrDefault();
            if (payment is null)
            {
                return (null, "K této faktuře nebyla nalezena uhrazená platba.", 400);
            }
        }

        // Update payment to Refunded
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        payment.Status = PaymentStatus.Refunded;
        payment.RefundedAt = now;
        payment.RefundReason = refundReason;
        payment.UpdatedAt = now;

        InvoicePaymentState.ApplyRefund(invoice, payment.Amount, now);

        await _paymentRepository.SaveChangesAsync(cancellationToken);

        // Send refund notification email to parent via template renderer
        var parentEmail = invoice.Application.Parent.Email;
        var campName = invoice.Application.Camp.Name;

        var refundFallbackSubject = $"Platba vrácena – {campName}";
        var refundFallbackBody = $"Vaše platba ve výši {CzechFormat.Money(payment.Amount, payment.Currency)} ({EmailHtml.Encode(campName)}) byla vrácena." +
                   (string.IsNullOrWhiteSpace(refundReason) ? "" : $" Důvod: {EmailHtml.Encode(refundReason)}");

        var refundVariables = new Dictionary<string, string>
        {
            ["campName"] = campName,
            ["amount"] = CzechFormat.Amount(payment.Amount),
            ["currency"] = CzechFormat.CurrencySymbol(payment.Currency),
            ["refundReason"] = refundReason ?? string.Empty,
            ["organizerName"] = invoice.Application.Camp.Organizer?.OrganizationName ?? string.Empty,
            ["organizerEmail"] = invoice.Application.Camp.Organizer?.ContactEmail ?? string.Empty,
            ["organizerPhone"] = invoice.Application.Camp.Organizer?.ContactPhone ?? string.Empty,
            ["applicationUrl"] = _emailTemplateRenderer.BuildOrganizerApplicationUrl(invoice.Application.CampId, invoice.ApplicationId),
            ["parentApplicationUrl"] = _emailTemplateRenderer.BuildParentApplicationUrl(invoice.ApplicationId)
        };

        var (refundRendered, _, refundRenderCode) = await _emailTemplateRenderer.RenderAsync(
            "payment_refunded", invoice.Application.CampId, refundVariables, cancellationToken);

        var refundEmailSubject = refundRenderCode == 200 && refundRendered != null ? refundRendered.Subject : refundFallbackSubject;
        var refundIdentity = await _mailIdentityService.GetAsync(invoice.Application.Camp, cancellationToken);
        var refundEmail = new EmailMessage
        {
            TemplateCode = "payment_refunded",
            To = parentEmail,
            Subject = refundEmailSubject,
            Body = refundRenderCode == 200 && refundRendered != null ? refundRendered.Body : await _emailTemplateRenderer.AppendSignatureAsync(refundFallbackBody, invoice.Application.CampId, cancellationToken),
            ReplyTo = refundIdentity.ReplyTo,
            ReplyToName = refundIdentity.ReplyToName,
            OrganizerId = refundIdentity.OrganizerId,
            CorrelationId = payment.Id
        };
        var refundQueued = await _emailQueueService.PublishEmailAsync(refundEmail, cancellationToken);

        // History entry only for an e-mail that was actually queued (domain#19).
        if (refundQueued)
        {
            await _applicationEmailLogRepository.AddAsync(new ApplicationEmailLog
            {
                Id = Guid.NewGuid(),
                ApplicationId = invoice.ApplicationId,
                Subject = refundEmailSubject,
                BodyPreview = EmailLogPreview.Truncate(refundEmailSubject),
                EmailType = ApplicationEmailType.Invoice,
                SentAt = _timeProvider.GetUtcNow().UtcDateTime,
                SentByUserId = organizerUserId,
                TemplateCode = "payment_refunded",
                EmailMessageId = refundEmail.MessageId
            }, cancellationToken);
            await _applicationEmailLogRepository.SaveChangesAsync(cancellationToken);
        }

        var response = new RefundPaymentResponse
        {
            PaymentId = payment.Id,
            InvoiceId = payment.InvoiceId,
            Amount = payment.Amount,
            Currency = payment.Currency,
            Status = payment.Status,
            PaymentMethod = payment.PaymentMethod,
            PaidAt = payment.PaidAt,
            RefundedAt = payment.RefundedAt,
            RefundReason = payment.RefundReason,
            RecordedByUserId = payment.RecordedByUserId,
            CreatedAt = payment.CreatedAt,
            UpdatedAt = payment.UpdatedAt,
            InvoiceStatus = invoice.Status,
            InvoicePaidAmount = invoice.PaidAmount,
            InvoiceAmountDue = InvoicePaymentState.AmountDue(invoice),
            InvoicePaidAt = invoice.PaidAt
        };

        return (response, null, 200);
    }

    // D-023: the business change and the e-mails it queues in the outbox (same DbContext) are committed in one
    // transaction - a failure in between leaves neither.
    public Task<(CancelInvoiceResponse? Response, string? Error, int StatusCode)> CancelInvoiceAsync(
        Guid invoiceId,
        Guid organizerUserId,
        string? cancelReason,
        bool isAdmin,
        CancellationToken cancellationToken = default) =>
        _unitOfWork.ExecuteInTransactionAsync(ct => CancelInvoiceCoreAsync(invoiceId, organizerUserId, cancelReason, isAdmin, ct), cancellationToken);

    private async Task<(CancelInvoiceResponse? Response, string? Error, int StatusCode)> CancelInvoiceCoreAsync(
        Guid invoiceId,
        Guid organizerUserId,
        string? cancelReason,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        // Load invoice with application, camp, organizer, and parent
        var invoice = await _invoiceRepository.GetByIdWithApplicationAsync(invoiceId, cancellationToken);
        if (invoice is null)
        {
            return (null, "Faktura nenalezena.", 404);
        }

        // Authorization: check organizer ownership or admin bypass
        var access = ResourceAccess.ForCamp(invoice.Application.Camp, new Caller(organizerUserId, isAdmin), AccessIntent.Write, "Nemáte oprávnění stornovat tuto fakturu.");
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        // Validate invoice status - cannot cancel an invoice with a payment (D-053: also a partial one) or a cancelled one
        if (InvoicePaymentState.HasPayment(invoice))
        {
            return (null, invoice.Status == InvoiceStatus.Paid
                ? "Nelze stornovat uhrazenou fakturu."
                : "Nelze stornovat fakturu, ke které je zaznamenaná platba. Nejdřív platby vraťte.", 400);
        }

        if (invoice.Status == InvoiceStatus.Cancelled)
        {
            return (null, "Faktura je již stornována.", 400);
        }

        // Check if the invoice was previously sent to the parent (Sent or Overdue status)
        var wasSentToParent = invoice.Status == InvoiceStatus.Sent || invoice.Status == InvoiceStatus.Overdue;

        // Update invoice status to Cancelled
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        invoice.Status = InvoiceStatus.Cancelled;
        invoice.CancelledAt = now;
        invoice.CancelReason = cancelReason;
        invoice.UpdatedAt = now;

        await _invoiceRepository.SaveChangesAsync(cancellationToken);

        // Send cancellation email if invoice was previously sent to parent via template renderer
        if (wasSentToParent)
        {
            var parentEmail = invoice.Application.Parent.Email;
            var campName = invoice.Application.Camp.Name;

            var cancelFallbackSubject = $"Faktura stornována – {campName}";
            var cancelFallbackBody = $"Faktura k vaší přihlášce ({EmailHtml.Encode(campName)}) byla stornována." +
                       (string.IsNullOrWhiteSpace(cancelReason) ? "" : $" Důvod: {EmailHtml.Encode(cancelReason)}");

            var cancelVariables = new Dictionary<string, string>
            {
                ["campName"] = campName,
                ["cancelReason"] = cancelReason ?? string.Empty,
                ["organizerName"] = invoice.Application.Camp.Organizer?.OrganizationName ?? string.Empty,
                ["organizerEmail"] = invoice.Application.Camp.Organizer?.ContactEmail ?? string.Empty,
                ["organizerPhone"] = invoice.Application.Camp.Organizer?.ContactPhone ?? string.Empty,
                ["applicationUrl"] = _emailTemplateRenderer.BuildOrganizerApplicationUrl(invoice.Application.CampId, invoice.ApplicationId),
                ["parentApplicationUrl"] = _emailTemplateRenderer.BuildParentApplicationUrl(invoice.ApplicationId)
            };

            var (cancelRendered, _, cancelRenderCode) = await _emailTemplateRenderer.RenderAsync(
                "invoice_cancelled", invoice.Application.CampId, cancelVariables, cancellationToken);

            var cancelEmailSubject = cancelRenderCode == 200 && cancelRendered != null ? cancelRendered.Subject : cancelFallbackSubject;
            var cancelIdentity = await _mailIdentityService.GetAsync(invoice.Application.Camp, cancellationToken);
            var cancelEmail = new EmailMessage
            {
                TemplateCode = "invoice_cancelled",
                To = parentEmail,
                Subject = cancelEmailSubject,
                Body = cancelRenderCode == 200 && cancelRendered != null ? cancelRendered.Body : await _emailTemplateRenderer.AppendSignatureAsync(cancelFallbackBody, invoice.Application.CampId, cancellationToken),
                ReplyTo = cancelIdentity.ReplyTo,
                ReplyToName = cancelIdentity.ReplyToName,
                OrganizerId = cancelIdentity.OrganizerId,
                CorrelationId = invoice.Id
            };
            var cancelQueued = await _emailQueueService.PublishEmailAsync(cancelEmail, cancellationToken);

            // History entry only for an e-mail that was actually queued (domain#19).
            if (cancelQueued)
            {
                await _applicationEmailLogRepository.AddAsync(new ApplicationEmailLog
                {
                    Id = Guid.NewGuid(),
                    ApplicationId = invoice.ApplicationId,
                    Subject = cancelEmailSubject,
                    BodyPreview = EmailLogPreview.Truncate(cancelEmailSubject),
                    EmailType = ApplicationEmailType.Invoice,
                    SentAt = _timeProvider.GetUtcNow().UtcDateTime,
                    SentByUserId = organizerUserId,
                    TemplateCode = "invoice_cancelled",
                    EmailMessageId = cancelEmail.MessageId
                }, cancellationToken);
                await _applicationEmailLogRepository.SaveChangesAsync(cancellationToken);
            }
        }

        var response = new CancelInvoiceResponse
        {
            InvoiceId = invoice.Id,
            ApplicationId = invoice.ApplicationId,
            InvoiceNumber = invoice.InvoiceNumber,
            Amount = invoice.Amount,
            Currency = invoice.Currency,
            DueDate = invoice.DueDate,
            VariableSymbol = invoice.VariableSymbol,
            Status = invoice.Status,
            CancelledAt = invoice.CancelledAt,
            CancelReason = invoice.CancelReason,
            CreatedAt = invoice.CreatedAt,
            UpdatedAt = invoice.UpdatedAt
        };

        return (response, null, 200);
    }
}
