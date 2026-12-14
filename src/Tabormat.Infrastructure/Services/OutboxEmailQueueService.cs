using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;

namespace Tabormat.Infrastructure.Services;

/// <summary>
/// <see cref="IEmailQueueService"/> nad transactional outboxem: e-mail se uloží do hlavní DB (stejný scoped
/// DbContext jako změna stavu, kterou volající provádí) a odešle ho <see cref="EmailOutboxDispatcher"/> přímo přes SMTP.
/// Výpadek SMTP serveru ani zrušení HTTP požadavku tak e-mail neztratí (gdpr-email#2, #4). Přílohy se ukládají
/// zvlášť (<see cref="EmailOutboxAttachmentSet"/>) a stejné přílohy v rámci jednoho požadavku (hromadný e-mail)
/// jen jednou.
/// </summary>
public class OutboxEmailQueueService : IEmailQueueService
{
    private readonly TabormatDbContext _dbContext;
    private readonly IEmailOutboxSignal _signal;
    private readonly ILogger<OutboxEmailQueueService> _logger;

    // Attachment sets stored by this scope (one request): a bulk e-mail sends the same attachments to everyone.
    private readonly List<StoredAttachmentSet> _storedSets = [];

    private sealed record StoredAttachmentSet(Guid Id, List<(string FileName, string ContentType, string Base64Content)> Attachments);

    public OutboxEmailQueueService(
        TabormatDbContext dbContext,
        IEmailOutboxSignal signal,
        ILogger<OutboxEmailQueueService> logger)
    {
        _dbContext = dbContext;
        _signal = signal;
        _logger = logger;
    }

    public async Task<bool> PublishEmailAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(message.To))
        {
            _logger.LogWarning("Email {TemplateCode} has no recipient, not queued", message.TemplateCode);
            return false;
        }

        if (AnonymizedAccount.IsUndeliverable(message.To))
        {
            // Deleted (anonymized) account: there is nobody to deliver to.
            _logger.LogInformation("Email {TemplateCode} addressed to a deleted account, not queued", message.TemplateCode);
            return false;
        }

        if (message.MessageId == Guid.Empty)
        {
            message.MessageId = Guid.NewGuid();
        }

        var now = DateTime.UtcNow;
        Guid? attachmentSetId = null;
        EmailOutboxAttachmentSet? newSet = null;
        if (message.Attachments.Count > 0)
        {
            attachmentSetId = FindStoredSet(message.Attachments);
            if (attachmentSetId is null)
            {
                newSet = new EmailOutboxAttachmentSet
                {
                    Id = Guid.NewGuid(),
                    Payload = JsonSerializer.Serialize(message.Attachments),
                    CreatedAt = now
                };
                _dbContext.EmailOutboxAttachmentSets.Add(newSet);
                attachmentSetId = newSet.Id;
            }
        }

        var row = new EmailOutboxMessage
        {
            Id = Guid.NewGuid(),
            MessageId = message.MessageId,
            Priority = message.Priority,
            Payload = SerializeWithoutAttachments(message),
            AttachmentSetId = attachmentSetId,
            OrganizerId = message.OrganizerId,
            AttemptCount = 0,
            NextAttemptAt = now,
            CreatedAt = now
        };
        _dbContext.EmailOutboxMessages.Add(row);

        // Not the caller's token: once the business change is decided, an aborted request must not drop the e-mail.
        await _dbContext.SaveChangesAsync(CancellationToken.None);
        // Attachments can take megabytes; do not keep them in the request's change tracker until the request ends.
        _dbContext.Entry(row).State = EntityState.Detached;
        if (newSet is not null)
        {
            _dbContext.Entry(newSet).State = EntityState.Detached;
            _storedSets.Add(new StoredAttachmentSet(newSet.Id,
                message.Attachments.Select(a => (a.FileName, a.ContentType, a.Base64Content)).ToList()));
        }
        // Inside a transaction the row is invisible to the dispatcher until the commit; whoever commits wakes it
        // (UnitOfWork, PasswordResetRequestProcessor). Waking it now would only make it sleep until the next poll.
        if (_dbContext.Database.CurrentTransaction is null)
            _signal.Notify();

        _logger.LogInformation("Email message {MessageId} ({TemplateCode}) stored in outbox",
            message.MessageId, message.TemplateCode);
        return true;
    }

    private Guid? FindStoredSet(List<EmailAttachment> attachments)
    {
        foreach (var set in _storedSets)
        {
            // Ordinal comparison; the bulk e-mail passes the very same strings, which compare by reference.
            if (set.Attachments.Count == attachments.Count &&
                set.Attachments.Zip(attachments).All(p =>
                    p.First.FileName == p.Second.FileName &&
                    p.First.ContentType == p.Second.ContentType &&
                    p.First.Base64Content == p.Second.Base64Content))
            {
                return set.Id;
            }
        }
        return null;
    }

    private static string SerializeWithoutAttachments(EmailMessage message)
    {
        var attachments = message.Attachments;
        message.Attachments = [];
        try
        {
            return JsonSerializer.Serialize(message);
        }
        finally
        {
            message.Attachments = attachments;
        }
    }
}
