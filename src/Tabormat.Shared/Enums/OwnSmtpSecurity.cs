using System.Text.Json.Serialization;

namespace Tabormat.Shared.Enums;

/// <summary>How the connection to the organizer's own SMTP server is secured (D-095, D-097). Both modes need TLS, there is no plain mode.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<OwnSmtpSecurity>))]
public enum OwnSmtpSecurity
{
    /// <summary>TLS from the first byte (port 465).</summary>
    SslOnConnect,

    /// <summary>A required upgrade of a plain connection (ports 587, 25, 2525).</summary>
    StartTls
}
