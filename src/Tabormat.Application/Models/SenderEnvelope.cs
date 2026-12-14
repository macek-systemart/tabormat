using System.Net;

namespace Tabormat.Application.Models;

/// <summary>
/// What the SMTP session of an incoming message says about its sender (D-094): the address of the connecting client, the name it
/// gave in HELO/EHLO and the reverse path of <c>MAIL FROM</c> (empty for a bounce). SPF is evaluated from it. A message that did not
/// come over SMTP (fetched from IMAP/POP3) has no envelope: pass null and SPF is not evaluated.
/// </summary>
public sealed record SenderEnvelope(IPAddress? ClientIp, string? Helo, string? MailFrom);
