using System.Text.Json.Serialization;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Models;

/// <summary>
/// The outcome of verifying the sender of an incoming message (D-094), serializable to JSON (enums as names) for
/// <c>InboundEmail.SenderVerification</c>. <see cref="Reason"/> is a short Czech sentence for the UI; the other properties are
/// the detail behind it.
/// </summary>
/// <param name="Status">The summary: see <see cref="SenderVerificationStatus"/>.</param>
/// <param name="Reason">One Czech sentence for the organizer, e.g. "Odesílatel nebyl ověřen: doména gmail.com nepublikuje politiku DMARC."</param>
/// <param name="Cause">Why the status is <see cref="SenderVerificationStatus.Unknown"/>; <see cref="SenderVerificationCause.None"/> otherwise.</param>
/// <param name="Spf">SPF of the SMTP envelope.</param>
/// <param name="Dkim">Every DKIM-Signature of the message that was verified (at most 10), in header order.</param>
/// <param name="Dmarc">DMARC of the domain in the From header.</param>
public sealed record SenderVerificationResult(
    SenderVerificationStatus Status,
    string Reason,
    SenderVerificationCause Cause,
    SpfCheck Spf,
    IReadOnlyList<DkimCheck> Dkim,
    DmarcCheck Dmarc)
{
    /// <summary>A result without any detail: the verification did not run or did not finish.</summary>
    public static SenderVerificationResult Unknown(SenderVerificationCause cause, string reason) =>
        new(SenderVerificationStatus.Unknown, reason, cause,
            new SpfCheck(SpfOutcome.NotEvaluated, null), [], new DmarcCheck(DmarcOutcome.NotEvaluated, null, null, false, false));

    // A value: the synthesized equality would compare the list of signatures by reference.
    public bool Equals(SenderVerificationResult? other) =>
        other is not null
        && Status == other.Status && Reason == other.Reason && Cause == other.Cause
        && Spf == other.Spf && Dmarc == other.Dmarc && Dkim.SequenceEqual(other.Dkim);

    public override int GetHashCode() => HashCode.Combine(Status, Reason, Cause, Spf, Dkim.Count, Dmarc);
}

/// <summary>Why a verification ended as <see cref="SenderVerificationStatus.Unknown"/>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<SenderVerificationCause>))]
public enum SenderVerificationCause
{
    /// <summary>The status is not <see cref="SenderVerificationStatus.Unknown"/>.</summary>
    None,

    /// <summary><c>MailVerification:Enabled</c> is off.</summary>
    Disabled,

    /// <summary>A DNS query needed for the verdict failed temporarily (server unreachable, SERVFAIL).</summary>
    DnsTemporaryFailure,

    /// <summary>The time limit for the whole verification elapsed.</summary>
    Timeout,

    /// <summary>An unexpected error.</summary>
    Error,
}

/// <summary>SPF check of the SMTP envelope: the result and the domain it was evaluated for (MAIL FROM, or HELO for a bounce).</summary>
public sealed record SpfCheck(SpfOutcome Status, string? Domain);

/// <summary>One verified DKIM-Signature: the signing domain (<c>d=</c>), the selector (<c>s=</c>) and the outcome.</summary>
public sealed record DkimCheck(string? Domain, string? Selector, DkimOutcome Status);

/// <summary>
/// DMARC of the From domain. <see cref="Policy"/> is what the domain owner asks for failing mail (<c>p=</c>, or <c>sp=</c> for a
/// subdomain), null without a DMARC record. <see cref="DkimAligned"/> / <see cref="SpfAligned"/>: a passing DKIM signature / SPF check
/// belongs to the From domain.
/// </summary>
public sealed record DmarcCheck(DmarcOutcome Status, DmarcPolicyKind? Policy, string? AuthorDomain, bool DkimAligned, bool SpfAligned);

[JsonConverter(typeof(JsonStringEnumConverter<SpfOutcome>))]
public enum SpfOutcome
{
    /// <summary>SPF was not checked: no SMTP envelope (message from IMAP/POP3) or no usable client address.</summary>
    NotEvaluated,

    /// <summary>The domain publishes no SPF record.</summary>
    None,
    Neutral,
    Pass,
    Fail,
    SoftFail,
    TempError,
    PermError,
}

[JsonConverter(typeof(JsonStringEnumConverter<DkimOutcome>))]
public enum DkimOutcome
{
    Pass,

    /// <summary>The body or the signed headers changed after signing, or the signature is not the one the key makes.</summary>
    Fail,

    /// <summary>A valid signature that local policy rejects (disabled algorithm, a key shorter than the minimum).</summary>
    Policy,

    /// <summary>The public key could not be fetched (temporary DNS failure).</summary>
    TempError,

    /// <summary>A malformed or expired signature, or a missing, revoked or invalid public key.</summary>
    PermError,
}

[JsonConverter(typeof(JsonStringEnumConverter<DmarcOutcome>))]
public enum DmarcOutcome
{
    /// <summary>DMARC was not evaluated (the verification did not finish).</summary>
    NotEvaluated,

    /// <summary>The From domain publishes no DMARC record (or the message has no usable From domain).</summary>
    None,
    Pass,
    Fail,
    TempError,

    /// <summary>Unrecoverable: several From headers, a broken DMARC record and the like.</summary>
    PermError,
}

[JsonConverter(typeof(JsonStringEnumConverter<DmarcPolicyKind>))]
public enum DmarcPolicyKind
{
    None,
    Quarantine,
    Reject,
}
