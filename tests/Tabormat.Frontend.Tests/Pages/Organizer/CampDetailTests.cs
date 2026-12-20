using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Bunit;
using Fluxor;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.Web.Virtualization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Ai;
using Tabormat.Frontend.Components.Data;
using Tabormat.Frontend.Components.Organizer.CampDetail;
using Tabormat.Frontend.Components.Special;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Store.CampDetail;
using Tabormat.Frontend.Pages.Organizer;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Frontend.Tests.Components.Organizer.CampDetail;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Pages.Organizer;

/// <summary>
/// The camp detail page: loading and error, breadcrumb, header (registration, share, poster), the tabs and what the
/// page shows in each of them. The tabs' own behaviour is tested on their components (Components/Organizer/CampDetail).
/// </summary>
[TestFixture]
public class CampDetailTests : CampDetailTestBase
{
    private IRenderedComponent<CampDetail> Render()
    {
        return _ctx.Render<CampDetail>(p =>
            p.Add(x => x.CampId, TestCampId));
    }

    private IRenderedComponent<CampDetail> RenderPageOnParticipantsTab(
        PaginatedResponseOfParticipantListItemResponse? response = null,
        PaginatedResponseOfCampInvoiceListItemResponse? invoicesResponse = null)
    {
        if (response != null)
            _apiClient.ParticipantsResult = response;
        if (invoicesResponse != null)
            _apiClient.CampInvoicesResult = invoicesResponse;
        _state.SetState(LoadedState() with { ActiveTab = "participants" });
        return Render();
    }

    // The page leaves a tab by dispatching SetCampDetailTabAction; the store's reducer switches the tab, which removes
    // the left tab's component together with its selection and floating bar.
    private void FollowTabChanges() => _dispatcher.Reduce = action =>
    {
        if (action is SetCampDetailTabAction tab)
            _state.SetState(CampDetailReducers.ReduceSetCampDetailTabAction(_state.Value, tab));
    };

    private void AsLeader()
    {
        _ctx.Services.AddSingleton<IState<AuthState>>(new FakeState<AuthState>(new AuthState
        {
            Role = "Organizer", OrganizerId = TestOrganizerId, TeamRole = TeamRole.Leader
        }));
        FollowTabChanges();
        _state.SetState(LoadedState());
    }

    [TestCase("readiness")]
    [TestCase("check-in")]
    [TestCase("invoices")]
    [TestCase("email-templates")]
    public void Leader_OwnerTabUrlFallsBackToOverviewWithoutMailOrAi(string tab)
    {
        AsLeader();
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo($"/organizer/camps/{TestCampId}?tab={tab}");
        var cut = Render();

        Assert.That(_state.Value.ActiveTab, Is.EqualTo("overview"));
        Assert.That(cut.FindAll("[role='tab']").Select(t => t.TextContent.Trim()), Is.EqualTo(new[] { "Přehled", "Účastníci", "Dokumenty", "Nastavení" }));
        Assert.That(cut.FindAll("[data-camp-inbox-link], a[href='/organizer/dashboard']"), Is.Empty);
        Assert.That(cut.FindComponents<McpProposals>(), Is.Empty);
        Assert.That(_apiClient.InboxUnreadRequests, Is.Empty);
        Assert.That(_apiClient.InvoicesCallCount, Is.Zero);

        nav.NavigateTo($"/organizer/camps/{TestCampId}?tab=settings");
        Assert.That(_state.Value.ActiveTab, Is.EqualTo("custom-fields"));
        Assert.That(cut.Markup, Does.Not.Contain("E-mailové šablony"));
        nav.NavigateTo($"/organizer/camps/{TestCampId}?tab={tab}");
        Assert.That(_state.Value.ActiveTab, Is.EqualTo("overview"));
    }

    [Test]
    public void Leader_ManagesParticipantsWithoutInvoicesOrExports()
    {
        AsLeader();
        var cut = RenderPageOnParticipantsTab(CreateParticipantsResponse(CreateParticipant("Jan", "Novák")));
        cut.Find("tbody input[type='checkbox']").Change(true);

        Assert.That(_apiClient.ParticipantsCallCount, Is.EqualTo(1));
        Assert.That(_apiClient.InvoicesCallCount, Is.Zero);
        Assert.That(cut.FindAll("[data-payment-status], [data-invoice-status], [data-part-payment-filter], [data-export-dropdown-toggle], [data-bulk-export-toggle]"), Is.Empty);
        Assert.That(cut.Markup, Does.Not.Contain("Vygenerovat faktury").And.Contain("Změnit stav"));
        cut.FindAll("button").Single(b => b.TextContent.Contains("Odeslat e-mail")).Click();
        Assert.That(cut.FindComponent<BulkEmailModal>().Instance.TeamMember, Is.True);
    }

    [Test]
    public void Leader_ManagesRequiredDocumentsWithoutFetchingTheOrganizationQueue()
    {
        AsLeader();
        _state.SetState(LoadedState() with { ActiveTab = "documents" });
        var cut = Render();
        Assert.That(cut.FindAll("[data-add-document]"), Has.Count.EqualTo(1));
        Assert.That(_apiClient.LastPendingDocumentsRequest, Is.Null);
    }

    // D-128: the Náhradníci tab where the event keeps a waitlist or somebody already waits; with the length of the line.
    [TestCase(false, null, null)]
    [TestCase(true, null, "Náhradníci")]
    [TestCase(true, 0, "Náhradníci")]
    [TestCase(true, 3, "Náhradníci (3)")]
    [TestCase(false, 2, "Náhradníci (2)")]
    public void TheNahradniciTab_AppearsWhereTheEventKeepsAWaitlistOrSomebodyWaits(bool allowWaitlist, int? waiting, string? expectedLabel)
    {
        _state.SetState(LoadedState(c => { c.AllowWaitlist = allowWaitlist; c.WaitlistCount = waiting; }));

        var cut = Render();

        var tab = cut.FindAll("button[role='tab']").SingleOrDefault(t => t.TextContent.Contains("Náhradníci"));
        if (expectedLabel is null)
        {
            Assert.That(tab, Is.Null);
            return;
        }

        Assert.That(tab, Is.Not.Null);
        // The text of a tab begins with the name of its icon.
        Assert.That(tab!.TextContent.Replace("hourglass_top", string.Empty).Trim(), Is.EqualTo(expectedLabel));
    }

    [Test]
    public void TheWaitlistTabOfTheUrl_ShowsTheWaitlist_EvenForAnEventWithoutOne()
    {
        _apiClient.WaitlistResult.AllowWaitlist = false;
        _state.SetState(LoadedState() with { ActiveTab = "waitlist" });

        var cut = Render();

        Assert.That(cut.FindAll("[data-tab='waitlist']"), Has.Count.EqualTo(1));
        Assert.That(cut.Find("[data-waitlist-disabled]").TextContent, Does.Contain("vypnutá"));
    }

    // ============================================================
    // READINESS TAB AND THE DRAFT OF A BULK E-MAIL (D-124, D-126)
    // ============================================================

    [Test]
    public void TheReadinessTab_ShowsTheReadinessOfTheEvent()
    {
        _apiClient.ReadinessResult = FakeReadinessApiClient.Event(2, 1, [FakeReadinessApiClient.Row("Anička", "Nováková", items: FakeReadinessApiClient.Item(ReadinessItemKind.DocumentMissing, "Chybí posudek"))]);
        _state.SetState(LoadedState() with { ActiveTab = "readiness" });

        var cut = Render();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-readiness-row]"), Has.Count.EqualTo(1)));
        Assert.That(cut.Find("[data-tab='readiness'] h2").TextContent, Is.EqualTo("Připravenost"));
    }

    // The draft of a bulk e-mail (D-126) is on the tab of the participants and of the readiness: "Upravit a odeslat" opens the form with its text and recipients, and the person's send carries the draft's id.
    [Test]
    public void TheDraftOfABulkEmail_OpensTheFormWithItsText_AndTheSendOfAPersonClosesTheDraft()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var draft = FakeProposalsApiClient.BulkDraft(TestCampId, [first, second]);
        _apiClient.Proposals.Add(draft);
        _apiClient.RecipientsResult = new BulkEmailRecipientsResponse
        {
            ParentCount = 2,
            Items = [new BulkEmailRecipientResponse { ApplicationId = first, ChildName = "Anička Nováková", HasParentEmail = true }],
        };
        var cut = RenderPageOnParticipantsTab();

        Assert.That(cut.WaitForElement("[data-proposals] h2").TextContent, Is.EqualTo("Koncept od AI asistenta"));
        Assert.That(cut.FindAll("[data-bulk-email-modal]"), Is.Empty, "the card opens nothing by itself");

        cut.Find("[data-proposal-open-draft]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-bulk-email-subject]").GetAttribute("value"), Is.EqualTo("Co chybí: {{childName}}"));
            Assert.That(cut.Find("[data-bulk-email-body]").TextContent, Does.Contain("{{missingItems}}"));
            Assert.That(cut.Find("[data-bulk-email-count]").TextContent, Does.Contain("2"));
            Assert.That(cut.Find("[data-bulk-email-draft-note]").TextContent, Does.Contain("Text napsal AI asistent"));
            Assert.That(_httpHandler.Requests, Is.Empty, "opening the form sends nothing");
        });

        cut.Find("[data-bulk-email-submit]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_httpHandler.Requests.Single().Fields["ProposalId"], Is.EqualTo(draft.Id.ToString()));
            Assert.That(cut.FindAll("[data-bulk-email-modal]"), Is.Empty);
            Assert.That(cut.FindAll($"[data-proposal-id='{draft.Id}']"), Is.Empty, "the card of a sent draft goes away");
        });
    }

    // ============================================================
    // INITIALIZATION
    // ============================================================

    // B-014: the header names the planned opening and closing (Prague time) next to the term and the place.
    [TestCase(true, true, "Plán registrace: od 01.03.2027 08:00 do 30.06.2027 23:59")]
    [TestCase(true, false, "Plán registrace: od 01.03.2027 08:00")]
    [TestCase(false, true, "Plán registrace: do 30.06.2027 23:59")]
    public void Header_ShowsThePlannedRegistration(bool hasFrom, bool hasTo, string expected)
    {
        _state.SetState(LoadedState(c =>
        {
            c.RegistrationOpenFrom = hasFrom ? new DateTime(2027, 3, 1, 7, 0, 0, DateTimeKind.Utc) : null;
            c.RegistrationOpenTo = hasTo ? new DateTime(2027, 6, 30, 21, 59, 0, DateTimeKind.Utc) : null;
        }));

        var cut = Render();

        Assert.That(cut.Find("[data-registration-schedule-text]").TextContent.Trim(), Is.EqualTo(expected));
    }

    [Test]
    public void Header_WithoutASchedule_SaysNothingAboutIt()
    {
        _state.SetState(LoadedState(c => { c.RegistrationOpenFrom = null; c.RegistrationOpenTo = null; }));

        var cut = Render();

        Assert.That(cut.FindAll("[data-registration-schedule]"), Is.Empty);
    }

    // B-027: next to the registration toggle the header lists what still blocks opening the registration, with links.
    private static RegistrationReadinessResponse PolicyMissing() => new()
    {
        Conditions =
        [
            new() { Condition = RegistrationCondition.PrivacyPolicy, IsMet = false, Message = "Vyplňte zásady ochrany osobních údajů." }
        ]
    };

    [Test]
    public void ClosedRegistration_WithUnmetConditions_ListsThemNextToTheToggle()
    {
        _state.SetState(LoadedState(c => c.IsRegistrationOpen = false) with { Readiness = PolicyMissing() });

        var cut = Render();

        var box = cut.Find("[data-before-opening]");
        Assert.Multiple(() =>
        {
            Assert.That(box.TextContent, Does.Contain("Než otevřete registraci"));
            Assert.That(box.QuerySelectorAll("a").Select(a => a.GetAttribute("href")),
                Is.EqualTo(new[] { "/organizer/privacy-policy" }));
            Assert.That(box.GetAttribute("role"), Is.Null, "shown on load, not announced");
        });
    }

    // A planned opening waits for the conditions (the scheduler skips it until they are met): the box says so, instead of
    // the header promising "Plán registrace: od …" next to a list of what blocks it. Without a plan, or after it, no lead.
    [TestCase(5, true)]
    [TestCase(null, false)]
    [TestCase(-1, false)]
    public void ClosedRegistration_WithUnmetConditions_SaysWhetherThePlannedOpeningWaitsForThem(int? closesInDays, bool expectLead)
    {
        var now = _clock.GetUtcNow().UtcDateTime;
        _state.SetState(LoadedState(c =>
        {
            c.IsRegistrationOpen = false;
            c.RegistrationOpenFrom = closesInDays is null ? null : now.AddDays(-2);
            c.RegistrationOpenTo = closesInDays is { } days ? now.AddDays(days) : null;
        }) with { Readiness = PolicyMissing() });

        var cut = Render();

        var lead = cut.FindAll("[data-before-opening] [data-readiness-lead]");
        Assert.That(lead.Select(l => l.TextContent.Trim()),
            Is.EqualTo(expectLead ? new[] { "Plánované otevření registrace proběhne, až vyřídíte:" } : Array.Empty<string>()));
    }

    [Test]
    public void OpenRegistration_ShowsNoBox()
    {
        _state.SetState(LoadedState(c => c.IsRegistrationOpen = true) with { Readiness = PolicyMissing() });

        var cut = Render();

        Assert.That(cut.FindAll("[data-before-opening]"), Is.Empty);
    }

    // A refused opening used to be one toast with the first missing condition; the box lists them all and is announced.
    [Test]
    public void RefusedOpening_AnnouncesTheUnmetConditions()
    {
        _state.SetState(CampDetailReducers.ReduceToggleCampRegistrationFailureAction(
            LoadedState(c => c.IsRegistrationOpen = false) with { IsTogglingRegistration = true },
            new ToggleCampRegistrationFailureAction("Před otevřením registrace musíte vyplnit zásady.", TestCampId, PolicyMissing())));

        var cut = Render();

        var box = cut.Find("[data-before-opening]");
        Assert.That(box.GetAttribute("role"), Is.EqualTo("alert"));
        Assert.That(box.QuerySelectorAll("li"), Has.Length.EqualTo(1));
        // The box was on the page before the click: its title changes, so the refused click visibly did something (D-076).
        Assert.That(box.QuerySelector("p")!.TextContent.Trim(), Is.EqualTo("Registraci zatím nejde otevřít"));
    }

    // A failed toggle is reported once – as the toast from CampDetailEffects. The page neither repeats it inline
    // nor replaces the camp detail with a page-level error.
    [Test]
    public void ToggleRegistrationFailure_PageStaysVisible_ErrorIsNotRepeatedInline()
    {
        const string error = "Před otevřením registrace vyplňte zásady ochrany osobních údajů.";
        _state.SetState(CampDetailReducers.ReduceToggleCampRegistrationFailureAction(
            LoadedState() with { IsTogglingRegistration = true },
            new ToggleCampRegistrationFailureAction(error)));

        var cut = Render();

        Assert.That(cut.Markup, Does.Not.Contain(error));
        Assert.That(cut.Markup, Does.Contain("Letní tábor 2025"), "camp header must stay rendered");
        Assert.That(cut.FindAll($"a[href='/organizer/camps/{TestCampId}/edit']"), Is.Not.Empty, "page actions must stay available");
    }

    // Regression: after a manual open the server cleared the passed RegistrationOpenTo, but the overview kept
    // showing "Registrace do <past date>" because only IsRegistrationOpen was copied from the toggle response.
    [Test]
    public void ToggleRegistrationSuccess_OverviewShowsTheReloadedSchedule()
    {
        var closedWithPassedPlan = LoadedState(c =>
        {
            c.IsRegistrationOpen = false;
            c.RegistrationOpenTo = new DateTime(2025, 6, 30);
        }) with { IsTogglingRegistration = true };
        var reloaded = CreateCamp(c =>
        {
            c.IsRegistrationOpen = true;
            c.RegistrationOpenTo = null;
        });
        _state.SetState(CampDetailReducers.ReduceToggleCampRegistrationSuccessAction(
            closedWithPassedPlan, new ToggleCampRegistrationSuccessAction(TestCampId, true, reloaded)));

        var cut = Render();

        // No planned end any more: the row is not drawn at all (an unplanned schedule is not a "—" row).
        Assert.That(cut.FindAll("dt").Select(dt => dt.TextContent.Trim()), Does.Not.Contain("Registrace do"));
        Assert.That(cut.Markup, Does.Not.Contain("30.06.2025"));
    }

    [Test]
    public void OnInit_DispatchesResetCampDetailAction()
    {
        Render();

        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<ResetCampDetailAction>());
    }

    [Test]
    public void OnInit_DispatchesLoadCampDetailAction_WithCampId()
    {
        Render();

        var loadAction = _dispatcher.DispatchedActions.OfType<LoadCampDetailAction>().FirstOrDefault();
        Assert.That(loadAction, Is.Not.Null);
        Assert.That(loadAction!.CampId, Is.EqualTo(TestCampId));
    }

    // ============================================================
    // LOADING STATE
    // ============================================================

    [Test]
    public void Loading_ShowsSkeleton()
    {
        _state.SetState(new CampDetailState { IsLoading = true });

        var cut = Render();

        Assert.That(cut.FindAll("[role='status'][aria-label='Načítání']"), Is.Not.Empty);
    }

    [Test]
    public void Loading_HidesContent()
    {
        _state.SetState(new CampDetailState { IsLoading = true });

        var cut = Render();

        // No tabs ("Přehled" is also the breadcrumb to the dashboard, so the tab bar itself is checked).
        Assert.That(cut.FindAll("[role='tablist']"), Is.Empty);
    }

    [Test]
    public void Error_ShowsAlert()
    {
        _state.SetState(new CampDetailState { IsLoading = false, ErrorMessage = "Tábor nenalezen" });

        var cut = Render();

        var alert = cut.Find("[role='alert']");
        Assert.That(alert, Is.Not.Null);
        Assert.That(cut.Markup, Does.Contain("Tábor nenalezen"));
    }

    // Regression: a failed load showed only an Alert, without the "Zkusit znovu" every other page offers.
    [Test]
    public void Error_OffersRetry_WhichReloadsTheCamp()
    {
        _state.SetState(new CampDetailState { IsLoading = false, ErrorMessage = "Tábor se nepodařilo načíst." });
        var cut = Render();
        var loadsBefore = _dispatcher.DispatchedActions.OfType<LoadCampDetailAction>().Count();

        cut.Find("[data-error-state] [data-retry-button]").Click();

        Assert.That(_dispatcher.DispatchedActions.OfType<LoadCampDetailAction>().Count(), Is.EqualTo(loadsBefore + 1));
    }

    // ============================================================
    // BREADCRUMB
    // ============================================================

    [Test]
    public void Breadcrumb_ShowsDashboardLink()
    {
        _state.SetState(LoadedState());

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("/organizer/dashboard"));
        Assert.That(cut.Markup, Does.Contain("Přehled"));
    }

    [Test]
    public void Breadcrumb_ShowsCampsLink()
    {
        _state.SetState(LoadedState());

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("/organizer/camps"));
        Assert.That(cut.Markup, Does.Contain("Tábory"));
    }

    [Test]
    public void Breadcrumb_ShowsCampName()
    {
        _state.SetState(LoadedState());

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Letní tábor 2025"));
    }

    // ============================================================
    // HEADER
    // ============================================================

    [Test]
    public void Header_ShowsCampName()
    {
        _state.SetState(LoadedState());

        var cut = Render();

        var heading = cut.Find("h1");
        Assert.That(heading.TextContent, Does.Contain("Letní tábor 2025"));
    }

    [Test]
    public void Header_ShowsDates()
    {
        _state.SetState(LoadedState());

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("01.07.2025 – 14.07.2025"));
    }

    // B-146: a one-day event (D-051) has its day once in the header, not „14.01.2027 – 14.01.2027“.
    [Test]
    public void Header_OneDayEvent_ShowsItsDayOnce()
    {
        _state.SetState(LoadedState(c => c.StartDate = c.EndDate = new DateTime(2027, 1, 14)));

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("14.01.2027"));
        Assert.That(cut.Markup, Does.Not.Contain("14.01.2027 –"));
    }

    [Test]
    public void Header_ShowsLocation()
    {
        _state.SetState(LoadedState());

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Sázava"));
        Assert.That(cut.Markup, Does.Contain("location_on"));
    }

    [Test]
    public void Header_ShowsPhoto_LazyLoaded()
    {
        _state.SetState(LoadedState());

        var cut = Render();

        var img = cut.Find("img");
        Assert.That(img.GetAttribute("src"), Is.EqualTo("https://tabor.cz/photo.jpg"));
        Assert.That(img.GetAttribute("loading"), Is.EqualTo("lazy"));
    }

    [Test]
    public void Header_NoPhoto_RendersNoImage()
    {
        _state.SetState(LoadedState(c => c.PhotoUrl = null));

        var cut = Render();

        Assert.That(cut.FindAll("img"), Is.Empty);
    }

    [Test]
    public void Header_HidesLocation_WhenNull()
    {
        _state.SetState(LoadedState(c => c.Location = null));

        var cut = Render();

        Assert.That(cut.Markup, Does.Not.Contain("location_on"));
    }

    // ============================================================
    // REGISTRATION TOGGLE
    // ============================================================

    [Test]
    public void Toggle_ShowsRegistrationLabel()
    {
        _state.SetState(LoadedState());

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Registrace"));
    }

    [Test]
    public void Toggle_Open_ShowsSuccessBadge()
    {
        _state.SetState(LoadedState(c => c.IsRegistrationOpen = true));

        var cut = Render();

        // The header badge is the one place of the state next to the toggle (B-092: no stat card repeats it).
        Assert.That(cut.Find("[data-registration-state]").TextContent.Trim(), Is.EqualTo("Otevřená"));
    }

    [Test]
    public void Toggle_Closed_ShowsNeutralBadge()
    {
        _state.SetState(LoadedState(c => c.IsRegistrationOpen = false));

        var cut = Render();

        Assert.That(cut.Find("[data-registration-state]").TextContent.Trim(), Is.EqualTo("Uzavřená"));
    }

    [Test]
    public void Toggle_ClosingRegistration_IsDispatched()
    {
        // Closing registration is always allowed.
        _state.SetState(LoadedState(c => c.IsRegistrationOpen = true));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("input[role='switch']").Change(false);

        Assert.That(_dispatcher.DispatchedActions.OfType<ToggleCampRegistrationAction>().Single(),
            Is.EqualTo(new ToggleCampRegistrationAction(TestCampId, false)));
        Assert.That(cut.Markup, Does.Not.Contain("Registraci nelze otevřít"));
    }

    // The rule of opening registration is the server's (the conditions it reports, such as the privacy policy): the page dispatches the
    // toggle, shows no copy of the rule and leaves the verdict (a 400 shown as a toast, CampDetailEffectsTests) to the server (audit A1).
    [Test]
    public void Toggle_OpeningRegistration_IsDispatched_TheServerDecides()
    {
        _state.SetState(LoadedState(c => c.IsRegistrationOpen = false));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("input[role='switch']").Change(true);

        Assert.That(_dispatcher.DispatchedActions.OfType<ToggleCampRegistrationAction>().ToList(),
            Is.EqualTo(new[] { new ToggleCampRegistrationAction(TestCampId, true) }));
        Assert.That(cut.Markup, Does.Not.Contain("Registraci nelze otevřít"));
    }

    [Test]
    public void Toggle_ShowsLoadingState()
    {
        _state.SetState(LoadedState() with { IsTogglingRegistration = true });

        var cut = Render();

        var toggle = cut.Find("input[role='switch']");
        Assert.That(toggle.GetAttribute("disabled"), Is.Not.Null);
    }

    // ============================================================
    // ACTION BUTTONS
    // ============================================================

    [Test]
    public void EditButton_NavigatesToCampEdit()
    {
        _state.SetState(LoadedState());

        var cut = Render();

        var editLink = cut.Find("a[href*='edit']");
        Assert.That(editLink.GetAttribute("href"), Is.EqualTo($"/organizer/camps/{TestCampId}/edit"));
        Assert.That(editLink.TextContent, Does.Contain("Upravit"));
    }

    // ============================================================
    // TABS
    // ============================================================

    [Test]
    public void Tabs_ShowsAllTabsInOrder()
    {
        _state.SetState(LoadedState());

        var cut = Render();

        // Visible label without the aria-hidden icon ligature.
        var tabTexts = cut.FindAll("[role='tab']")
            .Select(t => string.Concat(t.ChildNodes.Where(n => n.NodeType == AngleSharp.Dom.NodeType.Text).Select(n => n.TextContent)).Trim());
        Assert.That(tabTexts, Is.EqualTo(new[] { "Přehled", "Účastníci", "Připravenost", "Dokumenty", "Nástup", "Faktury", "Nastavení" }));
        Assert.That(cut.FindAll("[role='tablist'][aria-label='Záložky nastavení']"), Is.Empty, "the settings row opens only under Nastavení");
    }

    // UX review W1: twelve tabs in one row did not fit a 1366 px laptop; the settings are one tab with its own row, and each keeps its ?tab=<key>.
    [TestCase("custom-fields", "Vlastní pole")]
    [TestCase("parent-info", "Informace pro rodiče")]
    [TestCase("email-templates", "E-mailové šablony")]
    [TestCase("transport", "Doprava")]
    [TestCase("changes", "Změny po odeslání")]
    public void Tabs_ASettingsTab_SelectsNastaveni_AndItselfInTheRowBelow(string key, string label)
    {
        _state.SetState(LoadedState() with { ActiveTab = key });

        var cut = Render();

        var primary = cut.Find("[role='tablist'][aria-label='Záložky']");
        var settings = cut.Find("[role='tablist'][aria-label='Záložky nastavení']");
        Assert.Multiple(() =>
        {
            Assert.That(primary.QuerySelector("[role='tab'][aria-selected='true']")!.TextContent.Trim(), Is.EqualTo("Nastavení"));
            Assert.That(settings.QuerySelectorAll("[role='tab']").Select(t => t.TextContent.Trim()),
                Is.EqualTo(new[] { "E-mailové šablony", "Vlastní pole", "Informace pro rodiče", "Doprava", "Změny po odeslání" }));
            Assert.That(settings.QuerySelector("[role='tab'][aria-selected='true']")!.TextContent.Trim(), Is.EqualTo(label));
        });
    }

    [Test]
    public void Tabs_ClickOnNastaveni_OpensItsFirstTab()
    {
        _state.SetState(LoadedState());
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.FindAll("[role='tab']").First(t => t.TextContent.Trim() == "Nastavení").Click();

        // The fake state does not follow the action, so the page dispatches the same tab once more for the new ?tab=.
        Assert.Multiple(() =>
        {
            Assert.That(_dispatcher.DispatchedActions.OfType<SetCampDetailTabAction>().Select(a => a.Tab).Distinct(), Is.EqualTo(new[] { "email-templates" }));
            Assert.That(nav.Uri, Does.EndWith("?tab=email-templates"));
        });
    }

    [Test]
    public void Tabs_ClickInTheSettingsRow_SwitchesTheSettingsTab()
    {
        _state.SetState(LoadedState() with { ActiveTab = "custom-fields" });
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("[role='tablist'][aria-label='Záložky nastavení']").QuerySelectorAll("[role='tab']").First(t => t.TextContent.Trim() == "Informace pro rodiče").Click();

        Assert.That(_dispatcher.DispatchedActions.OfType<SetCampDetailTabAction>().Select(a => a.Tab).Distinct(), Is.EqualTo(new[] { "parent-info" }));
    }

    // Nobody links ?tab=settings, but a hand-typed one opens the first settings tab instead of an empty page.
    [Test]
    public void TabQuery_Settings_OpensTheFirstSettingsTab()
    {
        _state.SetState(LoadedState());
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo($"/organizer/camps/{TestCampId}?tab=settings");
        _dispatcher.DispatchedActions.Clear();

        Render();

        Assert.That(_dispatcher.DispatchedActions.OfType<SetCampDetailTabAction>().Single().Tab, Is.EqualTo("email-templates"));
    }

    [Test]
    public void Tabs_OverviewIsActiveByDefault()
    {
        _state.SetState(LoadedState());

        var cut = Render();

        var activeTab = cut.Find("[role='tab'][aria-selected='true']");
        Assert.That(activeTab.TextContent, Does.Contain("Přehled"));
    }

    [Test]
    public void Tabs_ClickDispatches_SetCampDetailTabAction()
    {
        _state.SetState(LoadedState());
        _dispatcher.DispatchedActions.Clear();

        var cut = Render();

        var participantsTab = cut.FindAll("[role='tab']").First(t => t.TextContent.Contains("Účastníci"));
        participantsTab.Click();

        var tabAction = _dispatcher.DispatchedActions.OfType<SetCampDetailTabAction>().FirstOrDefault();
        Assert.That(tabAction, Is.Not.Null);
        Assert.That(tabAction!.Tab, Is.EqualTo("participants"));
    }

    // Regression: ?tab= was only read on load, so a refresh or a shared link lost the tab.
    [Test]
    public void Tabs_Click_KeepsTheTabInTheUrl()
    {
        _state.SetState(LoadedState());
        var cut = Render();
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();

        cut.FindAll("[role='tab']").First(t => t.TextContent.Contains("Účastníci")).Click();
        Assert.That(nav.Uri, Does.EndWith("?tab=participants"));
    }

    // B-101: the order of a table (?sort=) belongs to the tab it was chosen on; another tab starts in its default order.
    [Test]
    public void Tabs_Click_DropsTheSortOfThePreviousTab()
    {
        _state.SetState(LoadedState() with { ActiveTab = "participants" });
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo($"/organizer/camps/{TestCampId}?tab=participants&sort=-age");
        var cut = Render();

        cut.FindAll("[role='tab']").First(t => t.TextContent.Contains("Faktury")).Click();

        Assert.That(new Uri(nav.Uri).Query, Is.EqualTo("?tab=invoices"));
    }

    [Test]
    public void Tabs_ClickOverview_DropsTheTabFromTheUrl()
    {
        _state.SetState(LoadedState() with { ActiveTab = "participants" });
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("/organizer/camps/x?tab=participants");
        var cut = Render();

        cut.FindAll("[role='tab']").First(t => t.TextContent.Contains("Přehled")).Click();

        Assert.That(nav.Uri, Does.Not.Contain("tab="));
    }

    // Regression (D-063): Přehled kept "1 nová přihláška čeká" after the organizer approved it in Účastníci, because it
    // shows the camp the page loaded once. Back on Přehled the page reloads the camp quietly.
    [Test]
    public void Tabs_BackOnOverview_RefreshesTheCamp()
    {
        _state.SetState(LoadedState() with { ActiveTab = "participants" });
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.FindAll("[role='tab']").First(t => t.TextContent.Contains("Přehled")).Click();

        Assert.Multiple(() =>
        {
            Assert.That(_dispatcher.DispatchedActions.OfType<RefreshCampDetailAction>().Single().CampId, Is.EqualTo(TestCampId));
            Assert.That(_dispatcher.DispatchedActions.OfType<LoadCampDetailAction>(), Is.Empty, "no skeleton over the page");
        });
    }

    // Only Přehled shows the page's counts: leaving it, or the first load, needs no second request.
    [Test]
    public void Tabs_LeavingOverview_DoesNotRefreshTheCamp()
    {
        _state.SetState(LoadedState());
        var cut = Render();

        cut.FindAll("[role='tab']").First(t => t.TextContent.Contains("Účastníci")).Click();

        Assert.That(_dispatcher.DispatchedActions.OfType<RefreshCampDetailAction>(), Is.Empty);
    }

    [Test]
    public void TabQuery_BackToOverview_RefreshesTheCamp()
    {
        _state.SetState(LoadedState() with { ActiveTab = "invoices" });
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo($"/organizer/camps/{TestCampId}?tab=invoices");
        Render();
        _dispatcher.DispatchedActions.Clear();

        nav.NavigateTo($"/organizer/camps/{TestCampId}");

        Assert.That(_dispatcher.DispatchedActions.OfType<RefreshCampDetailAction>().Single().CampId, Is.EqualTo(TestCampId));
    }

    // Back/forward or a link to another ?tab= of the open page changes only the query: the page follows it.
    [Test]
    public void TabQuery_ChangesWhileOpen_SwitchesTheTab()
    {
        _state.SetState(LoadedState());
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo($"/organizer/camps/{TestCampId}");
        Render();
        _dispatcher.DispatchedActions.Clear();

        nav.NavigateTo($"/organizer/camps/{TestCampId}?tab=invoices");

        var tabAction = _dispatcher.DispatchedActions.OfType<SetCampDetailTabAction>().SingleOrDefault();
        Assert.That(tabAction?.Tab, Is.EqualTo("invoices"));
    }

    [Test]
    public void TabQuery_RemovedWhileOpen_SwitchesBackToOverview()
    {
        _state.SetState(LoadedState() with { ActiveTab = "invoices" });
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo($"/organizer/camps/{TestCampId}?tab=invoices");
        Render();
        _dispatcher.DispatchedActions.Clear();

        nav.NavigateTo($"/organizer/camps/{TestCampId}");

        var tabAction = _dispatcher.DispatchedActions.OfType<SetCampDetailTabAction>().SingleOrDefault();
        Assert.That(tabAction?.Tab, Is.EqualTo("overview"));
    }

    // A re-render with the same ?tab= (any parameter update) must not pull the user back to the URL's tab.
    [Test]
    public void TabQuery_Unchanged_DoesNotSwitchTheTab()
    {
        _state.SetState(LoadedState() with { ActiveTab = "invoices" });
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo($"/organizer/camps/{TestCampId}?tab=invoices");
        var cut = Render();
        _state.SetState(LoadedState() with { ActiveTab = "participants" });
        _dispatcher.DispatchedActions.Clear();

        cut.Render(p => p.Add(x => x.CampId, TestCampId));

        Assert.That(_dispatcher.DispatchedActions.OfType<SetCampDetailTabAction>(), Is.Empty);
    }

    // Regression: on a phone the photo placeholder, three full-width buttons and a one-line truncated name filled the
    // whole first screen.
    [Test]
    public void Header_WithoutPhoto_HidesThePlaceholderOnPhones_AndWrapsTheName()
    {
        _state.SetState(LoadedState(c => c.PhotoUrl = null));
        var cut = Render();

        var photo = cut.Find("[data-camp-photo]");
        Assert.That(photo.ClassList, Does.Contain("hidden"));
        Assert.That(photo.ClassList, Does.Contain("md:flex"));
        var h1 = cut.Find("h1");
        Assert.That(h1.ClassList, Does.Contain("line-clamp-2"));
        Assert.That(h1.ClassList, Does.Not.Contain("truncate"));
        Assert.That(cut.Find("[data-camp-actions]").ClassList, Does.Contain("grid-cols-2"));
    }

    [Test]
    public void Header_WithPhoto_ShowsItOnAllScreens()
    {
        _state.SetState(LoadedState());
        var cut = Render();

        Assert.That(cut.Find("[data-camp-photo]").ClassList, Does.Not.Contain("hidden"));
    }

    // Regression: the "Sdílet" menu did not say it was open (aria-expanded) and Escape did not close it.
    [Test]
    public void ShareMenu_AnnouncesItsState_AndEscapeClosesIt()
    {
        _state.SetState(LoadedState());
        var cut = Render();
        var share = cut.Find("[data-camp-actions] button[aria-haspopup]");
        Assert.That(share.GetAttribute("aria-expanded"), Is.EqualTo("false"));

        share.Click();

        share = cut.Find("[data-camp-actions] button[aria-haspopup]");
        Assert.That(share.GetAttribute("aria-expanded"), Is.EqualTo("true"));
        Assert.That(cut.Find("[data-share-menu]").Id, Is.EqualTo(share.GetAttribute("aria-controls")));
        // The items stay buttons (camp-lifecycle e2e finds them by role and name).
        var items = cut.FindAll("[data-share-menu] button").Select(b => b.TextContent).ToList();
        Assert.That(items, Has.Count.EqualTo(2));
        Assert.That(items[0], Does.Contain("Kopírovat link na tábor"));
        Assert.That(items[1], Does.Contain("Kopírovat link na přihlášku"));

        cut.FindAll("[data-share-menu] button")[0].KeyDown(new KeyboardEventArgs { Key = "Escape" });

        Assert.That(cut.FindAll("[data-share-menu]"), Is.Empty);
        Assert.That(cut.Find("[data-camp-actions] button[aria-haspopup]").GetAttribute("aria-expanded"), Is.EqualTo("false"));
    }

    [Test]
    public void OverviewTab_ShowsLocation_InDetails()
    {
        _state.SetState(LoadedState());

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Sázava"));
    }

    // ============================================================
    // TAB SWITCHING
    // ============================================================

    [Test]
    public void ParticipantsTab_ShowsEmptyState_WhenNoParticipants()
    {
        _state.SetState(LoadedState() with { ActiveTab = "participants" });

        var cut = Render();

        cut.WaitForAssertion(() =>
        {
            var tabContent = cut.Find("[data-tab='participants']");
            Assert.That(tabContent, Is.Not.Null);
            Assert.That(cut.Markup, Does.Contain("Žádní účastníci"));
            Assert.That(cut.Markup, Does.Contain("Zatím nejsou žádné přihlášky do tohoto tábora"));
            Assert.That(cut.Markup, Does.Not.Contain("data-tab=\"overview\""));
        });
    }

    [Test]
    public void DocumentsTab_ShowsEmptyState_WhenNoDocuments()
    {
        _apiClient.RequiredDocumentsAllResult = new List<RequiredDocumentResponse>();
        _state.SetState(LoadedState() with { ActiveTab = "documents" });

        var cut = Render();

        cut.WaitForAssertion(() =>
        {
            var tabContent = cut.Find("[data-tab='documents']");
            Assert.That(tabContent, Is.Not.Null);
            Assert.That(cut.Markup, Does.Contain("Žádné požadované dokumenty"));
        });
    }

    [Test]
    public void ParticipantsTab_ShowsLoadingSkeleton_WhileDataIsLoading()
    {
        _apiClient.ParticipantsGate = new TaskCompletionSource();
        _state.SetState(LoadedState() with { ActiveTab = "participants" });

        var cut = Render();

        var tabContent = cut.Find("[data-tab='participants']");
        Assert.That(tabContent.QuerySelectorAll("[role='status'][aria-label='Načítání']"), Is.Not.Empty);
        Assert.That(tabContent.InnerHtml, Does.Not.Contain("Žádní účastníci"));
    }

    [Test]
    public void DocumentsTab_ShowsLoadingSkeleton_WhileDataIsLoading()
    {
        _apiClient.RequiredDocumentsAllGate = new TaskCompletionSource();
        _state.SetState(LoadedState() with { ActiveTab = "documents" });

        var cut = Render();

        var tabContent = cut.Find("[data-tab='documents']");
        Assert.That(tabContent.QuerySelectorAll("[role='status'][aria-label='Načítání']"), Is.Not.Empty);
        Assert.That(tabContent.InnerHtml, Does.Not.Contain("Žádné požadované dokumenty"));
    }

    [Test]
    public void InvoicesTab_ShowsLoadingSkeleton_WhileDataIsLoading()
    {
        _apiClient.CampInvoicesGate = new TaskCompletionSource();
        _state.SetState(LoadedState() with { ActiveTab = "invoices" });

        var cut = Render();

        var tabContent = cut.Find("[data-tab='invoices']");
        Assert.That(tabContent.QuerySelectorAll("[role='status'][aria-label='Načítání']"), Is.Not.Empty);
        Assert.That(tabContent.InnerHtml, Does.Not.Contain("Žádné faktury"));
    }

    // Regression: the invoices tab cut off the actions column and its toolbar did not wrap; bulk send/generate
    // lived only on the separate invoices page (later behind a link from the tab). The tab now shows the same panel as
    // that page, bulk actions included, so the link is gone (D-049, audit A2).
    [Test]
    public void InvoicesTab_ActionsStickAndToolbarWrapsAndOffersTheBulkActionsItself()
    {
        _apiClient.CampInvoicesResult = SingleInvoice(InvoiceStatus.Issued);
        _state.SetState(LoadedState() with { ActiveTab = "invoices" });
        var cut = Render();

        cut.WaitForElement("[data-invoices-table]");
        Assert.That(cut.FindAll("[data-sticky-actions]").All(c => c.ClassList.Contains("md:sticky") && c.ClassList.Contains("md:right-0")), Is.True);
        Assert.That(cut.FindAll("[data-sticky-actions]"), Has.Count.EqualTo(2));
        Assert.That(cut.Find("[data-inv-actions]").ClassList, Does.Contain("flex-wrap"));
        var tab = cut.Find("[data-tab='invoices']");
        Assert.That(tab.QuerySelectorAll("[data-bulk-send-open]"), Has.Length.EqualTo(1));
        Assert.That(tab.QuerySelectorAll("[data-bulk-generate-open]"), Has.Length.EqualTo(1));
        Assert.That(cut.FindAll("[data-inv-bulk-page-link]"), Is.Empty);
        Assert.That(cut.FindAll($"a[href='/organizer/camps/{TestCampId}/invoices']"), Is.Empty);
    }

    // D-052: the page tells the Účastníci and Faktury tabs whether the camp is free (price 0 Kč).
    [TestCase(0, true)]
    [TestCase(5000, false)]
    public void Tabs_LearnFromThePriceWhetherTheCampIsFree(int price, bool expectedFree)
    {
        _state.SetState(LoadedState(c => c.Price = price) with { ActiveTab = "participants" });
        var cut = Render();
        var participantsFree = cut.FindComponent<CampParticipantsTab>().Instance.IsFreeEvent;

        _state.SetState(LoadedState(c => c.Price = price) with { ActiveTab = "invoices" });
        cut.Render(p => p.Add(x => x.CampId, TestCampId));

        Assert.That(participantsFree, Is.EqualTo(expectedFree));
        Assert.That(cut.FindComponent<InvoiceManagementPanel>().Instance.IsFreeEvent, Is.EqualTo(expectedFree));
    }

    // The tab and the page /organizer/camps/{id}/invoices are one component (InvoiceManagementPanelTests).
    [Test]
    public void InvoicesTab_ShowsTheSharedInvoicePanel_UnderItsHeading()
    {
        _state.SetState(LoadedState(c => c.EventType = EventType.Training) with { ActiveTab = "invoices" });
        var cut = Render();

        var panel = cut.FindComponent<InvoiceManagementPanel>();
        Assert.Multiple(() =>
        {
            Assert.That(panel.Instance.CampId, Is.EqualTo(TestCampId));
            Assert.That(panel.Instance.EventType, Is.EqualTo(EventType.Training));
            Assert.That(cut.Find("[data-tab='invoices'] h2").TextContent.Trim(), Is.EqualTo("Faktury"));
            Assert.That(cut.Find("[data-tab='invoices'] h2").ParentElement, Is.SameAs(cut.Find("[data-inv-actions]").ParentElement));
        });
        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-tab='invoices']").TextContent, Does.Contain("Žádné faktury")));
    }

    // FE2 review: the panel's dialogs are fixed overlays; as items of a spaced list they would get a bottom margin that
    // shortens the backdrop. The panel spaces only its in-flow content.
    [Test]
    public void InvoicesTab_PanelDialogs_AreNotItemsOfASpacedList()
    {
        _state.SetState(LoadedState() with { ActiveTab = "invoices" });
        var cut = Render();

        cut.WaitForElement("[data-inv-upload-btn]").Click();
        var dialog = cut.WaitForElement("[data-inv-upload-modal]");

        Assert.Multiple(() =>
        {
            Assert.That(dialog.ParentElement!.ClassList.Any(c => c.StartsWith("space-y-", StringComparison.Ordinal)), Is.False);
            Assert.That(cut.Find("[data-invoice-panel-content]").ClassList, Does.Contain("space-y-4"));
        });
    }

    private static PaginatedResponseOfCampInvoiceListItemResponse SingleInvoice(InvoiceStatus status) => new()
    {
        Items = new List<CampInvoiceListItemResponse>
        {
            new()
            {
                Id = Guid.NewGuid(), ApplicationId = Guid.NewGuid(), InvoiceNumber = "INV-2026-001", Amount = 5000m,
                Currency = "CZK", Status = status, DueDate = new DateTime(2026, 3, 1), ChildFirstName = "Jan", ChildLastName = "Novák"
            }
        },
        TotalCount = 1,
        Page = 1,
        PageSize = 1000
    };

    [Test]
    public void InvoicesTab_ShowsActionButtons_ForSentInvoice()
    {
        var invoiceId = Guid.NewGuid();
        _apiClient.CampInvoicesResult = new PaginatedResponseOfCampInvoiceListItemResponse
        {
            Items = new List<CampInvoiceListItemResponse>
            {
                new()
                {
                    Id = invoiceId,
                    ApplicationId = Guid.NewGuid(),
                    InvoiceNumber = "INV-001",
                    Amount = 1000m,
                    Currency = "CZK",
                    Status = InvoiceStatus.Sent,
                    DueDate = new DateTime(2026, 3, 1),
                    ChildFirstName = "Jan",
                    ChildLastName = "Novák"
                }
            },
            TotalCount = 1,
            Page = 1,
            PageSize = 1000
        };
        _state.SetState(LoadedState() with { ActiveTab = "invoices" });

        var cut = Render();
        cut.WaitForAssertion(() =>
        {
            var row = cut.Find($"[data-invoice-id='{invoiceId}']");
            Assert.That(row, Is.Not.Null);
            // Mail, payments, cancel buttons should be shown for Sent
            Assert.That(row.InnerHtml, Does.Contain("mail"));
            Assert.That(row.InnerHtml, Does.Contain("payments"));
        });
    }

    [Test]
    public void EmailTemplatesTab_ShowsEditorPanel()
    {
        _state.SetState(LoadedState() with { ActiveTab = "email-templates" });

        var cut = Render();

        var tabContent = cut.Find("[data-tab='email-templates']");
        Assert.That(tabContent, Is.Not.Null);
        // Should show the email template editor panel with template tabs
        Assert.That(cut.Markup, Does.Contain("Potvrzení přihlášky"));
        Assert.That(cut.Markup, Does.Contain("Schválení přihlášky"));
    }

    [Test]
    public void EmailTemplatesTab_ShowsEditorWithSubjectAndBody()
    {
        _state.SetState(LoadedState() with { ActiveTab = "email-templates" });

        var cut = Render();

        // Should render the template editor with subject/body fields
        Assert.That(cut.Markup, Does.Contain("Předmět"));
        Assert.That(cut.Markup, Does.Contain("Tělo e-mailu"));
        Assert.That(cut.Markup, Does.Contain("Uložit"));
    }

    [Test]
    public void EmailTemplatesTab_ShowsTemplateVariables()
    {
        _state.SetState(LoadedState() with { ActiveTab = "email-templates" });

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Dostupné proměnné"));
        Assert.That(cut.Markup, Does.Contain("campName"));
    }

    // O19: edits of an e-mail template live only in the panel. Switching to another tab of the camp detail threw them
    // away without a word (switching templates inside the panel asks "Zahodit neuložené změny?").
    [Test]
    public void EmailTemplatesTab_SwitchingTab_WithUnsavedEdits_AsksFirst_StayKeepsThemDiscardLeaves()
    {
        _state.SetState(LoadedState() with { ActiveTab = "email-templates" });
        var cut = Render();
        cut.WaitForElement("#template-body").Input("Nový text e-mailu");
        _dispatcher.DispatchedActions.Clear();

        cut.FindAll("[role='tab']").First(t => t.TextContent.Contains("Přehled")).Click();

        var dialog = cut.WaitForElement("[role='dialog']");
        Assert.That(dialog.TextContent, Does.Contain("Zahodit neuložené změny?"));
        Assert.That(_dispatcher.DispatchedActions.OfType<SetCampDetailTabAction>(), Is.Empty, "nothing is switched before the answer");

        cut.FindAll("[role='dialog'] button").First(b => b.TextContent.Trim() == "Zůstat u úprav").Click();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[role='dialog']"), Is.Empty));
        Assert.That(_dispatcher.DispatchedActions.OfType<SetCampDetailTabAction>(), Is.Empty);
        Assert.That(cut.Find("#template-body").TextContent, Is.EqualTo("Nový text e-mailu"), "the edits are still there");

        cut.FindAll("[role='tab']").First(t => t.TextContent.Contains("Přehled")).Click();
        cut.WaitForElement("[role='dialog']");
        cut.FindAll("[role='dialog'] button").First(b => b.TextContent.Trim() == "Zahodit změny").Click();

        Assert.That(_dispatcher.DispatchedActions.OfType<SetCampDetailTabAction>().Single().Tab, Is.EqualTo("overview"));
    }

    // The same question when the person moves within the settings row (UX review W1: the settings are one row under Nastavení).
    [Test]
    public void EmailTemplatesTab_SwitchingInTheSettingsRow_WithUnsavedEdits_AsksFirst()
    {
        _state.SetState(LoadedState() with { ActiveTab = "email-templates" });
        var cut = Render();
        cut.WaitForElement("#template-body").Input("Nový text e-mailu");
        _dispatcher.DispatchedActions.Clear();

        cut.Find("[role='tablist'][aria-label='Záložky nastavení']").QuerySelectorAll("[role='tab']").First(t => t.TextContent.Trim() == "Vlastní pole").Click();

        Assert.That(cut.WaitForElement("[role='dialog']").TextContent, Does.Contain("Zahodit neuložené změny?"));
        Assert.That(_dispatcher.DispatchedActions.OfType<SetCampDetailTabAction>(), Is.Empty, "nothing is switched before the answer");

        cut.FindAll("[role='dialog'] button").First(b => b.TextContent.Trim() == "Zůstat u úprav").Click();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[role='dialog']"), Is.Empty));
        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[role='tablist'][aria-label='Záložky nastavení'] [role='tab'][aria-selected='true']").TextContent.Trim(), Is.EqualTo("E-mailové šablony"), "the row still shows the tab the edits are on");
            Assert.That(cut.Find("#template-body").TextContent, Is.EqualTo("Nový text e-mailu"));
        });
    }

    [Test]
    public void EmailTemplatesTab_SwitchingTab_WithoutEdits_DoesNotAsk()
    {
        _state.SetState(LoadedState() with { ActiveTab = "email-templates" });
        var cut = Render();
        cut.WaitForElement("#template-body");
        _dispatcher.DispatchedActions.Clear();

        cut.FindAll("[role='tab']").First(t => t.TextContent.Contains("Přehled")).Click();

        Assert.That(cut.FindAll("[role='dialog']"), Is.Empty);
        Assert.That(_dispatcher.DispatchedActions.OfType<SetCampDetailTabAction>().Single().Tab, Is.EqualTo("overview"));
    }

    [Test]
    public void EmailTemplatesTab_EmptyTemplates_ShowsEmptyState()
    {
        _apiClient.EmailTemplatesAllResult = new List<CampEmailTemplateListResponse>();
        _state.SetState(LoadedState() with { ActiveTab = "email-templates" });

        var cut = Render();

        var tabContent = cut.Find("[data-tab='email-templates']");
        Assert.That(tabContent, Is.Not.Null);
        Assert.That(cut.Markup, Does.Contain("Žádné šablony"));
    }

    [Test]
    public void CustomFieldsTab_ShowsCustomFieldPanel_EmptyState()
    {
        _state.SetState(LoadedState() with { ActiveTab = "custom-fields" });

        var cut = Render();

        var tabContent = cut.Find("[data-tab='custom-fields']");
        Assert.That(tabContent, Is.Not.Null);
        Assert.That(cut.Markup, Does.Contain("Žádná vlastní pole"));
        Assert.That(cut.Markup, Does.Contain("Další otázky přidáte tlačítkem Přidat pole."));
    }

    [Test]
    public void CustomFieldsTab_ShowsFieldsTable_WhenFieldsExist()
    {
        _apiClient.CustomFieldsAllResult = new List<CustomFieldResponse>
        {
            new() { Id = Guid.NewGuid(), CampId = TestCampId, FieldType = CustomFieldType.ShortText, Label = "Přezdívka", SortOrder = 0, CreatedAt = TestClock.PragueJustAfterMidnight.UtcDateTime, UpdatedAt = TestClock.PragueJustAfterMidnight.UtcDateTime },
            new() { Id = Guid.NewGuid(), CampId = TestCampId, FieldType = CustomFieldType.Select, Label = "Tričko", IsRequired = true, SortOrder = 1, CreatedAt = TestClock.PragueJustAfterMidnight.UtcDateTime, UpdatedAt = TestClock.PragueJustAfterMidnight.UtcDateTime }
        };
        _state.SetState(LoadedState() with { ActiveTab = "custom-fields" });

        var cut = Render();

        var table = cut.Find("[data-fields-table]");
        Assert.That(table, Is.Not.Null);
        Assert.That(cut.Markup, Does.Contain("Přezdívka"));
        Assert.That(cut.Markup, Does.Contain("Tričko"));
    }

    [Test]
    public void CustomFieldsTab_ShowsAddButton()
    {
        _state.SetState(LoadedState() with { ActiveTab = "custom-fields" });

        var cut = Render();

        var addBtn = cut.Find("[data-add-field]");
        Assert.That(addBtn, Is.Not.Null);
        Assert.That(addBtn.TextContent, Does.Contain("Přidat pole"));
    }

    [Test]
    public void CustomFieldsTab_NoLinkToSeparatePage()
    {
        _state.SetState(LoadedState() with { ActiveTab = "custom-fields" });

        var cut = Render();

        // Should NOT contain a link to the separate custom fields page
        Assert.That(cut.Markup, Does.Not.Contain("ActionHref"));
        Assert.That(cut.Markup, Does.Not.Contain("ActionText=\"Přidat vlastní pole\""));
    }

    [Test]
    public void SwitchingTab_HidesOverview()
    {
        _state.SetState(LoadedState() with { ActiveTab = "invoices" });

        var cut = Render();

        Assert.That(cut.Markup, Does.Not.Contain("data-tab=\"overview\""));
    }

    // ============================================================
    // PAGE TITLE
    // ============================================================

    [Test]
    public void PageTitle_Breadcrumb_ShowsDetail_WhenLoading()
    {
        _state.SetState(new CampDetailState { IsLoading = true });

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Detail"));
    }

    // ============================================================
    // SWITCHING TABS FROM AND AWAY FROM A TAB'S CONTENT
    // ============================================================

    [Test]
    public void OverviewTab_WithPendingApplications_LinksToParticipants()
    {
        _state.SetState(LoadedState(c => c.PendingApplicationCount = 3));
        var cut = Render();

        var link = cut.Find("a[data-pending-applications]");
        // An <a> without href is skipped by Tab; the link must be reachable from the keyboard.
        Assert.That(link.GetAttribute("href"), Is.EqualTo($"/organizer/camps/{TestCampId}?tab=participants"));

        link.Click();

        Assert.That(_dispatcher.DispatchedActions.OfType<SetCampDetailTabAction>().Select(a => a.Tab), Does.Contain("participants"));
    }

    [Test]
    public void TabSwitch_ClearsParticipantSelection_HidesFloatingBar()
    {
        FollowTabChanges();
        var response = CreateParticipantsResponse(
            CreateParticipant("Jan", "Novák"),
            CreateParticipant("Petra", "Svobodová")
        );
        var cut = RenderPageOnParticipantsTab(response);

        // Select a participant
        var checkbox = cut.Find("tbody input[type='checkbox']");
        checkbox.Change(true);
        Assert.That(cut.FindAll("[role='toolbar']").Count, Is.EqualTo(1));

        // Switch to invoices tab
        var invoicesTab = cut.FindAll("[role='tab']").First(t => t.TextContent.Contains("Faktury"));
        invoicesTab.Click();

        // FloatingActionBar should be hidden after tab switch
        Assert.That(cut.FindAll("[role='toolbar']").Count, Is.EqualTo(0));
    }

    [Test]
    public void TabSwitch_ClearsSelectAll_HidesFloatingBar()
    {
        FollowTabChanges();
        var response = CreateParticipantsResponse(
            CreateParticipant("Jan", "Novák"),
            CreateParticipant("Petra", "Svobodová")
        );
        var cut = RenderPageOnParticipantsTab(response);

        // Select all participants
        var selectAll = cut.Find("thead input[type='checkbox']");
        selectAll.Change(true);
        Assert.That(cut.FindAll("[role='toolbar']").Count, Is.EqualTo(1));

        // Switch to documents tab
        var docsTab = cut.FindAll("[role='tab']").First(t => t.TextContent.Contains("Dokumenty"));
        docsTab.Click();

        // FloatingActionBar should be hidden after tab switch
        Assert.That(cut.FindAll("[role='toolbar']").Count, Is.EqualTo(0));
    }

    [Test]
    public void TabSwitch_DispatchesSetCampDetailTabAction()
    {
        FollowTabChanges();
        var response = CreateParticipantsResponse(CreateParticipant("Jan", "Novák"));
        var cut = RenderPageOnParticipantsTab(response);

        // Select a participant
        var checkbox = cut.Find("tbody input[type='checkbox']");
        checkbox.Change(true);

        _dispatcher.DispatchedActions.Clear();

        // Switch tab
        var overviewTab = cut.FindAll("[role='tab']").First(t => t.TextContent.Contains("Přehled"));
        overviewTab.Click();

        // Verify tab action was dispatched
        var tabAction = _dispatcher.DispatchedActions.OfType<SetCampDetailTabAction>().FirstOrDefault();
        Assert.That(tabAction, Is.Not.Null);
        Assert.That(tabAction!.Tab, Is.EqualTo("overview"));

        // FloatingActionBar should be hidden
        Assert.That(cut.FindAll("[role='toolbar']").Count, Is.EqualTo(0));
    }

    // The tabs' dialogs and the floating bar are fixed overlays next to the tab's content. As items of a "space-y-*" list
    // they would get its bottom margin: the backdrop would end short of the bottom edge and the bar would lift.
    [Test]
    public void TabOverlays_AreNotItemsOfASpacedList()
    {
        var cut = RenderPageOnParticipantsTab(CreateParticipantsResponse(CreateParticipant("Jan", "Novák")));
        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Změnit stav")).Click();

        Assert.That(SpacedListParent(cut.Find("[data-bulk-status-modal]")), Is.False);
        Assert.That(SpacedListParent(cut.Find("[data-floating-action-bar]")), Is.False);

        _apiClient.RequiredDocumentsAllResult = new List<RequiredDocumentResponse>();
        _state.SetState(LoadedState() with { ActiveTab = "documents" });
        cut.WaitForElement("[data-add-document]").Click();

        Assert.That(SpacedListParent(cut.Find("[data-document-modal]")), Is.False);

        static bool SpacedListParent(AngleSharp.Dom.IElement overlay) =>
            overlay.ParentElement!.ClassList.Any(c => c.StartsWith("space-y-", StringComparison.Ordinal));
    }

    [Test]
    public void ParticipantsTab_DoesNotShowOldRedirectLink()
    {
        _state.SetState(LoadedState() with { ActiveTab = "participants" });
        var cut = Render();

        // Should NOT have the old "Správa účastníků" link
        Assert.That(cut.Markup, Does.Not.Contain("Správa účastníků"));
    }

    // ============================================================
    // INVOICE TAB RELOAD AFTER BULK GENERATION (TASK-113)
    // ============================================================

    [Test]
    public void BulkInvoiceGenerate_InvalidatesInvoiceTabData_SoTabSwitchReloads()
    {
        var appId = Guid.NewGuid();
        var response = CreateParticipantsResponse(CreateParticipant("Jan", "Novák", applicationId: appId));
        var cut = RenderPageOnParticipantsTab(response);

        // Record how many times invoices endpoint was called before
        var callsBefore = _apiClient.InvoicesCallCount;

        // Generate invoice from participants tab
        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Vygenerovat faktury")).Click();
        cut.Find("[data-bulk-invoice-submit]").Click();

        // Now switch to invoices tab
        _state.SetState(LoadedState() with { ActiveTab = "invoices" });
        cut.WaitForAssertion(() =>
        {
            Assert.That(_apiClient.InvoicesCallCount, Is.GreaterThan(callsBefore),
                "Invoice tab data should be reloaded after bulk generation from participants tab");
        });
    }

    // ============================================================
    // POSTER DOWNLOAD
    // ============================================================

    [Test]
    public void PosterButton_RendersWithCorrectTextAndIcon()
    {
        _state.SetState(LoadedState());
        var cut = Render();

        var button = cut.FindAll("button").First(b => b.TextContent.Contains("Stáhnout plakát"));
        Assert.That(button, Is.Not.Null);
        Assert.That(button.InnerHtml, Does.Contain("picture_as_pdf"));
    }

    [Test]
    public async Task PosterButton_Click_CallsFileDownloadService()
    {
        _state.SetState(LoadedState());
        var cut = Render();

        var button = cut.FindAll("button").First(b => b.TextContent.Contains("Stáhnout plakát"));
        await button.ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        Assert.That(_fileDownloadService.LastUrl, Is.EqualTo($"api/camps/{TestCampId}/poster"));
        Assert.That(_fileDownloadService.LastFallbackFileName, Is.EqualTo("plakat.pdf"));
    }

    [Test]
    public async Task PosterButton_Click_ShowsSuccessNotification()
    {
        _state.SetState(LoadedState());
        var cut = Render();

        var button = cut.FindAll("button").First(b => b.TextContent.Contains("Stáhnout plakát"));
        await button.ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Plakát byl stažen."));
    }

    [Test]
    public async Task PosterButton_Click_OnHttpError_ShowsErrorNotification()
    {
        _fileDownloadService.ShouldThrow = new HttpRequestException("Network error");
        _state.SetState(LoadedState());
        var cut = Render();

        var button = cut.FindAll("button").First(b => b.TextContent.Contains("Stáhnout plakát"));
        await button.ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        Assert.That(_notificationService.LastErrorMessage, Is.EqualTo("Nepodařilo se připojit k serveru."));
    }

    [Test]
    public async Task PosterButton_Click_OnGeneralError_ShowsErrorNotification()
    {
        _fileDownloadService.ShouldThrow = new InvalidOperationException("Something went wrong");
        _state.SetState(LoadedState());
        var cut = Render();

        var button = cut.FindAll("button").First(b => b.TextContent.Contains("Stáhnout plakát"));
        await button.ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        Assert.That(_notificationService.LastErrorMessage, Is.EqualTo("Nastala neočekávaná chyba. Zkuste to prosím znovu."));
    }
}
