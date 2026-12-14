using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Services;

public class InvoiceDeliveryService : IInvoiceDeliveryService
{
    private readonly IInvoiceRepository _invoiceRepository;
    private readonly IFileStorageService _fileStorageService;
    private readonly IEmailQueueService _emailQueueService;
    private readonly IEmailTemplateRenderer _emailTemplateRenderer;
    private readonly IChildInfoRepository _childInfoRepository;
    private readonly IApplicationEmailLogRepository _applicationEmailLogRepository;
    private readonly IOrganizerMailIdentityService _mailIdentityService;
    private readonly TimeProvider _timeProvider;
    private readonly IUnitOfWork _unitOfWork;

    /// <summary>
    /// The e-mail queue refused the message (<see cref="IEmailQueueService.PublishEmailAsync"/> returned false): no
    /// recipient address, or the parent's account was deleted (anonymized address).
    /// </summary>
    private const string EmailNotQueuedError =
        "Rodiči nelze odeslat e-mail: jeho účet byl smazán nebo nemá platnou e-mailovou adresu.";

    public InvoiceDeliveryService(
        IInvoiceRepository invoiceRepository,
        IFileStorageService fileStorageService,
        IEmailQueueService emailQueueService,
        IEmailTemplateRenderer emailTemplateRenderer,
        IChildInfoRepository childInfoRepository,
        IApplicationEmailLogRepository applicationEmailLogRepository,
        IOrganizerMailIdentityService mailIdentityService,
        TimeProvider timeProvider,
        IUnitOfWork unitOfWork)
    {
        _invoiceRepository = invoiceRepository;
        _fileStorageService = fileStorageService;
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
    public Task<(SendInvoiceResponse? Response, string? Error, int StatusCode)> SendInvoiceAsync(
        Guid invoiceId,
        Guid organizerUserId,
        bool isAdmin,
        CancellationToken cancellationToken = default) =>
        _unitOfWork.ExecuteInTransactionAsync(ct => SendInvoiceCoreAsync(invoiceId, organizerUserId, isAdmin, ct), cancellationToken);

    private async Task<(SendInvoiceResponse? Response, string? Error, int StatusCode)> SendInvoiceCoreAsync(
        Guid invoiceId,
        Guid organizerUserId,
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
        var access = ResourceAccess.ForCamp(invoice.Application.Camp, new Caller(organizerUserId, isAdmin), AccessIntent.Write, "Nemáte oprávnění odeslat tuto fakturu.");
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        if (FreeEventInvoices.AreRefused(invoice.Application.Camp))
        {
            return (null, FreeEventInvoices.Error, 400);
        }

        // Validate invoice status - allow Draft, Issued, or Sent (re-send)
        if (invoice.Status == InvoiceStatus.Paid)
        {
            return (null, "Nelze odeslat uhrazenou fakturu.", 400);
        }

        if (invoice.Status == InvoiceStatus.Cancelled)
        {
            return (null, "Nelze odeslat stornovanou fakturu.", 400);
        }

        if (invoice.Status == InvoiceStatus.Overdue)
        {
            return (null, "Nelze odeslat fakturu po splatnosti.", 400);
        }

        // Sending would turn it back to Sent and hide the payments (D-053); the reminder asks for the rest.
        if (invoice.Status == InvoiceStatus.PartiallyPaid)
        {
            return (null, "Částečně uhrazenou fakturu nelze odeslat znovu. Pošlete upomínku na zbývající částku.", 400);
        }

        // Send email to parent via template renderer
        var parentEmail = invoice.Application.Parent.Email;
        var campName = invoice.Application.Camp.Name;

        var sendFallbackSubject = $"Faktura – {campName}";
        var sendFallbackBody = $"K vaší přihlášce ({EmailHtml.Encode(campName)}) byla odeslána faktura. Částka: {CzechFormat.Money(invoice.Amount, invoice.Currency)}, Splatnost: {invoice.DueDate:dd.MM.yyyy}.";

        var sendChildInfo = await _childInfoRepository.GetByApplicationIdAsync(invoice.ApplicationId, cancellationToken);
        var sendVariables = new Dictionary<string, string>
        {
            ["campName"] = campName,
            ["childName"] = sendChildInfo?.FirstName ?? string.Empty,
            ["childSurname"] = sendChildInfo?.LastName ?? string.Empty,
            // The templates append „Kč“ themselves, so only the cs-CZ number goes in (P9).
            ["amount"] = CzechFormat.Amount(invoice.Amount),
            ["dueDate"] = invoice.DueDate.ToString("dd.MM.yyyy"),
            ["organizerName"] = invoice.Application.Camp.Organizer?.OrganizationName ?? string.Empty,
            ["organizerEmail"] = invoice.Application.Camp.Organizer?.ContactEmail ?? string.Empty,
            ["organizerPhone"] = invoice.Application.Camp.Organizer?.ContactPhone ?? string.Empty,
            ["applicationUrl"] = _emailTemplateRenderer.BuildOrganizerApplicationUrl(invoice.Application.CampId, invoice.ApplicationId),
            ["parentApplicationUrl"] = _emailTemplateRenderer.BuildParentApplicationUrl(invoice.ApplicationId)
        };

        var (sendRendered, _, sendRenderCode) = await _emailTemplateRenderer.RenderAsync(
            "invoice_sent", invoice.Application.CampId, sendVariables, cancellationToken);

        var sendAttachments = await LoadInvoiceAttachmentAsync(invoice, cancellationToken);

        var sendEmailSubject = sendRenderCode == 200 && sendRendered != null ? sendRendered.Subject : sendFallbackSubject;
        // The invoice becomes Sent only once its e-mail is queued (domain#19). The outbox saves through the request's
        // DbContext, so the invoice must not be changed before this call - its changes would be saved with the e-mail.
        var sendIdentity = await _mailIdentityService.GetAsync(invoice.Application.Camp, cancellationToken);
        var sendEmail = new EmailMessage
        {
            TemplateCode = "invoice_sent",
            To = parentEmail,
            Subject = sendEmailSubject,
            Body = sendRenderCode == 200 && sendRendered != null ? sendRendered.Body : await _emailTemplateRenderer.AppendSignatureAsync(sendFallbackBody, invoice.Application.CampId, cancellationToken),
            ReplyTo = sendIdentity.ReplyTo,
            ReplyToName = sendIdentity.ReplyToName,
            OrganizerId = sendIdentity.OrganizerId,
            CorrelationId = invoice.Id,
            Attachments = sendAttachments
        };
        if (!await _emailQueueService.PublishEmailAsync(sendEmail, cancellationToken))
        {
            return (null, EmailNotQueuedError, 400);
        }

        // Update status to Sent if not already
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        if (invoice.Status != InvoiceStatus.Sent)
        {
            invoice.Status = InvoiceStatus.Sent;
        }
        invoice.SentAt = now;
        invoice.UpdatedAt = now;

        await _invoiceRepository.SaveChangesAsync(cancellationToken);

        await _applicationEmailLogRepository.AddAsync(new ApplicationEmailLog
        {
            Id = Guid.NewGuid(),
            ApplicationId = invoice.ApplicationId,
            Subject = sendEmailSubject,
            BodyPreview = EmailLogPreview.Truncate(sendEmailSubject),
            EmailType = ApplicationEmailType.Invoice,
            SentAt = _timeProvider.GetUtcNow().UtcDateTime,
            SentByUserId = organizerUserId,
            TemplateCode = "invoice_sent",
            EmailMessageId = sendEmail.MessageId
        }, cancellationToken);
        await _applicationEmailLogRepository.SaveChangesAsync(cancellationToken);

        var response = new SendInvoiceResponse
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
            CreatedAt = invoice.CreatedAt,
            UpdatedAt = invoice.UpdatedAt
        };

        return (response, null, 200);
    }

    public async Task<(BulkSendInvoiceResponse? Response, string? Error, int StatusCode)> BulkSendInvoicesAsync(
        Guid organizerUserId,
        bool isAdmin,
        BulkSendInvoiceRequest request,
        CancellationToken cancellationToken = default)
    {
        // The items are authorized one by one, which would answer the admin with nothing sent; his write is refused whole (D-050).
        var caller = new Caller(organizerUserId, isAdmin);
        var access = ResourceAccess.ForOwnWrite(caller);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        // A batch with an invoice of a free event is refused before anything is sent (D-052). Invoices the caller may
        // not send are left to the per-invoice result, so the refusal says nothing about other organizers' events.
        foreach (var invoiceId in request.InvoiceIds)
        {
            var invoice = await _invoiceRepository.GetByIdWithApplicationAsync(invoiceId, cancellationToken);
            if (invoice is not null
                && !ResourceAccess.ForCamp(invoice.Application.Camp, caller, AccessIntent.Write).IsDenied
                && FreeEventInvoices.AreRefused(invoice.Application.Camp))
            {
                return (null, FreeEventInvoices.Error, 400);
            }
        }

        var results = new List<BulkSendInvoiceItemResult>();

        foreach (var invoiceId in request.InvoiceIds)
        {
            var (response, error, _) = await SendInvoiceAsync(
                invoiceId, organizerUserId, isAdmin, cancellationToken);

            if (response is not null)
            {
                results.Add(new BulkSendInvoiceItemResult
                {
                    InvoiceId = invoiceId,
                    Success = true,
                    InvoiceNumber = response.InvoiceNumber
                });
            }
            else
            {
                results.Add(new BulkSendInvoiceItemResult
                {
                    InvoiceId = invoiceId,
                    Success = false,
                    Error = error
                });
            }
        }

        var bulkResponse = new BulkSendInvoiceResponse
        {
            TotalRequested = request.InvoiceIds.Count,
            SuccessCount = results.Count(r => r.Success),
            FailureCount = results.Count(r => !r.Success),
            Results = results
        };

        return (bulkResponse, null, 200);
    }

    // D-023: the business change and the e-mails it queues in the outbox (same DbContext) are committed in one
    // transaction - a failure in between leaves neither.
    public Task<(SendInvoiceResponse? Response, string? Error, int StatusCode)> SendReminderAsync(
        Guid invoiceId,
        Guid organizerUserId,
        bool isAdmin,
        CancellationToken cancellationToken = default) =>
        _unitOfWork.ExecuteInTransactionAsync(ct => SendReminderCoreAsync(invoiceId, organizerUserId, isAdmin, ct), cancellationToken);

    private async Task<(SendInvoiceResponse? Response, string? Error, int StatusCode)> SendReminderCoreAsync(
        Guid invoiceId,
        Guid organizerUserId,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        var invoice = await _invoiceRepository.GetByIdWithApplicationAsync(invoiceId, cancellationToken);
        if (invoice is null)
        {
            return (null, "Faktura nenalezena.", 404);
        }

        var access = ResourceAccess.ForCamp(invoice.Application.Camp, new Caller(organizerUserId, isAdmin), AccessIntent.Write, "Nemáte oprávnění odeslat upomínku k této faktuře.");
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        if (FreeEventInvoices.AreRefused(invoice.Application.Camp))
        {
            return (null, FreeEventInvoices.Error, 400);
        }

        if (invoice.Status == InvoiceStatus.Paid)
        {
            return (null, "Nelze odeslat upomínku k uhrazené faktuře.", 400);
        }

        if (invoice.Status == InvoiceStatus.Cancelled)
        {
            return (null, "Nelze odeslat upomínku ke stornované faktuře.", 400);
        }

        // A partially paid invoice reached the parent even when it was not e-mailed (D-053): its reminder is allowed.
        if (invoice.Status == InvoiceStatus.Draft || invoice.Status == InvoiceStatus.Issued)
        {
            return (null, "Nelze odeslat upomínku k faktuře, která nebyla odeslána.", 400);
        }

        var parentEmail = invoice.Application.Parent?.Email;
        if (string.IsNullOrEmpty(parentEmail))
        {
            return (null, "Přihláška nemá přiřazeného rodiče s e-mailem.", 400);
        }

        // The reminder asks for what is still due (InvoicePaymentState).
        var amountDue = InvoicePaymentState.AmountDue(invoice);
        var campName = invoice.Application.Camp.Name;
        var reminderFallbackSubject = $"Upomínka platby – faktura {invoice.InvoiceNumber}";
        var reminderFallbackBody = $"Připomínáme, že faktura {EmailHtml.Encode(invoice.InvoiceNumber)} ({EmailHtml.Encode(campName)}) " +
                       $"je po splatnosti. Částka: {CzechFormat.Money(amountDue, invoice.Currency)}, " +
                       $"Splatnost: {invoice.DueDate:dd.MM.yyyy}. Prosíme o co nejrychlejší úhradu.";

        var childInfo = await _childInfoRepository.GetByApplicationIdAsync(invoice.ApplicationId, cancellationToken);
        var reminderVariables = new Dictionary<string, string>
        {
            ["campName"] = campName,
            ["childName"] = childInfo?.FirstName ?? string.Empty,
            ["childSurname"] = childInfo?.LastName ?? string.Empty,
            ["invoiceNumber"] = invoice.InvoiceNumber,
            ["amount"] = CzechFormat.Amount(amountDue),
            ["currency"] = CzechFormat.CurrencySymbol(invoice.Currency),
            ["dueDate"] = invoice.DueDate.ToString("dd.MM.yyyy"),
            ["organizerName"] = invoice.Application.Camp.Organizer?.OrganizationName ?? string.Empty,
            ["organizerEmail"] = invoice.Application.Camp.Organizer?.ContactEmail ?? string.Empty,
            ["organizerPhone"] = invoice.Application.Camp.Organizer?.ContactPhone ?? string.Empty,
            ["applicationUrl"] = _emailTemplateRenderer.BuildOrganizerApplicationUrl(invoice.Application.CampId, invoice.ApplicationId),
            ["parentApplicationUrl"] = _emailTemplateRenderer.BuildParentApplicationUrl(invoice.ApplicationId)
        };
        var (rendered, _, renderCode) = await _emailTemplateRenderer.RenderAsync(
            "invoice_reminder", invoice.Application.CampId, reminderVariables, cancellationToken);

        var attachments = await LoadInvoiceAttachmentAsync(invoice, cancellationToken);

        var emailSubject = renderCode == 200 && rendered != null ? rendered.Subject : reminderFallbackSubject;
        var emailBody = renderCode == 200 && rendered != null ? rendered.Body : await _emailTemplateRenderer.AppendSignatureAsync(reminderFallbackBody, invoice.Application.CampId, cancellationToken);

        // The reminder counts (ReminderCount, LastReminderSentAt, e-mail history) only once it is queued (domain#19).
        var reminderIdentity = await _mailIdentityService.GetAsync(invoice.Application.Camp, cancellationToken);
        var reminderEmail = new EmailMessage
        {
            TemplateCode = "invoice_reminder",
            To = parentEmail,
            Subject = emailSubject,
            Body = emailBody,
            ReplyTo = reminderIdentity.ReplyTo,
            ReplyToName = reminderIdentity.ReplyToName,
            OrganizerId = reminderIdentity.OrganizerId,
            CorrelationId = invoice.Id,
            Attachments = attachments
        };
        if (!await _emailQueueService.PublishEmailAsync(reminderEmail, cancellationToken))
        {
            return (null, EmailNotQueuedError, 400);
        }

        await _applicationEmailLogRepository.AddAsync(new ApplicationEmailLog
        {
            Id = Guid.NewGuid(),
            ApplicationId = invoice.ApplicationId,
            Subject = emailSubject,
            BodyPreview = EmailLogPreview.Truncate(emailSubject),
            EmailType = ApplicationEmailType.Invoice,
            SentAt = _timeProvider.GetUtcNow().UtcDateTime,
            SentByUserId = organizerUserId,
            TemplateCode = "invoice_reminder",
            EmailMessageId = reminderEmail.MessageId
        }, cancellationToken);
        await _applicationEmailLogRepository.SaveChangesAsync(cancellationToken);

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        invoice.ReminderCount++;
        invoice.LastReminderSentAt = now;
        invoice.UpdatedAt = now;
        await _invoiceRepository.SaveChangesAsync(cancellationToken);

        var response = new SendInvoiceResponse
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
            CreatedAt = invoice.CreatedAt,
            UpdatedAt = invoice.UpdatedAt
        };

        return (response, null, 200);
    }

    private async Task<List<EmailAttachment>> LoadInvoiceAttachmentAsync(
        Invoice invoice, CancellationToken cancellationToken)
    {
        var filePath = invoice.FilePath;
        if (string.IsNullOrEmpty(filePath))
            return new List<EmailAttachment>();

        var (fileBytes, _, fileStatusCode) = await _fileStorageService.GetFileAsync(filePath, cancellationToken);
        if (fileStatusCode != 200 || fileBytes is null)
            return new List<EmailAttachment>();

        // Named by the invoice number like the download in the application detail; the stored name is a GUID the
        // parent cannot tell apart in the mailbox or on disk (P10).
        var fileName = $"{invoice.InvoiceNumber}{Path.GetExtension(filePath).ToLowerInvariant()}";
        var contentType = GetContentTypeFromPath(filePath);

        return new List<EmailAttachment>
        {
            new()
            {
                FileName = fileName,
                ContentType = contentType,
                Base64Content = Convert.ToBase64String(fileBytes)
            }
        };
    }

    private static string GetContentTypeFromPath(string filePath)
    {
        var extension = Path.GetExtension(filePath)?.ToLowerInvariant();
        return extension switch
        {
            ".pdf" => "application/pdf",
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".doc" => "application/msword",
            ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            _ => "application/octet-stream"
        };
    }
}
