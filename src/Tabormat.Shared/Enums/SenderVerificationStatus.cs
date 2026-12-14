using System.Text.Json.Serialization;

namespace Tabormat.Shared.Enums;

/// <summary>
/// Summary of the SPF / DKIM / DMARC check of the sender of an inbound e-mail (D-093, D-094). Only a warning in the UI, never a
/// condition of accepting the message; the details of the checks are in <c>InboundEmail.SenderVerificationDetail</c>. The one
/// enum of the result of <c>ISenderVerifier</c> and of the column of <c>InboundEmail</c> (stored as its name).
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<SenderVerificationStatus>))]
public enum SenderVerificationStatus
{
    /// <summary>The verification did not run or did not finish (disabled, DNS failure, timeout, error), or the message is not checkable (a message from a mailbox of the organizer has no envelope and no client address); the cause is in the detail.</summary>
    Unknown,

    /// <summary>The sender's domain is authenticated: DMARC passed (the domain in the From header signed the message, or sent it from its own server).</summary>
    Verified,

    /// <summary>Nothing proves who sent it and nothing proves a forgery either: the domain publishes no DMARC policy, or none of the checks aligns with the From domain.</summary>
    Unverified,

    /// <summary>DMARC failed (the From domain neither signed the message nor sent it), or a DKIM signature is invalid and nothing else passed.</summary>
    Failed
}
