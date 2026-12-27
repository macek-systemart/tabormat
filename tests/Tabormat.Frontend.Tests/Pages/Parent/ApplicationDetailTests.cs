using System.Net;
using System.Net.Http.Headers;
using Bunit;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Pages.Parent;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.Components.Parent.ApplicationDetail;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using ApplicationDetailPage = Tabormat.Frontend.Pages.Parent.ApplicationDetail;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Pages.Parent;

/// <summary>The parent's application detail page: loading, errors, tabs and the cancellation.</summary>
[TestFixture]
public class ApplicationDetailTests : ParentApplicationDetailTestBase
{
    [TestCase("Parent", true, true)]
    [TestCase("Parent", false, false)]
    [TestCase("Admin", true, false)]
    public void MessagesTab_ForParentsOfSubmittedApplicationsOnly(string role, bool submitted, bool visible)
    {
        var auth = _ctx.AddAuthorization();
        auth.SetAuthorized("account@example.com");
        auth.SetRoles(role);
        if (!submitted) _apiClient.ApplicationResult.SubmittedAt = null;
        var cut = Render();
        Assert.That(cut.FindAll("[role=tab]").Any(tab => tab.TextContent.Contains("Zprávy")), Is.EqualTo(visible));
    }

    [Test]
    public void CallsExpectedApisOnLoad()
    {
        Render();

        Assert.That(_apiClient.ApplicationsCalled, Is.True);
        Assert.That(_apiClient.LastApplicationId, Is.EqualTo(TestApplicationId));
        Assert.That(_apiClient.RequiredDocumentsCalled, Is.True);
        Assert.That(_apiClient.DocumentsCalled, Is.True);
        Assert.That(_apiClient.InvoiceDetailCalled, Is.True);
        Assert.That(_apiClient.LastInvoiceId, Is.EqualTo(TestInvoiceId));
    }

    // L18 of the independent review of W7: the page asks the server for the readiness of this application and shows what comes back; the card itself is covered by ParentReadinessCardTests.
    [Test]
    public void TheCardWhatIsStillMissing_IsFilledFromTheReadinessOfThisApplication()
    {
        _apiClient.ReadinessResult = new ApplicationReadinessResponse
        {
            ApplicationId = TestApplicationId,
            IsApplicable = true,
            MissingCount = 1,
            Items =
            [
                new ReadinessItemResponse { Kind = ReadinessItemKind.DocumentMissing, Severity = ReadinessSeverity.Missing, Label = "Chybí dokument „Posudek“" },
            ],
        };

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.LastReadinessApplicationId, Is.EqualTo(TestApplicationId));
            Assert.That(cut.Find("[data-readiness-card]").TextContent, Does.Contain("Chybí dokument „Posudek“"));
            Assert.That(cut.Find("[data-readiness-card]").GetAttribute("data-readiness-state"), Is.EqualTo("missing"));
        });
    }

    // D-127 (B-432, B-456): a substitute lacks nothing, so the page gives him his place in the line and the offer (the next step), never a card of what he is missing.
    [Test]
    public void ASubstitute_IsToldHisPlaceInTheLine_AndGetsNoCardWhatIsStillMissing()
    {
        _apiClient.ApplicationResult = CreateApplication(status: ApplicationStatus.Waitlisted);
        _apiClient.ApplicationResult.WaitlistPosition = 2;
        _apiClient.ReadinessResult = new ApplicationReadinessResponse { ApplicationId = TestApplicationId, Status = ApplicationStatus.Waitlisted, IsApplicable = false };

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-readiness-card]"), Is.Empty, "nothing to complete for a place that is not his yet");
            Assert.That(cut.Find("[data-next-step]").GetAttribute("data-next-step"), Is.EqualTo("waitlist"));
            Assert.That(cut.Find("[data-next-step]").TextContent, Does.Contain("pořadí 2"));
        });
    }

    [Test]
    public void WhenTheReadinessCannotBeRead_TheRestOfThePageStillShows_AndNoCardDoes()
    {
        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-application-header]"), Is.Not.Empty);
            Assert.That(cut.FindAll("[data-readiness-card]"), Is.Empty);
        });
    }

    [Test]
    public void ShowsLoadingStatusWhileDataLoads()
    {
        _apiClient.ApplicationsGate = new TaskCompletionSource();

        var cut = Render();

        Assert.That(cut.FindAll("[role='status'][aria-label='Načítání']"), Is.Not.Empty);
        Assert.That(cut.FindAll("[data-application-header]"), Is.Empty);
    }

    [TestCase(ApplicationStatus.New)]
    [TestCase(ApplicationStatus.PendingCompletion)]
    [TestCase(ApplicationStatus.Approved)]
    [TestCase(ApplicationStatus.Cancelled)]
    [TestCase(ApplicationStatus.Rejected)]
    [TestCase(ApplicationStatus.Waitlisted)]
    public void ParentInfo_IsOnItsOwnTab_WhenTheServerAllowsAccessForTheEvent(ApplicationStatus status)
    {
        _apiClient.ApplicationResult = CreateApplication(status: status);
        _apiClient.ApplicationResult.CanReadParentInfo = true;
        var cut = Render();
        Assert.That(cut.FindAll("[data-event-info]"), Is.Empty, "the overview does not contain the instructions");
        Assert.That(_apiClient.ParentInfoCalls, Is.Zero);
        cut.FindAll("[role=tab]").Single(t => t.TextContent.Contains("Pokyny pořadatelů")).Click();
        cut.WaitForElement("[data-event-info-frame]");
        Assert.That(_apiClient.ParentInfoCalls, Is.EqualTo(1));
    }

    [TestCase(ApplicationStatus.Cancelled)]
    [TestCase(ApplicationStatus.Rejected)]
    [TestCase(ApplicationStatus.Waitlisted)]
    [TestCase(ApplicationStatus.New)]
    public void NoEligibleApplication_OffersNoInstructionsAndDoesNotAskForThem(ApplicationStatus status)
    {
        _apiClient.ApplicationResult = CreateApplication(status: status);
        if (status == ApplicationStatus.New)
        {
            _apiClient.ApplicationResult.SubmittedAt = null;
        }
        var cut = Render();
        Assert.That(cut.Markup, Does.Not.Contain("Pokyny pořadatelů"));
        Assert.That(_apiClient.ParentInfoCalls, Is.Zero);
    }

    [Test]
    public void RendersTabsInCzech()
    {
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Údaje"));
        Assert.That(cut.Markup, Does.Contain("Dokumenty"));
        Assert.That(cut.Markup, Does.Contain("Faktura a platby"));
    }

    [Test]
    public void CancelDialog_WithActiveInvoice_SaysTheInvoiceStaysAndOrganizerIsNotified()
    {
        _apiClient.ApplicationResult = CreateApplication(status: ApplicationStatus.Approved);

        var cut = Render();
        Assert.That(cut.Find("[data-cancel-application]").ClassList, Does.Contain("h-11"));
        cut.Find("[data-cancel-application]").Click();

        cut.WaitForAssertion(() =>
        {
            Assert.That(cut.Markup, Does.Contain("Opravdu chcete zrušit tuto přihlášku? Tuto akci nelze vrátit zpět."));
            Assert.That(cut.Markup, Does.Contain("Faktura 2026-001 se tím nestornuje"));
            Assert.That(cut.Markup, Does.Contain("Pořadatel dostane o zrušení e-mail."));
        });
    }

    [Test]
    public void CancelDialog_WithoutInvoice_HasOnlyTheConfirmation()
    {
        _apiClient.ApplicationResult = CreateApplication(withInvoice: false);

        var cut = Render();
        cut.Find("[data-cancel-application]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("Opravdu chcete zrušit tuto přihlášku?")));
        Assert.That(cut.Markup, Does.Not.Contain("nestornuje"));
    }

    // The dialog is a fixed overlay. As an item of the page's "space-y-*" list it would get its bottom margin: the
    // backdrop would end short of the bottom edge (D-063).
    [Test]
    public void CancelDialog_IsNotAnItemOfASpacedList()
    {
        var cut = Render();
        cut.Find("[data-cancel-application]").Click();

        var dialog = cut.Find("[role='dialog']");
        Assert.That(dialog.ParentElement!.ClassList.Any(c => c.StartsWith("space-y-", StringComparison.Ordinal)), Is.False);
    }

    [TestCaseSource(nameof(CancelErrors))]
    public void CancelApplication_Failure_ShowsErrorAndKeepsTheApplication(Exception error, string expectedMessage)
    {
        _apiClient.CancelException = error;
        var cut = Render();

        cut.Find("[data-cancel-application]").Click();
        cut.FindAll("button").First(button => button.TextContent.Contains("Ano, zrušit")).Click();

        Assert.That(_notificationService.History, Is.EqualTo(new[] { (ToastLevel.Error, expectedMessage) }));
        Assert.That(cut.FindAll("[data-cancel-application]"), Has.Count.EqualTo(1));
        Assert.That(HeaderStatus(cut), Is.EqualTo("Čeká na doplnění"));
    }

    // B-084: withdrawing is the last thing on the page ("Další akce" below the tabs), not the header's first action, and
    // it is there on every tab.
    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    public void CancelButton_IsInMoreActionsBelowTheTabs_OnEveryTab(int tab)
    {
        var cut = Render();
        cut.FindAll("[role='tab']")[tab].Click();

        Assert.That(cut.Find("[data-application-header]").QuerySelector("[data-cancel-application]"), Is.Null);
        var moreActions = cut.Find("section[data-more-actions]");
        Assert.That(moreActions.QuerySelector("h2")!.TextContent, Is.EqualTo("Další akce"));
        Assert.That(moreActions.QuerySelectorAll("[data-cancel-application]"), Has.Length.EqualTo(1));
    }

    // B-200, B-121: the AppShell header has the trail; the page adds only the phone's back link to "Moje přihlášky".
    [Test]
    public void PageTrail_IsOnlyThePhonesBackLink()
    {
        var cut = Render();

        var trail = cut.Find("[data-page-trail]");
        Assert.That(trail.ClassList, Does.Contain("sm:hidden"));
        Assert.That(trail.QuerySelectorAll("a").Select(a => a.GetAttribute("href")), Is.EqualTo(new[] { "/parent/applications" }));
        Assert.That(cut.Markup, Does.Not.Contain("Detail přihlášky</span>"), "no second trail with the current page");
    }

    [TestCase(true)]
    [TestCase(false)]
    public void Cancellation_ReloadsAccessToInstructionsForRemainingSiblings(bool stillEligible)
    {
        _apiClient.ApplicationResult.CanReadParentInfo = true;
        var cut = Render();
        cut.FindAll("[role=tab]").Single(t => t.TextContent.Contains("Pokyny pořadatelů")).Click();
        cut.WaitForElement("[data-event-info-frame]");
        cut.Find("[data-cancel-application]").Click();
        _apiClient.ApplicationResult = CreateApplication(status: ApplicationStatus.Cancelled);
        _apiClient.ApplicationResult.CanReadParentInfo = stillEligible;
        cut.Find("[role=dialog] [data-confirm]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-event-info-frame]"), Is.Empty));
        Assert.That(cut.FindAll("[role=tab]").Any(t => t.TextContent.Contains("Pokyny pořadatelů")), Is.EqualTo(stillEligible));
    }

    [Test]
    public void CancelApplication_ConfirmCallsApiAndShowsSuccess()
    {
        var cut = Render();

        cut.Find("[data-cancel-application]").Click();

        cut.WaitForAssertion(() =>
        {
            Assert.That(cut.Markup, Does.Contain("Opravdu chcete zrušit tuto přihlášku?"));
        });

        cut.FindAll("button").First(button => button.TextContent.Contains("Ano, zrušit")).Click();

        cut.WaitForAssertion(() =>
        {
            Assert.That(_apiClient.CancelCalled, Is.True);
            Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Přihláška byla zrušena."));
            Assert.That(cut.FindAll("[data-cancel-application]").Count, Is.EqualTo(0));
        });
    }

    [Test]
    public void ShowsProblemDetailsLoadError()
    {
        _apiClient.ApplicationsException = new ApiException<ProblemDetails>(
            "Error", 404, "", null!,
            new ProblemDetails { Detail = "Přihláška nebyla nalezena." }, null!);

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Přihláška nebyla nalezena."));
    }
}
