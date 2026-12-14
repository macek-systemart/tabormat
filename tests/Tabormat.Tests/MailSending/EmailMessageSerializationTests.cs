using System.Text.Json;
using Tabormat.Application.Models;

namespace Tabormat.Tests.MailSending;

/// <summary>The outbox keeps an e-mail as its JSON: what the JSON holds is what a dump of the database holds.</summary>
[TestFixture]
public class EmailMessageSerializationTests
{
    [Test]
    public void Message_NeverCarriesAPassword_NotEvenTheEncryptedOne()
    {
        var message = new EmailMessage
        {
            To = "rodic@example.com", Subject = "Faktura", Body = "<p>x</p>", OrganizerId = Guid.NewGuid(),
            Transport = new EmailTransport
            {
                Host = "smtp.orlici.example", Port = 587, Username = "tabor@orlici.example", PasswordCipher = "v1.cipher.of.the.password", FromEmail = "tabor@orlici.example"
            }
        };

        var json = JsonSerializer.Serialize(message);

        Assert.Multiple(() =>
        {
            Assert.That(json, Does.Not.Contain("v1.cipher.of.the.password"), "no password of a server in the stored e-mail");
            Assert.That(json, Does.Not.Contain("Transport"));
            Assert.That(json, Does.Not.Contain("smtp.orlici.example"));
        });
    }

    [Test]
    public void TheOrganizer_IsStored_AndComesBack()
    {
        var organizerId = Guid.NewGuid();

        var read = JsonSerializer.Deserialize<EmailMessage>(JsonSerializer.Serialize(new EmailMessage { OrganizerId = organizerId, To = "a@example.com" }))!;

        Assert.That(read.OrganizerId, Is.EqualTo(organizerId));
        Assert.That(read.Transport, Is.Null, "the server is chosen again when the e-mail is sent");
    }

    [Test]
    public void AnOldStoredEmail_WithATransportInItsJson_IsReadWithoutIt()
    {
        // Rows queued before the upgrade have the transport (with the encrypted password) in the payload; it is ignored and the route is decided anew.
        const string json = """{"MessageId":"3f2504e0-4f89-41d3-9a0c-0305e82c3301","To":"rodic@example.com","Subject":"x","Body":"y","Transport":{"Host":"smtp.old.example","Port":587,"PasswordCipher":"v1.old"}}""";

        var read = JsonSerializer.Deserialize<EmailMessage>(json)!;

        Assert.Multiple(() =>
        {
            Assert.That(read.Transport, Is.Null);
            Assert.That(read.OrganizerId, Is.Null);
            Assert.That(read.To, Is.EqualTo("rodic@example.com"));
        });
    }
}
