using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tabormat.Application.Models;
using Tabormat.Application.Security;
using Tabormat.Application.Settings;
using Tabormat.Shared;
using Tabormat.Shared.Enums;

namespace Tabormat.Infrastructure.MailboxPolling;

/// <summary>
/// Runs the rounds of the mailboxes that are due (E5, D-100): claims them, downloads each one over its own bounded connection and records how the round
/// ended. A round never throws to the caller: a failure becomes a category on the mailbox (the text of an exception or of a server's answer goes nowhere),
/// and only the host stopping ends a round without a record (the lease is let go so that the mailbox is not held until it runs out).
/// </summary>
internal sealed class MailboxPollingRunner
{
    /// <summary>The notification that a mailbox was switched off is a courtesy: it gets this long, then the round ends without it.</summary>
    private static readonly TimeSpan NotificationTimeout = TimeSpan.FromSeconds(10);

    private readonly IMailboxPollStore _store;
    private readonly IMailboxPollSink _sink;
    private readonly IMailboxConnector _connector;
    private readonly IMailboxDisabledNotifier _notifier;
    private readonly ISecretProtector _secrets;
    private readonly MailboxPollingSettings _settings;
    private readonly ILogger<MailboxPollingRunner> _logger;

    public MailboxPollingRunner(
        IMailboxPollStore store,
        IMailboxPollSink sink,
        IMailboxConnector connector,
        IMailboxDisabledNotifier notifier,
        ISecretProtector secrets,
        IOptions<MailboxPollingSettings> settings,
        ILogger<MailboxPollingRunner> logger)
    {
        _store = store;
        _sink = sink;
        _connector = connector;
        _notifier = notifier;
        _secrets = secrets;
        _settings = settings.Value;
        _logger = logger;
    }

    /// <summary>The number of rounds one call may start: as many as can run at the same time.</summary>
    public int BatchSize => _settings.MaxConcurrency;

    /// <returns>How many mailboxes were downloaded; as many as <see cref="BatchSize"/> means that more may be waiting.</returns>
    public async Task<int> RunDueAsync(CancellationToken cancellationToken)
    {
        // Without the key no password can be read; nothing is due that could be downloaded.
        if (!_secrets.IsConfigured)
        {
            return 0;
        }

        var jobs = await _store.ClaimDueAsync(BatchSize, cancellationToken);
        if (jobs.Count == 0)
        {
            return 0;
        }

        await Parallel.ForEachAsync(
            jobs,
            new ParallelOptions { MaxDegreeOfParallelism = _settings.MaxConcurrency, CancellationToken = cancellationToken },
            async (job, ct) => await RunJobAsync(job, ct));
        return jobs.Count;
    }

    internal async Task RunJobAsync(MailboxPollJob job, CancellationToken hostToken)
    {
        using var round = CancellationTokenSource.CreateLinkedTokenSource(hostToken);
        round.CancelAfter(TimeSpan.FromSeconds(_settings.RoundTimeoutSeconds));

        try
        {
            var connection = ConnectionOf(job);
            var progress = job.Details.Protocol == MailboxProtocol.Pop3
                ? await RunPop3Async(connection, job, round.Token)
                : await RunImapAsync(connection, job, round.Token);

            await _store.CompleteSuccessAsync(job, progress, CancellationToken.None);
            _logger.LogInformation(
                "Mailbox {MailboxId}: {Stored} messages stored, {Skipped} left out as too big{More}",
                job.MailboxId, progress.Stored, progress.SkippedTooLarge, progress.HasMore ? ", more waiting" : string.Empty);
        }
        catch (MailboxRoundSupersededException)
        {
            // The organizer changed or deleted the mailbox during the round, or another instance has it now: what was stored stays, nothing more is written.
            _logger.LogInformation("Mailbox {MailboxId}: the round was overtaken", job.MailboxId);
        }
        catch (OperationCanceledException) when (hostToken.IsCancellationRequested)
        {
            // The host is stopping: the lease goes, the next start takes the mailbox again.
            await ReleaseQuietlyAsync(job);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            await FailAsync(job, ex);
        }
    }

    private MailboxConnection ConnectionOf(MailboxPollJob job)
    {
        var details = job.Details;
        if (details.PasswordCipher is null)
        {
            throw new MailboxPasswordUnavailableException();
        }

        string password;
        try
        {
            password = _secrets.Decrypt(details.PasswordCipher);
        }
        catch (SecretProtectionException)
        {
            throw new MailboxPasswordUnavailableException();
        }

        return new MailboxConnection(details.Protocol, details.Host, details.Port, details.Security, details.Username, password, details.Folder);
    }

    private async Task<MailboxPollProgress> RunImapAsync(MailboxConnection connection, MailboxPollJob job, CancellationToken cancellationToken)
    {
        await using var session = await _connector.OpenImapAsync(connection, cancellationToken);
        return await ImapPollStep.RunAsync(session, job, _sink, _settings, _settings.MaxMessageSizeBytes, cancellationToken);
    }

    private async Task<MailboxPollProgress> RunPop3Async(MailboxConnection connection, MailboxPollJob job, CancellationToken cancellationToken)
    {
        await using var session = await _connector.OpenPop3Async(connection, cancellationToken);
        return await Pop3PollStep.RunAsync(session, job, _sink, _settings, _settings.MaxMessageSizeBytes, cancellationToken);
    }

    private async Task FailAsync(MailboxPollJob job, Exception ex)
    {
        var category = ex switch
        {
            MailboxLocalException => MailboxFailureCategories.LocalError,
            MailboxPasswordUnavailableException => MailboxFailureCategories.PasswordUnavailable,
            _ => MailboxFailureClassifier.Categorize(ex)
        };

        if (ex is MailboxLocalException local)
        {
            // Ours (the disk, the database): the exception is not the organizer's server's text, so it is logged whole.
            _logger.LogError(local.InnerException, "Mailbox {MailboxId}: a step on the platform's side failed", job.MailboxId);
        }
        else
        {
            _logger.LogInformation(
                "Mailbox {MailboxId}: the round failed ({Category}, {Failure})", job.MailboxId, category, MailboxFailureClassifier.Describe(ex));
        }

        bool switchedOff;
        try
        {
            switchedOff = await _store.CompleteFailureAsync(job, category, CancellationToken.None);
        }
        catch (Exception storeFailure) when (storeFailure is not OutOfMemoryException)
        {
            // The database is away: the lease runs out and the mailbox is tried again.
            _logger.LogError("Mailbox {MailboxId}: the outcome of a round could not be written ({ExceptionType})", job.MailboxId, storeFailure.GetType().Name);
            return;
        }

        if (switchedOff)
        {
            _logger.LogWarning("Mailbox {MailboxId}: the download was switched off after {Failures} failures in a row ({Category})", job.MailboxId, _settings.MaxConsecutiveFailures, category);
            await NotifySwitchedOffAsync(job, category);
        }
    }

    // The organizer is told once, when the download goes off (the update that switched it off is the only one that says so). A failure of the notification
    // never undoes it: the banner in the settings of the mail says the same, and only the type of the exception is logged.
    private async Task NotifySwitchedOffAsync(MailboxPollJob job, string category)
    {
        try
        {
            using var timeout = new CancellationTokenSource(NotificationTimeout);
            var outcome = await _notifier.NotifyAsync(job.OrganizerId, category, timeout.Token);
            _logger.LogInformation("Mailbox {MailboxId}: the notification about the switched off download: {Outcome}", job.MailboxId, outcome);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.LogWarning("Mailbox {MailboxId}: the notification about the switched off download failed ({ExceptionType})", job.MailboxId, ex.GetType().Name);
        }
    }

    private async Task ReleaseQuietlyAsync(MailboxPollJob job)
    {
        try
        {
            await _store.ReleaseAsync(job, CancellationToken.None);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.LogWarning("Mailbox {MailboxId}: the lease could not be released ({ExceptionType})", job.MailboxId, ex.GetType().Name);
        }
    }
}

/// <summary>The stored password cannot be read (the key is gone or the text is damaged): only the organizer can fix it, by entering the password again.</summary>
internal sealed class MailboxPasswordUnavailableException : Exception
{
    public MailboxPasswordUnavailableException() : base("The stored mailbox password cannot be read.")
    {
    }
}
