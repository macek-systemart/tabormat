using Bunit;
using Fluxor;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Pages.Organizer;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Store.Inbox;
using Tabormat.Frontend.Tests.Components.Organizer.Inbox;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Pages.Organizer;

/// <summary>
/// /organizer/inbox/{id} (E3b-1, D-101): the conversation of one e-mail of the mailbox, what opening it does and the actions of the page. Most tests have a conversation of
/// one message; how several of them behave together is in the last part and in MailThreadConversationTests.
/// </summary>
[TestFixture]
public class InboxMessageTests
{
    private BunitContext _ctx = null!;
    private InboxDetailApiClient _api = null!;
    private FakeState<AuthState> _auth = null!;
    private FakeState<InboxState> _inbox = null!;
    private RecordingDispatcher _dispatcher = null!;
    private FakeNotificationService _notifications = null!;
    private FakeFileDownloadService _downloads = null!;
    private NavigationManager _navigation = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _api = new InboxDetailApiClient();
        _auth = new FakeState<AuthState>(new AuthState { OrganizerId = InboxDetail.OrganizerId, Role = "Organizer", EventTypes = [EventType.Camp] });
        _inbox = new FakeState<InboxState>();
        _dispatcher = new RecordingDispatcher();
        _notifications = new FakeNotificationService();
        _downloads = new FakeFileDownloadService();
        _ctx.Services.AddSingleton<ITabormatApiClient>(_api);
        _ctx.Services.AddSingleton<IState<AuthState>>(_auth);
        _ctx.Services.AddSingleton<IState<InboxState>>(_inbox);
        _ctx.Services.AddSingleton<IDispatcher>(_dispatcher);
        _ctx.Services.AddSingleton<INotificationService>(_notifications);
        _ctx.Services.AddSingleton<IFileDownloadService>(_downloads);
        _ctx.Services.AddSingleton<IInboxReplyClient>(new FakeInboxReplyClient());
        _ctx.Services.AddSingleton<TimeProvider>(new Microsoft.Extensions.Time.Testing.FakeTimeProvider(new DateTimeOffset(2026, 2, 12, 10, 0, 0, TimeSpan.Zero)));
        _navigation = _ctx.Services.GetRequiredService<NavigationManager>();
        // What scrolls and what moves a lost focus is the browser's: e2e.
        _ctx.JSInterop.SetupVoid("Tabormat.revealIfBelow", _ => true).SetVoidResult();
        _ctx.JSInterop.SetupVoid("Tabormat.focusIfLost", _ => true).SetVoidResult();
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<InboxMessage> Render(Guid? emailId = null)
    {
        var id = emailId ?? InboxDetail.EmailId;
        _navigation.NavigateTo($"/organizer/inbox/{id}");
        return _ctx.Render<InboxMessage>(p => p.Add(x => x.EmailId, id));
    }

    private string CurrentAddress => "/" + _navigation.ToBaseRelativePath(_navigation.Uri);

    private static string Text(IRenderedComponent<InboxMessage> cut, string selector) => cut.Find(selector).TextContent.Trim();

    private static void ClickAction(IRenderedComponent<InboxMessage> cut, string action) => cut.Find($"[data-inbox-action='{action}']").Click();

    private bool ForcedRefresh => _dispatcher.OfType<InboxUnreadCountRequestedAction>().Any(a => a.Force);

    // ===== Showing the message =====

    [Test]
    public void Opens_TheMessageOfTheSignedInOrganizer_WithItsHeaders()
    {
        _api.Detail = InboxDetail.Message(m => m.Cc = "otec@rodic.test");

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(Text(cut, "h1"), Is.EqualTo("Potvrzení od lékaře"));
            Assert.That(Text(cut, "[data-inbox-from]"), Is.EqualTo("Jana Nováková <matka@rodic.test>"));
            Assert.That(Text(cut, "[data-inbox-to]"), Is.EqualTo("tabor@pripravy.test"));
            Assert.That(Text(cut, "[data-inbox-cc]"), Is.EqualTo("otec@rodic.test"));
            Assert.That(Text(cut, "[data-thread-message-date]"), Is.EqualTo("01.12.2026 15:05"), "shown in the time of Prague");
            Assert.That(cut.FindAll("[data-inbox-sent]"), Is.Empty, "the sender wrote no Date");
            Assert.That(Text(cut, "[data-inbox-text]"), Does.Contain("posílám potvrzení od lékaře."));
        });
    }

    [Test]
    public void Headers_OmitCc_AndShowTheSendersDateWhenThereIsOne()
    {
        _api.Detail = InboxDetail.Message(m => m.SentDate = new DateTime(2026, 12, 1, 13, 0, 0, DateTimeKind.Utc));

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-inbox-cc]"), Is.Empty);
            Assert.That(Text(cut, "[data-inbox-sent]"), Is.EqualTo("01.12.2026 14:00"));
        });
    }

    [Test]
    public void SubjectAndSenderWithoutText_FallBackToWhatTheListSays()
    {
        _api.Detail = InboxDetail.Message(m =>
        {
            m.Subject = "  ";
            m.FromName = string.Empty;
        });

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(Text(cut, "h1"), Is.EqualTo("(bez předmětu)"));
            Assert.That(Text(cut, "[data-inbox-from]"), Is.EqualTo("matka@rodic.test"));
        });
    }

    [Test]
    public void Loading_AsksForTheMessageOnce_AndForTheConversationItSaysItIsIn()
    {
        Render();

        Assert.Multiple(() =>
        {
            Assert.That(_api.DetailReads, Is.EqualTo(new[] { InboxDetail.EmailId }));
            Assert.That(_api.ThreadReads, Is.EqualTo(new[] { (InboxDetail.ThreadId, (Guid?)null, 1) }));
        });
    }

    [Test]
    public void BackLink_LeadsToTheListAsTheOrganizerLeftIt()
    {
        _inbox.Value = new InboxState { ListUri = "/organizer/inbox?view=unread&page=2" };

        var cut = Render();

        Assert.That(cut.Find("[data-page-trail] a").GetAttribute("href"), Is.EqualTo("/organizer/inbox?view=unread&page=2"));
    }

    [Test]
    public void BackLink_WithoutAnOpenedList_LeadsToTheBareList()
    {
        var cut = Render();

        Assert.That(cut.Find("[data-page-trail] a").GetAttribute("href"), Is.EqualTo("/organizer/inbox"));
    }

    // ===== Opening is reading =====

    [Test]
    public void Opening_AnUnreadMessage_MarksItRead_AndAsksForTheCountAgain()
    {
        _api.Detail = InboxDetail.Message(m => m.IsRead = false);

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(_api.Updates.Single().IsRead, Is.True);
            Assert.That(ForcedRefresh, Is.True, "the badge of the menu follows");
            Assert.That(Text(cut, "[data-inbox-action='read']"), Does.Contain("Označit jako nepřečtenou"));
        });
    }

    [Test]
    public void Opening_AReadMessage_ChangesNothing()
    {
        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(_api.Updates, Is.Empty);
            Assert.That(Text(cut, "[data-inbox-action='read']"), Does.Contain("Označit jako nepřečtenou"));
        });
    }

    // A failed marking only leaves the message unread in the list, which is true: nothing to tell the organizer.
    [Test]
    public void Opening_WhenMarkingReadFails_StillShowsTheMessage_Quietly()
    {
        _api.Detail = InboxDetail.Message(m => m.IsRead = false);
        _api.UpdateError = new HttpRequestException("offline");

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(Text(cut, "h1"), Is.EqualTo("Potvrzení od lékaře"));
            Assert.That(_notifications.History, Is.Empty);
            Assert.That(Text(cut, "[data-inbox-action='read']"), Does.Contain("Označit jako přečtenou"));
        });
    }

    [Test]
    public void ToggleRead_MarksUnread_AndBackRead()
    {
        var cut = Render();

        ClickAction(cut, "read");

        Assert.Multiple(() =>
        {
            Assert.That(_api.Bulks.Single().Action, Is.EqualTo(InboxBulkAction.Unread));
            Assert.That(_api.Bulks.Single().Ids, Is.EqualTo(new[] { InboxDetail.EmailId }));
            Assert.That(Text(cut, "[data-inbox-action='read']"), Does.Contain("Označit jako přečtenou"));
            Assert.That(ForcedRefresh, Is.True);
            Assert.That(_api.Updates, Is.Empty, "reading the conversation again does not mark it read again");
        });

        ClickAction(cut, "read");

        Assert.Multiple(() =>
        {
            Assert.That(_api.Bulks[1].Action, Is.EqualTo(InboxBulkAction.Read));
            Assert.That(Text(cut, "[data-inbox-action='read']"), Does.Contain("Označit jako nepřečtenou"));
        });
    }

    [Test]
    public void ToggleRead_WhenItFails_ToastsTheServersMessage_AndKeepsTheState()
    {
        var cut = Render();
        _api.BulkError = ApiErrorResponses.ServiceError(404, "Zpráva nebyla nalezena.");

        ClickAction(cut, "read");

        Assert.Multiple(() =>
        {
            Assert.That(_notifications.LastErrorMessage, Is.EqualTo("Zpráva nebyla nalezena."));
            Assert.That(Text(cut, "[data-inbox-action='read']"), Does.Contain("Označit jako nepřečtenou"));
        });
    }

    // ===== Archive =====

    [Test]
    public void Archive_ArchivesIt_AndLeadsBackToTheListAsItWas()
    {
        _inbox.Value = new InboxState { ListUri = "/organizer/inbox?view=unread" };
        var cut = Render();

        ClickAction(cut, "archive");

        Assert.Multiple(() =>
        {
            Assert.That(_api.Bulks.Single().Action, Is.EqualTo(InboxBulkAction.Archive));
            Assert.That(_notifications.LastSuccessMessage, Is.EqualTo("Zpráva byla archivována."));
            Assert.That(CurrentAddress, Is.EqualTo("/organizer/inbox?view=unread"));
            Assert.That(ForcedRefresh, Is.True);
        });
    }

    [Test]
    public void Unarchive_BringsItBack_AndStaysOnTheMessage()
    {
        _api.Detail = InboxDetail.Message(m => m.IsArchived = true);
        var cut = Render();
        Assert.That(cut.FindAll("[data-inbox-archived-flag]"), Has.Count.EqualTo(1), "an archived message says so");

        ClickAction(cut, "archive");

        Assert.Multiple(() =>
        {
            Assert.That(_api.Bulks.Single().Action, Is.EqualTo(InboxBulkAction.Unarchive));
            Assert.That(_notifications.LastSuccessMessage, Is.EqualTo("Zpráva byla vrácena z archivu."));
            Assert.That(CurrentAddress, Is.EqualTo($"/organizer/inbox/{InboxDetail.EmailId}"));
            Assert.That(cut.FindAll("[data-inbox-archived-flag]"), Is.Empty);
            Assert.That(Text(cut, "[data-inbox-action='archive']"), Does.Contain("Archivovat"));
        });
    }

    [Test]
    public void Archive_WhenItFails_ToastsAnError_AndStays()
    {
        var cut = Render();
        _api.BulkError = new HttpRequestException("offline");

        ClickAction(cut, "archive");

        Assert.Multiple(() =>
        {
            Assert.That(_notifications.LastErrorMessage, Is.EqualTo("Nepodařilo se připojit k serveru."));
            Assert.That(CurrentAddress, Is.EqualTo($"/organizer/inbox/{InboxDetail.EmailId}"));
        });
    }

    // ===== Spam and delete =====

    [Test]
    public void Spam_AsksFirst_AndCancelChangesNothing()
    {
        var cut = Render();

        ClickAction(cut, "spam");
        Assert.That(cut.Markup, Does.Contain("Označit jako spam"));
        cut.Find("[data-cancel]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_api.Bulks, Is.Empty);
            Assert.That(_api.Deletes, Is.Empty);
            Assert.That(cut.FindAll("[data-confirm]"), Is.Empty, "the question is closed");
        });
    }

    // D-098: "spam" deletes at once (the platform keeps no spam).
    [Test]
    public void Spam_Confirmed_DeletesIt_AndLeadsBackToTheList()
    {
        _inbox.Value = new InboxState { ListUri = "/organizer/inbox?campId=" + InboxDetail.CampId };
        var cut = Render();

        ClickAction(cut, "spam");
        cut.Find("[data-confirm]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_api.Bulks.Single().Action, Is.EqualTo(InboxBulkAction.Spam));
            Assert.That(_notifications.LastSuccessMessage, Is.EqualTo("Zpráva byla smazána jako spam."));
            Assert.That(CurrentAddress, Is.EqualTo("/organizer/inbox?campId=" + InboxDetail.CampId));
            Assert.That(ForcedRefresh, Is.True);
        });
    }

    [Test]
    public void Delete_AsksFirst_ThenDeletes_AndLeadsBackToTheList()
    {
        var cut = Render();

        ClickAction(cut, "delete");
        Assert.That(_api.Bulks, Is.Empty, "nothing before the confirmation");
        cut.Find("[data-confirm]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_api.Bulks.Single().Action, Is.EqualTo(InboxBulkAction.Delete));
            Assert.That(_api.Bulks.Single().Ids, Is.EqualTo(new[] { InboxDetail.EmailId }));
            Assert.That(_notifications.LastSuccessMessage, Is.EqualTo("Zpráva byla smazána."));
            Assert.That(CurrentAddress, Is.EqualTo("/organizer/inbox"));
        });
    }

    private void AConversationOf(int received)
    {
        for (var i = 1; i < received; i++)
        {
            _api.Others.Add(InboxDetail.Message(m => { m.Id = Guid.NewGuid(); m.ReceivedAt = m.ReceivedAt.AddHours(-i); }));
        }
    }

    // The server takes 100 messages at once; "the whole conversation" is all of them.
    [Test]
    public void Delete_OfALongConversation_DeletesAllOfIt_InParts()
    {
        AConversationOf(130);
        var cut = Render();

        ClickAction(cut, "delete");
        Assert.That(cut.Find("[role=alertdialog], [role=dialog]").TextContent, Does.Contain("Smaže se celá konverzace: 130 přijatých zpráv"));
        cut.Find("[data-confirm]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_api.Bulks.Select(b => (b.Ids.Length, b.Action)), Is.EqualTo(new[] { (100, InboxBulkAction.Delete), (30, InboxBulkAction.Delete) }));
            Assert.That(_api.Bulks.SelectMany(b => b.Ids).Distinct().Count(), Is.EqualTo(130));
            Assert.That(_notifications.LastSuccessMessage, Is.EqualTo("Konverzace byla smazána."));
            Assert.That(CurrentAddress, Is.EqualTo("/organizer/inbox"));
        });
    }

    [Test]
    public void AnActionOnALongConversation_ThatFailsInTheMiddle_SaysSo_AndReadsTheConversationAgain()
    {
        AConversationOf(130);
        var cut = Render();
        var reads = _api.ThreadReads.Count;
        _api.BulkError = new HttpRequestException("offline");
        _api.BulkErrorFromCall = 2;

        ClickAction(cut, "archive");

        Assert.Multiple(() =>
        {
            Assert.That(_notifications.LastErrorMessage, Is.EqualTo("Nepodařilo se připojit k serveru."));
            Assert.That(_notifications.SuccessMessages, Is.Empty);
            Assert.That(_api.ThreadReads, Has.Count.GreaterThan(reads), "a part of it is in the archive now");
            Assert.That(CurrentAddress, Is.EqualTo($"/organizer/inbox/{InboxDetail.EmailId}"));
        });
    }

    [Test]
    public void Delete_OfAMessageThatIsAlreadyGone_JustLeadsBack()
    {
        var cut = Render();
        _api.BulkAffected = 0;

        ClickAction(cut, "delete");
        cut.Find("[data-confirm]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_notifications.History, Is.Empty);
            Assert.That(CurrentAddress, Is.EqualTo("/organizer/inbox"));
        });
    }

    [Test]
    public void Delete_WhenItFails_ToastsTheError_AndStaysOnTheMessage()
    {
        var cut = Render();
        _api.BulkError = new HttpRequestException("offline");

        ClickAction(cut, "delete");
        cut.Find("[data-confirm]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_notifications.LastErrorMessage, Is.EqualTo("Nepodařilo se připojit k serveru."));
            Assert.That(CurrentAddress, Is.EqualTo($"/organizer/inbox/{InboxDetail.EmailId}"));
            Assert.That(cut.FindAll("[data-inbox-action='delete']"), Has.Count.EqualTo(1));
        });
    }

    // ===== Source =====

    [Test]
    public void Source_DownloadsTheRawMessageAsAnEml()
    {
        var cut = Render();

        ClickAction(cut, "source");

        Assert.Multiple(() =>
        {
            Assert.That(_downloads.LastUrl, Is.EqualTo($"api/organizers/{InboxDetail.OrganizerId}/inbox/{InboxDetail.EmailId}/source"));
            Assert.That(_downloads.LastFallbackFileName, Is.EqualTo($"zprava-{InboxDetail.EmailId}.eml"));
        });
    }

    [Test]
    public void Source_WhenItFails_ToastsTheServersMessage()
    {
        var cut = Render();
        _downloads.ShouldThrow = new FileDownloadException(404, "{\"error\":\"Původní zpráva už není uložena.\"}");

        ClickAction(cut, "source");

        Assert.That(_notifications.LastErrorMessage, Is.EqualTo("Původní zpráva už není uložena."));
    }

    // ===== Failing to load =====

    [Test]
    public void NotFound_SaysSo_AndLeadsBackToTheList()
    {
        _api.GetError = InboxDetail.NotFound();
        _inbox.Value = new InboxState { ListUri = "/organizer/inbox?view=archive" };

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-not-found]").TextContent, Does.Contain("Zpráva nenalezena"));
            Assert.That(cut.Find("[data-inbox-not-found] a").GetAttribute("href"), Is.EqualTo("/organizer/inbox?view=archive"));
            Assert.That(cut.FindAll("h1"), Has.Count.EqualTo(1), "the page keeps its heading");
            Assert.That(cut.FindAll("[data-error-state]"), Is.Empty);
        });
    }

    [Test]
    public void LoadFailure_ShowsTheErrorState_AndRetryLoadsAgain()
    {
        _api.GetError = new HttpRequestException("offline");
        var cut = Render();
        Assert.That(cut.Find("[data-error-state]").TextContent, Does.Contain("Nepodařilo se připojit k serveru."));

        _api.GetError = null;
        cut.Find("[data-retry-button]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-error-state]"), Is.Empty);
            Assert.That(Text(cut, "h1"), Is.EqualTo("Potvrzení od lékaře"));
            Assert.That(_api.GetCount, Is.EqualTo(2));
        });
    }

    [Test]
    public void WithoutTheOrganizerYet_WaitsForHim_ThenLoads()
    {
        _auth.Value = new AuthState { Role = "Organizer" };
        var cut = Render();
        Assert.That(_api.GetCount, Is.EqualTo(0), "nobody to ask for");

        _auth.SetState(new AuthState { OrganizerId = InboxDetail.OrganizerId, Role = "Organizer" });

        cut.WaitForAssertion(() => Assert.That(Text(cut, "h1"), Is.EqualTo("Potvrzení od lékaře")));
        Assert.That(_api.GetCount, Is.EqualTo(1));
    }

    // ===== Another message in the same page =====

    [Test]
    public async Task OpeningAnotherMessage_LoadsIt_AndIgnoresALateAnswerOfTheOlderOne()
    {
        var older = new TaskCompletionSource<InboxMessageDetailResponse>();
        _api.PendingGets.Enqueue(older);
        var cut = Render(); // the first answer is pending
        var otherId = Guid.NewGuid();
        _api.Detail = InboxDetail.Message(m =>
        {
            m.Id = otherId;
            m.Subject = "Nová zpráva";
        });

        cut.Render(p => p.Add(x => x.EmailId, otherId));
        cut.WaitForAssertion(() => Assert.That(Text(cut, "h1"), Is.EqualTo("Nová zpráva")));

        older.SetResult(InboxDetail.Message(m => m.Subject = "Stará zpráva"));
        await cut.InvokeAsync(() => { });

        Assert.That(Text(cut, "h1"), Is.EqualTo("Nová zpráva"));
    }

    [Test]
    public void OpeningAnotherMessage_StartsItsReplyFromScratch()
    {
        var cut = Render();
        cut.Find("[data-inbox-reply] textarea").Input("Rozepsaná odpověď");

        var otherId = Guid.NewGuid();
        _api.Detail = InboxDetail.Message(m => m.Id = otherId);
        cut.Render(p => p.Add(x => x.EmailId, otherId));

        Assert.That(cut.Find("[data-inbox-reply] textarea").TextContent, Is.Empty, "a draft of another message is not carried over");
    }

    // ===== Answers sent (B-282, D-103) =====

    private static InboxSentReplyResponse SentReply(string subject = "Re: Potvrzení od lékaře") => InboxDetail.SentReply(r => r.Subject = subject);

    private static string[] SentSubjects(IRenderedComponent<InboxMessage> cut) =>
        [.. cut.FindAll("[data-direction='outgoing'] [data-thread-message-subject]").Select(s => s.TextContent.Trim())];

    [Test]
    public void TheAnswersSent_AreMessagesOfTheConversation_BeforeTheFormOfANewOne()
    {
        _api.Detail = InboxDetail.Message(m => m.Replies = [SentReply()]);

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-thread-message]").Select(m => m.GetAttribute("data-direction")), Is.EqualTo(new[] { "incoming", "outgoing" }), "in the order they were sent");
            Assert.That(SentSubjects(cut), Is.EqualTo(new[] { "Re: Potvrzení od lékaře" }), "the answer is the newest message, so it is open");
            Assert.That(cut.Find("[data-mail-thread]").LastElementChild!.QuerySelector("[data-inbox-reply]"), Is.Not.Null, "the form is under the messages");
        });
    }

    [Test]
    public void WithoutAnswersSent_TheMessageIsAlone()
    {
        var cut = Render();

        Assert.That(cut.FindAll("[data-thread-message]"), Has.Count.EqualTo(1));
    }

    // ===== The draft of an AI assistant (D-120) =====

    private static InboxReplyDraftResponse AiDraft(string body = "Dobrý den, děkujeme za potvrzení.") => new()
    {
        Body = body, ClientName = "Claude", CreatedAt = new DateTime(2026, 12, 5, 9, 0, 0, DateTimeKind.Utc), UpdatedAt = new DateTime(2026, 12, 5, 9, 0, 0, DateTimeKind.Utc),
    };

    [Test]
    public void WithoutADraftOfAnAssistant_NoBoxIsShown()
    {
        var cut = Render();

        Assert.That(cut.FindAll("[data-inbox-ai-draft]"), Is.Empty);
    }

    [Test]
    public void TheDraftOfAnAssistant_ShowsInPlaceOfTheOrdinaryForm_AndNothingIsSentByShowingIt()
    {
        _api.Detail = InboxDetail.Message(m => m.AiReplyDraft = AiDraft());

        var cut = Render();

        var box = cut.Find("[data-inbox-ai-draft]");
        Assert.Multiple(() =>
        {
            Assert.That(box.QuerySelector("h2")!.TextContent, Is.EqualTo("Koncept od AI asistenta"));
            Assert.That(box.QuerySelector("textarea")!.TextContent, Does.Contain("děkujeme za potvrzení"));
            Assert.That(cut.FindAll("[data-inbox-reply]"), Is.Empty, "one form of a reply while a draft waits, not two with two send buttons (B-400)");
            Assert.That(cut.FindAll("[data-inbox-ai-draft-send]"), Has.Count.EqualTo(1));
            Assert.That(cut.Find("[data-inbox-ai-draft]").NextElementSibling!.QuerySelector("[data-inbox-own-reply]"), Is.Not.Null, "the way to an ordinary reply is right under the draft");
            Assert.That(_api.DraftDiscards, Is.Empty);
        });
    }

    // B-400: the ordinary form is behind "Napsat vlastní odpověď", next to the draft that is not discarded, and takes the focus.
    [Test]
    public void WritingOneOwnReply_ShowsTheOrdinaryFormNextToTheDraft_AndMovesTheFocusToIt()
    {
        _api.Detail = InboxDetail.Message(m => m.AiReplyDraft = AiDraft());
        var cut = Render();
        var focusCalls = () => _ctx.JSInterop.Invocations.Count(i => i.Identifier == "Blazor._internal.domWrapper.focus");

        cut.Find("[data-inbox-own-reply]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-inbox-reply]"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("[data-inbox-ai-draft]"), Has.Count.EqualTo(1), "the draft stays: nothing was discarded");
            Assert.That(cut.FindAll("[data-inbox-own-reply]"), Is.Empty, "the way to it is gone when it is taken");
            Assert.That(_api.DraftDiscards, Is.Empty);
        });
        cut.WaitForAssertion(() => Assert.That(focusCalls(), Is.EqualTo(1), "the heading of the ordinary form"));
    }

    [Test]
    public void AMessageThatCannotBeAnswered_WithADraft_ShowsOnlyTheDraft()
    {
        _api.Detail = InboxDetail.Message(m => { m.AiReplyDraft = AiDraft(); m.CanReply = false; m.IsAutomatic = true; });

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-inbox-ai-draft]"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("[data-inbox-own-reply]"), Is.Empty, "there is nothing to write an own reply to");
            Assert.That(cut.FindAll("[data-inbox-reply]"), Is.Empty);
        });
    }

    [Test]
    public void WithoutADraft_TheOrdinaryFormIsThere_AndNeitherTheBarNorTheWayToItIs()
    {
        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-inbox-reply]"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("[data-inbox-own-reply]"), Is.Empty);
            Assert.That(cut.FindAll("[data-inbox-ai-draft-bar]"), Is.Empty);
        });
    }

    [Test]
    public void OpeningAnotherMessage_TakesBackTheChoiceOfAnOwnReply()
    {
        _api.Detail = InboxDetail.Message(m => m.AiReplyDraft = AiDraft("Koncept první zprávy"));
        var cut = Render();
        cut.Find("[data-inbox-own-reply]").Click();
        Assert.That(cut.FindAll("[data-inbox-reply]"), Has.Count.EqualTo(1));

        var otherId = Guid.NewGuid();
        _api.Detail = InboxDetail.Message(m => { m.Id = otherId; m.AiReplyDraft = AiDraft("Koncept druhé zprávy"); });
        cut.Render(p => p.Add(x => x.EmailId, otherId));

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-inbox-reply]"), Is.Empty, "the other message has its draft alone again");
            Assert.That(cut.FindAll("[data-inbox-own-reply]"), Has.Count.EqualTo(1));
        });
    }

    // B-403: on a phone the draft is far below the e-mail, so the top of the thread says it waits and leads to it.
    [Test]
    public void TheDraftOfAnAssistant_HasABarOnTopOfTheThread_ThatMovesTheFocusToTheDraft()
    {
        _api.Detail = InboxDetail.Message(m => m.AiReplyDraft = AiDraft());
        var cut = Render();
        var focusCalls = () => _ctx.JSInterop.Invocations.Count(i => i.Identifier == "Blazor._internal.domWrapper.focus");
        var bar = cut.Find("[data-inbox-ai-draft-bar]");

        Assert.Multiple(() =>
        {
            Assert.That(bar.TextContent, Does.Contain("Koncept odpovědi od AI asistenta čeká"));
            Assert.That(bar.GetAttribute("class"), Does.Not.Contain("hidden"), "a long conversation puts the draft out of sight on a desktop too");
            Assert.That(cut.Find("[data-inbox-ai-draft] h2").GetAttribute("tabindex"), Is.EqualTo("-1"), "the heading can take the focus by script");
            Assert.That(focusCalls(), Is.Zero, "opening the message moves no focus");
        });

        bar.Click();

        cut.WaitForAssertion(() => Assert.That(focusCalls(), Is.EqualTo(1), "the heading of the box of the draft"));
    }

    [Test]
    public void DiscardingTheDraft_HidesTheBox_AndLeavesTheOrdinaryFormAndTheMessage()
    {
        _api.Detail = InboxDetail.Message(m => m.AiReplyDraft = AiDraft());
        var cut = Render();

        cut.Find("[data-inbox-ai-draft-discard]").Click();
        cut.Find("[role=dialog] [data-confirm]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-inbox-ai-draft]"), Is.Empty));
        Assert.Multiple(() =>
        {
            Assert.That(_api.DraftDiscards, Is.EqualTo(new[] { InboxDetail.EmailId }));
            Assert.That(cut.FindAll("[data-inbox-reply]"), Has.Count.EqualTo(1));
            Assert.That(Text(cut, "h1"), Is.EqualTo("Potvrzení od lékaře"));
        });
    }

    // UX review M3: Zahodit had the focus and goes with the box, so the focus moves to the heading of the ordinary form right below.
    [Test]
    public void DiscardingTheDraft_PutsTheFocusOnTheOrdinaryForm()
    {
        _api.Detail = InboxDetail.Message(m => m.AiReplyDraft = AiDraft());
        var cut = Render();
        var focusCalls = () => _ctx.JSInterop.Invocations.Count(i => i.Identifier == "Blazor._internal.domWrapper.focus");
        Assert.That(focusCalls(), Is.Zero, "opening the message moves no focus");

        cut.Find("[data-inbox-ai-draft-discard]").Click();
        cut.Find("[role=dialog] [data-confirm]").Click();

        // One focus call, after the discard: the heading of the ordinary form (focusable by script only, tabindex -1).
        cut.WaitForAssertion(() => Assert.That(focusCalls(), Is.EqualTo(1)));
        Assert.That(cut.Find("[data-inbox-reply] h2").GetAttribute("tabindex"), Is.EqualTo("-1"));
    }

    [Test]
    public void SendingTheDraft_ReadsTheConversationAgain_SoTheAnswerShowsAndTheDraftIsGone()
    {
        _api.Detail = InboxDetail.Message(m => m.AiReplyDraft = AiDraft());
        var cut = Render();
        _api.Detail = InboxDetail.Message(m => m.Replies = [SentReply("Re: z konceptu")]);

        cut.Find("[data-inbox-ai-draft-send]").Click();

        cut.WaitForAssertion(() => Assert.That(SentSubjects(cut), Is.EqualTo(new[] { "Re: z konceptu" })));
        Assert.Multiple(() =>
        {
            Assert.That(_api.ThreadReads, Has.Count.EqualTo(2));
            Assert.That(cut.FindAll("[data-inbox-ai-draft]"), Is.Empty, "the server removed the draft when the answer was sent");
        });
    }

    [Test]
    public void OpeningAnotherMessage_ShowsItsOwnDraft_NotTheOneOfTheOther()
    {
        _api.Detail = InboxDetail.Message(m => m.AiReplyDraft = AiDraft("Koncept první zprávy"));
        var cut = Render();

        var otherId = Guid.NewGuid();
        _api.Detail = InboxDetail.Message(m => { m.Id = otherId; m.AiReplyDraft = AiDraft("Koncept druhé zprávy"); });
        cut.Render(p => p.Add(x => x.EmailId, otherId));

        Assert.That(cut.Find("[data-inbox-ai-draft] textarea").TextContent, Does.Contain("Koncept druhé zprávy"));
    }

    [Test]
    public void SendingAReply_ReadsTheConversationAgain_SoTheAnswerShowsUnderTheMessage()
    {
        var cut = Render();
        Assert.That(cut.FindAll("[data-direction='outgoing']"), Is.Empty);
        _api.Detail = InboxDetail.Message(m => m.Replies = [SentReply("Re: odpověď z formuláře")]);
        cut.Find("[data-inbox-reply] textarea").Input("Děkujeme, potvrzení jsme přijali.");

        cut.Find("[data-inbox-reply-send]").Click();

        cut.WaitForAssertion(() => Assert.That(SentSubjects(cut), Is.EqualTo(new[] { "Re: odpověď z formuláře" }), "the answer is open, the parent's message stays as it was"));
        Assert.Multiple(() =>
        {
            Assert.That(_api.ThreadReads, Has.Count.EqualTo(2));
            Assert.That(cut.FindAll("[data-expanded='true']"), Has.Count.EqualTo(2));
            Assert.That(cut.FindAll("[data-inbox-reply-sent]"), Has.Count.EqualTo(1), "the form still says where the answer went");
        });
    }

    // The answer is sent already: when the page cannot read the message again, the form says so and the page stays as it was.
    [Test]
    public void SendingAReply_WhenTheConversationCannotBeReadAgain_KeepsThePageAsItWas()
    {
        var cut = Render();
        _api.ThreadError = new HttpRequestException("down");
        cut.Find("[data-inbox-reply] textarea").Input("Děkujeme.");

        cut.Find("[data-inbox-reply-send]").Click();

        cut.WaitForAssertion(() => Assert.That(_api.ThreadReads, Has.Count.EqualTo(2)));
        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-inbox-reply-sent]"), Has.Count.EqualTo(1));
            Assert.That(Text(cut, "h1"), Is.EqualTo("Potvrzení od lékaře"));
            Assert.That(cut.FindAll("[data-error-state]"), Is.Empty);
        });
    }

    // ===== Links of the formatted view (B-281, D-103) =====

    [TestCase(SenderVerificationStatus.Verified, "allow-popups allow-popups-to-escape-sandbox")]
    [TestCase(SenderVerificationStatus.Failed, "")]
    [TestCase(SenderVerificationStatus.Unverified, "")]
    [TestCase(SenderVerificationStatus.Unknown, "")]
    public void TheLinksOfTheFormattedView_OpenOnlyForASenderWhoPassedTheCheck(SenderVerificationStatus status, string sandbox)
    {
        _api.Detail = InboxDetail.Message(m =>
        {
            m.SenderVerification = status;
            m.SafeHtml = "<p>Dobrý den <a href=\"https://obec.test/\" target=\"_blank\" rel=\"noopener noreferrer\">odkaz</a></p>";
        });
        var cut = Render();

        cut.Find("[data-inbox-toggle-format]").Click();

        Assert.That(cut.Find("iframe[data-inbox-html-frame]").GetAttribute("sandbox"), Is.EqualTo(sandbox));
    }

    // ===== The parts =====

    [Test]
    public void AssigningInTheDialog_ReplacesWhatThePageShows()
    {
        var cut = Render();
        Assert.That(cut.Find("[data-inbox-assignment-state]").GetAttribute("data-inbox-assignment-state"), Is.EqualTo("application"));

        cut.Find("[data-inbox-assign-open]").Click();
        cut.Find("[data-inbox-assign-mode='None'] input").Change(true);
        cut.Find("[data-inbox-dialog-save]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_api.Assignments.Single(), Has.Property(nameof(AssignInboxMessageRequest.ApplicationId)).Null);
            Assert.That(cut.Find("[data-inbox-assignment-state]").GetAttribute("data-inbox-assignment-state"), Is.EqualTo("none"));
            Assert.That(cut.FindAll("[data-inbox-assign]"), Is.Empty, "the dialog is closed");
        });
    }

    // UX review B-417: the warning of the draft about a message without an application assigns it in the dialog of the panel; the server counts the warnings again
    // and the focus, whose button went away with the warning, goes to the heading of the draft.
    private static InboxMessageDetailResponse UnassignedWithDraftWarning() => InboxDetail.Message(m =>
    {
        m.ApplicationId = null;
        m.CampId = null;
        m.CampName = null;
        m.AiReplyDraft = AiDraft();
        m.AiReplyDraft.Warnings = [InboxReplyDraftWarning.RecipientNotGuardian];
    });

    [Test]
    public void TheWarningOfTheDraft_AssignsTheMessageInTheDialogOfThePanel_AndTheFocusGoesToTheDraft()
    {
        _api.Detail = UnassignedWithDraftWarning();
        _api.AssignResult = InboxDetail.Message(m => m.AiReplyDraft = AiDraft());
        var cut = Render();
        var focusCalls = () => _ctx.JSInterop.Invocations.Count(i => i.Identifier == "Blazor._internal.domWrapper.focus");
        var before = focusCalls();

        cut.Find("[data-inbox-ai-draft-assign]").Click();
        Assert.That(cut.FindAll("[data-inbox-assign]"), Has.Count.EqualTo(1), "the dialog of the assignment is open");
        cut.Find("[data-inbox-dialog-save]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_api.Assignments.Single().ApplicationId, Is.EqualTo(InboxDetail.ApplicationId), "the only suggestion is chosen");
            Assert.That(cut.FindAll("[data-inbox-assign]"), Is.Empty, "the dialog is closed");
            Assert.That(cut.FindAll("[data-inbox-ai-draft-warning='RecipientNotGuardian']"), Is.Empty, "the warning as the server counted it again");
            Assert.That(focusCalls() - before, Is.EqualTo(1), "the focus goes to the heading of the draft");
        });
    }

    [Test]
    public void AnAssignmentFromThePanel_AfterADialogFromTheDraftWasCancelled_DoesNotMoveTheFocusToTheDraft()
    {
        _api.Detail = UnassignedWithDraftWarning();
        _api.AssignResult = InboxDetail.Message(m => m.AiReplyDraft = AiDraft());
        var cut = Render();
        var focusCalls = () => _ctx.JSInterop.Invocations.Count(i => i.Identifier == "Blazor._internal.domWrapper.focus");

        cut.Find("[data-inbox-ai-draft-assign]").Click();
        cut.Find("[data-inbox-dialog-cancel]").Click();
        var before = focusCalls();
        cut.Find("[data-inbox-assign-open]").Click();
        cut.Find("[data-inbox-dialog-save]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_api.Assignments, Has.Count.EqualTo(1));
            Assert.That(focusCalls() - before, Is.Zero, "the dialog script gives the focus back to Změnit přiřazení, which stays");
        });
    }

    // "Jen k akci" from the warning leaves the message without an application, so the warning stays and so does its button: the focus does not leave for the heading of the draft.
    [Test]
    public void TheWarningOfTheDraft_ThenSavingOnlyToTheEvent_LeavesTheMessageUnassigned_AndMovesNoFocus()
    {
        _api.Detail = UnassignedWithDraftWarning();
        _api.AssignResult = InboxDetail.Message(m =>
        {
            m.ApplicationId = null;
            m.AiReplyDraft = AiDraft();
            m.AiReplyDraft.Warnings = [InboxReplyDraftWarning.RecipientNotGuardian];
        });
        var cut = Render();
        var focusCalls = () => _ctx.JSInterop.Invocations.Count(i => i.Identifier == "Blazor._internal.domWrapper.focus");
        var before = focusCalls();

        cut.Find("[data-inbox-ai-draft-assign]").Click();
        cut.Find("[data-inbox-assign-mode='Camp'] input").Change(true);
        cut.Find("[data-inbox-assign-camp] select").Change(InboxDetail.CampId.ToString());
        cut.Find("[data-inbox-dialog-save]").Click();

        Assert.Multiple(() =>
        {
            Assert.That((_api.Assignments.Single().ApplicationId, _api.Assignments.Single().CampId), Is.EqualTo(((Guid?)null, (Guid?)InboxDetail.CampId)));
            Assert.That(cut.FindAll("[data-inbox-assign]"), Is.Empty, "the dialog is closed");
            Assert.That(cut.FindAll("[data-inbox-ai-draft-warning='RecipientNotGuardian']"), Has.Count.EqualTo(1), "the message has no application, so the warning is counted again as it was");
            Assert.That(focusCalls() - before, Is.Zero, "the focus stays where the dialog script gave it back");
        });
    }

    // ===== A conversation of several messages =====

    private static readonly Guid OlderId = Guid.Parse("23232323-2323-2323-2323-232323232323");

    private static InboxMessageDetailResponse Older(Action<InboxMessageDetailResponse>? customize = null) => InboxDetail.Message(m =>
    {
        m.Id = OlderId;
        m.ReceivedAt = new DateTime(2026, 11, 20, 9, 0, 0, DateTimeKind.Utc);
        m.Subject = "Dotaz na doklady";
        m.TextBody = "Co je potřeba dodat?";
        customize?.Invoke(m);
    });

    [Test]
    public void TheHeading_IsTheSubjectTheConversationBeganWith_AndSaysHowManyMessagesItHas()
    {
        _api.Others.Add(Older(m => { m.IsRead = false; m.Replies = [SentReply()]; }));

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(Text(cut, "h1"), Is.EqualTo("Dotaz na doklady"));
            Assert.That(Text(cut, "[data-thread-count]"), Is.EqualTo("3 zprávy, 1 nepřečtená"));
        });
    }

    [Test]
    public void AConversationOfOneMessage_HasNoCount()
    {
        var cut = Render();

        Assert.That(cut.FindAll("[data-thread-count]"), Is.Empty);
    }

    [Test]
    public void TheActions_AreForTheWholeConversation_AndSaySo()
    {
        _api.Others.Add(Older());
        var cut = Render();

        ClickAction(cut, "archive");

        Assert.Multiple(() =>
        {
            Assert.That(_api.Bulks.Single().Ids, Is.EqualTo(new[] { InboxDetail.EmailId, OlderId }));
            Assert.That(_notifications.LastSuccessMessage, Is.EqualTo("Konverzace byla archivována."));
        });
    }

    [Test]
    public void DeletingAConversation_SaysHowMuchGoes_BeforeItGoes()
    {
        _api.Others.Add(Older());
        var cut = Render();

        ClickAction(cut, "delete");
        var question = cut.Find("[role='dialog']").TextContent;
        cut.Find("[data-confirm]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(question, Does.Contain("Smazat konverzaci").And.Contain("2 přijaté zprávy").And.Contain("s texty vašich odpovědí"));
            Assert.That(_api.Bulks.Single().Action, Is.EqualTo(InboxBulkAction.Delete));
            Assert.That(_api.Bulks.Single().Ids, Is.EqualTo(new[] { InboxDetail.EmailId, OlderId }));
            Assert.That(_notifications.LastSuccessMessage, Is.EqualTo("Konverzace byla smazána."));
        });
    }

    // All the old messages turned unread would make the number in the menu jump; one is enough for the conversation to stand out.
    [Test]
    public void MarkingAConversationUnread_MarksOnlyItsNewestMessage()
    {
        _api.Others.Add(Older());
        var cut = Render();

        ClickAction(cut, "read");

        Assert.That(_api.Bulks.Single().Ids, Is.EqualTo(new[] { InboxDetail.EmailId }));
    }

    // Opening reads what is open; the older message that stayed collapsed is still unread, so the button of the page offers to read it.
    [Test]
    public void AnOlderUnreadMessage_StaysUnread_UntilThePageMarksTheConversation()
    {
        _api.Detail.IsRead = false;
        _api.Others.Add(Older(m => m.IsRead = false));
        var cut = Render();
        Assert.Multiple(() =>
        {
            Assert.That(_api.UpdatedIds, Is.EqualTo(new[] { InboxDetail.EmailId }), "only the open one was read");
            Assert.That(Text(cut, "[data-thread-count]"), Is.EqualTo("2 zprávy, 1 nepřečtená"));
            Assert.That(Text(cut, "[data-inbox-action='read']"), Does.Contain("Označit jako přečtenou"));
        });

        ClickAction(cut, "read");

        Assert.Multiple(() =>
        {
            Assert.That(_api.Bulks.Single().Ids, Is.EqualTo(new[] { InboxDetail.EmailId, OlderId }));
            Assert.That(Text(cut, "[data-thread-count]"), Is.EqualTo("2 zprávy"));
        });
    }

    // The address names the older message: it is open besides the newest one.
    [Test]
    public void ALinkToAnOlderMessage_OpensIt_BesidesTheNewestOne()
    {
        _api.Others.Add(Older());
        _api.Others.Add(Older(m => { m.Id = Guid.NewGuid(); m.ReceivedAt = new DateTime(2026, 11, 10, 9, 0, 0, DateTimeKind.Utc); }));

        var cut = Render(OlderId);

        Assert.That(cut.FindAll("[data-expanded='true']").Select(m => m.GetAttribute("data-message-id")), Is.EqualTo(new[] { OlderId.ToString(), InboxDetail.EmailId.ToString() }));
    }

    [Test]
    public void DeletingTheMessageOfTheAddress_MovesThePageToTheNewestOneThatIsLeft()
    {
        _api.Others.Add(Older());
        var cut = Render(OlderId);

        cut.Find($"[data-message-id='{OlderId}'] [data-thread-message-action='delete']").Click();
        cut.Find("[data-confirm]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_api.Deletes, Is.EqualTo(new[] { OlderId }));
            Assert.That(_api.Bulks, Is.Empty);
            Assert.That(_notifications.LastSuccessMessage, Is.EqualTo("Zpráva byla smazána."));
            Assert.That(CurrentAddress, Is.EqualTo($"/organizer/inbox/{InboxDetail.EmailId}"));
        });
    }

    [Test]
    public void DeletingAnotherMessage_StaysOnThePage_AndTheMessageIsGone()
    {
        _api.Others.Add(Older());
        var cut = Render();
        cut.Find($"[data-message-id='{OlderId}'] [data-thread-message-toggle]").Click();

        cut.Find($"[data-message-id='{OlderId}'] [data-thread-message-action='delete']").Click();
        cut.Find("[data-confirm]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(CurrentAddress, Is.EqualTo($"/organizer/inbox/{InboxDetail.EmailId}"));
            Assert.That(cut.FindAll("[data-thread-message]").Select(m => m.GetAttribute("data-message-id")), Is.EqualTo(new[] { InboxDetail.EmailId.ToString() }));
        });
    }

    // The actions need to know what they act on: they wait for the conversation.
    [Test]
    public void BeforeTheConversationIsLoaded_TheActionsWait()
    {
        _api.PendingThreads.Enqueue(new TaskCompletionSource<MailThreadResponse>());

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(Text(cut, "h1"), Is.EqualTo("Potvrzení od lékaře"), "the e-mail itself is known");
            Assert.That(cut.FindAll("[data-inbox-actions] button").All(b => b.HasAttribute("disabled")), Is.True);
            Assert.That(cut.FindAll("[data-mail-thread-loading]"), Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task Dispose_UnsubscribesFromTheStores()
    {
        Render();
        Assert.That((_auth.SubscriberCount, _inbox.SubscriberCount), Is.EqualTo((1, 1)));

        await _ctx.DisposeComponentsAsync();

        Assert.That((_auth.SubscriberCount, _inbox.SubscriberCount), Is.EqualTo((0, 0)));
    }
}
