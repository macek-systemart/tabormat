namespace Tabormat.Application.Security;

/// <summary>Why <see cref="ExternalMailHostPolicy"/> refused a mail server an organizer named.</summary>
public enum MailHostRejection
{
    /// <summary>Empty, too long, not a host name or an IP address (a URL, a path, a port in the host, spaces).</summary>
    InvalidHost,

    /// <summary>A name without a dot (<c>mailpit</c>, <c>postgres</c>), or a name of a private zone (<c>.local</c>, <c>.internal</c>).</summary>
    InternalHostName,

    /// <summary>The port is not one of the standard ports of the protocol.</summary>
    PortNotAllowed,

    /// <summary>The name does not resolve.</summary>
    NotResolvable,

    /// <summary>The name or the IP literal is, or resolves to, a loopback, private, link-local or other non-public address.</summary>
    AddressNotAllowed,

    /// <summary>The public demo connects to no mail server at all (<c>DemoExternalMailHostPolicy</c>): it would be a request to an address a visitor typed.</summary>
    Demo
}

/// <summary>
/// A mail server the platform must not connect to (D-095). The message is fixed text per <see cref="Reason"/> and never holds the
/// host or an address, so the answer to the organizer does not tell what a name resolves to inside the network.
/// </summary>
public sealed class MailHostNotAllowedException(MailHostRejection reason) : Exception(MessageFor(reason))
{
    public MailHostRejection Reason { get; } = reason;

    private static string MessageFor(MailHostRejection reason) => reason switch
    {
        MailHostRejection.InvalidHost => "The mail server host is not a valid host name or IP address.",
        MailHostRejection.InternalHostName => "The mail server host is a name of a private network.",
        MailHostRejection.PortNotAllowed => "The port is not a standard port of this mail protocol.",
        MailHostRejection.NotResolvable => "The mail server host does not resolve.",
        MailHostRejection.AddressNotAllowed => "The mail server host is not a public internet address.",
        MailHostRejection.Demo => "The demo connects to no mail server.",
        _ => "The mail server is not allowed."
    };
}
