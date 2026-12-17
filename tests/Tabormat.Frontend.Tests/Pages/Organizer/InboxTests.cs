using Bunit;
using Fluxor;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Forms;
using Tabormat.Frontend.Pages.Organizer;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Store.Inbox;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Pages.Organizer;

/// <summary>/organizer/inbox (E3b-1, D-101): the list of the mailbox by conversations, its filters in the query string, search, paging and the empty states.</summary>
[TestFixture]
public class InboxTests
{
    private static readonly Guid OrganizerId = Guid.NewGuid();
    private static readonly Guid SummerCampId = Guid.NewGuid();
    private static readonly Guid AutumnCampId = Guid.NewGuid();

    private BunitContext _ctx = null!;
    private InboxApiClient _api = null!;
    private FakeState<AuthState> _auth = null!;
    private FakeState<InboxState> _inbox = null!;
    private RecordingDispatcher _dispatcher = null!;
    private FakeTimeProvider _time = null!;
    private FakeNotificationService _notifications = null!;
    private NavigationManager _navigation = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _api = new InboxApiClient();
        _notifications = new FakeNotificationService();
        _auth = new FakeState<AuthState>(new AuthState { OrganizerId = OrganizerId, Role = "Organizer", EventTypes = [EventType.Camp] });
        _inbox = new FakeState<InboxState>();
        _dispatcher = new RecordingDispatcher();
        _time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero));
        _ctx.Services.AddSingleton<ITabormatApiClient>(_api);
        _ctx.Services.AddSingleton<IState<AuthState>>(_auth);
        _ctx.Services.AddSingleton<IState<InboxState>>(_inbox);
        _ctx.Services.AddSingleton<IDispatcher>(_dispatcher);
        _ctx.Services.AddSingleton<TimeProvider>(_time);
        _ctx.Services.AddSingleton<INotificationService>(_notifications);
        // After an action on several e-mails the focus, which the disabled button dropped, goes back to the bar.
        _ctx.JSInterop.SetupVoid("Tabormat.focusIfLost", _ => true).SetVoidResult();
        _navigation =_ctx.Services.GetRequiredService<NavigationManager>();
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<Inbox> Render(string query = "")
    {
        _navigation.NavigateTo("/organizer/inbox" + query);
        return _ctx.Render<Inbox>();
    }

    private string CurrentAddress => "/" + _navigation.ToBaseRelativePath(_navigation.Uri);

    /// <summary>A conversation of one read message of a parent, unless the test says otherwise.</summary>
    private static MailThreadSummaryResponse Message(Action<MailThreadSummaryResponse>? customize = null)
    {
        var thread = new MailThreadSummaryResponse
        {
            Id = Guid.NewGuid(), CounterpartyAddress = "matka@rodic.test", CounterpartyName = "Jana Nováková", Subject = "Dotaz k táboru", MessageCount = 1,
            LastMessageAt = new DateTime(2026, 12, 1, 14, 5, 0, DateTimeKind.Utc), LastMessageDirection = MailDirection.Received,
            SenderVerification = SenderVerificationStatus.Verified, ReceivedMessageIds = [Guid.NewGuid()],
        };
        customize?.Invoke(thread);
        return thread;
    }

    /// <summary>A conversation with the given number of received messages, the newest first, and one answer.</summary>
    private static MailThreadSummaryResponse Conversation(int received, Action<MailThreadSummaryResponse>? customize = null) => Message(t =>
    {
        t.ReceivedMessageIds = [.. Enumerable.Range(0, received).Select(_ => Guid.NewGuid())];
        t.MessageCount = received + 1;
        customize?.Invoke(t);
    });

    private static Guid NewestOf(MailThreadSummaryResponse thread) => thread.ReceivedMessageIds[0];

    // ===== Request and filters =====

    [Test]
    public void Default_AsksForTheInboxOfTheSignedInOrganizer_AndRemembersTheAddressOfTheList()
    {
        Render();

        Assert.Multiple(() =>
        {
            Assert.That(_api.Requests.Single(), Is.EqualTo(new ListRequest(OrganizerId, null, null, null, null, null, 1, Inbox.PageSize)));
            Assert.That(_dispatcher.OfType<InboxListOpenedAction>().Single().ListUri, Is.EqualTo("/organizer/inbox"));
        });
    }

    // The link "Pošta akce" of an event opens the list of that event.
    [Test]
    public void CampIdInTheAddress_FiltersToThatEvent_AndTheSelectShowsIt()
    {
        var cut = Render($"?campId={SummerCampId}");

        Assert.Multiple(() =>
        {
            Assert.That(_api.Requests.Single().CampId, Is.EqualTo(SummerCampId));
            Assert.That(cut.Find("[data-inbox-camp-filter]").GetAttribute("value"), Is.EqualTo(SummerCampId.ToString()));
            Assert.That(_dispatcher.OfType<InboxListOpenedAction>().Single().ListUri, Is.EqualTo($"/organizer/inbox?campId={SummerCampId}"));
        });
    }

    [Test]
    public void QueryString_IsTheWholeFilter()
    {
        Render($"?campId={SummerCampId}&view=unread&search=dotaz&page=2");

        Assert.That(_api.Requests.Single(), Is.EqualTo(new ListRequest(OrganizerId, SummerCampId, null, true, null, "dotaz", 2, Inbox.PageSize)));
    }

    [TestCase("archive", null, null, true)]
    [TestCase("unread", null, true, null)]
    [TestCase("Unread", null, true, null)]
    [TestCase("nonsense", null, null, null)]
    public void View_IsTranslatedToTheFiltersOfTheApi(string view, bool? unassigned, bool? unread, bool? archived)
    {
        Render($"?view={view}");

        var request = _api.Requests.Single();
        Assert.That((request.Unassigned, request.Unread, request.Archived), Is.EqualTo((unassigned, unread, archived)));
    }

    // An e-mail without an event is "nepřiřazená" by definition: a camp next to that view would never match.
    [Test]
    public void UnassignedView_IgnoresTheCamp_AndLocksTheCampFilter()
    {
        var cut = Render($"?view=unassigned&campId={SummerCampId}");

        Assert.Multiple(() =>
        {
            Assert.That(_api.Requests.Single(), Is.EqualTo(new ListRequest(OrganizerId, null, true, null, null, null, 1, Inbox.PageSize)));
            Assert.That(cut.Find("[data-inbox-camp-filter]").HasAttribute("disabled"), Is.True);
        });
    }

    [Test]
    public void CampFilter_OffersTheOrganizersEvents_InTheOrderOfTheirStart()
    {
        var cut = Render();

        var options = cut.FindAll("[data-inbox-camp-filter] option").Select(o => o.TextContent.Trim()).ToList();
        Assert.That(options, Is.EqualTo(new[] { "Tábor: Všechny", "Letní tábor Sázava", "Podzimní soustředění" }));
    }

    [Test]
    public void ChoosingAView_NavigatesToItsAddress_AndReloads()
    {
        var cut = Render("?page=3");

        cut.Find("[data-inbox-view-filter]").Change("unread");

        cut.WaitForAssertion(() => Assert.That(_api.Requests, Has.Count.EqualTo(2)));
        Assert.Multiple(() =>
        {
            Assert.That(CurrentAddress, Is.EqualTo("/organizer/inbox?view=unread"), "a new filter starts on the first page");
            Assert.That(_api.Requests[1].Unread, Is.True);
        });
    }

    [Test]
    public void ChoosingAnEvent_NavigatesToItsAddress_AndReloads()
    {
        var cut = Render();

        cut.Find("[data-inbox-camp-filter]").Change(AutumnCampId.ToString());

        cut.WaitForAssertion(() => Assert.That(_api.Requests, Has.Count.EqualTo(2)));
        Assert.Multiple(() =>
        {
            Assert.That(CurrentAddress, Is.EqualTo($"/organizer/inbox?campId={AutumnCampId}"));
            Assert.That(_api.Requests[1].CampId, Is.EqualTo(AutumnCampId));
        });
    }

    [Test]
    public void ChoosingTheUnassignedView_DropsTheCampOfTheAddress()
    {
        var cut = Render($"?campId={SummerCampId}");

        cut.Find("[data-inbox-view-filter]").Change("unassigned");

        cut.WaitForAssertion(() => Assert.That(_api.Requests, Has.Count.EqualTo(2)));
        Assert.That(CurrentAddress, Is.EqualTo("/organizer/inbox?view=unassigned"));
    }

    [Test]
    public void Search_RunsOnceAfterTheTyping_AndStartsOnTheFirstPage()
    {
        var cut = Render("?page=2");

        cut.Find("[data-inbox-filters] input[type=text]").Input("faktura");
        _time.Advance(SearchInput.DebounceDelay);

        cut.WaitForAssertion(() => Assert.That(_api.Requests, Has.Count.EqualTo(2)));
        Assert.Multiple(() =>
        {
            Assert.That(CurrentAddress, Is.EqualTo("/organizer/inbox?search=faktura"));
            Assert.That(_api.Requests[1].Search, Is.EqualTo("faktura"));
            Assert.That(_api.Requests[1].Page, Is.EqualTo(1));
        });
    }

    [Test]
    public void SearchInTheAddress_IsShownInTheBox()
    {
        var cut = Render("?search=Nov%C3%A1kov%C3%A1");

        Assert.That(cut.Find("[data-inbox-filters] input[type=text]").GetAttribute("value"), Is.EqualTo("Nováková"));
    }

    [Test]
    public void ClearFilters_AppearsWithAFilter_AndLeadsToTheBareList()
    {
        var cut = Render();
        Assert.That(cut.FindAll("[data-inbox-clear-filters]"), Is.Empty, "no filter, nothing to clear");

        cut = Render($"?campId={SummerCampId}&view=archive&search=x");
        cut.Find("[data-inbox-clear-filters]").Click();

        cut.WaitForAssertion(() => Assert.That(CurrentAddress, Is.EqualTo("/organizer/inbox")));
        cut.WaitForAssertion(() => Assert.That(_api.Requests[^1], Is.EqualTo(new ListRequest(OrganizerId, null, null, null, null, null, 1, Inbox.PageSize))));
    }

    [Test]
    public void Paging_NavigatesToThePage_AndKeepsTheFilters()
    {
        _api.TotalCount = 45;
        _api.Items = [Message()];
        var cut = Render("?view=unread");

        cut.Find("button[aria-label='Stránka 2']").Click();

        cut.WaitForAssertion(() => Assert.That(_api.Requests[^1].Page, Is.EqualTo(2)));
        Assert.That(CurrentAddress, Is.EqualTo("/organizer/inbox?view=unread&page=2"));
    }

    // ===== Rows =====

    [Test]
    public void Row_ShowsSenderSubjectDateAndOpensTheDetail()
    {
        var message = Message();
        _api.Items = [message];

        var cut = Render();

        var row = cut.Find($"[data-inbox-row][data-email-id='{NewestOf(message)}']");
        Assert.Multiple(() =>
        {
            Assert.That(row.QuerySelector("[data-inbox-sender]")!.TextContent.Trim(), Is.EqualTo("Jana Nováková"));
            Assert.That(row.QuerySelector("[data-inbox-subject]")!.TextContent.Trim(), Is.EqualTo("Dotaz k táboru"));
            Assert.That(row.QuerySelector("[data-inbox-date] [aria-hidden=true]")!.TextContent.Trim(), Is.EqualTo("1. 12."), "this year, so the day");
            Assert.That(row.QuerySelector("[data-inbox-date]")!.GetAttribute("title"), Is.EqualTo("01.12.2026 15:05"), "the whole date in Prague time");
            Assert.That(row.QuerySelector("[data-inbox-date] .sr-only")!.TextContent.Trim(), Is.EqualTo("01.12.2026 15:05"), "and for a screen reader");
            Assert.That(row.QuerySelector("a")!.GetAttribute("href"), Is.EqualTo($"/organizer/inbox/{NewestOf(message)}"));
        });
    }

    // B-293: the date of the row is the time for today, the day for this year, the whole date for an older one.
    // The clock of the fixture starts at 2026-12-02 10:00 UTC (11:00 in Prague) and only goes forward; the same rule for the dates before it
    // is in InboxLabelsTests.
    [TestCase("2026-12-02T10:00:00Z", "2026-12-02T08:30:00Z", "09:30")]
    [TestCase("2026-12-02T10:00:00Z", "2026-12-01T22:59:59Z", "1. 12.")]   // 23:59:59 of yesterday in Prague
    [TestCase("2026-12-02T10:00:00Z", "2026-12-01T23:00:00Z", "00:00")]    // the first second of today in Prague
    [TestCase("2026-12-02T10:00:00Z", "2026-02-03T10:00:00Z", "3. 2.")]
    [TestCase("2026-12-02T10:00:00Z", "2025-12-31T22:59:00Z", "31.12.2025")]
    [TestCase("2026-12-02T22:59:59Z", "2026-12-02T10:00:00Z", "11:00")]    // 23:59:59 in Prague: still today
    [TestCase("2026-12-02T23:00:00Z", "2026-12-02T10:00:00Z", "2. 12.")]   // midnight in Prague: yesterday
    [TestCase("2026-12-31T22:59:59Z", "2026-12-31T10:00:00Z", "11:00")]
    [TestCase("2026-12-31T23:00:00Z", "2026-12-31T10:00:00Z", "31.12.2026")] // the new year began in Prague: an older year
    public void Row_Date_FollowsTheDayOfPrague(string now, string receivedAt, string expected)
    {
        _time.SetUtcNow(DateTimeOffset.Parse(now, System.Globalization.CultureInfo.InvariantCulture));
        _api.Items = [Message(m => m.LastMessageAt = DateTime.Parse(receivedAt, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal))];

        var cut = Render();

        Assert.That(cut.Find("[data-inbox-date] [aria-hidden=true]").TextContent.Trim(), Is.EqualTo(expected));
    }

    // ===== Preview, answered flag, selection (B-280, B-282, B-283) =====

    [Test]
    public void Row_ShowsThePreviewAsPlainText_UnderTheSubject()
    {
        _api.Items = [Message(m => m.LastMessagePreview = "Dobrý den, <b>dcera</b> nemůže přijet & prosím o omluvu")];

        var cut = Render();

        var preview = cut.Find("[data-inbox-preview]");
        Assert.Multiple(() =>
        {
            Assert.That(preview.TextContent, Is.EqualTo("Dobrý den, <b>dcera</b> nemůže přijet & prosím o omluvu"), "text, not markup");
            Assert.That(preview.QuerySelector("b"), Is.Null);
            Assert.That(preview.PreviousElementSibling!.HasAttribute("data-inbox-subject"), Is.True);
        });
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public void Row_WithoutAPreview_HasNoEmptyLine(string? preview)
    {
        _api.Items = [Message(m => m.LastMessagePreview = preview!)];

        var cut = Render();

        Assert.That(cut.FindAll("[data-inbox-preview]"), Is.Empty);
    }

    [Test]
    public void Row_Replied_SaysSo_AndAnUnansweredOneDoesNot()
    {
        var replied = Message(m => m.LastMessageDirection = MailDirection.Sent);
        var open = Message();
        _api.Items = [replied, open];

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find($"[data-email-id='{NewestOf(replied)}'] [data-inbox-replied]").TextContent, Does.Contain("Odpovězeno"));
            Assert.That(cut.FindAll($"[data-email-id='{NewestOf(open)}'] [data-inbox-replied]"), Is.Empty);
        });
    }

    // The SMTP servers refused the answer: the parent has got nothing, so the conversation is not answered.
    [Test]
    public void Row_WhoseLastAnswerDidNotLeave_SaysNotSent_InsteadOfReplied()
    {
        _api.Items = [Message(m => { m.LastMessageDirection = MailDirection.Sent; m.LastMessageDeliveryStatus = EmailDeliveryStatus.Failed; })];

        var cut = Render();

        Assert.That(cut.FindAll("[data-inbox-replied]"), Is.Empty);
        Assert.That(cut.Find("[data-inbox-not-sent]").TextContent.Trim(), Is.EqualTo("Neodesláno"));
    }

    // axe: nested-interactive. The box is next to the link of the row, never inside it.
    [Test]
    public void Row_HasASelectBox_ThatIsNotInsideTheLink_AndIsNamedByTheConversation()
    {
        _api.Items = [Message()];

        var cut = Render();

        var box = cut.Find("[data-inbox-row-select]");
        Assert.Multiple(() =>
        {
            Assert.That(box.GetAttribute("aria-label"), Is.EqualTo("Vybrat konverzaci: Jana Nováková, Dotaz k táboru"));
            Assert.That(box.Closest("a"), Is.Null);
            Assert.That(cut.FindAll("[data-inbox-row-link] input, [data-inbox-row-link] button"), Is.Empty);
        });
    }

    [Test]
    public void Selecting_ShowsTheCount_AndTheBulkBar_AndNothingSelectedShowsMarkAllRead()
    {
        _api.Items = [Message(m => m.UnreadCount = 1), Message(), Message()];
        var cut = Render();
        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-inbox-bulk-actions]"), Is.Empty);
            Assert.That(cut.FindAll("[data-inbox-selected-count]"), Is.Empty);
            Assert.That(cut.FindAll("[data-inbox-mark-all-read]"), Has.Count.EqualTo(1));
        });

        cut.FindAll("[data-inbox-row-select]")[0].Change(true);
        cut.FindAll("[data-inbox-row-select]")[2].Change(true);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-selected-count]").TextContent, Is.EqualTo("Vybráno: 2 konverzace"));
            Assert.That(cut.Find("[data-inbox-selection-status]").TextContent, Is.EqualTo("Vybráno: 2 konverzace"));
            Assert.That(cut.FindAll("[data-inbox-bulk]").Select(b => b.GetAttribute("data-inbox-bulk")),
                Is.EqualTo(new[] { "read", "unread", "archive", "spam", "delete" }));
            Assert.That(cut.FindAll("[data-inbox-mark-all-read]"), Is.Empty, "the bar replaces it");
        });
    }

    [Test]
    public void SelectAll_SelectsThePage_AndUnselectingOneUnchecksTheBox()
    {
        _api.Items = [Message(), Message(), Message()];
        _api.TotalCount = 45; // the list goes on, but "all" is the page that is shown
        var cut = Render();
        var selectAll = () => cut.Find("[data-inbox-toolbar] input[type=checkbox]");

        selectAll().Change(true);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-selected-count]").TextContent, Is.EqualTo("Vybráno: 3 konverzace"));
            Assert.That(cut.FindAll("[data-inbox-row-select]").All(b => b.HasAttribute("checked")), Is.True);
            Assert.That(selectAll().GetAttribute("aria-checked"), Is.EqualTo("true"));
        });

        cut.FindAll("[data-inbox-row-select]")[1].Change(false);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-selected-count]").TextContent, Is.EqualTo("Vybráno: 2 konverzace"));
            Assert.That(selectAll().GetAttribute("aria-checked"), Is.EqualTo("false"), "not \"mixed\": axe refuses it on a native checkbox");
        });

        selectAll().Change(false);

        Assert.That(cut.FindAll("[data-inbox-bulk-actions]"), Is.Empty);
    }

    [TestCase("read", InboxBulkAction.Read, "Označeno jako přečtené: 2 konverzace.")]
    [TestCase("unread", InboxBulkAction.Unread, "Označeno jako nepřečtené: 2 konverzace.")]
    [TestCase("archive", InboxBulkAction.Archive, "Archivováno: 2 konverzace.")]
    public async Task BulkAction_WithoutAQuestion_CallsTheServerWithTheSelectedIds_AndReloadsTheList(string button, InboxBulkAction action, string toast)
    {
        var first = Message();
        var second = Message();
        var third = Message();
        _api.Items = [first, second, third];
        var cut = Render();
        cut.FindAll("[data-inbox-row-select]")[0].Change(true);
        cut.FindAll("[data-inbox-row-select]")[2].Change(true);
        _dispatcher.Clear();

        cut.Find($"[data-inbox-bulk='{button}']").Click();

        await cut.WaitForAssertionAsync(() => Assert.That(_api.Requests, Has.Count.EqualTo(2), "the list is read again"));
        Assert.Multiple(() =>
        {
            Assert.That(_api.BulkCalls.Single().OrganizerId, Is.EqualTo(OrganizerId));
            Assert.That(_api.BulkCalls.Single().Request.Action, Is.EqualTo(action));
            Assert.That(_api.BulkCalls.Single().Request.Ids, Is.EquivalentTo(new[] { NewestOf(first), NewestOf(third) }));
            Assert.That(_notifications.LastSuccessMessage, Is.EqualTo(toast));
            Assert.That(_dispatcher.OfType<InboxUnreadCountRequestedAction>().Single().Force, Is.True, "the unread count of the menu follows");
            Assert.That(cut.FindAll("[data-inbox-bulk-actions]"), Is.Empty, "the selection is gone");
        });
    }

    [Test]
    public void ArchiveView_OffersToReturnFromTheArchive_NotToArchive()
    {
        _api.Items = [Message()];
        var cut = Render("?view=archive");
        cut.Find("[data-inbox-row-select]").Change(true);

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-inbox-bulk='unarchive']"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("[data-inbox-bulk='archive']"), Is.Empty);
        });
    }

    // Delete and spam are final (D-098): the server is not asked before the organizer confirms, and not at all when he cancels.
    [TestCase("delete", InboxBulkAction.Delete, "Smazáno: 2 konverzace.")]
    [TestCase("spam", InboxBulkAction.Spam, "Smazáno jako spam: 2 konverzace.")]
    public async Task DeleteAndSpam_AskFirst_AndCallTheServerOnlyAfterTheConfirmation(string button, InboxBulkAction action, string toast)
    {
        _api.Items = [Message(), Message()];
        var cut = Render();
        cut.Find("[data-inbox-toolbar] input[type=checkbox]").Change(true);

        cut.Find($"[data-inbox-bulk='{button}']").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_api.BulkCalls, Is.Empty, "nothing before the question is answered");
            Assert.That(cut.Find("[role=alertdialog], [role=dialog]").TextContent, Does.Contain("Smažou se celé vybrané konverzace (2): 2 přijaté zprávy i s přílohami a s texty vašich odpovědí. Nejde to vrátit."));
        });

        cut.Find("[data-confirm]").Click();

        await cut.WaitForAssertionAsync(() => Assert.That(_api.BulkCalls, Has.Count.EqualTo(1)));
        Assert.Multiple(() =>
        {
            Assert.That(_api.BulkCalls.Single().Request.Action, Is.EqualTo(action));
            Assert.That(_api.BulkCalls.Single().Request.Ids, Has.Count.EqualTo(2));
            Assert.That(_notifications.LastSuccessMessage, Is.EqualTo(toast));
        });
    }

    [Test]
    public void Delete_Cancelled_CallsNothing_AndKeepsTheSelection()
    {
        _api.Items = [Message(), Message()];
        var cut = Render();
        cut.Find("[data-inbox-toolbar] input[type=checkbox]").Change(true);
        cut.Find("[data-inbox-bulk='delete']").Click();

        cut.Find("[data-cancel]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_api.BulkCalls, Is.Empty);
            Assert.That(cut.Find("[data-inbox-selected-count]").TextContent, Is.EqualTo("Vybráno: 2 konverzace"));
            Assert.That(cut.FindAll("[role=alertdialog], [role=dialog]"), Is.Empty);
        });
    }

    // A selection far down a long page must still see its actions: the bar sticks to the top while e-mails are selected. Without a
    // selection it scrolls away with the list (on a phone it is two rows tall), except while it holds the focus after an action.
    [Test]
    public void TheBar_SticksWhileMessagesAreSelected()
    {
        _api.Items = [Message(), Message()];
        var cut = Render();
        var bar = () => cut.Find("[data-inbox-toolbar]").ClassList;
        Assert.Multiple(() =>
        {
            Assert.That(bar(), Does.Contain("focus-within:sticky"));
            Assert.That(bar(), Does.Not.Contain("sticky"));
            Assert.That(cut.Find("[data-inbox-toolbar]").GetAttribute("tabindex"), Is.EqualTo("-1"), "a target the focus can be moved to");
        });

        cut.FindAll("[data-inbox-row-select]")[1].Change(true);

        Assert.That(bar(), Does.Contain("sticky"));
    }

    // The action reads the list again without the skeleton: the rows and the bar stay while it asks, so the page keeps its place.
    [Test]
    public async Task BulkAction_ReadsTheListAgainWithoutTheSkeleton_AndGivesTheFocusBackToTheBar()
    {
        _api.Items = [Message(), Message()];
        var cut = Render();
        var bar = cut.Find("[data-inbox-toolbar]").GetAttribute("blazor:elementReference");
        Assert.That(bar, Is.Not.Null.And.Not.Empty, "the id is printed in the render that created the bar");
        cut.FindAll("[data-inbox-row-select]")[1].Change(true);
        var reload = new TaskCompletionSource<PaginatedResponseOfMailThreadSummaryResponse>();
        _api.Pending.Enqueue(reload);

        cut.Find("[data-inbox-bulk='read']").Click();

        await cut.WaitForAssertionAsync(() => Assert.That(_api.Requests, Has.Count.EqualTo(2)));
        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-inbox-loading]"), Is.Empty, "no skeleton while the list is read again");
            Assert.That(cut.FindAll("[data-inbox-row]"), Has.Count.EqualTo(2));
            Assert.That(cut.FindAll("[data-inbox-bulk]").All(b => b.HasAttribute("disabled")), Is.True, "nothing twice while it runs");
            Assert.That(cut.Find("[data-inbox-list]").GetAttribute("aria-busy"), Is.EqualTo("true"));
            Assert.That(cut.Find("[data-inbox-list]").ClassList, Does.Contain("pointer-events-none"), "rows that may be gone are not clickable");
            Assert.That(FocusCalls(), Is.Empty, "not while the buttons are still disabled");
        });

        reload.SetResult(Response(Message(), Message()));

        await cut.WaitForAssertionAsync(() => Assert.That(FocusCalls(), Has.Count.EqualTo(1)));
        Assert.That(((ElementReference)FocusCalls()[0].Arguments[0]!).Id, Is.EqualTo(bar));
        Assert.That(cut.Find("[data-inbox-list]").HasAttribute("aria-busy"), Is.False);
        Assert.That(cut.Find("[data-inbox-list]").ClassList, Does.Not.Contain("pointer-events-none"));
    }

    [Test]
    public async Task MarkAllRead_GivesTheFocusBackToTheBar_WhoseButtonIsGone()
    {
        _api.Items = [Message(m => m.UnreadCount = 1)];
        var cut = Render();
        var bar = cut.Find("[data-inbox-toolbar]").GetAttribute("blazor:elementReference");
        _api.Items = [Message()];

        cut.Find("[data-inbox-mark-all-read]").Click();

        await cut.WaitForAssertionAsync(() => Assert.That(FocusCalls(), Has.Count.EqualTo(1)));
        Assert.Multiple(() =>
        {
            Assert.That(((ElementReference)FocusCalls()[0].Arguments[0]!).Id, Is.EqualTo(bar));
            Assert.That(cut.FindAll("[data-inbox-mark-all-read]"), Is.Empty, "nothing left to mark: the button the focus was on is gone");
        });
    }

    [Test]
    public async Task BulkDelete_OfEveryMessage_MovesTheFocusNowhere()
    {
        // The list and its bar are gone (the empty mailbox stands there): focusIfLost is not asked to focus a bar that does not exist.
        _api.Items = [Message()];
        var cut = Render();
        cut.Find("[data-inbox-row-select]").Change(true);
        cut.Find("[data-inbox-bulk='delete']").Click();
        _api.Items = [];

        cut.Find("[data-confirm]").Click();

        await cut.WaitForAssertionAsync(() => Assert.That(cut.FindAll("[data-inbox-empty]"), Has.Count.EqualTo(1)));
        Assert.That(FocusCalls(), Is.Empty);
    }

    private IReadOnlyList<JSRuntimeInvocation> FocusCalls() =>
        _ctx.JSInterop.Invocations.Where(i => i.Identifier == "Tabormat.focusIfLost").ToList();

    [Test]
    public async Task BulkAction_WhenTheServerFails_ShowsTheErrorAndKeepsTheSelection()
    {
        _api.Items = [Message()];
        _api.BulkError = new HttpRequestException("down");
        var cut = Render();
        cut.Find("[data-inbox-row-select]").Change(true);

        cut.Find("[data-inbox-bulk='read']").Click();

        await cut.WaitForAssertionAsync(() => Assert.That(_notifications.ErrorMessages, Has.Count.EqualTo(1)));
        Assert.Multiple(() =>
        {
            Assert.That(_notifications.LastSuccessMessage, Is.Null);
            Assert.That(cut.Find("[data-inbox-selected-count]").TextContent, Is.EqualTo("Vybráno: 1 konverzace"), "the organizer can try again");
        });
    }

    [Test]
    public async Task BulkAction_WhenNoneOfTheMessagesExistAnyMore_SaysSoInsteadOfSuccess()
    {
        _api.Items = [Message()];
        _api.BulkAffected = 0;
        var cut = Render();
        cut.Find("[data-inbox-row-select]").Change(true);

        cut.Find("[data-inbox-bulk='read']").Click();

        await cut.WaitForAssertionAsync(() => Assert.That(_notifications.LastSuccessMessage, Is.EqualTo("Žádná ze zpráv už neexistuje.")));
    }

    [TestCase("")]
    [TestCase("?view=unassigned")]
    [TestCase("?view=archive")]
    public async Task MarkAllRead_SendsTheFiltersOfTheList_NotThePage(string query)
    {
        _api.Items = [Message(m => m.UnreadCount = 1)];
        var cut = Render($"{query}{(query.Length == 0 ? "?" : "&")}campId={SummerCampId}&search=dotaz");

        cut.Find("[data-inbox-mark-all-read]").Click();

        await cut.WaitForAssertionAsync(() => Assert.That(_api.MarkAllReadCalls, Has.Count.EqualTo(1)));
        var request = _api.MarkAllReadCalls.Single().Request;
        Assert.Multiple(() =>
        {
            Assert.That(request.CampId, Is.EqualTo(query == "?view=unassigned" ? null : SummerCampId), "an unassigned e-mail has no event");
            Assert.That(request.Unassigned, Is.EqualTo(query == "?view=unassigned"));
            Assert.That(request.Archived, Is.EqualTo(query == "?view=archive"));
            Assert.That(request.Search, Is.EqualTo("dotaz"));
            Assert.That(_notifications.LastSuccessMessage, Is.EqualTo("Označeno jako přečtené: 3 zprávy."));
            Assert.That(_dispatcher.OfType<InboxUnreadCountRequestedAction>().Single().Force, Is.True);
        });
    }

    // Everything on the page is read, but the list goes on: the unread e-mails of the other pages are the reason for the button.
    [TestCase(1, 0, TestName = "MarkAllRead_OnePageAllRead_NothingToMark")]
    [TestCase(45, 1, TestName = "MarkAllRead_AllReadHereButMoreThanOnePage_IsOffered")]
    public void MarkAllRead_IsOffered_WhenThePageHasNoUnread_ButOtherPagesMay(int totalCount, int expectedButtons)
    {
        _api.Items = [Message()];
        _api.TotalCount = totalCount;

        var cut = Render();

        Assert.That(cut.FindAll("[data-inbox-mark-all-read]"), Has.Count.EqualTo(expectedButtons));
    }

    [Test]
    public async Task MarkAllRead_WhenNothingWasUnread_SaysSo()
    {
        _api.Items = [Message(m => m.UnreadCount = 1)];
        _api.MarkAllReadAffected = 0;
        var cut = Render();

        cut.Find("[data-inbox-mark-all-read]").Click();

        await cut.WaitForAssertionAsync(() => Assert.That(_notifications.LastSuccessMessage, Is.EqualTo("Žádná nepřečtená zpráva k označení.")));
    }

    [Test]
    public async Task MarkAllRead_WhenTheServerFails_ShowsTheError_AndTheListStaysAsItWas()
    {
        _api.Items = [Message(m => m.UnreadCount = 1)];
        _api.MarkAllReadError = new HttpRequestException("down");
        var cut = Render();

        cut.Find("[data-inbox-mark-all-read]").Click();

        await cut.WaitForAssertionAsync(() => Assert.That(_notifications.ErrorMessages, Has.Count.EqualTo(1)));
        Assert.Multiple(() =>
        {
            Assert.That(_notifications.LastSuccessMessage, Is.Null);
            Assert.That(_api.Requests, Has.Count.EqualTo(1), "no reload after a failure");
            Assert.That(cut.FindAll("[data-inbox-mark-all-read]"), Has.Count.EqualTo(1), "the organizer can try again");
            Assert.That(_dispatcher.OfType<InboxUnreadCountRequestedAction>(), Is.Empty);
        });
    }

    // The last page is emptied by the action: the list goes back to the last page that still exists instead of showing an empty one.
    [Test]
    public async Task BulkDelete_OfTheWholeLastPage_GoesBackToThePageBefore()
    {
        _api.Items = [Message(), Message()];
        _api.TotalCount = 22; // two e-mails on page 2 (20 per page)
        var cut = Render("?page=2");
        cut.Find("[data-inbox-toolbar] input[type=checkbox]").Change(true);
        cut.Find("[data-inbox-bulk='delete']").Click();
        _api.Items = [];
        _api.TotalCount = 20; // what is left after the delete: one page

        cut.Find("[data-confirm]").Click();

        await cut.WaitForAssertionAsync(() => Assert.That(CurrentAddress, Is.EqualTo("/organizer/inbox"), "page 1 is the default, so it is not written"));
        await cut.WaitForAssertionAsync(() => Assert.That(_api.Requests[^1].Page, Is.EqualTo(1)));
    }

    [Test]
    public async Task BulkDelete_OfPartOfTheLastPage_StaysOnThePage()
    {
        var stays = Message();
        var goes = Message();
        _api.Items = [stays, goes];
        _api.TotalCount = 22;
        var cut = Render("?page=2");
        selectBoxOf(cut, NewestOf(goes)).Change(true);
        cut.Find("[data-inbox-bulk='delete']").Click();
        _api.Items = [stays];
        _api.TotalCount = 21;

        cut.Find("[data-confirm]").Click();

        await cut.WaitForAssertionAsync(() => Assert.That(_api.Requests, Has.Count.EqualTo(2)));
        Assert.That(CurrentAddress, Is.EqualTo("/organizer/inbox?page=2"));

        static AngleSharp.Dom.IElement selectBoxOf(IRenderedComponent<Inbox> cut, Guid id) =>
            cut.Find($"[data-inbox-row][data-email-id='{id}'] [data-inbox-row-select]");
    }

    [Test]
    public void Selection_IsDropped_WhenTheFilterChanges()
    {
        _api.Items = [Message()];
        var cut = Render();
        cut.Find("[data-inbox-row-select]").Change(true);
        Assert.That(cut.FindAll("[data-inbox-selected-count]"), Has.Count.EqualTo(1));

        cut.Find("[data-inbox-view-filter]").Change("unread");

        cut.WaitForAssertion(() => Assert.That(_api.Requests, Has.Count.EqualTo(2)));
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-inbox-selected-count]"), Is.Empty));
    }

    [Test]
    public async Task Refresh_KeepsTheSelectionOfTheMessagesThatAreStillThere()
    {
        var stays = Message();
        var goes = Message();
        _api.Items = [stays, goes];
        var cut = Render();
        cut.Find("[data-inbox-toolbar] input[type=checkbox]").Change(true);

        _api.Items = [stays];
        cut.Find("[data-inbox-refresh]").Click();

        await cut.WaitForAssertionAsync(() => Assert.That(cut.Find("[data-inbox-selected-count]").TextContent, Is.EqualTo("Vybráno: 1 konverzace")));
    }

    [Test]
    public void Row_Unread_IsBoldMarkedAndSaidToAScreenReader()
    {
        var read = Message();
        var unread = Message(m => m.UnreadCount = 1);
        _api.Items = [unread, read];

        var cut = Render();

        var unreadRow = cut.Find($"[data-email-id='{NewestOf(unread)}']");
        var readRow = cut.Find($"[data-email-id='{NewestOf(read)}']");
        Assert.Multiple(() =>
        {
            Assert.That(unreadRow.GetAttribute("data-unread"), Is.EqualTo("true"));
            Assert.That(unreadRow.QuerySelector("[data-inbox-sender]")!.ClassList, Does.Contain("font-bold"));
            Assert.That(unreadRow.QuerySelector(".sr-only")!.TextContent, Does.Contain("Nepřečtená zpráva"));
            Assert.That(readRow.GetAttribute("data-unread"), Is.EqualTo("false"));
            Assert.That(readRow.QuerySelector("[data-inbox-sender]")!.ClassList, Does.Not.Contain("font-bold"));
            Assert.That(readRow.TextContent, Does.Not.Contain("Nepřečtená zpráva"));
        });
    }

    // ===== Conversations =====

    [Test]
    public void Row_OfAConversation_SaysHowManyMessagesItHas_AndHowManyAreUnread()
    {
        var thread = Conversation(3, t => t.UnreadCount = 2);
        _api.Items = [thread, Message(m => m.UnreadCount = 1)];

        var cut = Render();

        var row = cut.Find($"[data-thread-id='{thread.Id}']");
        var single = cut.FindAll("[data-inbox-row]")[1];
        Assert.Multiple(() =>
        {
            Assert.That(row.QuerySelector("[data-inbox-message-count] [aria-hidden=true]")!.TextContent, Is.EqualTo("4"));
            Assert.That(row.QuerySelector("[data-inbox-message-count] .sr-only")!.TextContent, Is.EqualTo("4 zprávy"));
            Assert.That(row.QuerySelector("[data-inbox-unread-count]")!.TextContent.Trim(), Is.EqualTo("2 nepřečtené"));
            Assert.That(row.QuerySelector("[data-inbox-sender] .sr-only")!.TextContent, Does.Contain("Nepřečtená konverzace."));
            Assert.That(row.QuerySelector("a")!.GetAttribute("href"), Is.EqualTo($"/organizer/inbox/{NewestOf(thread)}"), "the detail opens at the newest received message");
            Assert.That(single.QuerySelector("[data-inbox-message-count], [data-inbox-unread-count]"), Is.Null, "one message needs no numbers");
        });
    }

    [Test]
    public void Row_WhoseLastMessageIsTheOrganizersOwn_SaysItInThePreview()
    {
        _api.Items = [Conversation(1, t => { t.LastMessageDirection = MailDirection.Sent; t.LastMessagePreview = "Dobrý den, platí to."; })];

        var cut = Render();

        Assert.That(cut.Find("[data-inbox-preview]").TextContent, Is.EqualTo("Odchozí: Dobrý den, platí to."));
    }

    // The view "Nepřiřazené" has a conversation as soon as one of its messages belongs nowhere; the row says why it is there.
    [Test]
    public void Row_WithAnUnassignedMessage_AmongThoseOfAnApplication_SaysSo()
    {
        _api.Items =
        [
            Conversation(3, t => { t.CampId = SummerCampId; t.CampName = "Letní tábor Sázava"; t.UnassignedCount = 1; }),
            Conversation(2, t => t.UnassignedCount = 2),
        ];

        var cut = Render("?view=unassigned");

        var rows = cut.FindAll("[data-inbox-row]");
        Assert.Multiple(() =>
        {
            Assert.That(rows[0].QuerySelector("[data-inbox-unassigned-count]")!.TextContent.Trim(), Is.EqualTo("1 nepřiřazená zpráva"));
            Assert.That(rows[1].QuerySelector("[data-inbox-unassigned-count]"), Is.Null, "\"Nepřiřazeno\" says it already");
            Assert.That(rows[1].QuerySelector("[data-inbox-assignment=none]"), Is.Not.Null);
        });
    }

    [TestCase("read", InboxBulkAction.Read)]
    [TestCase("archive", InboxBulkAction.Archive)]
    public async Task BulkAction_TakesEveryReceivedMessageOfTheSelectedConversations(string button, InboxBulkAction action)
    {
        var first = Conversation(3);
        var second = Conversation(2);
        _api.Items = [first, second, Conversation(4)];
        var cut = Render();
        cut.FindAll("[data-inbox-row-select]")[0].Change(true);
        cut.FindAll("[data-inbox-row-select]")[1].Change(true);

        cut.Find($"[data-inbox-bulk='{button}']").Click();

        await cut.WaitForAssertionAsync(() => Assert.That(_api.BulkCalls, Has.Count.EqualTo(1)));
        Assert.Multiple(() =>
        {
            Assert.That(_api.BulkCalls.Single().Request.Action, Is.EqualTo(action));
            Assert.That(_api.BulkCalls.Single().Request.Ids, Is.EquivalentTo(first.ReceivedMessageIds.Concat(second.ReceivedMessageIds)));
        });
    }

    // All the old messages turned unread would make the number in the menu jump: the newest one is enough for the conversation to stand out again.
    [Test]
    public async Task BulkUnread_TakesOnlyTheNewestMessageOfEachConversation()
    {
        var first = Conversation(3);
        var second = Conversation(2);
        _api.Items = [first, second];
        var cut = Render();
        cut.Find("[data-inbox-toolbar] input[type=checkbox]").Change(true);

        cut.Find("[data-inbox-bulk='unread']").Click();

        await cut.WaitForAssertionAsync(() => Assert.That(_api.BulkCalls, Has.Count.EqualTo(1)));
        Assert.That(_api.BulkCalls.Single().Request.Ids, Is.EquivalentTo(new[] { NewestOf(first), NewestOf(second) }));
    }

    [Test]
    public void DeletingConversations_SaysHowManyMessagesGo()
    {
        _api.Items = [Conversation(3), Conversation(2), Conversation(1)];
        var cut = Render();
        cut.FindAll("[data-inbox-row-select]")[0].Change(true);
        cut.FindAll("[data-inbox-row-select]")[1].Change(true);

        cut.Find("[data-inbox-bulk='delete']").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[role=alertdialog], [role=dialog]").TextContent, Does.Contain("Smažou se celé vybrané konverzace (2): 5 přijatých zpráv"));
            Assert.That(cut.Find("[data-confirm]").TextContent, Does.Contain("Smazat konverzace (2)"));
        });
    }

    // The endpoint takes 100 messages: a page of long conversations goes in several requests.
    [Test]
    public async Task BulkAction_OnMoreMessagesThanTheServerTakesAtOnce_GoesInParts()
    {
        var threads = new[] { Conversation(100), Conversation(60) };
        _api.Items = [.. threads];
        var cut = Render();
        cut.Find("[data-inbox-toolbar] input[type=checkbox]").Change(true);

        cut.Find("[data-inbox-bulk='archive']").Click();

        await cut.WaitForAssertionAsync(() => Assert.That(_notifications.LastSuccessMessage, Is.EqualTo("Archivováno: 2 konverzace.")));
        Assert.Multiple(() =>
        {
            Assert.That(_api.BulkCalls.Select(c => c.Request.Ids.Count), Is.EqualTo(new[] { InboxBulkRequest.MaxIds, 60 }));
            Assert.That(_api.BulkCalls.SelectMany(c => c.Request.Ids), Is.EquivalentTo(threads.SelectMany(t => t.ReceivedMessageIds)));
        });
    }

    [Test]
    public async Task BulkAction_ThatFailsInTheMiddle_SaysSo_AndShowsWhatIsTrueNow()
    {
        _api.Items = [Conversation(100), Conversation(60)];
        _api.BulkError = new HttpRequestException("down");
        _api.BulkErrorFromCall = 2;
        var cut = Render();
        cut.Find("[data-inbox-toolbar] input[type=checkbox]").Change(true);
        _dispatcher.Clear();

        cut.Find("[data-inbox-bulk='archive']").Click();

        await cut.WaitForAssertionAsync(() => Assert.That(_api.Requests, Has.Count.EqualTo(2), "the list is read again"));
        Assert.Multiple(() =>
        {
            Assert.That(_notifications.ErrorMessages, Has.Count.EqualTo(1));
            Assert.That(_notifications.LastSuccessMessage, Is.Null);
            Assert.That(cut.Find("[data-inbox-selected-count]").TextContent, Is.EqualTo("Vybráno: 2 konverzace"), "the organizer can try again");
            Assert.That(_dispatcher.OfType<InboxUnreadCountRequestedAction>().Count(), Is.EqualTo(1));
        });
    }

    [Test]
    public void Row_WithoutNameOrSubject_FallsBackToTheAddressAndSaysThereIsNoSubject()
    {
        _api.Items = [Message(m => { m.CounterpartyName = ""; m.Subject = " "; })];

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-sender]").TextContent.Trim(), Is.EqualTo("matka@rodic.test"));
            Assert.That(cut.Find("[data-inbox-subject]").TextContent.Trim(), Is.EqualTo("(bez předmětu)"));
        });
    }

    [Test]
    public void Row_Flags_SayWhereTheMessageBelongs_AndWhatIsOddAboutIt()
    {
        var toApplication = Message(m => { m.ApplicationId = Guid.NewGuid(); m.ApplicationChildName = "Ondřej Testový"; m.CampId = SummerCampId; m.CampName = "Letní tábor Sázava"; m.HasAttachments = true; });
        var toCamp = Message(m => { m.CampId = SummerCampId; m.CampName = "Letní tábor Sázava"; });
        var unassigned = Message(m => { m.IsAutomatic = true; m.SenderVerification = SenderVerificationStatus.Failed; });
        _api.Items = [toApplication, toCamp, unassigned];

        var cut = Render();

        var first = cut.Find($"[data-email-id='{NewestOf(toApplication)}']");
        var second = cut.Find($"[data-email-id='{NewestOf(toCamp)}']");
        var third = cut.Find($"[data-email-id='{NewestOf(unassigned)}']");
        Assert.Multiple(() =>
        {
            Assert.That(first.QuerySelector("[data-inbox-assignment=application]")!.TextContent, Does.Contain("Ondřej Testový · Letní tábor Sázava"));
            Assert.That(first.QuerySelector("[data-inbox-attachments]")!.TextContent, Does.Contain("S přílohami"));
            Assert.That(second.QuerySelector("[data-inbox-assignment=camp]")!.TextContent, Does.Contain("Letní tábor Sázava"));
            Assert.That(second.QuerySelector("[data-inbox-attachments]"), Is.Null, "no attachments, no icon");
            Assert.That(third.QuerySelector("[data-inbox-assignment=none]")!.TextContent, Does.Contain("Nepřiřazeno"));
            Assert.That(third.QuerySelector("[data-inbox-automatic]")!.TextContent, Does.Contain("Automatická zpráva"));
            Assert.That(third.QuerySelector("[data-inbox-unverified]")!.TextContent, Does.Contain("Neověřený odesílatel"));
            Assert.That(first.QuerySelector("[data-inbox-unverified]"), Is.Null);
        });
    }

    // Only a failed check is a flag in the list: most domains publish no policy, so "unverified" would be on every row.
    [TestCase(SenderVerificationStatus.Unverified)]
    [TestCase(SenderVerificationStatus.Unknown)]
    [TestCase(SenderVerificationStatus.Verified)]
    public void Row_OnlyAFailedSenderCheckIsFlagged(SenderVerificationStatus status)
    {
        _api.Items = [Message(m => m.SenderVerification = status)];

        var cut = Render();

        Assert.That(cut.FindAll("[data-inbox-unverified]"), Is.Empty);
    }

    // ===== Header =====

    [Test]
    public void Summary_SaysHowManyAreUnread_WhenTheStoreKnows()
    {
        var cut = Render();
        Assert.That(cut.Find("[data-inbox-summary]").TextContent, Does.Not.Contain("nepřeč"));

        _inbox.SetState(new InboxState { IsLoaded = true, UnreadCount = 3 });

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-inbox-summary]").TextContent, Does.Contain("3 nepřečtené zprávy")));
    }

    [Test]
    public void SettingsLink_LeadsToTheMailSettings()
    {
        var cut = Render();

        Assert.That(cut.Find("[data-inbox-settings-link]").GetAttribute("href"), Is.EqualTo("/organizer/mail-settings"));
    }

    // No polling (D-101): the organizer asks again, and the menu's count is asked with it.
    [Test]
    public void Refresh_LoadsTheListAgain_AndAsksForTheUnreadCountAtOnce()
    {
        var cut = Render();

        cut.Find("[data-inbox-refresh]").Click();

        cut.WaitForAssertion(() => Assert.That(_api.Requests, Has.Count.EqualTo(2)));
        Assert.That(_dispatcher.OfType<InboxUnreadCountRequestedAction>().Single().Force, Is.True);
    }

    // ===== Empty states =====

    [Test]
    public void EmptyMailbox_SaysWhatArrivesThere_AndLinksTheSettings()
    {
        var cut = Render();

        var empty = cut.Find("[data-inbox-empty]");
        Assert.Multiple(() =>
        {
            Assert.That(empty.GetAttribute("data-inbox-empty"), Is.EqualTo("mailbox"));
            Assert.That(empty.TextContent, Does.Contain("Zatím tu nic není").And.Contain("které Tabormat stáhne z vaší schránky"));
            Assert.That(empty.TextContent, Does.Contain("Stahování schránky zapnete v Nastavení pošty."));
            Assert.That(empty.TextContent, Does.Not.Contain("@"), "no address is shown, the e-mails come from the mailbox of the organizer");
            Assert.That(cut.Find("[data-inbox-empty-settings]").GetAttribute("href"), Is.EqualTo("/organizer/mail-settings"));
        });
    }

    [TestCase("archive", "archive", "Archiv je prázdný")]
    [TestCase("unread", "unread", "Žádné nepřečtené zprávy")]
    [TestCase("unassigned", "unassigned", "Žádné nepřiřazené zprávy")]
    public void EmptyView_SaysWhatItMeans_NotThatNothingMatched(string view, string kind, string title)
    {
        var cut = Render($"?view={view}");

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-empty]").GetAttribute("data-inbox-empty"), Is.EqualTo(kind));
            Assert.That(cut.Find("[data-inbox-empty]").TextContent, Does.Contain(title));
        });
    }

    [TestCase("?search=nic")]
    [TestCase("?view=unread&search=nic")]
    public void EmptyFiltered_SaysNothingMatched(string query)
    {
        var cut = Render(query);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-empty]").GetAttribute("data-inbox-empty"), Is.EqualTo("filtered"));
            Assert.That(cut.Find("[data-inbox-empty]").TextContent, Does.Contain("Žádné zprávy neodpovídají zadaným filtrům."));
        });
    }

    // ===== Failure, loading and the signed-in organizer =====

    [Test]
    public void LoadFailure_ShowsTheError_AndRetryLoadsAgain()
    {
        _api.ListError = new HttpRequestException("down");
        var cut = Render();
        Assert.That(cut.Markup, Does.Contain("Nepodařilo se připojit k serveru."));

        _api.ListError = null;
        _api.Items = [Message()];
        cut.Find("[data-retry-button]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-inbox-row]"), Has.Count.EqualTo(1)));
    }

    [Test]
    public void ACampsFailure_DoesNotHideTheMessages()
    {
        _api.CampsError = new HttpRequestException("down");
        _api.Items = [Message()];

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-inbox-row]"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("[data-inbox-camp-filter] option"), Has.Count.EqualTo(1), "only \"Všechny\"");
        });
    }

    [Test]
    public void TheOrganizerBecomingKnownLater_LoadsTheList()
    {
        _auth.SetStateWithoutNotify(new AuthState { Role = "Organizer", EventTypes = [EventType.Camp] });
        _api.Items = [Message()];
        var cut = Render();
        Assert.That(_api.Requests, Is.Empty, "no organizer yet, nothing to ask");

        _auth.SetState(new AuthState { OrganizerId = OrganizerId, Role = "Organizer", EventTypes = [EventType.Camp] });

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-inbox-row]"), Has.Count.EqualTo(1)));
        Assert.That(_api.Requests.Single().OrganizerId, Is.EqualTo(OrganizerId));
    }

    // Typing in the search box changes the address again and again; only the answer to the last one is shown.
    [Test]
    public async Task AnOlderAnswerArrivingLate_DoesNotReplaceTheNewerOne()
    {
        var older = new TaskCompletionSource<PaginatedResponseOfMailThreadSummaryResponse>();
        var newer = new TaskCompletionSource<PaginatedResponseOfMailThreadSummaryResponse>();
        _api.Pending.Enqueue(older);
        _api.Pending.Enqueue(newer);
        var cut = Render("?search=a");
        _navigation.NavigateTo("/organizer/inbox?search=ab");
        cut.WaitForAssertion(() => Assert.That(_api.Requests, Has.Count.EqualTo(2)));

        newer.SetResult(Response(Message(m => m.Subject = "Nová odpověď")));
        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("Nová odpověď")));
        older.SetResult(Response(Message(m => m.Subject = "Stará odpověď")));

        await cut.InvokeAsync(() => { }); // the late answer is processed on the same dispatcher before this returns
        Assert.That(cut.Markup, Does.Not.Contain("Stará odpověď"));
    }

    [Test]
    public async Task Dispose_UnsubscribesFromTheStores()
    {
        Render();
        Assert.That((_auth.SubscriberCount, _inbox.SubscriberCount), Is.EqualTo((1, 1)));

        await _ctx.DisposeComponentsAsync();

        Assert.That((_auth.SubscriberCount, _inbox.SubscriberCount), Is.EqualTo((0, 0)));
    }

    private static PaginatedResponseOfMailThreadSummaryResponse Response(params MailThreadSummaryResponse[] items) =>
        new() { Items = items.ToList(), Page = 1, PageSize = Inbox.PageSize, TotalCount = items.Length };

    public sealed record ListRequest(
        Guid OrganizerId, Guid? CampId, bool? Unassigned, bool? Unread, bool? Archived, string? Search, int? Page, int? PageSize);

    private sealed class InboxApiClient : FakeTabormatApiClientBase
    {
        public List<ListRequest> Requests { get; } = new();
        public List<MailThreadSummaryResponse> Items { get; set; } = new();
        public int? TotalCount { get; set; }
        public Exception? ListError { get; set; }
        public Exception? CampsError { get; set; }
        public Queue<TaskCompletionSource<PaginatedResponseOfMailThreadSummaryResponse>> Pending { get; } = new();
        public List<(Guid OrganizerId, InboxBulkRequest Request)> BulkCalls { get; } = new();
        public List<(Guid OrganizerId, InboxMarkAllReadRequest Request)> MarkAllReadCalls { get; } = new();
        public Exception? BulkError { get; set; }
        public int BulkErrorFromCall { get; set; } = 1;
        public Exception? MarkAllReadError { get; set; }
        public int BulkAffected { get; set; } = 2;
        public int MarkAllReadAffected { get; set; } = 3;

        public override Task<InboxBulkResponse> BulkUpdateInboxMessagesAsync(Guid organizerId, InboxBulkRequest body, CancellationToken cancellationToken = default)
        {
            BulkCalls.Add((organizerId, body));
            return BulkError is not null && BulkCalls.Count >= BulkErrorFromCall
                ? Task.FromException<InboxBulkResponse>(BulkError)
                : Task.FromResult(new InboxBulkResponse { Affected = BulkAffected });
        }

        public override Task<InboxBulkResponse> MarkAllInboxMessagesReadAsync(Guid organizerId, InboxMarkAllReadRequest body, CancellationToken cancellationToken = default)
        {
            MarkAllReadCalls.Add((organizerId, body));
            return MarkAllReadError is not null
                ? Task.FromException<InboxBulkResponse>(MarkAllReadError)
                : Task.FromResult(new InboxBulkResponse { Affected = MarkAllReadAffected });
        }

        public override Task<PaginatedResponseOfMailThreadSummaryResponse> ListInboxThreadsAsync(Guid organizerId, Guid? campId = null,
            Guid? applicationId = null, bool? unassigned = null, bool? unread = null, bool? archived = null, string search = null!,
            int? page = null, int? pageSize = null, CancellationToken cancellationToken = default)
        {
            Requests.Add(new ListRequest(organizerId, campId, unassigned, unread, archived, search, page, pageSize));
            if (Pending.Count > 0)
            {
                return Pending.Dequeue().Task;
            }

            return ListError is not null
                ? Task.FromException<PaginatedResponseOfMailThreadSummaryResponse>(ListError)
                : Task.FromResult(new PaginatedResponseOfMailThreadSummaryResponse
                {
                    Items = Items, Page = page ?? 1, PageSize = pageSize ?? 20, TotalCount = TotalCount ?? Items.Count,
                });
        }

        public override Task<PaginatedResponseOfCampListItemResponse> GetOrganizerCampsAsync(Guid organizerId, int? page = null,
            int? pageSize = null, string sortBy = null!, CancellationToken cancellationToken = default) =>
            CampsError is not null
                ? Task.FromException<PaginatedResponseOfCampListItemResponse>(CampsError)
                : Task.FromResult(new PaginatedResponseOfCampListItemResponse
                {
                    Items =
                    [
                        new() { Id = AutumnCampId, Name = "Podzimní soustředění", StartDate = new DateTime(2026, 10, 1) },
                        new() { Id = SummerCampId, Name = "Letní tábor Sázava", StartDate = new DateTime(2026, 7, 1) },
                    ],
                    Page = 1, PageSize = pageSize ?? 10, TotalCount = 2,
                });
    }
}
