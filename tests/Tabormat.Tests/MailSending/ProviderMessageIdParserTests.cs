using Tabormat.Infrastructure.MailSending;

namespace Tabormat.Tests.MailSending;

/// <summary>
/// The id the SMTP server names in its answer to the end of the message (D-089, D-095). The answer of a server the organizer named is not
/// trusted: only a short id of safe characters is taken.
/// </summary>
[TestFixture]
public class ProviderMessageIdParserTests
{
    // What MailKit's SmtpResponse.ResponseText holds: the text after the status code.
    [TestCase("Ok 0102018e1b2c3d4e-5f6a7b8c-9d0e-1f2a-3b4c-5d6e7f8a9b0c-000000", "0102018e1b2c3d4e-5f6a7b8c-9d0e-1f2a-3b4c-5d6e7f8a9b0c-000000")]
    [TestCase("250 Ok 0102018e1b2c3d4e-000000", "0102018e1b2c3d4e-000000")]
    [TestCase("250 2.0.0 Ok 0102018e1b2c3d4e-000000", "0102018e1b2c3d4e-000000")]
    [TestCase("2.0.0 OK: 0102018e1b2c3d4e-000000", "0102018e1b2c3d4e-000000")]
    [TestCase("  OK 0102018e1b2c3d4e-000000  ", "0102018e1b2c3d4e-000000")]
    [TestCase("2.0.0 Ok: queued as 4B8F1A1234", "4B8F1A1234")]
    [TestCase("OK queued as 4B8F1A1234", "4B8F1A1234")]
    [TestCase("queued as 0e8c1f3a-77", "0e8c1f3a-77")]
    public void Parse_ReadsTheIdOfTheCommonServers(string response, string expected)
    {
        Assert.That(ProviderMessageIdParser.Parse(response), Is.EqualTo(expected));
    }

    // Mailpit, the scripted servers and many MTAs say just "OK": no id.
    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase("OK")]
    [TestCase("2.0.0 OK")]
    [TestCase("2.0.0 OK queued")]
    [TestCase("Ok queued")]
    [TestCase("Message accepted for delivery")]
    [TestCase("Ok short1")]
    [TestCase("Ok 1234567")]
    public void Parse_AnswerWithoutAnId_GivesNull(string? response)
    {
        Assert.That(ProviderMessageIdParser.Parse(response), Is.Null);
    }

    // A word after "Ok" is not an id: an id has a digit.
    [Test]
    public void Parse_WordAfterOk_IsNotAnId()
    {
        Assert.That(ProviderMessageIdParser.Parse("Ok acknowledged"), Is.Null);
    }

    [TestCase("Ok 0102018e1b2c3d4e\r\nX-Injected: 1")]
    [TestCase("Ok 0102018e1b2c3d4e; DROP TABLE")]
    [TestCase("Ok 0102018e1b2c3d4e <script>")]
    [TestCase("Ok 0102018e1b2c3d4e é")]
    // An address is not an id: a server that echoes the recipient must not put it into an event and the database through here.
    [TestCase("2.0.0 Ok: queued as <4B8F1A1234@mx.example.cz>")]
    [TestCase("Ok queued as rodic1@example.com")]
    [TestCase("Ok 4B8F1A1234@mx.example.cz")]
    [TestCase("Ok \"0102018e1b2c3d4e\"")]
    public void Parse_UnsafeCharacters_GiveNull(string response)
    {
        Assert.That(ProviderMessageIdParser.Parse(response), Is.Null);
    }

    [Test]
    public void Parse_LongAnswerOrLongId_GivesNull()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ProviderMessageIdParser.Parse("Ok " + new string('a', 3) + new string('1', 600)), Is.Null, "the answer is over 512 characters");
            Assert.That(ProviderMessageIdParser.Parse("Ok 1" + new string('a', 200)), Is.Null, "the id is over 128 characters");
            Assert.That(ProviderMessageIdParser.Parse("Ok 1" + new string('a', 127)), Is.Not.Null, "the id has exactly 128 characters");
        });
    }
}
