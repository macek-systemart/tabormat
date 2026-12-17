using AngleSharp.Dom;
using Bunit;
using Fluxor;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Organizer.Inbox;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.Inbox;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Components.Organizer.Inbox;

/// <summary>A conversation: what is open, what opening a message does, the older pages, whom the reply answers, the assignment; in the mailbox and in the tab of an application.</summary>
[TestFixture]
public class MailThreadConversationTests
{
    private static readonly Guid OlderId = Guid.Parse("23232323-2323-2323-2323-232323232323");
    private static readonly Guid OldestId = Guid.Parse("24242424-2424-2424-2424-242424242424");

    private BunitContext _ctx = null!;
    private InboxDetailApiClient _api = null!;
    private FakeInboxReplyClient _replies = null!;
    private RecordingDispatcher _dispatcher = null!;
    private FakeNotificationService _notifications = null!;
    private FakeFileDownloadService _downloads = null!;
    private List<MailThreadResponse> _changes = null!;
    private List<Guid> _deleted = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _api = new InboxDetailApiClient();
        _replies = new FakeInboxReplyClient();
        _dispatcher = new RecordingDispatcher();
        _notifications = new FakeNotificationService();
        _downloads = new FakeFileDownloadService();
        _changes = [];
        _deleted = [];
        _ctx.Services.AddSingleton<ITabormatApiClient>(_api);
        _ctx.Services.AddSingleton<IInboxReplyClient>(_replies);
        _ctx.Services.AddSingleton<IDispatcher>(_dispatcher);
        _ctx.Services.AddSingleton<INotificationService>(_notifications);
        _ctx.Services.AddSingleton<IFileDownloadService>(_downloads);
        _ctx.Services.AddSingleton<TimeProvider>(new Microsoft.Extensions.Time.Testing.FakeTimeProvider(new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero)));
        // What scrolls and what moves a lost focus is the browser's: e2e.
        _ctx.JSInterop.SetupVoid("Tabormat.revealIfBelow", _ => true).SetVoidResult();
        _ctx.JSInterop.SetupVoid("Tabormat.focusIfLost", _ => true).SetVoidResult();
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    /// <summary>The conversation of the mailbox, opened at the newest message unless the test says another one.</summary>
    private IRenderedComponent<MailThreadConversation> RenderMailbox(InboxMessageDetailResponse? linked = null) => _ctx.Render<MailThreadConversation>(p => p
        .Add(x => x.OrganizerId, InboxDetail.OrganizerId)
        .Add(x => x.ThreadId, InboxDetail.ThreadId)
        .Add(x => x.Linked, linked ?? _api.Detail)
        .Add(x => x.OnChanged, EventCallback.Factory.Create<MailThreadResponse>(this, _changes.Add))
        .Add(x => x.OnMessageDeleted, EventCallback.Factory.Create<Guid>(this, _deleted.Add)));

    /// <summary>The same conversation under its line in the tab of an application.</summary>
    private IRenderedComponent<MailThreadConversation> RenderInTab() => _ctx.Render<MailThreadConversation>(p => p
        .Add(x => x.OrganizerId, InboxDetail.OrganizerId)
        .Add(x => x.ThreadId, InboxDetail.ThreadId)
        .Add(x => x.ApplicationId, InboxDetail.ApplicationId)
        .Add(x => x.OnChanged, EventCallback.Factory.Create<MailThreadResponse>(this, _changes.Add)));

    private static InboxMessageDetailResponse Email(Guid id, DateTime receivedAt, Action<InboxMessageDetailResponse>? customize = null) => InboxDetail.Message(m =>
    {
        m.Id = id;
        m.ReceivedAt = receivedAt;
        m.TextBody = "Starší dotaz";
        customize?.Invoke(m);
    });

    private static InboxMessageDetailResponse Older(Action<InboxMessageDetailResponse>? customize = null) =>
        Email(OlderId, new DateTime(2026, 11, 20, 9, 0, 0, DateTimeKind.Utc), customize);

    private static IElement MessageOf(IRenderedComponent<MailThreadConversation> cut, Guid id) => cut.Find($"[data-message-id='{id}']");

    private static string[] Ids(IRenderedComponent<MailThreadConversation> cut, string selector = "[data-thread-message]") =>
        [.. cut.FindAll(selector).Select(m => m.GetAttribute("data-message-id")!)];

    private static void Toggle(IRenderedComponent<MailThreadConversation> cut, Guid id) => cut.Find($"[data-message-id='{id}'] [data-thread-message-toggle]").Click();

    private int FocusCalls => _ctx.JSInterop.Invocations.Count(i => i.Identifier == "Blazor._internal.domWrapper.focus");

    private static InboxReplyDraftResponse AiDraft(string body = "Dobrý den, děkujeme.") => new()
    {
        Body = body, ClientName = "Claude", CreatedAt = new DateTime(2026, 12, 5, 9, 0, 0, DateTimeKind.Utc), UpdatedAt = new DateTime(2026, 12, 5, 9, 0, 0, DateTimeKind.Utc),
    };

    // ===== What is shown =====

    [Test]
    public void TheMessages_StandInTheOrderTheyCame_AndOnlyTheNewestIsOpen()
    {
        _api.Others.Add(Older(m => m.Replies = [InboxDetail.SentReply(r => r.SentAt = new DateTime(2026, 11, 21, 9, 0, 0, DateTimeKind.Utc))]));

        var cut = RenderMailbox();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-thread-message]").Select(m => m.GetAttribute("data-direction")), Is.EqualTo(new[] { "incoming", "outgoing", "incoming" }));
            Assert.That(Ids(cut)[^1], Is.EqualTo(InboxDetail.EmailId.ToString()), "the newest is the last, right above the reply");
            Assert.That(Ids(cut, "[data-expanded='true']"), Is.EqualTo(new[] { InboxDetail.EmailId.ToString() }));
            Assert.That(_api.DetailReads, Is.Empty, "the page has read the e-mail already");
            Assert.That(_changes, Has.Count.EqualTo(1), "the page learns about the conversation");
        });
    }

    [Test]
    public void AnAnswerOfTheOrganizer_IsOneMessage()
    {
        _api.Detail = InboxDetail.Message(m => m.Replies = [InboxDetail.SentReply()]);

        var cut = RenderMailbox();

        Assert.That(cut.FindAll("[data-thread-message]"), Has.Count.EqualTo(2));
        Assert.That(cut.FindAll("[data-inbox-text]").Count(t => t.TextContent.Contains("potvrzení jsme přijali")), Is.EqualTo(1));
    }

    [Test]
    public void ALoadFailure_OfTheConversation_ShowsTheEmailItself_AndSaysTheRestIsMissing()
    {
        _api.Detail = InboxDetail.Message(m => m.Replies = [InboxDetail.SentReply()]);
        _api.Others.Add(Older());
        _api.ThreadError = new HttpRequestException("offline");
        var cut = RenderMailbox();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-inline-error]"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("[data-thread-message]"), Has.Count.EqualTo(2), "the e-mail of the address and the answer to it are known");
            Assert.That(cut.FindAll("[data-inbox-reply]"), Has.Count.EqualTo(1), "it can be answered");
        });

        _api.ThreadError = null;
        cut.Find("[data-inline-error] button").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-inline-error]"), Is.Empty);
            Assert.That(cut.FindAll("[data-thread-message]"), Has.Count.EqualTo(3));
        });
    }

    // ===== Opening a message =====

    [Test]
    public void OpeningAnUnreadMessage_ReadsTheWholeEmail_MarksItRead_AndTheNumberInTheMenuFollows()
    {
        _api.Others.Add(Older(m => m.IsRead = false));
        var cut = RenderMailbox();
        Assert.Multiple(() =>
        {
            Assert.That(_api.UpdatedIds, Is.Empty, "a message that is not open is not read");
            Assert.That(MessageOf(cut, OlderId).QuerySelector("[data-thread-message-unread]"), Is.Not.Null);
        });

        Toggle(cut, OlderId);

        Assert.Multiple(() =>
        {
            Assert.That(_api.DetailReads, Is.EqualTo(new[] { OlderId }));
            Assert.That(_api.UpdatedIds, Is.EqualTo(new[] { OlderId }));
            Assert.That(MessageOf(cut, OlderId).QuerySelector("[data-thread-message-unread]"), Is.Null);
            Assert.That(MessageOf(cut, OlderId).QuerySelector("[data-inbox-attachment]"), Is.Not.Null, "its own attachments");
            Assert.That(_changes[^1].Thread.UnreadCount, Is.Zero);
            Assert.That(_dispatcher.OfType<InboxUnreadCountRequestedAction>().Count(a => a.Force), Is.EqualTo(1));
        });

        Toggle(cut, OlderId);
        Toggle(cut, OlderId);

        Assert.That((_api.DetailReads.Count, _api.UpdatedIds.Count), Is.EqualTo((1, 1)), "opened again it asks for nothing");
    }

    [Test]
    public void OpeningASentMessage_AsksForNothing()
    {
        var sent = InboxDetail.Sent(m => m.At = new DateTime(2026, 11, 1, 8, 0, 0, DateTimeKind.Utc));
        _api.SentEmails.Add(sent);
        var cut = RenderMailbox();

        Toggle(cut, sent.Id);

        Assert.Multiple(() =>
        {
            Assert.That(MessageOf(cut, sent.Id).GetAttribute("data-expanded"), Is.EqualTo("true"));
            Assert.That(_api.DetailReads, Is.Empty);
            Assert.That(_api.UpdatedIds, Is.Empty);
        });
    }

    // Two people look at the same conversation, or the e-mail was deleted meanwhile: the text of the conversation stays, what is missing is said at the message.
    [Test]
    public void OpeningAMessage_WhoseEmailDoesNotLoad_KeepsItsText_AndOffersARetry()
    {
        _api.Others.Add(Older());
        var cut = RenderMailbox();
        _api.GetError = InboxDetail.NotFound();

        Toggle(cut, OlderId);

        Assert.Multiple(() =>
        {
            Assert.That(MessageOf(cut, OlderId).TextContent, Does.Contain("Starší dotaz").And.Contain("Zpráva už neexistuje"));
            Assert.That(MessageOf(cut, OlderId).QuerySelector("[data-inline-error] button"), Is.Not.Null);
        });

        _api.GetError = null;
        MessageOf(cut, OlderId).QuerySelector("[data-inline-error] button")!.Click();

        Assert.That(MessageOf(cut, OlderId).QuerySelector("[data-inbox-attachment]"), Is.Not.Null);
    }

    [Test]
    public void TheSource_IsDownloadedOfTheMessageItStandsAt()
    {
        _api.Others.Add(Older());
        var cut = RenderMailbox();
        Toggle(cut, OlderId);

        MessageOf(cut, OlderId).QuerySelector("[data-inbox-action='source']")!.Click();

        Assert.That(_downloads.LastUrl, Is.EqualTo($"api/organizers/{InboxDetail.OrganizerId}/inbox/{OlderId}/source"));
    }

    // ===== Older pages =====

    private void ALongConversation(int count)
    {
        for (var i = 1; i < count; i++)
        {
            _api.Others.Add(Email(Guid.NewGuid(), InboxDetail.Message().ReceivedAt.AddDays(-i)));
        }
    }

    [Test]
    public void ALongConversation_ShowsItsEnd_AndReadsTheOlderPagesWhenAsked()
    {
        ALongConversation(45);
        var cut = RenderMailbox();
        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-thread-message]"), Has.Count.EqualTo(20));
            Assert.That(cut.Find("[data-thread-older]").TextContent, Does.Contain("Zobrazit starší zprávy (25)"));
        });

        cut.Find("[data-thread-older]").Click();
        cut.Find("[data-thread-older]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-thread-message]"), Has.Count.EqualTo(45));
            Assert.That(Ids(cut), Is.EqualTo(_api.Conversation.Select(m => m.Id.ToString()).Reverse()));
            Assert.That(cut.FindAll("[data-thread-older]"), Is.Empty);
            Assert.That(_api.ThreadReads.Select(r => r.Page), Is.EqualTo(new[] { 1, 2, 3 }));
        });
    }

    [Test]
    public void ALinkToAMessageOnAnOlderPage_ReadsUpToIt()
    {
        ALongConversation(45);
        var linked = _api.Others[29];

        var cut = RenderMailbox(linked);

        Assert.Multiple(() =>
        {
            Assert.That(_api.ThreadReads.Select(r => r.Page), Is.EqualTo(new[] { 1, 2 }));
            Assert.That(Ids(cut, "[data-expanded='true']"), Is.EqualTo(new[] { linked.Id.ToString(), InboxDetail.EmailId.ToString() }));
        });
    }

    [Test]
    public void AnOlderPageThatDoesNotLoad_SaysSo_AndKeepsWhatIsThere()
    {
        ALongConversation(25);
        _api.ThreadError = new HttpRequestException("offline");
        _api.ThreadErrorFromPage = 2;
        var cut = RenderMailbox();

        cut.Find("[data-thread-older]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-thread-message]"), Has.Count.EqualTo(20));
            Assert.That(cut.FindAll("[data-inline-error]"), Has.Count.EqualTo(1));
        });

        _api.ThreadError = null;
        cut.Find("[data-inline-error] button").Click();

        Assert.That(cut.FindAll("[data-thread-message]"), Has.Count.EqualTo(25));
    }

    // ===== The reply =====

    [Test]
    public void TheReply_AnswersTheNewestMessageThatCanBeAnswered()
    {
        _api.Detail = InboxDetail.Message(m => { m.CanReply = false; m.IsAutomatic = true; });
        _api.Others.Add(Older(m => m.ReplyAddress = "babicka@rodic.test"));
        var cut = RenderMailbox();

        Assert.That(cut.Find("[data-inbox-reply-address]").TextContent, Is.EqualTo("babicka@rodic.test"), "the automatic message is not answered");
        cut.Find("[data-inbox-reply] textarea").Input("Děkujeme.");
        cut.Find("[data-inbox-reply-send]").Click();

        Assert.That(_replies.Sent.Single().EmailId, Is.EqualTo(OlderId));
    }

    [Test]
    public void AConversationWhereNothingCanBeAnswered_SaysWhy()
    {
        _api.Detail = InboxDetail.Message(m => { m.CanReply = false; m.IsAutomatic = true; });

        var cut = RenderMailbox();

        Assert.That(cut.Find("[data-inbox-reply-disabled]").TextContent, Does.Contain("Na automatickou zprávu nejde odpovědět."));
    }

    [Test]
    public void ReplyingToAnOlderMessage_SaysWhichOne_AndHasAWayBack()
    {
        _api.Others.Add(Older(m => m.ReplyAddress = "babicka@rodic.test"));
        var cut = RenderMailbox();
        Assert.That(cut.FindAll("[data-reply-older]"), Is.Empty);
        Toggle(cut, OlderId);

        MessageOf(cut, OlderId).QuerySelector("[data-thread-message-action='reply']")!.Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-reply-address]").TextContent, Is.EqualTo("babicka@rodic.test"));
            Assert.That(cut.Find("[data-reply-older]").TextContent, Does.Contain("Odpovídáte na starší zprávu z 20.11.2026 10:00"));
            Assert.That(MessageOf(cut, OlderId).QuerySelector("[data-thread-message-action='reply']"), Is.Null, "this one is being answered");
            Assert.That(FocusCalls, Is.EqualTo(1), "the focus goes to the form");
        });

        cut.Find("[data-reply-newest]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-reply-address]").TextContent, Is.EqualTo("matka@rodic.test"));
            Assert.That(cut.FindAll("[data-reply-older]"), Is.Empty);
        });
    }

    private const string StrangerAddress = "jana.novakova@podvod.test";

    /// <summary>The newest message has the name and the address of the parent and wants the answer elsewhere; the older one is the parent's.</summary>
    private void AForgedMessageAfterTheParents(Action<InboxMessageDetailResponse>? customize = null)
    {
        _api.Others.Add(Older());
        _api.Detail = InboxDetail.Message(m =>
        {
            m.ReplyAddress = StrangerAddress;
            m.SenderVerification = SenderVerificationStatus.Failed;
            customize?.Invoke(m);
        });
        _api.NewAddresses.Add(StrangerAddress);
    }

    // The organizer opened the message of the parent by its address; a newer one of somebody else must not take the answer to himself.
    [Test]
    public void OpenedAtAnOlderMessage_TheReplyAnswersThatOne()
    {
        _api.Others.Add(Older(m => m.ReplyAddress = "babicka@rodic.test"));

        var cut = RenderMailbox(_api.Others[0]);

        Assert.That(cut.Find("[data-inbox-reply-address]").TextContent, Is.EqualTo("babicka@rodic.test"));
        Assert.That(cut.Find("[data-reply-older]").TextContent, Does.Contain("Odpovídáte na starší zprávu z 20.11.2026 10:00."));
    }

    // The list opens the newest message, so being opened there is no choice of it: the answer goes to whom the conversation is with, and the page says why not to the newest.
    [Test]
    public void ANewestMessageFromANewAddress_IsNotAnsweredByItself_AndTheFormSaysWhy()
    {
        AForgedMessageAfterTheParents();
        var cut = RenderMailbox();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-reply-address]").TextContent, Is.EqualTo("matka@rodic.test"));
            Assert.That(cut.Find("[data-reply-older]").TextContent, Does.Contain("Nejnovější zpráva chce odpověď na adresu, na kterou jste v této konverzaci ještě nepsali."));
            Assert.That(cut.FindAll("[data-inbox-reply-caution]"), Is.Empty, "the one that is answered is all right");
        });

        cut.Find("[data-reply-newest]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-reply-address]").TextContent, Is.EqualTo(StrangerAddress));
            Assert.That(cut.Find("[data-inbox-reply-caution]").TextContent, Does.Contain("není ověřený").And.Contain("ještě nepsali"));
        });
    }

    // A stranger can be verified too (his own domain passes the check): what counts first is whether the conversation is with him.
    [Test]
    public void AVerifiedStranger_IsNotAnsweredByItself_Either()
    {
        AForgedMessageAfterTheParents(m => { m.FromAddress = StrangerAddress; m.SenderVerification = SenderVerificationStatus.Verified; });
        _api.Others[0].SenderVerification = SenderVerificationStatus.Unverified;

        var cut = RenderMailbox();

        Assert.That(cut.Find("[data-inbox-reply-address]").TextContent, Is.EqualTo("matka@rodic.test"));
        Assert.That(cut.Find("[data-inbox-reply-caution]").TextContent, Does.Contain("není ověřený").And.Not.Contain("ještě nepsali"));
    }

    [Test]
    public void AnUnverifiedNewestMessage_FromTheKnownAddress_LeavesTheReplyAtTheVerifiedOne()
    {
        _api.Others.Add(Older());
        _api.Detail = InboxDetail.Message(m => m.SenderVerification = SenderVerificationStatus.Unverified);

        var cut = RenderMailbox();

        Assert.That(cut.Find("[data-reply-older]").TextContent, Does.Contain("Nejnovější zpráva má neověřeného odesílatele."));
        cut.Find("[data-inbox-reply] textarea").Input("Děkujeme.");
        cut.Find("[data-inbox-reply-send]").Click();
        Assert.That(_replies.Sent.Single().EmailId, Is.EqualTo(OlderId));
    }

    // Where nothing is verified (a domain without DMARC), the newest is as good as any: it is answered, and the form says what is not known.
    [TestCase(SenderVerificationStatus.Failed)]
    [TestCase(SenderVerificationStatus.Unverified)]
    [TestCase(SenderVerificationStatus.Unknown)]
    public void WhenNoSenderIsVerified_TheNewestIsAnswered_WithACaution(SenderVerificationStatus status)
    {
        _api.Others.Add(Older(m => m.SenderVerification = status));
        _api.Detail = InboxDetail.Message(m => m.SenderVerification = status);

        var cut = RenderMailbox();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-reply-older]"), Is.Empty);
            Assert.That(cut.Find("[data-inbox-reply-caution]").TextContent, Does.Contain("Odesílatel této zprávy není ověřený"));
        });
    }

    // The message that was being answered is deleted: the next one offered is chosen by the same rule, not just the newest.
    [Test]
    public async Task WhenTheAnsweredMessageIsGone_TheReplyDoesNotFallToAStranger()
    {
        AForgedMessageAfterTheParents();
        _api.Others.Add(Email(OldestId, new DateTime(2026, 11, 1, 9, 0, 0, DateTimeKind.Utc)));
        var cut = RenderMailbox();
        _api.Others.RemoveAt(0);

        await cut.InvokeAsync(() => cut.Instance.RefreshAsync());

        Assert.That(cut.Find("[data-inbox-reply-address]").TextContent, Is.EqualTo("matka@rodic.test"));
    }

    // Without the conversation the page has only the message it was opened with; it must not stay the answered one when the conversation loads, unless somebody is writing to it.
    [TestCase(false, "matka@rodic.test")]
    [TestCase(true, StrangerAddress)]
    public void WhenTheConversationLoadsAtLast_TheReplyIsChosenAgain_UnlessItIsWritten(bool written, string expected)
    {
        AForgedMessageAfterTheParents();
        _api.ThreadError = new HttpRequestException("offline");
        var cut = RenderMailbox();
        Assert.That(cut.Find("[data-inbox-reply-address]").TextContent, Is.EqualTo(StrangerAddress), "there is nobody else");
        if (written)
        {
            cut.Find("[data-inbox-reply] textarea").Input("Rozepsaná odpověď");
        }

        _api.ThreadError = null;
        cut.Find("[data-inline-retry]").Click();

        Assert.That(cut.Find("[data-inbox-reply-address]").TextContent, Is.EqualTo(expected));
    }

    // Somebody wrote while the organizer was writing: reading the conversation again must not move the text to another message nor throw it away.
    [Test]
    public async Task AMessageThatComesMeanwhile_KeepsTheWrittenText_AndWhomItAnswers()
    {
        var cut = RenderMailbox();
        cut.Find("[data-inbox-reply] textarea").Input("Rozepsaná odpověď");
        _api.Others.Add(Email(Guid.NewGuid(), new DateTime(2026, 12, 10, 8, 0, 0, DateTimeKind.Utc), m => m.TextBody = "Ještě jedna věc"));

        var isThere = await cut.InvokeAsync(() => cut.Instance.RefreshAsync());
        cut.Find("[data-inbox-reply-send]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(isThere, Is.True);
            Assert.That(cut.FindAll("[data-thread-message]"), Has.Count.EqualTo(2));
            Assert.That(_replies.Sent.Single().EmailId, Is.EqualTo(InboxDetail.EmailId));
            Assert.That(_replies.Sent.Single().Body, Is.EqualTo("Rozepsaná odpověď"));
        });
    }

    [Test]
    public async Task AConversationThatIsGone_IsReported_AndAFailureIsNot()
    {
        var cut = RenderMailbox();

        _api.ThreadError = new HttpRequestException("offline");
        Assert.That(await cut.InvokeAsync(() => cut.Instance.RefreshAsync()), Is.True);
        _api.ThreadError = InboxDetail.NotFound();
        Assert.That(await cut.InvokeAsync(() => cut.Instance.RefreshAsync()), Is.False);
    }

    // ===== The draft of an assistant (D-120) =====

    [Test]
    public void ADraftToAnOlderMessage_ShowsInTheConversation_AndSaysThatANewerMessageCame()
    {
        _api.Others.Add(Older(m => m.AiReplyDraft = AiDraft()));

        var cut = RenderMailbox();

        Assert.Multiple(() =>
        {
            Assert.That(_api.DetailReads, Is.EqualTo(new[] { OlderId }), "the draft is in the detail of its message");
            Assert.That(cut.Find("[data-inbox-ai-draft] textarea").TextContent, Does.Contain("děkujeme"));
            Assert.That(cut.Find("[data-inbox-ai-draft-older]").TextContent, Does.Contain("Koncept odpovídá na zprávu z 20.11.2026 10:00"));
            Assert.That(cut.FindAll("[data-inbox-reply]"), Is.Empty);
        });
    }

    [Test]
    public void ADraftToTheNewestMessage_HasNoSuchNote()
    {
        _api.Others.Add(Older());
        _api.Detail = InboxDetail.Message(m => m.AiReplyDraft = AiDraft());

        var cut = RenderMailbox();

        Assert.That(cut.FindAll("[data-inbox-ai-draft]"), Has.Count.EqualTo(1));
        Assert.That(cut.FindAll("[data-inbox-ai-draft-older]"), Is.Empty);
    }

    private IRenderedComponent<MailThreadConversation> ADraftOnTheOlderPage()
    {
        ALongConversation(25);
        _api.Others[22].AiReplyDraft = AiDraft();
        return RenderMailbox();
    }

    // The draft is at a message the first page does not have: it shows when the page with it is read, and a text that is being written stays where it is.
    [Test]
    public void ADraftOnAnOlderPage_ShowsOnceThePageIsRead_AndKeepsAWrittenReply()
    {
        var cut = ADraftOnTheOlderPage();
        cut.Find("[data-inbox-reply] textarea").Input("Rozepsaná odpověď");

        cut.Find("[data-thread-older]").Click();

        Assert.That(cut.FindAll("[data-inbox-ai-draft], [data-inbox-ai-draft-bar]"), Has.Count.EqualTo(2));
        cut.Find("[data-inbox-reply-send]").Click();
        Assert.That((_replies.Sent.Single().EmailId, _replies.Sent.Single().Body), Is.EqualTo((InboxDetail.EmailId, "Rozepsaná odpověď")));
    }

    [Test]
    public void ADraftOnAnOlderPage_TakesThePlaceOfAnEmptyReply()
    {
        var cut = ADraftOnTheOlderPage();

        cut.Find("[data-thread-older]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-inbox-ai-draft]"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("[data-inbox-reply]"), Is.Empty, "one form of a reply (B-400)");
            Assert.That(cut.FindAll("[data-inbox-own-reply]"), Has.Count.EqualTo(1));
        });
    }

    [Test]
    public void ADraftThatDoesNotLoad_SaysSo_AndLeavesTheOrdinaryReply()
    {
        _api.Others.Add(Older(m => m.AiReplyDraft = AiDraft()));
        _api.GetError = new HttpRequestException("offline");
        var cut = RenderMailbox();
        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-inbox-ai-draft]"), Is.Empty);
            Assert.That(cut.Find("[data-inbox-ai-draft-failed]").TextContent, Does.Contain("Koncept odpovědi od AI asistenta se nepodařilo načíst."));
            Assert.That(cut.FindAll("[data-inbox-reply] textarea"), Has.Count.EqualTo(1));
        });

        _api.GetError = null;
        cut.Find("[data-inbox-ai-draft-failed] button").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-inbox-ai-draft]"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("[data-inbox-ai-draft-failed], [data-inbox-reply]"), Is.Empty);
        });
    }

    // The organizer has begun to write under the error; the draft that loads at last, by the retry or by opening its message, must not throw his text away.
    [TestCase(true)]
    [TestCase(false)]
    public void ADraftThatLoadsLate_KeepsAWrittenReply(bool byRetry)
    {
        _api.Others.Add(Older(m => m.AiReplyDraft = AiDraft()));
        _api.GetError = new HttpRequestException("offline");
        var cut = RenderMailbox();
        cut.Find("[data-inbox-reply] textarea").Input("Rozepsaná odpověď");
        _api.GetError = null;

        if (byRetry)
        {
            cut.Find("[data-inbox-ai-draft-failed] button").Click();
        }
        else
        {
            Toggle(cut, OlderId);
        }

        Assert.That(cut.FindAll("[data-inbox-ai-draft]"), Has.Count.EqualTo(1));
        cut.Find("[data-inbox-reply-send]").Click();
        Assert.That(_replies.Sent.Single().Body, Is.EqualTo("Rozepsaná odpověď"));
    }

    // The button of the retry goes away with the error, so the focus goes to what it brought.
    [Test]
    public void TheRetryOfTheDraft_LeadsTheFocusToIt()
    {
        _api.Others.Add(Older(m => m.AiReplyDraft = AiDraft()));
        _api.GetError = new HttpRequestException("offline");
        var cut = RenderMailbox();
        _api.GetError = null;
        var before = FocusCalls;

        cut.Find("[data-inbox-ai-draft-failed] button").Click();

        Assert.That(FocusCalls, Is.EqualTo(before + 1));
    }

    // ===== Where it belongs =====

    private static void Unassign(InboxMessageDetailResponse message)
    {
        message.ApplicationId = null;
        message.ApplicationChildName = null;
        message.CampId = null;
        message.CampName = null;
        message.AssignmentSource = InboundAssignmentSource.None;
    }

    private static void AssignInThePanel(IRenderedComponent<MailThreadConversation> cut)
    {
        cut.Find("[data-inbox-assign-open]").Click();
        cut.Find("[data-inbox-dialog-save]").Click();
    }

    [Test]
    public void AssigningInThePanel_TakesTheOtherMessagesOfTheSameSenderWithIt_AndSaysSo()
    {
        _api.Detail = InboxDetail.Message(Unassign);
        _api.Others.Add(Older(Unassign));
        var cut = RenderMailbox();

        AssignInThePanel(cut);

        Assert.Multiple(() =>
        {
            Assert.That(_api.AssignedIds, Is.EqualTo(new[] { InboxDetail.EmailId, OlderId }));
            Assert.That(_api.Assignments.Select(a => a.ApplicationId), Is.All.EqualTo(InboxDetail.ApplicationId));
            Assert.That(_notifications.LastSuccessMessage, Does.Contain("přiřazení dalších zpráv odesílatele v konverzaci (1)"));
            Assert.That(cut.FindAll("[data-thread-message-assignment]"), Is.Empty, "all of them are where the panel says");
        });
    }

    // Anybody can write the address of the parent into From: only the messages whose sender is proved go along, the others wait for a decision of their own.
    [TestCase(SenderVerificationStatus.Failed)]
    [TestCase(SenderVerificationStatus.Unverified)]
    [TestCase(SenderVerificationStatus.Unknown)]
    public void AssigningInThePanel_LeavesTheMessagesOfTheSameAddress_WhoseSenderIsNotVerified_AndSaysSo(SenderVerificationStatus status)
    {
        _api.Detail = InboxDetail.Message(Unassign);
        _api.Others.Add(Older(m => { Unassign(m); m.SenderVerification = status; }));
        _api.Others.Add(Email(OldestId, new DateTime(2026, 11, 1, 9, 0, 0, DateTimeKind.Utc), Unassign));
        var cut = RenderMailbox();

        AssignInThePanel(cut);

        Assert.Multiple(() =>
        {
            Assert.That(_api.AssignedIds, Is.EqualTo(new[] { InboxDetail.EmailId, OldestId }));
            Assert.That(_notifications.LastInfoMessage, Does.Contain("Zprávy s neověřeným odesílatelem zůstaly, kde byly (1)"));
        });
    }

    [Test]
    public void AssigningAMessageOfAnUnverifiedSender_InThePanel_TakesNothingWithIt()
    {
        _api.Detail = InboxDetail.Message(m => { Unassign(m); m.SenderVerification = SenderVerificationStatus.Unverified; });
        _api.Others.Add(Older(Unassign));
        var cut = RenderMailbox();
        MessageOf(cut, InboxDetail.EmailId).QuerySelector("[data-thread-message-action='reply']")!.Click();

        AssignInThePanel(cut);

        Assert.Multiple(() =>
        {
            Assert.That(_api.AssignedIds, Is.EqualTo(new[] { InboxDetail.EmailId }));
            Assert.That(_notifications.LastInfoMessage, Does.Contain("Odesílatel přiřazené zprávy není ověřený").And.Contain("(1)"));
        });
    }

    // D-098: the mail of a stranger who joined a conversation is not assigned to a child by the way: that is a decision of the organizer at that message.
    [Test]
    public void AssigningInThePanel_LeavesTheMessagesOfOthers_AndThoseAssignedElsewhere()
    {
        _api.Detail = InboxDetail.Message(Unassign);
        _api.Others.Add(Older(m => { Unassign(m); m.FromAddress = "cizi@jinde.test"; }));
        _api.Others.Add(Email(OldestId, new DateTime(2026, 11, 1, 9, 0, 0, DateTimeKind.Utc), m => m.ApplicationId = InboxDetail.OtherApplicationId));
        var cut = RenderMailbox();

        AssignInThePanel(cut);
        Toggle(cut, OlderId);

        Assert.Multiple(() =>
        {
            Assert.That(_api.AssignedIds, Is.EqualTo(new[] { InboxDetail.EmailId }));
            Assert.That(MessageOf(cut, OlderId).QuerySelector("[data-thread-message-assignment]")!.TextContent, Does.Contain("Nepřiřazeno"));
        });
    }

    [Test]
    public void AMessageThatBelongsElsewhere_SaysWhere_AndIsAssignedOnItsOwn()
    {
        _api.Others.Add(Older(m => { Unassign(m); m.FromAddress = "cizi@jinde.test"; }));
        var cut = RenderMailbox();
        Toggle(cut, OlderId);

        MessageOf(cut, OlderId).QuerySelector("[data-thread-message-assign]")!.Click();
        cut.Find("[data-inbox-dialog-save]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_api.AssignedIds, Is.EqualTo(new[] { OlderId }));
            Assert.That(cut.FindAll("[data-inbox-assign]"), Is.Empty, "the dialog is closed");
            Assert.That(cut.FindAll("[data-thread-message-assignment]"), Is.Empty);
        });
    }

    // ===== Related conversations =====

    [Test]
    public void RelatedConversations_AreLinks_AndNothingIsJoined()
    {
        var other = Guid.NewGuid();
        _api.Related =
        [
            new() { Id = Guid.NewGuid(), Subject = "Potvrzení od lékaře", MessageCount = 2, LastMessageAt = new DateTime(2026, 11, 5, 8, 0, 0, DateTimeKind.Utc), ReceivedMessageIds = [other] },
            new() { Id = Guid.NewGuid(), Subject = "Potvrzení od lékaře", MessageCount = 1, LastMessageAt = new DateTime(2026, 11, 1, 8, 0, 0, DateTimeKind.Utc), CampId = InboxDetail.CampId, ApplicationId = InboxDetail.ApplicationId },
        ];

        var cut = RenderMailbox();

        var section = cut.Find("[data-thread-related]");
        Assert.Multiple(() =>
        {
            Assert.That(section.QuerySelector("h2")!.TextContent, Is.EqualTo("Související konverzace"));
            Assert.That(section.QuerySelectorAll("a").Select(a => a.GetAttribute("href")), Is.EqualTo(new[]
            {
                $"/organizer/inbox/{other}",
                $"/organizer/camps/{InboxDetail.CampId}/participants/{InboxDetail.ApplicationId}?tab=emails",
            }));
            Assert.That(section.TextContent, Does.Contain("2 zprávy · 05.11.2026 09:00"));
            Assert.That(cut.FindAll("[data-thread-message]"), Has.Count.EqualTo(1));
        });
    }

    [Test]
    public void WithoutRelatedConversations_ThereIsNoSuchCard()
    {
        Assert.That(RenderMailbox().FindAll("[data-thread-related]"), Is.Empty);
    }

    // ===== In the tab of an application =====

    [Test]
    public void InTheTab_TheMessagesAreUnderH4_AndThePanelOfTheMailboxIsNot()
    {
        _api.Others.Add(Older());

        var cut = RenderInTab();

        Assert.Multiple(() =>
        {
            Assert.That(_api.ThreadReads.Single(), Is.EqualTo((InboxDetail.ThreadId, (Guid?)InboxDetail.ApplicationId, 1)), "only what belongs to the application");
            Assert.That(cut.FindAll("[data-thread-message] [role='heading'][aria-level='4']"), Has.Count.EqualTo(2));
            Assert.That(cut.FindAll("[data-inbox-assignment-panel], [data-thread-related]"), Is.Empty);
            Assert.That(cut.FindAll("[data-inbox-reply]"), Has.Count.EqualTo(1));
            Assert.That(MessageOf(cut, InboxDetail.EmailId).QuerySelector("[data-open-in-inbox]")!.GetAttribute("href"), Is.EqualTo($"/organizer/inbox/{InboxDetail.EmailId}"));
            Assert.That(MessageOf(cut, InboxDetail.EmailId).QuerySelector("[data-thread-message-action='delete']"), Is.Null, "the mailbox is managed in the mailbox");
        });
    }

    [Test]
    public void InTheTab_AConversationOfSentEmailsOnly_HasNoReply()
    {
        _api.SentEmails.Add(InboxDetail.Sent());
        _api.BelongsToApplication = m => m.Direction == MailDirection.Sent;

        var cut = RenderInTab();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-thread-message]"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("[data-inbox-reply]"), Is.Empty, "there is nothing to answer");
        });
    }

    [Test]
    public void InTheTab_AWaitingDraft_LeadsToTheMailbox_WhereItIsSent()
    {
        _api.Detail = InboxDetail.Message(m => m.AiReplyDraft = AiDraft());

        var cut = RenderInTab();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("a[data-inbox-ai-draft-bar]").GetAttribute("href"), Is.EqualTo($"/organizer/inbox/{InboxDetail.EmailId}"));
            Assert.That(cut.FindAll("[data-inbox-ai-draft]"), Is.Empty);
        });
    }

    [Test]
    public void InTheTab_AConversationThatDoesNotLoad_SaysSo_AndOffersARetry()
    {
        _api.ThreadError = new HttpRequestException("offline");
        var cut = RenderInTab();
        Assert.That(cut.FindAll("[data-mail-thread]"), Is.Empty);

        _api.ThreadError = null;
        cut.Find("[data-inline-error] button").Click();

        Assert.That(cut.FindAll("[data-thread-message]"), Has.Count.EqualTo(1));
    }
}
