using Bunit;
using NUnit.Framework;
using Tabormat.Frontend.Components.Organizer.Inbox;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Components.Organizer.Inbox;

/// <summary>The answers the organizer sent to an e-mail of the mailbox, shown under that e-mail (B-282, D-103).</summary>
[TestFixture]
public class InboxSentRepliesTests
{
    private BunitContext _ctx = null!;

    [SetUp]
    public void SetUp() => _ctx = new BunitContext();

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private static InboxSentReplyResponse Reply(Action<InboxSentReplyResponse>? customize = null)
    {
        var reply = new InboxSentReplyResponse
        {
            Id = Guid.NewGuid(),
            SentAt = new DateTime(2026, 12, 2, 8, 30, 0, DateTimeKind.Utc),
            Recipient = "matka@rodic.test",
            Subject = "Re: Potvrzení od lékaře",
            Body = "Dobrý den,\nděkujeme, potvrzení jsme přijali.",
            DeliveryStatus = EmailDeliveryStatus.Sent,
        };
        customize?.Invoke(reply);
        return reply;
    }

    private IRenderedComponent<InboxSentReplies> Render(params InboxSentReplyResponse[] replies) =>
        _ctx.Render<InboxSentReplies>(p => p.Add(x => x.Replies, replies.ToList()));

    [Test]
    public void WithoutReplies_ShowsNothing()
    {
        var cut = Render();

        Assert.That(cut.FindAll("[data-inbox-replies]"), Is.Empty);
    }

    [Test]
    public void ShowsWhoItWentTo_WhenInPragueTime_TheSubjectAndTheText()
    {
        var cut = Render(Reply());

        var item = cut.Find("[data-inbox-reply-item]");
        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-replies] h2").TextContent, Is.EqualTo("Odeslané odpovědi"));
            Assert.That(item.QuerySelector("[data-inbox-reply-recipient]")!.TextContent, Is.EqualTo("matka@rodic.test"));
            Assert.That(item.QuerySelector("[data-inbox-reply-sent-at]")!.TextContent, Is.EqualTo("02.12.2026 09:30"));
            Assert.That(item.QuerySelector("[data-inbox-reply-subject]")!.TextContent, Is.EqualTo("Re: Potvrzení od lékaře"));
            Assert.That(item.QuerySelector("[data-inbox-reply-body]")!.TextContent, Is.EqualTo("Dobrý den,\nděkujeme, potvrzení jsme přijali."));
        });
    }

    // In the conversation of an application (B-292) the replies stand inside its card, under its h2: no card in a card, and an h3.
    [Test]
    public void Embedded_HasNoCardOfItsOwn_AndAnH3()
    {
        var cut = _ctx.Render<InboxSentReplies>(p => p.Add(x => x.Replies, [Reply()]).Add(x => x.Embedded, true));

        var section = cut.Find("[data-inbox-replies]");
        Assert.Multiple(() =>
        {
            Assert.That(section.QuerySelector("h3")!.TextContent, Is.EqualTo("Odeslané odpovědi"));
            Assert.That(section.QuerySelector("h2"), Is.Null);
            Assert.That(section.ClassList, Does.Not.Contain("bg-bg-card").And.Not.Contain("shadow-sm"));
            Assert.That(section.GetAttribute("aria-labelledby"), Is.EqualTo(section.QuerySelector("h3")!.Id));
        });
    }

    [Test]
    public void OnItsOwn_IsACardWithAnH2()
    {
        var cut = Render(Reply());

        Assert.That(cut.Find("[data-inbox-replies]").ClassList, Does.Contain("bg-bg-card"));
        Assert.That(cut.FindAll("[data-inbox-replies] h3"), Is.Empty);
    }

    // What the organizer typed is plain text: it is shown as text, whatever it looks like.
    [Test]
    public void TheText_IsShownAsText_NotAsMarkup()
    {
        const string text = "<script>alert(1)</script><b>tučně</b>";

        var cut = Render(Reply(r => r.Body = text));

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-reply-body]").TextContent, Is.EqualTo(text));
            Assert.That(cut.FindAll("[data-inbox-reply-body] script, [data-inbox-reply-body] b"), Is.Empty);
        });
    }

    [Test]
    public void SeveralReplies_AreListedInTheOrderTheyCome()
    {
        var cut = Render(Reply(r => r.Subject = "První"), Reply(r => r.Subject = "Druhá"));

        Assert.That(cut.FindAll("[data-inbox-reply-subject]").Select(s => s.TextContent), Is.EqualTo(new[] { "První", "Druhá" }));
    }

    [TestCase(EmailDeliveryStatus.Queued, "Předáno k odeslání")]
    [TestCase(EmailDeliveryStatus.Sent, "Odesláno")]
    [TestCase(EmailDeliveryStatus.SentViaOwnSmtp, "Odesláno z vašeho serveru")]
    [TestCase(EmailDeliveryStatus.SentViaFallback, "Odesláno přes server instalace")]
    [TestCase(EmailDeliveryStatus.Failed, "Neodesláno")]
    [TestCase(EmailDeliveryStatus.Demo, "Ukázka – neodesláno")]
    public void ShowsWhatBecameOfTheEmail_InTheWordsOfTheHistoryOfApplications(EmailDeliveryStatus status, string text)
    {
        var cut = Render(Reply(r => r.DeliveryStatus = status));

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-reply-status]").TextContent.Trim(), Is.EqualTo(text));
            Assert.That(cut.Find("[data-inbox-reply-item]").GetAttribute("data-delivery-status"), Is.EqualTo(status.ToString()));
        });
    }

    [TestCase(EmailDeliveryStatus.Failed, "E-mail se nepodařilo odeslat")]
    [TestCase(EmailDeliveryStatus.SentViaFallback, "Váš poštovní server selhal")]
    public void AFailureOrAFallback_SaysWhatToDo(EmailDeliveryStatus status, string hint)
    {
        var cut = Render(Reply(r => r.DeliveryStatus = status));

        Assert.That(cut.Find("[data-inbox-reply-hint]").TextContent, Does.Contain(hint));
    }

    [Test]
    public void AReplyThatIsSent_NeedsNoHint()
    {
        var cut = Render(Reply());

        Assert.That(cut.FindAll("[data-inbox-reply-hint]"), Is.Empty);
    }

    [Test]
    public void TheFiles_AreListedWithTheirSize_AndAReplyWithoutFilesHasNoList()
    {
        var withFiles = Reply(r => r.Attachments = [new() { FileName = "potvrzeni.pdf", Size = 2048 }, new() { FileName = "foto.jpg", Size = 3 * 1024 * 1024 }]);
        var cut = Render(withFiles, Reply());

        var lists = cut.FindAll("[data-inbox-reply-attachments-sent]");
        Assert.Multiple(() =>
        {
            Assert.That(lists, Has.Count.EqualTo(1));
            Assert.That(lists[0].GetAttribute("aria-label"), Is.EqualTo("Přílohy odpovědi"));
            Assert.That(lists[0].TextContent, Does.Contain("potvrzeni.pdf (2,0 KB)"));
            Assert.That(lists[0].TextContent, Does.Contain("foto.jpg (3,0 MB)"));
        });
    }
}
