using Tabormat.Application.Models;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Application;

/// <summary>What the history of an application keeps of an e-mail sent about it: the text the parent got, and never anything that lets whoever reads it in.</summary>
[TestFixture]
public class SentEmailLogTests
{
    private static readonly DateTime SentAt = new(2026, 12, 2, 10, 0, 0, DateTimeKind.Utc);

    private static EmailMessage Message(string html, string template = "invoice_sent") => new()
    {
        TemplateCode = template, To = "jana@example.test", Subject = "Faktura za tábor", Body = html
    };

    private static ApplicationEmailLog Log(EmailMessage message, Guid? threadKey = null, string? preview = null) =>
        SentEmailLog.Create(Guid.NewGuid(), message, ApplicationEmailType.Invoice, SentAt, null, preview, threadKey);

    [Test]
    public void TheText_IsWhatTheTextPartOfTheSentMessageCarries()
    {
        const string html = "<html><head><title>Letní tábor</title></head><body><p>Dobrý den,</p><p>posíláme <b>fakturu</b> na 4&nbsp;500 Kč.</p></body></html>";

        var log = Log(Message(html));

        Assert.Multiple(() =>
        {
            Assert.That(log.BodyText, Is.EqualTo(EmailPlainText.FromHtml(html)));
            Assert.That(log.BodyText, Is.EqualTo("Dobrý den,\nposíláme fakturu na 4 500 Kč."));
            Assert.That(log.BodyPreview, Is.EqualTo("Faktura za tábor"));
        });
    }

    [Test]
    public void AnEmail_StartsItsOwnThread_UnlessItContinuesOne()
    {
        var message = Message("<p>Text</p>");
        var thread = Guid.NewGuid();

        Assert.Multiple(() =>
        {
            Assert.That(Log(message).ThreadKey, Is.EqualTo(message.MessageId));
            Assert.That(Log(message, thread).ThreadKey, Is.EqualTo(thread));
            Assert.That(Log(message).EmailMessageId, Is.EqualTo(message.MessageId));
        });
    }

    [Test]
    public void TheNamesOfTheAttachments_AreKept_NeverTheFiles()
    {
        var message = Message("<p>Text</p>");
        message.Attachments = [new() { FileName = "FV-2026-001.pdf", Base64Content = "AAAA" }, new() { FileName = "pokyny.pdf", Base64Content = "AAAA" }];

        Assert.That(Log(message).AttachmentNames, Is.EqualTo("FV-2026-001.pdf\npokyny.pdf"));
        Assert.That(Log(Message("<p>Text</p>")).AttachmentNames, Is.Empty, "none, which is not the same as not known (null, an older e-mail)");
    }

    [TestCase("https://tabor.example/auth/reset-password#token=SECRET-1")]
    [TestCase("https://tabor.example/auth/verify-email#email=jana%40example.test&amp;code=SECRET-1")]
    [TestCase("http://tabor.example/pripojeni-ai#request=SECRET-1")]
    [TestCase("https://tabor.example/api/mcp/links/SECRET-1")]
    [TestCase("https://tabor.example/api/backups/download/SECRET-1?x=1")]
    [TestCase("https://tabor.example/anything?a=1&amp;token=SECRET-1")]
    public void ALinkWithAToken_IsNotKept_AndTheRestOfTheTextIs(string url)
    {
        var text = Log(Message($"<p>Před odkazem <a href=\"{url}\">Otevřít</a> za odkazem.</p><p>{url}</p>")).BodyText;

        Assert.Multiple(() =>
        {
            Assert.That(text, Does.Not.Contain("SECRET-1"));
            Assert.That(text, Does.StartWith($"Před odkazem Otevřít ({SentEmailLog.RemovedLink}"));
            Assert.That(text, Does.Contain("za odkazem."));
        });
    }

    [TestCase("https://tabor.example/parent/applications/2f1c8c2e-1f0a-4c0e-9d7e-0f3b0a0c1d2e")]
    [TestCase("https://obchod.example/batohy?code=TABOR10")]
    public void AnOrdinaryLink_Stays(string url) => Assert.That(Log(Message($"<p>{url}</p>")).BodyText, Is.EqualTo(url));

    // None of these is sent about an application; were one ever logged to it, its code or its link would be read by everybody who reads the history.
    [TestCase("password-reset")]
    [TestCase("team-invitation")]
    [TestCase("email-verification")]
    [TestCase("registration-existing-account")]
    public void AnEmailOfAnAccount_HasNoTextAtAll(string template) => Assert.That(Log(Message("<p>Váš kód je 482913.</p>", template)).BodyText, Is.Null);

    // The text, the thread and the attachments are filled because every history line is made here: a service that made one by itself would leave them out and nobody would notice.
    [Test]
    public void NothingElseMakesALineOfTheHistory()
    {
        var source = Directory.GetParent(Path.GetDirectoryName(RepositoryFiles.Find("src/Tabormat.Application/DependencyInjection.cs"))!)!.FullName;
        var makers = Directory.GetFiles(source, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(f => System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(f), @"new ApplicationEmailLog\b"))
            .Select(Path.GetFileName);

        Assert.That(makers, Is.Empty);
    }
}
