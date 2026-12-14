using System.Net.Security;
using System.Reflection;
using System.Security.Cryptography.X509Certificates;
using MailKit.Net.Imap;
using MailKit.Net.Pop3;
using MailKit.Net.Smtp;
using InfrastructureClients = Tabormat.Infrastructure.Services;

namespace Tabormat.Tests.MailSecurity;

/// <summary>
/// The TLS check of a connection to a server an organizer named (own SMTP, own mailbox; D-095, D-100). The host passed the guard against the platform's own
/// network, but the certificate the server shows can name URLs of its own (AIA: the issuer's certificate, a CRL, an OCSP responder) and the chain builder
/// fetches them: a blind SSRF the guard never saw. The check of these clients fetches nothing. One case per client, and the stock clients as the control that the default is the opposite.
/// </summary>
[TestFixture]
public class ExternalMailTlsTests
{
    private static readonly RemoteCertificateValidationCallback Callback = (_, _, _, _) => true;

    private static SslClientAuthenticationOptions OptionsOf(object client)
    {
        // The method is protected (MailKit gives it to a subclass); the clients under test override it.
        var method = client.GetType().GetMethod(
            "GetSslClientAuthenticationOptions", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
        return (SslClientAuthenticationOptions)method.Invoke(client, ["mail.orlici.example", Callback])!;
    }

    private static IEnumerable<TestCaseData> ExternalClients()
    {
        yield return new TestCaseData(new InfrastructureClients.ExternalImapClient()).SetName("ExternalImapClient");
        yield return new TestCaseData(new InfrastructureClients.ExternalPop3Client()).SetName("ExternalPop3Client");
        yield return new TestCaseData(new InfrastructureClients.ExternalSmtpClient()).SetName("ExternalSmtpClient");
    }

    [TestCaseSource(nameof(ExternalClients))]
    public void TheCheckOfTheCertificate_FetchesNothing(object client)
    {
        var options = OptionsOf(client);

        Assert.Multiple(() =>
        {
            Assert.That(options.CertificateChainPolicy, Is.Not.Null, "the policy of the platform is replaced by one that cannot reach the network");
            Assert.That(options.CertificateChainPolicy!.DisableCertificateDownloads, Is.True, "no AIA download of the issuer's certificate");
            Assert.That(options.CertificateChainPolicy.RevocationMode, Is.EqualTo(X509RevocationMode.NoCheck), "no CRL, no OCSP");
            Assert.That(options.CertificateRevocationCheckMode, Is.EqualTo(X509RevocationMode.NoCheck));
            Assert.That(options.TargetHost, Is.EqualTo("mail.orlici.example"), "the name the certificate is checked against stays");
            Assert.That(options.RemoteCertificateValidationCallback, Is.SameAs(Callback), "the validation of the library stays");
        });
    }

    [TestCaseSource(nameof(ExternalClients))]
    public void EveryConnectionGetsAPolicyOfItsOwn(object client)
    {
        // The policy is mutable: one that was shared could be changed by one connection for all the others.
        var first = OptionsOf(client).CertificateChainPolicy;
        var second = OptionsOf(client).CertificateChainPolicy;

        Assert.That(second, Is.Not.SameAs(first));
    }

    private static IEnumerable<TestCaseData> StockClients()
    {
        yield return new TestCaseData(new ImapClient()).SetName("ImapClient");
        yield return new TestCaseData(new Pop3Client()).SetName("Pop3Client");
        yield return new TestCaseData(new SmtpClient()).SetName("SmtpClient");
    }

    [TestCaseSource(nameof(StockClients))]
    public void TheStockClient_ChecksRevocationOnline_ThatIsWhatTheExternalClientsReplace(object client)
    {
        var options = OptionsOf(client);

        Assert.That(options.CertificateRevocationCheckMode, Is.EqualTo(X509RevocationMode.Online));
    }
}
