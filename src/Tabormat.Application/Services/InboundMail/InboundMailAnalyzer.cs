using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Options;
using MimeKit;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Settings;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Services.InboundMail;

/// <summary>How a stored message was delivered (the columns of <c>InboundMessage</c> that are not the raw message).</summary>
/// <param name="OrganizerId">The organizer whose mailbox the message is in.</param>
/// <param name="Source">The protocol the message was downloaded with.</param>
public sealed record InboundDelivery(Guid OrganizerId, InboundMessageSource Source);

/// <summary>The result of the check of the sender as it is stored: the summary and the JSON of the single checks.</summary>
public sealed record InboundSenderVerification(SenderVerificationStatus Status, string Detail);

/// <summary>
/// What is known of a raw message once it is read (<see cref="InboundMailAnalyzer.Analyze"/>). The parsed message of MimeKit is kept
/// inside, for the verification of the sender and for nothing else: see <see cref="InboundMailAnalyzer.VerifyAsync"/>.
/// </summary>
public sealed class InboundMailAnalysis
{
    internal InboundMailAnalysis(MimeMessage message, ParsedInboundMail mail, InboundMailVerdict verdict, string rawSha256)
    {
        Message = message;
        Mail = mail;
        Verdict = verdict;
        RawSha256 = rawSha256;
    }

    public ParsedInboundMail Mail { get; }

    public InboundMailVerdict Verdict { get; }

    /// <summary>SHA-256 of the raw message as 64 lower-case hex characters.</summary>
    public string RawSha256 { get; }

    internal MimeMessage Message { get; }
}

/// <summary>
/// The steps of the processing of one stored message that do not touch the database, in the order the processor takes them (D-096):
/// <see cref="Analyze"/> (read, parse, the loop rules), then <see cref="VerifyAsync"/> (the sender) and <see cref="RouteAsync"/> (the
/// camp and the application) for a message that is kept.
/// </summary>
public sealed class InboundMailAnalyzer
{
    private readonly ISenderVerifier _verifier;
    private readonly InboundMailRouter _router;
    private readonly InboundMailLimits _limits;
    private readonly IReadOnlyList<string> _systemDomains;

    public InboundMailAnalyzer(
        ISenderVerifier verifier,
        InboundMailRouter router,
        IOptions<MailProcessingSettings> processing)
    {
        _verifier = verifier;
        _router = router;
        _limits = processing.Value.Limits;
        _systemDomains = processing.Value.NormalizedSystemDomains();
    }

    /// <param name="raw">The raw message.</param>
    /// <param name="ownSenderAddress">The sender address of the own SMTP server of the organizer whose mailbox it is (null: none saved); see <see cref="InboundMailRules.Evaluate"/>.</param>
    /// <exception cref="InboundMailRejectedException">The message is no message or breaks a limit of <see cref="MailProcessingSettings"/>.</exception>
    public InboundMailAnalysis Analyze(byte[] raw, string? ownSenderAddress, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(raw);

        var message = InboundMailReader.Read(raw, _limits, cancellationToken);
        // Everything that needs the content of the message is read here, before the sender is verified (D-094).
        var mail = InboundMailParser.Parse(message, _limits);
        var verdict = InboundMailRules.Evaluate(mail, _systemDomains, ownSenderAddress);
        return new InboundMailAnalysis(message, mail, verdict, Convert.ToHexStringLower(SHA256.HashData(raw)));
    }

    /// <summary>
    /// Verifies the sender (D-094). Nothing reads <see cref="InboundMailAnalysis.Message"/> after this call: when the verification runs
    /// into its time limit, work it abandoned may still be reading the message, and the message is not safe to touch from here on.
    /// A verifier that fails nevertheless is an unknown sender, not a lost message.
    /// </summary>
    public async Task<InboundSenderVerification> VerifyAsync(InboundMailAnalysis analysis, CancellationToken cancellationToken = default)
    {
        SenderVerificationResult result;
        try
        {
            // A message downloaded from a mailbox has no SMTP envelope, so there is nothing to check the address of the server against.
            result = await _verifier.VerifyAsync(analysis.Message, null, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            result = SenderVerificationResult.Unknown(SenderVerificationCause.Error, "Odesílatele se nepodařilo ověřit.");
        }

        return Serialize(result);
    }

    /// <summary>
    /// The camp and the application of the message (<see cref="InboundMailRouter"/>); reads only the parsed data. The organizer is the owner of the
    /// mailbox the message was downloaded from, the application comes from <c>In-Reply-To</c> and <c>References</c> (D-100).
    /// </summary>
    public Task<InboundRouting> RouteAsync(InboundMailAnalysis analysis, InboundDelivery delivery, CancellationToken cancellationToken = default) =>
        _router.RouteAsync(delivery.OrganizerId, analysis.Mail.InReplyToIds, analysis.Mail.ReferenceIds, cancellationToken);

    // jsonb refuses a NUL, which JSON allows and System.Text.Json writes as the six characters backslash-u-0-0-0-0. The strings of a
    // result come from the message and from DNS, so they are not trusted to be free of it; a result that cannot be serialized at all
    // is an unknown sender.
    private static InboundSenderVerification Serialize(SenderVerificationResult result)
    {
        try
        {
            var json = JsonSerializer.Serialize(result).Replace("\\u0000", "\\uFFFD", StringComparison.OrdinalIgnoreCase);
            return new InboundSenderVerification(result.Status, json);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var unknown = SenderVerificationResult.Unknown(SenderVerificationCause.Error, "Výsledek ověření odesílatele nelze uložit.");
            return new InboundSenderVerification(unknown.Status, JsonSerializer.Serialize(unknown));
        }
    }
}
