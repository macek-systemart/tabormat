using System.Net;
using MimeKit.Cryptography;

namespace Tabormat.Infrastructure.Services.SenderVerification;

/// <summary>
/// SPF <c>check_host</c> (RFC 7208) for the identity of an SMTP session. A seam in front of ARSoft, so that the verification of
/// the sender is tested without DNS and the library can be replaced.
/// </summary>
internal interface ISpfChecker
{
    /// <summary>
    /// Is <paramref name="clientIp"/> allowed to send mail for <paramref name="domain"/>? Throws only when cancelled; every other
    /// problem is a <see cref="SpfStatus.TempError"/> or <see cref="SpfStatus.PermError"/> result.
    /// </summary>
    /// <param name="clientIp">The address of the connecting client (IPv4-mapped IPv6 already unwrapped).</param>
    /// <param name="helo">The name the client gave in HELO/EHLO (for the <c>%{h}</c> macro); may be null.</param>
    /// <param name="domain">The domain whose SPF record is evaluated: the domain of MAIL FROM, or the HELO name for a bounce.</param>
    /// <param name="sender">The full identity (<c>local@domain</c>; <c>postmaster@helo</c> for a bounce).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<SpfCheckResult> CheckAsync(IPAddress clientIp, string? helo, string domain, string sender, CancellationToken cancellationToken);
}
