using MimeKit;
using Tabormat.Application.Models;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Interfaces;

/// <summary>
/// Verifies who really sent an incoming message (D-094): SPF of the SMTP envelope, DKIM signatures and DMARC of the From domain.
/// The result is only a warning for the organizer, never a condition of accepting the message.
/// </summary>
public interface ISenderVerifier
{
    /// <summary>
    /// Verifies the message. Does not throw and does not block processing: DNS failures, timeouts (<c>MailVerification</c> settings)
    /// and any unexpected error come back as <see cref="SenderVerificationStatus.Unknown"/> with the cause. The only exception is
    /// the caller's own cancellation, which surfaces as <see cref="OperationCanceledException"/>.
    /// </summary>
    /// <param name="message">
    /// The parsed message (its headers and body are what the DKIM signatures cover). Its content must stay readable for the whole call:
    /// a message loaded with <c>MimeContentStorage.Source</c> needs its stream open. A body that cannot be read ends as
    /// <see cref="SenderVerificationCause.Error"/>, not as "not signed".
    /// </param>
    /// <param name="envelope">The SMTP envelope; null when the message did not come over SMTP (SPF is then not evaluated).</param>
    /// <param name="cancellationToken">Cancellation token of the caller.</param>
    Task<SenderVerificationResult> VerifyAsync(MimeMessage message, SenderEnvelope? envelope, CancellationToken cancellationToken = default);
}
