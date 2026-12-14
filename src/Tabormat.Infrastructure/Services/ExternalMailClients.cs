using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Net.Pop3;
using MailKit.Net.Smtp;

namespace Tabormat.Infrastructure.Services;

/// <summary>
/// The TLS check of a connection to a server an organizer named (own SMTP, own mailbox; D-095, D-100). The host and the address of the connection passed
/// <c>IExternalMailHostPolicy</c>, but the certificate the server shows can name URLs of its own (the AIA extension: the issuer's certificate, a CRL, an OCSP
/// responder), and the chain builder of the platform fetches them: a request from our network to an address the organizer chose, one the guard never saw
/// (a blind SSRF). So the check fetches nothing: no certificate download, no revocation lookup. The price: a server that does not send its intermediate
/// certificates (and relies on the client to fetch them) fails the check as <c>TlsFailed</c>; the organizer's provider has to send the whole chain.
/// </summary>
internal static class ExternalMailTls
{
    /// <summary>The options the library built for the connection, with a chain policy that never reaches for the network.</summary>
    public static SslClientAuthenticationOptions WithoutNetworkLookups(SslClientAuthenticationOptions options)
    {
        options.CertificateRevocationCheckMode = X509RevocationMode.NoCheck;
        // A new policy for every connection: it is mutable, and its default revocation mode is the online one.
        options.CertificateChainPolicy = new X509ChainPolicy
        {
            DisableCertificateDownloads = true,
            RevocationMode = X509RevocationMode.NoCheck
        };
        return options;
    }
}

/// <summary>The IMAP client of a server an organizer named: the TLS check fetches nothing (<see cref="ExternalMailTls"/>).</summary>
internal sealed class ExternalImapClient : ImapClient
{
    public ExternalImapClient()
    {
        CheckCertificateRevocation = false;
    }

    /// <summary>A client whose reads from the server <paramref name="protocolLogger"/> sees (the budget of the answers of the mailbox).</summary>
    public ExternalImapClient(IProtocolLogger protocolLogger) : base(protocolLogger)
    {
        CheckCertificateRevocation = false;
    }

    protected override SslClientAuthenticationOptions GetSslClientAuthenticationOptions(string host, RemoteCertificateValidationCallback remoteCertificateValidationCallback) =>
        ExternalMailTls.WithoutNetworkLookups(base.GetSslClientAuthenticationOptions(host, remoteCertificateValidationCallback));
}

/// <summary>The POP3 client of a server an organizer named: the TLS check fetches nothing (<see cref="ExternalMailTls"/>).</summary>
internal sealed class ExternalPop3Client : Pop3Client
{
    public ExternalPop3Client()
    {
        CheckCertificateRevocation = false;
    }

    /// <summary>A client whose reads from the server <paramref name="protocolLogger"/> sees (the budget of the answers of the mailbox).</summary>
    public ExternalPop3Client(IProtocolLogger protocolLogger) : base(protocolLogger)
    {
        CheckCertificateRevocation = false;
    }

    protected override SslClientAuthenticationOptions GetSslClientAuthenticationOptions(string host, RemoteCertificateValidationCallback remoteCertificateValidationCallback) =>
        ExternalMailTls.WithoutNetworkLookups(base.GetSslClientAuthenticationOptions(host, remoteCertificateValidationCallback));
}

/// <summary>The SMTP client of a server an organizer named: the TLS check fetches nothing (<see cref="ExternalMailTls"/>).</summary>
internal sealed class ExternalSmtpClient : SmtpClient
{
    public ExternalSmtpClient()
    {
        CheckCertificateRevocation = false;
    }

    protected override SslClientAuthenticationOptions GetSslClientAuthenticationOptions(string host, RemoteCertificateValidationCallback remoteCertificateValidationCallback) =>
        ExternalMailTls.WithoutNetworkLookups(base.GetSslClientAuthenticationOptions(host, remoteCertificateValidationCallback));
}
