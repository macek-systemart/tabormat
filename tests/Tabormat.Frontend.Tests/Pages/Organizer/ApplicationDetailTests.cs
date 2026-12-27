using System.Net;
using System.Net.Http.Headers;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Pages.Organizer;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.ApplicationNavigation;
using Tabormat.Frontend.Tests.Components.Organizer.ApplicationDetail;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using ApplicationDetailPage = Tabormat.Frontend.Pages.Organizer.ApplicationDetail;

namespace Tabormat.Frontend.Tests.Pages.Organizer;

/// <summary>The organizer's application detail page: loading, errors, breadcrumb, tabs, lazy tab loading and the status change.</summary>
[TestFixture]
public class ApplicationDetailTests : ApplicationDetailTestBase
{
    // ============================================================
    // API CALLS
    // ============================================================

    [Test]
    public void OnInit_CallsApplicationsApi_WithApplicationId()
    {
        Render();
        Assert.That(_apiClient.LastApplicationsAsyncId, Is.EqualTo(TestApplicationId));
    }

    [Test]
    public void OnInit_CallsChildGET_WithApplicationId()
    {
        Render();
        Assert.That(_apiClient.LastChildGETAsyncId, Is.EqualTo(TestApplicationId));
    }

    // ============================================================
    // LOADING STATE
    // ============================================================

    [Test]
    public void ShowsLoadingState_WhenApiDelayed()
    {
        _apiClient.ApplicationsGate = new TaskCompletionSource();
        var cut = Render();
        Assert.That(cut.Markup, Does.Contain("Načítání přihlášky..."));
        Assert.That(cut.FindAll("[role='tab']"), Is.Empty, "the tabs appear once the application is loaded");
    }

    // ============================================================
    // ERROR STATE
    // ============================================================

    [Test]
    public void ShowsErrorAlert_WhenApiThrows()
    {
        _apiClient.ApplicationsException = new ApiException<ProblemDetails>(
            "error", 404, null!, null!, new ProblemDetails { Detail = "Přihláška nenalezena" }, null!);
        var cut = Render();

        var alert = cut.Find("[role='alert']");
        Assert.That(alert, Is.Not.Null);
        Assert.That(cut.Markup, Does.Contain("Přihláška nenalezena"));
    }

    [Test]
    public void ShowsGenericError_WhenApiExceptionWithoutProblemDetails()
    {
        _apiClient.ApplicationsException = new ApiException("error", 500, null!, null!, null!);
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Nepodařilo se načíst přihlášku."));
    }

    [Test]
    public void ShowsServerError_WhenHttpRequestException()
    {
        _apiClient.ApplicationsException = new HttpRequestException("connection refused");
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Nepodařilo se připojit k serveru."));
    }

    // ============================================================
    // BREADCRUMB
    // ============================================================

    [Test]
    public void Breadcrumb_ShowsDashboardLink()
    {
        var cut = Render();
        var dashLink = cut.FindAll("a").FirstOrDefault(a => a.TextContent.Trim() == "Přehled");
        Assert.That(dashLink, Is.Not.Null);
        Assert.That(dashLink!.GetAttribute("href"), Does.Contain("/organizer/dashboard"));
    }

    // D-092: the trail names the organizer's events after the types of his events (one other type → its name, a mix → "akce").
    [TestCase(new[] { EventType.Training }, "Soustředění")]
    [TestCase(new[] { EventType.Camp, EventType.Training }, "Akce")]
    public void Breadcrumb_NamesTheEventsAfterTheTypesOfTheOrganizersEvents(EventType[] types, string expected)
    {
        _ctx.Services.AddAuthStateOfEvents(types);
        var cut = Render();
        var eventsLink = cut.FindAll("a").FirstOrDefault(a => a.TextContent.Trim() == expected);
        Assert.That(eventsLink, Is.Not.Null);
        Assert.That(eventsLink!.GetAttribute("href"), Does.Contain("/organizer/camps"));
    }

    [Test]
    public void Breadcrumb_ShowsCampsLink()
    {
        var cut = Render();
        var campsLink = cut.FindAll("a").FirstOrDefault(a => a.TextContent.Trim() == "Tábory");
        Assert.That(campsLink, Is.Not.Null);
        Assert.That(campsLink!.GetAttribute("href"), Does.Contain("/organizer/camps"));
    }

    [Test]
    public void Breadcrumb_ShowsCampNameLink()
    {
        var cut = Render();
        var detailLink = cut.FindAll("a").FirstOrDefault(a => a.TextContent.Trim() == "Letní tábor 2025");
        Assert.That(detailLink, Is.Not.Null);
        Assert.That(detailLink!.GetAttribute("href"), Does.Contain($"/organizer/camps/{TestCampId}"));
    }

    [Test]
    public void Breadcrumb_ShowsParticipantsLink()
    {
        var cut = Render();
        var partLink = cut.FindAll("a").FirstOrDefault(a => a.TextContent.Trim() == "Účastníci");
        Assert.That(partLink, Is.Not.Null);
        Assert.That(partLink!.GetAttribute("href"), Does.Contain($"/organizer/camps/{TestCampId}"));
    }

    [Test]
    public void Breadcrumb_ShowsChildName()
    {
        var cut = Render();
        Assert.That(cut.Markup, Does.Contain("Jan Novák"));
    }

    // ============================================================
    // TABS
    // ============================================================

    [Test]
    public void ShowsTabs()
    {
        var cut = Render();
        Assert.That(cut.Markup, Does.Contain("Údaje o dítěti"));
        Assert.That(cut.Markup, Does.Contain("Zákonní zástupci"));
        Assert.That(cut.Markup, Does.Contain("Souhlasy"));
        Assert.That(cut.Markup, Does.Contain("Dokumenty"));
        Assert.That(cut.Markup, Does.Contain("Vlastní pole"));
        Assert.That(cut.Markup, Does.Contain("Faktura"));
        Assert.That(cut.Markup, Does.Contain("E-maily"));
    }

    [TestCase("Organizer", null, true, true)]
    [TestCase("Organizer", TeamRole.Leader, true, true)]
    [TestCase("Organizer", TeamRole.Viewer, true, false)]
    [TestCase("Organizer", null, false, false)]
    [TestCase("Admin", null, true, false)]
    public void MessagesTab_RequiresSubmittedApplicationAndTeamAccess(string role, TeamRole? team, bool submitted, bool visible)
    {
        _authState.SetState(_authState.Value with { Role = role, TeamRole = team });
        if (!submitted) _apiClient.ApplicationsResult.SubmittedAt = null;
        var cut = Render();
        Assert.That(cut.FindAll("[role=tab]").Any(tab => tab.TextContent.Contains("Zprávy")), Is.EqualTo(visible));
    }

    [Test]
    public void Leader_CanReviewDocumentsWithoutBeingSentToTheMailbox()
    {
        _authState.SetState(_authState.Value with { TeamRole = TeamRole.Leader });
        _ctx.Services.GetRequiredService<NavigationManager>()
            .NavigateTo($"/organizer/camps/{TestCampId}/participants/{TestApplicationId}?tab=documents");

        var cut = Render();

        Assert.That(cut.Find("[data-application-files]").TextContent, Does.Contain("Přidat soubor").And.Not.Contain("Poště"));
    }

    [TestCase("invoice")]
    [TestCase("emails")]
    public void Leader_CannotOpenMailOrFinanceThroughQuery(string tab)
    {
        _authState.SetState(_authState.Value with { TeamRole = TeamRole.Leader });
        _ctx.Services.GetRequiredService<NavigationManager>()
            .NavigateTo($"/organizer/camps/{TestCampId}/participants/{TestApplicationId}?tab={tab}");

        var cut = Render();

        Assert.That(cut.Find("[role='tab'][aria-selected='true']").TextContent, Does.Contain("Údaje o dítěti"));
        Assert.That(cut.FindAll("[role='tab']").Select(t => t.TextContent.Trim()), Does.Not.Contain("Faktura").And.Not.Contain("E-maily"));
        Assert.That(cut.FindAll("a[href='/organizer/dashboard'], button[title='Tisk přihlášky']"), Is.Empty);
        Assert.That(_apiClient.LastChildGETAsyncId, Is.EqualTo(TestApplicationId));
        Assert.That(_apiClient.EmailLogsCallCount, Is.Zero);
    }

    // B-032: the documents to review open the application on its Dokumenty tab, the unpaid invoices on its Faktura tab.
    [TestCase("documents", "Dokumenty")]
    [TestCase("invoice", "Faktura")]
    public void TabQuery_OpensThatTab(string tab, string label)
    {
        _ctx.Services.GetRequiredService<NavigationManager>()
            .NavigateTo($"/organizer/camps/{TestCampId}/participants/{TestApplicationId}?tab={tab}");

        var cut = Render();

        Assert.That(cut.Find("[role='tab'][aria-selected='true']").TextContent, Does.Contain(label));
        Assert.That(_apiClient.LastChildGETAsyncId, Is.Null, "the child tab is not shown, so it loads nothing");
    }

    // B-032: Previous / Next keep the page and change its parameters; the neighbour loads with its own tab data.
    [Test]
    public void Next_LoadsTheNeighbour_OnTheSameTab()
    {
        var neighbourId = Guid.NewGuid();
        _navigationState.Value = new ApplicationNavigationState
        {
            Items = [new ApplicationNavigationItem(TestCampId, TestApplicationId), new ApplicationNavigationItem(TestCampId, neighbourId)],
            SourceLabel = "Účastníci",
            SourceUrl = $"/organizer/camps/{TestCampId}?tab=participants",
        };
        var cut = Render();
        Assert.That(cut.Find("a[data-navigator-next]").GetAttribute("href"),
            Is.EqualTo($"/organizer/camps/{TestCampId}/participants/{neighbourId}"));

        cut.Render(p => p.Add(x => x.CampId, TestCampId).Add(x => x.ApplicationId, neighbourId));

        cut.WaitForAssertion(() => Assert.That(_apiClient.LastApplicationsAsyncId, Is.EqualTo(neighbourId)));
        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.ApplicationsCallCount, Is.EqualTo(2));
            Assert.That(_apiClient.LastChildGETAsyncId, Is.EqualTo(neighbourId), "the tab loads the neighbour's data");
            Assert.That(cut.Find("[data-navigator-position]").TextContent, Does.Contain("2 z 2"));
            Assert.That(cut.FindAll("a[data-navigator-previous]"), Has.Count.EqualTo(1));
        });
    }

    [Test]
    public void WithoutAList_ThereIsNoNavigation()
    {
        var cut = Render();

        Assert.That(cut.FindAll("[data-application-navigator]"), Is.Empty);
    }

    [Test]
    public void TabQuery_Unknown_OpensTheChildTab()
    {
        _ctx.Services.GetRequiredService<NavigationManager>()
            .NavigateTo($"/organizer/camps/{TestCampId}/participants/{TestApplicationId}?tab=bogus");

        var cut = Render();

        Assert.That(cut.Find("[role='tab'][aria-selected='true']").TextContent, Does.Contain("Údaje o dítěti"));
    }

    // ============================================================
    // TAB: EMAILS
    // ============================================================

    [Test]
    public void ShowsEmailsTab()
    {
        var cut = Render();
        Assert.That(cut.Markup, Does.Contain("E-maily"));
    }

    // ============================================================
    // STATUS CHANGE - APPROVE
    // ============================================================

    [Test]
    public void StatusChange_Approve_ShowsConfirmDialog()
    {
        var cut = Render();

        var select = cut.Find("select");
        select.Change("Approved");

        Assert.That(cut.Markup, Does.Contain("Potvrzení změny stavu"));
        Assert.That(cut.Markup, Does.Contain("schválení"));
    }

    [Test]
    public void StatusChange_Approve_CallsApi_OnConfirm()
    {
        _apiClient.StatusResult = new UpdateApplicationStatusResponse
        {
            ApplicationId = TestApplicationId,
            CampId = TestCampId,
            Status = ApplicationStatus.Approved,
            UpdatedAt = DateTime.UtcNow
        };
        var cut = Render();

        var select = cut.Find("select");
        select.Change("Approved");

        // Confirm
        var confirmBtn = cut.FindAll("button").FirstOrDefault(b => b.TextContent.Trim() == "Potvrdit");
        confirmBtn!.Click();

        Assert.That(_apiClient.LastStatusAsyncId, Is.EqualTo(TestApplicationId));
        Assert.That(_apiClient.LastStatusRequest?.NewStatus, Is.EqualTo(ApplicationStatus.Approved));
    }

    [Test]
    public void StatusChange_Approve_ShowsSuccessToast()
    {
        _apiClient.StatusResult = new UpdateApplicationStatusResponse
        {
            ApplicationId = TestApplicationId,
            CampId = TestCampId,
            Status = ApplicationStatus.Approved,
            UpdatedAt = DateTime.UtcNow
        };
        var cut = Render();

        var select = cut.Find("select");
        select.Change("Approved");

        var confirmBtn = cut.FindAll("button").FirstOrDefault(b => b.TextContent.Trim() == "Potvrdit");
        confirmBtn!.Click();

        Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Přihláška schválena"));
    }

    // D-133: a substitute rejected while it waited goes back to the line, to the place it had, not to a decision about the child. The dialog says what happens and the success is told.
    [Test]
    public void StatusChange_ReturnARejectedSubstituteToTheLine_ConfirmsAndSendsWaitlisted()
    {
        _apiClient.ApplicationsResult = CreateApplication(a =>
        {
            a.Status = ApplicationStatus.Rejected;
            a.RejectedFromWaitlist = true;
            a.RejectionReason = "Důvod zamítnutí";
        });
        _apiClient.StatusResult = new UpdateApplicationStatusResponse
        {
            ApplicationId = TestApplicationId,
            CampId = TestCampId,
            Status = ApplicationStatus.Waitlisted,
            UpdatedAt = DateTime.UtcNow
        };
        var cut = Render();

        cut.Find("select").Change("Waitlisted");

        Assert.That(cut.Markup, Does.Contain("Vrátit mezi náhradníky"));
        Assert.That(cut.Markup, Does.Contain("na pořadí, které měla"));
        cut.FindAll("button").First(b => b.TextContent.Trim() == "Potvrdit").Click();

        Assert.That(_apiClient.LastStatusRequest?.NewStatus, Is.EqualTo(ApplicationStatus.Waitlisted));
        Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Přihláška je znovu mezi náhradníky"));
    }

    // ============================================================
    // STATUS CHANGE - REJECT (REQUIRES REASON)
    // ============================================================

    [Test]
    public void StatusChange_Reject_ShowsReasonModal()
    {
        var cut = Render();

        var select = cut.Find("select");
        select.Change("Rejected");

        Assert.That(cut.Markup, Does.Contain("Důvod zamítnutí"));
        Assert.That(cut.Markup, Does.Contain("Důvod pošleme rodiči v e-mailu o zamítnutí a uvidí ho i v detailu přihlášky."), "the dialog says who reads the reason");
    }

    [Test]
    public void StatusChange_Reject_DisablesButton_WhenNoReason()
    {
        var cut = Render();

        var select = cut.Find("select");
        select.Change("Rejected");

        var rejectBtn = cut.FindAll("button").FirstOrDefault(b => b.TextContent.Trim() == "Zamítnout");
        Assert.That(rejectBtn, Is.Not.Null);
        Assert.That(rejectBtn!.GetAttribute("disabled"), Is.Not.Null);
    }

    [Test]
    public void StatusChange_Reject_CallsApi_WithReason()
    {
        _apiClient.StatusResult = new UpdateApplicationStatusResponse
        {
            ApplicationId = TestApplicationId,
            CampId = TestCampId,
            Status = ApplicationStatus.Rejected,
            RejectionReason = "Nesplňuje věkový limit",
            UpdatedAt = DateTime.UtcNow
        };
        var cut = Render();

        var select = cut.Find("select");
        select.Change("Rejected");

        // Enter reason
        var textarea = cut.Find("textarea");
        textarea.Input("Nesplňuje věkový limit");

        var rejectBtn = cut.FindAll("button").FirstOrDefault(b => b.TextContent.Trim() == "Zamítnout");
        rejectBtn!.Click();

        Assert.That(_apiClient.LastStatusAsyncId, Is.EqualTo(TestApplicationId));
        Assert.That(_apiClient.LastStatusRequest?.NewStatus, Is.EqualTo(ApplicationStatus.Rejected));
        Assert.That(_apiClient.LastStatusRequest?.RejectionReason, Is.EqualTo("Nesplňuje věkový limit"));
    }

    [Test]
    public void StatusChange_Reject_ShowsSuccessToast()
    {
        _apiClient.StatusResult = new UpdateApplicationStatusResponse
        {
            ApplicationId = TestApplicationId,
            CampId = TestCampId,
            Status = ApplicationStatus.Rejected,
            UpdatedAt = DateTime.UtcNow
        };
        var cut = Render();

        var select = cut.Find("select");
        select.Change("Rejected");

        var textarea = cut.Find("textarea");
        textarea.Input("Důvod");

        var rejectBtn = cut.FindAll("button").FirstOrDefault(b => b.TextContent.Trim() == "Zamítnout");
        rejectBtn!.Click();

        Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Přihláška zamítnuta"));
    }

    // ============================================================
    // STATUS CHANGE - PENDING COMPLETION
    // ============================================================

    [Test]
    public void StatusChange_PendingCompletion_ShowsCompletionModal()
    {
        var cut = Render();

        var select = cut.Find("select");
        select.Change("PendingCompletion");

        Assert.That(cut.Markup, Does.Contain("Vyžádat doplnění"));
        Assert.That(cut.Markup, Does.Contain("Zpráva pro rodiče"));
    }

    // The organizer's note goes to the parent in the e-mail; after the change the header shows the new status.
    [Test]
    public void StatusChange_PendingCompletion_SendsTheMessageAndUpdatesTheHeader()
    {
        var cut = Render();
        Assert.That(HeaderStatus(cut), Is.EqualTo("Nová"));
        _apiClient.ApplicationsResult = CreateApplication(a => a.Status = ApplicationStatus.PendingCompletion);

        cut.Find("select").Change("PendingCompletion");
        cut.Find("textarea").Input("Chybí potvrzení od lékaře.");
        cut.Find("[data-completion-confirm]").Click();

        Assert.That(_apiClient.LastStatusRequest!.NewStatus, Is.EqualTo(ApplicationStatus.PendingCompletion));
        Assert.That(_apiClient.LastStatusRequest.CompletionMessage, Is.EqualTo("Chybí potvrzení od lékaře."));
        Assert.That(_apiClient.LastStatusRequest.RejectionReason, Is.Null);
        Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Přihláška čeká na doplnění"));
        Assert.That(HeaderStatus(cut), Is.EqualTo("Čeká na doplnění"));
    }

    [Test]
    public void StatusChange_Cancel_AsksForConfirmationAndMentionsTheInvoices()
    {
        _apiClient.ApplicationsResult = CreateApplication(a => a.Status = ApplicationStatus.Approved);
        var cut = Render();

        cut.Find("select").Change("Cancelled");

        Assert.That(cut.Markup, Does.Contain("Zrušit přihlášku"));
        Assert.That(cut.Markup, Does.Contain("Neuhrazené faktury"));
        Assert.That(_apiClient.LastStatusRequest, Is.Null, "nothing is sent before the organizer confirms");
    }

    // D-092: the child loses a place at the event of the application, named by its type.
    [TestCase(EventType.Camp, "dítě přijde o místo na táboře a rodič")]
    [TestCase(EventType.Training, "dítě přijde o místo na soustředění a rodič")]
    [TestCase(EventType.Other, "dítě přijde o místo na akci a rodič")]
    public void StatusChange_Cancel_NamesTheTypeOfTheEvent(EventType eventType, string expected)
    {
        _apiClient.CampEventType = eventType;
        _apiClient.ApplicationsResult = CreateApplication(a => a.Status = ApplicationStatus.Approved);
        var cut = Render();

        cut.Find("select").Change("Cancelled");

        Assert.That(cut.Markup, Does.Contain(expected));
    }

    [Test]
    public void StatusChange_Cancel_CallsApiAfterConfirm()
    {
        _apiClient.ApplicationsResult = CreateApplication(a => a.Status = ApplicationStatus.Approved);
        _apiClient.StatusResult = new UpdateApplicationStatusResponse
        {
            ApplicationId = TestApplicationId,
            CampId = TestCampId,
            Status = ApplicationStatus.Cancelled,
            UpdatedAt = DateTime.UtcNow
        };
        var cut = Render();

        cut.Find("select").Change("Cancelled");
        cut.FindAll("button").First(b => b.TextContent.Trim() == "Potvrdit").Click();

        Assert.That(_apiClient.LastStatusRequest?.NewStatus, Is.EqualTo(ApplicationStatus.Cancelled));
        Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Přihláška zrušena"));
    }

    [Test]
    public void StatusChange_ReopenRejected_CallsApiAfterConfirm()
    {
        _apiClient.ApplicationsResult = CreateApplication(a => a.Status = ApplicationStatus.Rejected);
        _apiClient.StatusResult = new UpdateApplicationStatusResponse
        {
            ApplicationId = TestApplicationId,
            CampId = TestCampId,
            Status = ApplicationStatus.Approved,
            UpdatedAt = DateTime.UtcNow
        };
        var cut = Render();

        cut.Find("select").Change("Approved");
        cut.FindAll("button").First(b => b.TextContent.Trim() == "Potvrdit").Click();

        Assert.That(_apiClient.LastStatusRequest?.NewStatus, Is.EqualTo(ApplicationStatus.Approved));
    }

    [Test]
    public void StatusChange_PendingCompletion_Cancel_SendsNothing()
    {
        var cut = Render();

        cut.Find("select").Change("PendingCompletion");
        cut.Find("textarea").Input("Rozepsaná zpráva");
        cut.FindAll("button").Last(b => b.TextContent.Trim() == "Zrušit").Click();

        Assert.That(cut.Markup, Does.Not.Contain("Vyžádat doplnění"));
        Assert.That(_apiClient.LastStatusRequest, Is.Null);
    }

    // ============================================================
    // STATUS CHANGE - ERROR
    // ============================================================

    [Test]
    public void StatusChange_ShowsErrorToast_OnApiFailure()
    {
        _apiClient.StatusException = new ApiException<ProblemDetails>(
            "error", 400, null!, null!, new ProblemDetails { Detail = "Neplatný přechod stavu" }, null!);
        var cut = Render();

        var select = cut.Find("select");
        select.Change("Approved");

        var confirmBtn = cut.FindAll("button").FirstOrDefault(b => b.TextContent.Trim() == "Potvrdit");
        confirmBtn!.Click();

        Assert.That(_notificationService.LastErrorMessage, Is.EqualTo("Neplatný přechod stavu"));
    }

    // ============================================================
    // TAB LAZY LOADING
    // ============================================================

    [Test]
    public void DoesNotLoadGuardians_UntilTabClicked()
    {
        var cut = Render();
        // On initial load, only application and child are loaded
        Assert.That(_apiClient.LastGuardiansGETAsyncId, Is.Null);
    }

    [Test]
    public void LoadsGuardians_WhenTabClicked()
    {
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Zákonní zástupci")).Click();

        Assert.That(_apiClient.LastGuardiansGETAsyncId, Is.EqualTo(TestApplicationId));
    }

    [Test]
    public void DoesNotLoadDocuments_UntilTabClicked()
    {
        var cut = Render();
        Assert.That(_apiClient.LastDocumentsAllAsyncId, Is.Null);
    }

    [Test]
    public void LoadsDocuments_WhenTabClicked()
    {
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Dokumenty")).Click();

        Assert.That(_apiClient.LastDocumentsAllAsyncId, Is.EqualTo(TestApplicationId));
    }

    // D-063: each tab is a component that loads its data whenever it is shown, so a tab opened again is current.
    [Test]
    public void ReturningToATab_LoadsItAgain()
    {
        var cut = Render();
        cut.FindAll("button").First(b => b.TextContent.Contains("Zákonní zástupci")).Click();
        Assert.That(cut.Markup, Does.Contain("Nováková"));

        _apiClient.GuardiansGETResult = CreateGuardians(g => g.PrimaryGuardian!.LastName = "Dvořáková");
        cut.FindAll("button").First(b => b.TextContent.Contains("Údaje o dítěti")).Click();
        cut.FindAll("button").First(b => b.TextContent.Contains("Zákonní zástupci")).Click();

        Assert.That(cut.Markup, Does.Contain("Dvořáková"));
        Assert.That(cut.Markup, Does.Not.Contain("Nováková"));
    }

    // The dialogs are fixed overlays. As items of the page's "space-y-*" list they would get its bottom margin: the
    // backdrop would end short of the bottom edge (D-063).
    [Test]
    public void Overlays_AreNotItemsOfASpacedList()
    {
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse>
        {
            new()
            {
                Id = Guid.NewGuid(),
                RequiredDocumentId = Guid.NewGuid(),
                RequiredDocumentName = "Potvrzení od lékaře",
                FileName = "lekar.pdf",
                FileSize = 1024,
                ContentType = "application/pdf",
                Status = ApplicationDocumentStatus.PendingReview,
                UploadedAt = new DateTime(2025, 6, 15)
            }
        };
        _apiClient.ApplicationsResult = CreateApplication(a => PaidInvoice(a, Guid.NewGuid()));
        var cut = Render();

        cut.Find("select").Change("Rejected");
        Assert.That(SpacedListParent(cut.Find("[role='dialog']")), Is.False, "the status dialog");
        cut.Find("[role='dialog'] [data-dialog-dismiss]").Click();

        cut.FindAll("button").First(b => b.TextContent.Contains("Dokumenty")).Click();
        cut.FindAll("button").First(b => b.GetAttribute("title") == "Zamítnout").Click();
        Assert.That(SpacedListParent(cut.Find("[role='dialog']")), Is.False, "the document dialog");
        cut.Find("[role='dialog'] [data-dialog-dismiss]").Click();

        cut.FindAll("button").First(b => b.TextContent.Contains("Faktura")).Click();
        cut.Find("[data-refund-payment]").Click();
        Assert.That(SpacedListParent(cut.Find("[role='dialog']")), Is.False, "the refund dialog");

        static bool SpacedListParent(AngleSharp.Dom.IElement overlay) =>
            overlay.ParentElement!.ClassList.Any(c => c.StartsWith("space-y-", StringComparison.Ordinal));
    }
}
