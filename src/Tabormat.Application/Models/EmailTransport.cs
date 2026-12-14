using System.Text.Json.Serialization;

namespace Tabormat.Application.Models;

/// <summary>
/// The organizer's own SMTP server for one e-mail (D-095), as the dispatcher reads it from the mail settings when it sends
/// (<see cref="OrganizerMailSettingsRules.ToTransport"/>); <c>null</c> in <see cref="EmailMessage.Transport"/> = the SMTP server of the instance.
/// The password is the <c>SecretProtector</c> text (<see cref="PasswordCipher"/>), decrypted only at the moment of the connection.
/// </summary>
public class EmailTransport
{
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; }
    public EmailTransportSecurity Security { get; set; }

    /// <summary>Login name; empty = the server needs no login (<see cref="PasswordCipher"/> is then ignored).</summary>
    public string Username { get; set; } = string.Empty;

    /// <summary>The password as <c>SecretProtector.Encrypt</c> wrote it (<c>v1.{keyId}.{nonce}.{ciphertext}.{tag}</c>).</summary>
    public string PasswordCipher { get; set; } = string.Empty;

    /// <summary>The organizer's sender address on that server (From of the e-mail and the envelope sender).</summary>
    public string FromEmail { get; set; } = string.Empty;

    public string? FromName { get; set; }
}

/// <summary>
/// How the connection to the organizer's server is secured. Both modes need TLS, there is no plain mode: <c>SslOnConnect</c> is TLS from
/// the first byte (port 465), <c>StartTls</c> is a required upgrade of a plain connection (587, 25, 2525); a server that does not offer
/// it fails the attempt, so the password is never sent in the clear. On the wire the name is written, not the number.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum EmailTransportSecurity
{
    SslOnConnect,
    StartTls
}
