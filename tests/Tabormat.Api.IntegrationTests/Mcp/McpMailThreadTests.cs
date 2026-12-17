using System.Text;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Authz;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Api.Mcp;
using Tabormat.Api.Mcp.Tools;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// An AI client reads a whole conversation (get_mail_thread): what was received and what was sent, in order, with the attachments, a long text to its last character, and it is told when a text is
/// not stored. The e-mails of an application (list_application_emails) carry their real text and lead to the conversation.
/// </summary>
[TestFixture]
public class McpMailThreadTests
{
    private const int LongTextLines = 900;

    private McpReadWorld _world = null!;
    private Guid _thread;
    private Guid _oldInvoiceMail;
    private Guid _longQuestion;
    private Guid _answer;
    private Guid _otherThread;
    private Guid _otherQuestion;

    [OneTimeSetUp]
    public async Task SetUp()
    {
        _world = await McpReadWorld.BuildAsync();
        _thread = Guid.NewGuid();
        _oldInvoiceMail = Guid.NewGuid();
        _answer = Guid.NewGuid();
        var start = DateTime.UtcNow.AddHours(-6);
        _longQuestion = await _world.AddMailOfApplicationAsync(_world.MarkedApplicationId, "rodic@example.test", "Re: Faktura", LongText, email =>
        {
            email.ThreadKey = _thread;
            email.ReceivedAt = start.AddHours(1);
            email.Preview = "Řádek 0";
        });
        _otherThread = Guid.NewGuid();
        _otherQuestion = await _world.AddMailOfApplicationAsync(_world.MarkedApplicationId, "rodic@example.test", "Dotaz", "Krátký dotaz.", email => email.ThreadKey = _otherThread);
        await _world.WithDbAsync(async db =>
        {
            // An e-mail sent before the text was kept, and the answer to the question in the history and in the mailbox: one message.
            db.ApplicationEmailLogs.Add(new ApplicationEmailLog
            {
                Id = _oldInvoiceMail, ApplicationId = _world.MarkedApplicationId, Subject = "Faktura", BodyPreview = "Faktura", EmailType = ApplicationEmailType.Invoice, SentAt = start, ThreadKey = _thread,
            });
            var messageId = Guid.NewGuid();
            db.ApplicationEmailLogs.Add(new ApplicationEmailLog
            {
                Id = Guid.NewGuid(), ApplicationId = _world.MarkedApplicationId, Subject = "Re: Faktura", BodyPreview = "Re: Faktura", BodyText = "Splátky jsou možné.\n\nTábory z.s.",
                AttachmentNames = "splatky.pdf", TemplateCode = "inbox_reply", EmailType = ApplicationEmailType.Custom, SentAt = start.AddHours(2), ThreadKey = _thread, EmailMessageId = messageId,
            });
            db.InboundEmailReplies.Add(new InboundEmailReply
            {
                Id = _answer, InboundEmailId = _longQuestion, Recipient = "rodic@example.test", Subject = "Re: Faktura", Body = "Splátky jsou možné.", SentAt = start.AddHours(2),
                EmailMessageId = messageId, Attachments = [new InboundEmailReplyAttachment { Id = Guid.NewGuid(), FileName = "splatky.pdf", Size = 1200 }],
            });
            await db.SaveChangesAsync();
            return 0;
        });
    }

    [OneTimeTearDown]
    public void TearDown() => _world.Dispose();

    private static string LongText => string.Concat(Enumerable.Range(0, LongTextLines).Select(i => $"Řádek {i}: kdy a kde bude sraz? 😀\n")) + "KONEC";

    private async Task<JsonNode> ThreadAsync(object arguments)
    {
        var reply = await _world.CallAsync(Actor.OrganizerA, "get_mail_thread", arguments);
        Assert.That(McpReadWorld.IsError(reply), Is.False, McpReadWorld.Searchable(reply));
        return McpReadWorld.StructuredOf(reply)!;
    }

    private async Task<string> ErrorAsync(object arguments)
    {
        var reply = await _world.CallAsync(Actor.OrganizerA, "get_mail_thread", arguments);
        Assert.That(McpReadWorld.IsError(reply), Is.True, McpReadWorld.Searchable(reply));
        return McpReadWorld.Searchable(reply);
    }

    [Test]
    public async Task TheWholeConversation_ReceivedAndSent_NewestFirst_EachMessageOnce()
    {
        var thread = await ThreadAsync(new { threadId = _thread });

        var messages = thread["messages"]!.AsArray();
        Assert.That(messages.Select(m => m!["id"]!.GetValue<Guid>()), Is.EqualTo(new[] { _answer, _longQuestion, _oldInvoiceMail }));
        Assert.That(messages.Select(m => m!["direction"]!.GetValue<string>()), Is.EqualTo(new[] { "Sent", "Received", "Sent" }));
        Assert.That(thread["messageCount"]!.GetValue<int>(), Is.EqualTo(3));
        Assert.That(thread["notice"]!.GetValue<string>(), Is.EqualTo(McpUntrusted.Notice));
        Assert.That(messages[0]!["untrustedText"]!.GetValue<string>(), Does.StartWith("Splátky jsou možné."));
        Assert.That(messages[0]!["attachments"]!.AsArray().Select(a => a!["untrustedFileName"]!.GetValue<string>()), Is.EqualTo(new[] { "splatky.pdf" }));
        Assert.That(messages[0]!["answersMessageId"]!.GetValue<Guid>(), Is.EqualTo(_longQuestion));
        Assert.That(messages[1]!["attachments"]!.AsArray().Select(a => a!["untrustedFileName"]!.GetValue<string>()), Is.EqualTo(new[] { "marker-priloha.pdf" }));
        Assert.That(messages.Select(m => m!["applicationId"]!.GetValue<Guid>()), Has.All.EqualTo(_world.MarkedApplicationId));
    }

    [Test]
    public async Task AnEmailWhoseTextIsNotStored_SaysSo()
    {
        var message = (await ThreadAsync(new { threadId = _thread, messageId = _oldInvoiceMail }))["messages"]!.AsArray().Single()!;

        Assert.That(message["textStored"]!.GetValue<bool>(), Is.False);
        Assert.That(message["textNote"]!.GetValue<string>(), Is.EqualTo(McpTextBudget.NotStoredNote));
        Assert.That(message["untrustedText"], Is.Null);
        Assert.That(message["textTruncated"]!.GetValue<bool>(), Is.False);
    }

    [TestCase(null, 4_000)]
    [TestCase("full", 20_000)]
    public async Task ALongText_IsReadByParts_ToTheLastCharacter(string? detail, int limit)
    {
        var first = (await ThreadAsync(new { threadId = _thread, detail }))["messages"]!.AsArray().Single(m => m!["id"]!.GetValue<Guid>() == _longQuestion)!;
        Assert.That(first["textTruncated"]!.GetValue<bool>(), Is.True);
        Assert.That(first["textLength"]!.GetValue<int>(), Is.EqualTo(LongText.Length));
        Assert.That(first["untrustedText"]!.GetValue<string>(), Has.Length.InRange(limit - 1, limit));

        var text = new StringBuilder(first["untrustedText"]!.GetValue<string>());
        for (var next = first["nextTextFrom"]; next is not null;)
        {
            var part = (await ThreadAsync(new { threadId = _thread, messageId = _longQuestion, textFrom = next.GetValue<int>(), detail }))["messages"]!.AsArray().Single()!;
            text.Append(part["untrustedText"]!.GetValue<string>());
            next = part["nextTextFrom"];
            Assert.That(part["textTruncated"]!.GetValue<bool>(), Is.EqualTo(next is not null));
        }

        Assert.That(text.ToString(), Is.EqualTo(LongText));
    }

    // The list of the e-mails of an application names a message by its line of the history; in the conversation the same message is the answer of the mailbox, and a bulk e-mail is one for all its
    // applications. The identifier the assistant has got leads to the message either way.
    [Test]
    public async Task ALongEmailOfAnApplication_IsReadToItsEnd_ByTheIdentifierOfTheListOfItsEmails()
    {
        var applicationId = _world.MarkedApplicationId;
        var sibling = await _world.WithDbAsync(async db =>
        {
            var marked = await db.Applications.AsNoTracking().SingleAsync(a => a.Id == applicationId);
            var other = new CampApplication { Id = Guid.NewGuid(), CampId = marked.CampId, ParentId = marked.ParentId, Status = marked.Status, SubmittedAt = marked.SubmittedAt, CreatedAt = marked.CreatedAt, UpdatedAt = marked.UpdatedAt };
            db.Applications.Add(other);
            var (answerId, bulkId, bulkThread) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
            var sentAt = DateTime.UtcNow.AddHours(-1);
            ApplicationEmailLog Line(Guid application, Guid messageId, Guid thread, string subject) => new()
            {
                Id = Guid.NewGuid(), ApplicationId = application, Subject = subject, BodyPreview = subject, BodyText = LongText, EmailType = ApplicationEmailType.Custom, SentAt = sentAt,
                ThreadKey = thread, EmailMessageId = messageId,
            };
            db.ApplicationEmailLogs.AddRange(
                Line(applicationId, answerId, _otherThread, "Dlouhá odpověď"),
                Line(applicationId, bulkId, bulkThread, "Hromadný e-mail"),
                Line(other.Id, bulkId, bulkThread, "Hromadný e-mail"));
            db.InboundEmailReplies.Add(new InboundEmailReply
            {
                Id = Guid.NewGuid(), InboundEmailId = _otherQuestion, Recipient = "rodic@example.test", Subject = "Dlouhá odpověď", Body = LongText, SentAt = sentAt, EmailMessageId = answerId,
            });
            await db.SaveChangesAsync();
            return other.Id;
        });

        foreach (var (application, subject) in new[] { (applicationId, "Dlouhá odpověď"), (applicationId, "Hromadný e-mail"), (sibling, "Hromadný e-mail") })
        {
            var listed = await _world.CallAsync(Actor.OrganizerA, "list_application_emails", new { applicationId = application });
            Assert.That(McpReadWorld.IsError(listed), Is.False, McpReadWorld.Searchable(listed));
            var item = McpReadWorld.StructuredOf(listed)!["items"]!.AsArray().Single(i => i!["subject"]!.GetValue<string>() == subject)!;
            Assert.That(item["textTruncated"]!.GetValue<bool>(), Is.True);

            var text = new StringBuilder();
            for (int? next = 0; next is not null;)
            {
                var part = (await ThreadAsync(new { threadId = item["threadId"]!.GetValue<Guid>(), messageId = item["id"]!.GetValue<Guid>(), textFrom = next, detail = "full" }))["messages"]!.AsArray().Single()!;
                text.Append(part["untrustedText"]!.GetValue<string>());
                next = part["nextTextFrom"]?.GetValue<int>();
            }

            Assert.That(text.ToString(), Is.EqualTo(LongText), $"{subject} of {application}");
        }
    }

    [Test]
    public async Task ALongConversation_ComesByPages()
    {
        var read = new List<Guid>();
        string? cursor = null;
        do
        {
            var page = await ThreadAsync(new { threadId = _thread, cursor, limit = cursor is null ? 2 : (int?)null });
            read.AddRange(page["messages"]!.AsArray().Select(m => m!["id"]!.GetValue<Guid>()));
            cursor = page["nextCursor"]?.GetValue<string>();
        }
        while (cursor is not null);

        Assert.That(read, Is.EqualTo(new[] { _answer, _longQuestion, _oldInvoiceMail }));
    }

    [Test]
    public async Task WrongArguments_AreRefusedInWords()
    {
        Assert.That(await ErrorAsync(new { threadId = _thread, textFrom = 5 }), Does.Contain(InboxTools.TextFromWithoutMessageText));
        Assert.That(await ErrorAsync(new { threadId = _thread, messageId = _answer, textFrom = -1 }), Does.Contain(InboxTools.BadTextFromText));
        Assert.That(await ErrorAsync(new { threadId = Guid.NewGuid() }), Does.Contain(McpToolResult.NotFoundText));
        Assert.That(await ErrorAsync(new { threadId = _thread, messageId = _world.InboxEmailId }), Does.Contain(McpToolResult.NotFoundText), "a message of another conversation");
    }

    [Test]
    public async Task TheEmailsOfAnApplication_CarryTheirText_AndLeadToTheConversation()
    {
        var reply = await _world.CallAsync(Actor.OrganizerA, "list_application_emails", new { applicationId = _world.MarkedApplicationId });
        Assert.That(McpReadWorld.IsError(reply), Is.False, McpReadWorld.Searchable(reply));
        var items = McpReadWorld.StructuredOf(reply)!["items"]!.AsArray();

        var answer = items.Single(i => i!["subject"]!.GetValue<string>() == "Re: Faktura")!;
        Assert.That(answer["untrustedText"]!.GetValue<string>(), Is.EqualTo("Splátky jsou možné.\n\nTábory z.s."), "what the parent got, the signature included");
        Assert.That(answer["textStored"]!.GetValue<bool>(), Is.True);
        Assert.That(answer["attachmentNames"]!.AsArray().Select(n => n!.GetValue<string>()), Is.EqualTo(new[] { "splatky.pdf" }));
        Assert.That(answer["threadId"]!.GetValue<Guid>(), Is.EqualTo(_thread));

        var old = items.Single(i => i!["id"]!.GetValue<Guid>() == _oldInvoiceMail)!;
        Assert.That(old["textStored"]!.GetValue<bool>(), Is.False);
        Assert.That(old["textNote"]!.GetValue<string>(), Is.EqualTo(McpTextBudget.NotStoredNote));
        Assert.That(items.Where(i => i!["templateCode"]?.GetValue<string>() == "application_confirmed").Select(i => i!["untrustedText"]?.GetValue<string>()), Has.All.Not.Empty, "the e-mails sent by the app keep their text");
    }
}
