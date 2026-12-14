using System.Security.Cryptography;
using System.Text;
using MimeKit;
using MimeKit.Cryptography;

namespace Tabormat.Tests.TestDoubles;

/// <summary>
/// DKIM-signed test messages and the public key record that goes with them. The key is generated at run time (a secret in the
/// repository would trip the gate) and shared by the whole run: generating 2048 bits costs a moment. Only its exported text is
/// shared (fixtures run in parallel, an <see cref="RSA"/> instance is not documented as thread-safe).
/// </summary>
public static class DkimTestMail
{
    private static readonly Lazy<(string PublicKey, string PrivateKeyPem)> Key = new(() =>
    {
        using var rsa = RSA.Create(2048);
        return (Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo()), rsa.ExportRSAPrivateKeyPem());
    });

    /// <summary>The TXT record of the selector: <c>v=DKIM1; k=rsa; p=…</c>.</summary>
    public static string KeyRecord => $"v=DKIM1; k=rsa; p={Key.Value.PublicKey}";

    /// <summary>The DNS name the verifier asks for the key of <paramref name="selector"/>.</summary>
    public static string KeyName(string selector, string domain) => $"{selector}._domainkey.{domain}";

    /// <summary>A plain message from <paramref name="from"/>, as the raw text a SMTP server would have stored.</summary>
    public static string Unsigned(string from = "parent@example.test", string body = "Hello, I am registering my child for the camp.") =>
        string.Join("\r\n",
            $"From: <{from}>",
            "To: <kancelar@example.test>",
            "Subject: Prihlaska",
            "Date: Wed, 02 Dec 2026 10:00:00 +0000",
            "Message-ID: <test-1@example.test>",
            "MIME-Version: 1.0",
            "Content-Type: text/plain; charset=utf-8",
            "Content-Transfer-Encoding: 8bit",
            "",
            body,
            "");

    /// <summary>
    /// The same message signed with <see cref="KeyRecord"/>'s key, once per entry of <paramref name="signatures"/> (domain, selector),
    /// as the raw text. Signed after parsing, like a real sender would sign what it sends.
    /// </summary>
    public static string Signed(
        string from = "parent@example.test",
        DkimSignatureAlgorithm algorithm = DkimSignatureAlgorithm.RsaSha256,
        params (string Domain, string Selector)[] signatures)
    {
        if (signatures.Length == 0)
        {
            signatures = [("example.test", "s1")];
        }

        var message = Parse(Unsigned(from));
        message.Prepare(EncodingConstraint.SevenBit);
        HeaderId[] headers = [HeaderId.From, HeaderId.To, HeaderId.Subject, HeaderId.Date, HeaderId.MessageId];
        foreach (var (domain, selector) in signatures)
        {
            using var privateKey = new MemoryStream(Encoding.ASCII.GetBytes(Key.Value.PrivateKeyPem));
            var signer = new DkimSigner(privateKey, domain, selector, algorithm)
            {
                HeaderCanonicalizationAlgorithm = DkimCanonicalizationAlgorithm.Relaxed,
                BodyCanonicalizationAlgorithm = DkimCanonicalizationAlgorithm.Relaxed,
            };
            signer.Sign(message, headers);
        }

        using var raw = new MemoryStream();
        message.WriteTo(raw);
        return Encoding.UTF8.GetString(raw.ToArray());
    }

    public static MimeMessage Parse(string raw) => MimeMessage.Load(new MemoryStream(Encoding.UTF8.GetBytes(raw)));
}
