using System.Buffers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared.Enums;

namespace Tabormat.Infrastructure.MailProcessing;

/// <summary>What of a stored inbound message is not the raw bytes: who it is for and where it came from.</summary>
internal sealed class InboundMessageDraft
{
    public required Guid OrganizerId { get; init; }

    public required InboundMessageSource Source { get; init; }
}

/// <summary>
/// The one way a received message enters the queue of the processing (D-100, E5): the raw bytes as a file, then a row of
/// <see cref="InboundMessage"/> committed to the database. The download of an organizer's own mailbox (IMAP, POP3) goes through it, whichever
/// protocol it came by. When anything fails the file is deleted and the exception goes
/// on: nothing of the attempt is left behind. Signalling the processor is the caller's job (<see cref="IInboundMailSignal"/>), after the commit.
/// </summary>
internal sealed class InboundMessageWriter
{
    private readonly IServiceScopeFactory _scopes;
    private readonly TimeProvider _time;
    private readonly ILogger<InboundMessageWriter> _logger;

    public InboundMessageWriter(IServiceScopeFactory scopes, TimeProvider time, ILogger<InboundMessageWriter> logger)
    {
        _scopes = scopes;
        _time = time;
        _logger = logger;
    }

    /// <param name="draft">What the message is.</param>
    /// <param name="raw">The raw message exactly as it was received (the bytes are the identity of the message, SHA-256 of them is its deduplication).</param>
    /// <param name="inTransaction">
    /// Runs on the same database context after the row was written and before the commit; what it writes is committed with the row, and when it throws
    /// nothing is (the download moves its cursor with the message, so a message is never stored twice because the cursor was not moved, and the cursor
    /// never moves past a message that was not stored). Null = the row alone, without an explicit transaction.
    /// </param>
    /// <exception cref="Exception">Whatever the storage, the database or <paramref name="inTransaction"/> throws, after the file of the attempt was deleted.</exception>
    public async Task<InboundMessage> SaveAsync(
        InboundMessageDraft draft,
        ReadOnlySequence<byte> raw,
        Func<TabormatDbContext, CancellationToken, Task>? inTransaction,
        CancellationToken cancellationToken)
    {
        using var scope = _scopes.CreateScope();
        string? rawPath = null;
        try
        {
            var storage = scope.ServiceProvider.GetRequiredService<IFileStorageService>();
            var repository = scope.ServiceProvider.GetRequiredService<IInboundMailRepository>();

            var receivedAt = _time.GetUtcNow().UtcDateTime;
            rawPath = await storage.SaveRawInboundMailAsync(receivedAt, raw, cancellationToken);

            var message = new InboundMessage
            {
                Id = Guid.NewGuid(),
                OrganizerId = draft.OrganizerId,
                Source = draft.Source,
                Size = raw.Length,
                RawPath = rawPath,
                ReceivedAt = receivedAt,
                Status = InboundMessageStatus.Received,
            };

            if (inTransaction is null)
            {
                await repository.AddMessageAsync(message, cancellationToken);
                await repository.SaveChangesAsync(cancellationToken);
                return message;
            }

            var context = scope.ServiceProvider.GetRequiredService<TabormatDbContext>();
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            await repository.AddMessageAsync(message, cancellationToken);
            await repository.SaveChangesAsync(cancellationToken);
            await inTransaction(context, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return message;
        }
        catch
        {
            // The row never was committed, so the file goes: no cursor of the mailbox has been told it is safe.
            await DeleteRawAsync(scope, rawPath);
            throw;
        }
    }

    private async Task DeleteRawAsync(IServiceScope scope, string? rawPath)
    {
        if (rawPath is null)
        {
            return;
        }

        try
        {
            await scope.ServiceProvider.GetRequiredService<IFileStorageService>().DeleteFileAsync(rawPath, CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Inbound mail: the file of a message that was not stored could not be deleted ({ExceptionType})", ex.GetType().Name);
        }
    }
}
