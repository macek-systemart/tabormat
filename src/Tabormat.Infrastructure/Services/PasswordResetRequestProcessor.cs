using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Tabormat.Application.Interfaces;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared.DTOs;

namespace Tabormat.Infrastructure.Services;

public interface IPasswordResetRequestProcessor
{
    /// <summary>Zpracuje nejstarší čekající žádost o reset hesla; vrací false, když žádná nečeká.</summary>
    Task<bool> ProcessNextAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Zpracuje uloženou žádost o reset hesla (<see cref="IPasswordResetRequestStore"/>): pro existující účet vytvoří token
/// a e-mail s odkazem (<see cref="IAuthService.ForgotPasswordAsync"/>), pro neexistující e-mail nic. Token, e-mail
/// v outboxu i označení žádosti jako vyřízené se uloží v jedné transakci, takže restart uprostřed nic neztratí ani
/// nezdvojí. Selhání se zkusí znovu po <see cref="RetryDelay"/> × pokus, po <see cref="MaxAttempts"/> pokusech se
/// žádost vzdá; žádost starší než <see cref="RequestLifetime"/> se už nezpracuje. Vyřízené a prošlé žádosti maže retence.
/// </summary>
public sealed class PasswordResetRequestProcessor : IPasswordResetRequestProcessor
{
    public const int MaxAttempts = 5;

    public static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(1);

    /// <summary>Stejně dlouho platí odkaz z e-mailu; starší žádost by uživatele spíš zmátla.</summary>
    public static readonly TimeSpan RequestLifetime = TimeSpan.FromHours(24);

    private readonly TabormatDbContext _db;
    private readonly IAuthService _authService;
    private readonly IEmailOutboxSignal _outboxSignal;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<PasswordResetRequestProcessor> _logger;

    public PasswordResetRequestProcessor(
        TabormatDbContext db,
        IAuthService authService,
        IEmailOutboxSignal outboxSignal,
        TimeProvider timeProvider,
        ILogger<PasswordResetRequestProcessor> logger)
    {
        _db = db;
        _authService = authService;
        _outboxSignal = outboxSignal;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<bool> ProcessNextAsync(CancellationToken cancellationToken)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var expiredBefore = now - RequestLifetime;

        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
        // SKIP LOCKED: a second API instance (e.g. during a deploy) takes another request, none is processed twice.
        var requests = await _db.PasswordResetRequests
            .FromSql($"""
                SELECT * FROM "PasswordResetRequests"
                WHERE "ProcessedAt" IS NULL AND "NextAttemptAt" <= {now} AND "RequestedAt" > {expiredBefore}
                ORDER BY "NextAttemptAt", "RequestedAt"
                LIMIT 1
                FOR UPDATE SKIP LOCKED
                """)
            .ToListAsync(cancellationToken);
        if (requests.Count == 0)
        {
            return false;
        }

        var request = requests[0];
        try
        {
            await _authService.ForgotPasswordAsync(new ForgotPasswordRequest { Email = request.Email }, cancellationToken);
            request.ProcessedAt = now;
            await _db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            _db.ChangeTracker.Clear();
            await RecordFailureAsync(request.Id, request.AttemptCount + 1, now, ex);
            return true;
        }

        // The outbox row is visible only now that the transaction is committed.
        _outboxSignal.Notify();
        return true;
    }

    private async Task RecordFailureAsync(Guid requestId, int attempt, DateTime now, Exception error)
    {
        var request = await _db.PasswordResetRequests.SingleAsync(r => r.Id == requestId, CancellationToken.None);
        request.AttemptCount = attempt;
        if (attempt >= MaxAttempts)
        {
            request.ProcessedAt = now;
            // E-mailovou adresu do logu nedáváme (osobní údaj).
            _logger.LogError(error, "Žádost o reset hesla {RequestId} se nepodařilo zpracovat ani na {Attempt}. pokus, zpracování ji vzdalo.",
                requestId, attempt);
        }
        else
        {
            request.NextAttemptAt = now + RetryDelay * attempt;
            _logger.LogWarning(error, "Zpracování žádosti o reset hesla {RequestId} selhalo ({Attempt}. pokus), zkusí se znovu.",
                requestId, attempt);
        }
        await _db.SaveChangesAsync(CancellationToken.None);
    }
}
