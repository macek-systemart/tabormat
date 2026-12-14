using System.Collections.Concurrent;
using MimeKit;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests.Infrastructure;

/// <summary>
/// The sender verification of the processing tests: no DNS (the real one would query the test domains), and a test decides what it
/// does (answer, wait, fail). It records every call: the Message-ID of the message and the envelope it was given.
/// </summary>
public sealed class ScriptedSenderVerifier : ISenderVerifier
{
    public static readonly SenderVerificationResult Verified = new(
        SenderVerificationStatus.Verified,
        "Odesílatel ověřen: zpráva prošla kontrolou DMARC domény example.test (podpis DKIM).",
        SenderVerificationCause.None,
        new SpfCheck(SpfOutcome.NotEvaluated, null),
        [new DkimCheck("example.test", "s1", DkimOutcome.Pass)],
        new DmarcCheck(DmarcOutcome.Pass, DmarcPolicyKind.Reject, "example.test", true, false));

    /// <summary>A result of the given status (<see cref="Verified"/> for Verified); the detail is only as much as the tests need.</summary>
    public static SenderVerificationResult WithStatus(SenderVerificationStatus status) =>
        status == SenderVerificationStatus.Verified
            ? Verified
            : new SenderVerificationResult(
                status,
                $"Scripted result: {status}.",
                SenderVerificationCause.None,
                new SpfCheck(SpfOutcome.NotEvaluated, null),
                [],
                new DmarcCheck(status == SenderVerificationStatus.Failed ? DmarcOutcome.Fail : DmarcOutcome.None, null, "example.test", false, false));

    /// <summary>What a call does; null answers <see cref="Verified"/>.</summary>
    public Func<MimeMessage, SenderEnvelope?, CancellationToken, Task<SenderVerificationResult>>? Handler { get; set; }

    public ConcurrentQueue<(string? MessageId, SenderEnvelope? Envelope)> Calls { get; } = new();

    public Task<SenderVerificationResult> VerifyAsync(MimeMessage message, SenderEnvelope? envelope, CancellationToken cancellationToken = default)
    {
        Calls.Enqueue((message.MessageId, envelope));
        return Handler is null ? Task.FromResult(Verified) : Handler(message, envelope, cancellationToken);
    }
}
