using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Settings;
using Tabormat.Shared.Enums;

namespace Tabormat.Infrastructure.MailboxPolling;

/// <summary>
/// The test of an organizer's own mailbox (E5, D-100): it connects exactly as the download does (<see cref="IMailboxConnector"/>), so a passed test means
/// the download can read the mailbox too, opens the folder, counts the messages and, for a mailbox that is just being enabled, notes where the download
/// starts. The text the server answers never leaves here: the log gets the category and the type of the failure, the caller the category.
/// </summary>
internal sealed class MailKitMailboxTester : IMailboxTester
{
    /// <summary>
    /// A limit for the whole test, so a server that answers every command just in time cannot hold the request. Under the 60 s of the reverse proxy
    /// (nginx <c>proxy_read_timeout</c> by default): a test that ran into it would answer 504 and the organizer would never learn why; the same 45 s as the test of the own SMTP.
    /// </summary>
    public static readonly TimeSpan TotalTimeout = TimeSpan.FromSeconds(45);

    private readonly IMailboxConnector _connector;
    private readonly MailboxPollingSettings _settings;
    private readonly ILogger<MailKitMailboxTester> _logger;

    public MailKitMailboxTester(IMailboxConnector connector, IOptions<MailboxPollingSettings> settings, ILogger<MailKitMailboxTester> logger)
    {
        _connector = connector;
        _settings = settings.Value;
        _logger = logger;
    }

    public async Task<MailboxTestResult> TestAsync(MailboxConnection connection, bool includeBaseline, CancellationToken cancellationToken = default)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TotalTimeout);

        try
        {
            return connection.Protocol == MailboxProtocol.Pop3
                ? await TestPop3Async(connection, includeBaseline, deadline.Token)
                : await TestImapAsync(connection, includeBaseline, deadline.Token);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            var category = MailboxFailureClassifier.Categorize(ex);
            _logger.LogInformation("The mailbox test failed ({Category}, {Failure})", category, MailboxFailureClassifier.Describe(ex));
            return MailboxTestResult.Failed(category);
        }
    }

    private async Task<MailboxTestResult> TestImapAsync(MailboxConnection connection, bool includeBaseline, CancellationToken cancellationToken)
    {
        await using var session = await _connector.OpenImapAsync(connection, cancellationToken);
        if (!includeBaseline)
        {
            return MailboxTestResult.Passed(session.Folder.Count, null);
        }

        // Everything the folder holds now is old: the starting point is the last UID there is. UIDNEXT says it without a command; a server that does
        // not say it is asked.
        var lastUid = session.Folder.UidNext is { } next ? next - 1 : await session.LastUidAsync(cancellationToken) ?? 0;
        return MailboxTestResult.Passed(session.Folder.Count, new MailboxBaseline(session.Folder.UidValidity, lastUid, []));
    }

    private async Task<MailboxTestResult> TestPop3Async(MailboxConnection connection, bool includeBaseline, CancellationToken cancellationToken)
    {
        await using var session = await _connector.OpenPop3Async(connection, cancellationToken);
        var messages = await session.ListAsync(_settings.Pop3MaxMessages, cancellationToken);
        var baseline = includeBaseline
            ? new MailboxBaseline(null, null, messages.Select(m => m.Uidl).ToList())
            : null;
        return MailboxTestResult.Passed(messages.Count, baseline);
    }
}
