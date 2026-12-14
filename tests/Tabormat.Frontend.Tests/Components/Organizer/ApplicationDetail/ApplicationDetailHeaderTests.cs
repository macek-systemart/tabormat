using System.Net;
using System.Net.Http.Headers;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Pages.Organizer;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.Components.Organizer.ApplicationDetail;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using ApplicationDetailPage = Tabormat.Frontend.Pages.Organizer.ApplicationDetail;

namespace Tabormat.Frontend.Tests.Components.Organizer.ApplicationDetail;

/// <summary>The header of the organizer's application detail: child, status, camp, print and the status actions.</summary>
[TestFixture]
public class ApplicationDetailHeaderTests : ApplicationDetailTestBase
{
    // ============================================================
    // HEADER
    // ============================================================

    [Test]
    public void Header_ShowsChildName()
    {
        var cut = Render();
        var h1 = cut.Find("h1");
        Assert.That(h1.TextContent, Does.Contain("Jan Novák"));
    }

    [Test]
    public void Header_ShowsFallback_WhenNoChildSummary()
    {
        _apiClient.ApplicationsResult = CreateApplication(a => a.ChildSummary = null);
        var cut = Render();
        var h1 = cut.Find("h1");
        Assert.That(h1.TextContent, Does.Contain("Přihláška"));
    }

    [Test]
    public void Header_ShowsStatusPill()
    {
        var cut = Render();
        // The status badge itself: "Nová" is also a substring of the child's surname "Novák" in the heading.
        Assert.That(HeaderStatus(cut), Is.EqualTo("Nová"));
    }

    [Test]
    public void Header_ShowsSubmittedDate()
    {
        var cut = Render();
        Assert.That(cut.Markup, Does.Contain("15.06.2025"));
    }

    [Test]
    public void Header_HidesDate_WhenNoSubmittedAt()
    {
        _apiClient.ApplicationsResult = CreateApplication(a => a.SubmittedAt = null);
        var cut = Render();
        Assert.That(cut.Markup, Does.Not.Contain("Podáno"));
    }

    [Test]
    public void Header_ShowsCampName()
    {
        var cut = Render();
        Assert.That(cut.Markup, Does.Contain("Letní tábor 2025"));
    }

    [Test]
    public void Header_ShowsStatusChangeDropdown()
    {
        var cut = Render();
        Assert.That(cut.Markup, Does.Contain("Změnit stav..."));
    }

    [Test]
    public void Header_StatusChangeDropdown_HasAccessibleName()
    {
        var cut = Render();

        var select = cut.FindAll("select").Single(s => s.TextContent.Contains("Změnit stav..."));
        Assert.That(select.GetAttribute("aria-label"), Is.EqualTo("Změnit stav přihlášky"));
    }

    // ============================================================
    // STATUS CHANGE OPTIONS
    // ============================================================

    // The organizer is offered exactly the transitions the server allows for the current status (FEATURES §5.1):
    // an approved application can be cancelled (never rejected), a rejected one reopened, a cancelled one is final.
    [TestCase(ApplicationStatus.New, new[] { "Approved", "Rejected", "PendingCompletion", "Cancelled" })]
    [TestCase(ApplicationStatus.PendingCompletion, new[] { "Approved", "Rejected", "PendingCompletion", "Cancelled" })]
    [TestCase(ApplicationStatus.Approved, new[] { "Cancelled" })]
    [TestCase(ApplicationStatus.Rejected, new[] { "Approved", "PendingCompletion" })]
    [TestCase(ApplicationStatus.Cancelled, new string[0])]
    public void StatusDropdown_OffersTheTransitionsOfTheCurrentStatus(ApplicationStatus status, string[] expected)
    {
        _apiClient.ApplicationsResult = CreateApplication(a => a.Status = status);

        var cut = Render();

        Assert.That(StatusActions(cut), Is.EqualTo(expected));
    }

    // Approving is the decision made most often: a button of its own that goes through the same confirmation.
    [Test]
    public void Header_ApproveButton_ConfirmsAndApproves()
    {
        _apiClient.StatusResult = new UpdateApplicationStatusResponse
        {
            ApplicationId = TestApplicationId,
            CampId = TestCampId,
            Status = ApplicationStatus.Approved,
            UpdatedAt = DateTime.UtcNow
        };
        var cut = Render();

        cut.Find("[data-approve-application]").Click();
        Assert.That(cut.Markup, Does.Contain("Potvrzení změny stavu"));
        cut.FindAll("button").First(b => b.TextContent.Trim() == "Potvrdit").Click();

        Assert.That(_apiClient.LastStatusRequest?.NewStatus, Is.EqualTo(ApplicationStatus.Approved));
    }

    [TestCase(ApplicationStatus.Approved)]
    [TestCase(ApplicationStatus.Cancelled)]
    public void Header_ApproveButton_OnlyWhereApprovingIsATransition(ApplicationStatus status)
    {
        _apiClient.ApplicationsResult = CreateApplication(a => a.Status = status);

        var cut = Render();

        Assert.That(cut.FindAll("[data-approve-application]"), Is.Empty);
    }

    // B-199: approving a rejected application reverses a decision (under the red "Důvod zamítnutí" box); it stays in
    // "Změnit stav…" and is not the page's green primary action.
    [Test]
    public void Header_RejectedApplication_ApprovesOnlyFromTheStatusSelect()
    {
        _apiClient.ApplicationsResult = CreateApplication(a => a.Status = ApplicationStatus.Rejected);

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-approve-application]"), Is.Empty);
            Assert.That(StatusActions(cut), Does.Contain("Approved"));
        });
    }

    // D-133 (N2): a substitute that was rejected never held a place, so the select does not reopen it to a decision about the child: it only offers the way back to the line,
    // and the header says why (the approval after a rejection is for an application that was not waiting).
    [Test]
    public void Header_RejectedSubstitute_OffersOnlyTheWayBackToTheLine_AndSaysItNeverHeldAPlace()
    {
        _apiClient.ApplicationsResult = CreateApplication(a =>
        {
            a.Status = ApplicationStatus.Rejected;
            a.RejectionReason = "Omyl.";
            a.RejectedFromWaitlist = true;
        });

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(StatusActions(cut), Is.EqualTo(new[] { "Waitlisted" }));
            Assert.That(cut.FindAll("[data-approve-application]"), Is.Empty);
            Assert.That(cut.Find("[data-rejected-from-waitlist]").TextContent, Does.Contain("nedržela místo").And.Contain("původní pořadí"));
            Assert.That(cut.Find("select[aria-label='Změnit stav přihlášky']").InnerHtml, Does.Contain("Vrátit mezi náhradníky"));
        });
    }

    [Test]
    public void Header_RejectedApplicationThatDidNotWait_KeepsTheReopeningAndHasNoSubstituteNote()
    {
        _apiClient.ApplicationsResult = CreateApplication(a =>
        {
            a.Status = ApplicationStatus.Rejected;
            a.RejectionReason = "Důvod.";
            a.RejectedFromWaitlist = false;
        });

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(StatusActions(cut), Is.EqualTo(new[] { "Approved", "PendingCompletion" }));
            Assert.That(cut.FindAll("[data-rejected-from-waitlist]"), Is.Empty);
        });
    }

    // A cancelled application is final: no select with nothing to choose.
    [Test]
    public void Header_CancelledApplication_HasNoStatusSelect()
    {
        _apiClient.ApplicationsResult = CreateApplication(a => a.Status = ApplicationStatus.Cancelled);

        var cut = Render();

        Assert.That(cut.FindAll("select[aria-label='Změnit stav přihlášky']"), Is.Empty);
        Assert.That(cut.FindAll("button[title='Tisk přihlášky']"), Has.Count.EqualTo(1), "printing stays available");
    }

    // ============================================================
    // PAGE TITLE
    // ============================================================

    [Test]
    public void Header_ContainsChildFullName_InHeading()
    {
        var cut = Render();
        var h1 = cut.Find("h1");
        Assert.That(h1.TextContent, Does.Contain("Jan"));
        Assert.That(h1.TextContent, Does.Contain("Novák"));
    }

    // ============================================================
    // PRINT FORM DOWNLOAD
    // ============================================================

    [Test]
    public void Header_ShowsPrintButton()
    {
        var cut = Render();

        var printBtn = cut.FindAll("button").FirstOrDefault(b => b.GetAttribute("title") == "Tisk přihlášky");
        Assert.That(printBtn, Is.Not.Null);
        Assert.That(printBtn!.InnerHtml, Does.Contain("print"));
    }

    [Test]
    public void PrintButton_Click_CallsFileDownloadService()
    {
        var cut = Render();

        var printBtn = cut.FindAll("button").First(b => b.GetAttribute("title") == "Tisk přihlášky");
        printBtn.Click();

        Assert.That(_fileDownloadService.LastUrl, Is.EqualTo($"api/applications/{TestApplicationId}/print-form"));
    }

    [Test]
    public void PrintButton_Click_UsesFallbackFileName_WithChildName()
    {
        _apiClient.ApplicationsResult = CreateApplication(a =>
        {
            a.ChildSummary = new ApplicationDetailChildSummary
            {
                FirstName = "Jan",
                LastName = "Novák"
            };
        });
        var cut = Render();

        var printBtn = cut.FindAll("button").First(b => b.GetAttribute("title") == "Tisk přihlášky");
        printBtn.Click();

        Assert.That(_fileDownloadService.LastFallbackFileName, Is.EqualTo("prihlaska-Novák-Jan.pdf"));
    }

    [Test]
    public void PrintButton_Click_ShowsSuccessToast()
    {
        var cut = Render();

        var printBtn = cut.FindAll("button").First(b => b.GetAttribute("title") == "Tisk přihlášky");
        printBtn.Click();

        Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Přihláška byla stažena."));
    }

    [Test]
    public void PrintButton_Click_ShowsErrorToast_OnHttpRequestException()
    {
        _fileDownloadService.ShouldThrow = new HttpRequestException("Connection failed");
        var cut = Render();

        var printBtn = cut.FindAll("button").First(b => b.GetAttribute("title") == "Tisk přihlášky");
        printBtn.Click();

        Assert.That(_notificationService.LastErrorMessage, Is.EqualTo("Nepodařilo se připojit k serveru."));
    }

    [Test]
    public void PrintButton_Click_ShowsErrorToast_OnGeneralException()
    {
        _fileDownloadService.ShouldThrow = new Exception("Unexpected error");
        var cut = Render();

        var printBtn = cut.FindAll("button").First(b => b.GetAttribute("title") == "Tisk přihlášky");
        printBtn.Click();

        Assert.That(_notificationService.LastErrorMessage, Is.EqualTo("Nastala neočekávaná chyba. Zkuste to prosím znovu."));
    }

    // ============================================================
    // REJECTION REASON AND COMPLETION REQUEST (B-100)
    // ============================================================

    private static readonly DateTime RequestedAt = new(2026, 11, 20, 9, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime ResubmittedAt = new(2026, 11, 21, 15, 30, 0, DateTimeKind.Utc);

    // B-100: the organizer wrote the reason, but the detail showed it nowhere; another organizer did not know why.
    [Test]
    public void RejectedApplication_ShowsTheReasonUnderTheStatus()
    {
        _apiClient.ApplicationsResult = CreateApplication(a =>
        {
            a.Status = ApplicationStatus.Rejected;
            a.RejectionReason = "Tábor je určen pro starší děti.\nZkuste prosím příští rok.";
        });

        var cut = Render();

        var reason = cut.Find("[data-rejection-reason]");
        Assert.That(reason.TextContent, Does.Contain("Důvod zamítnutí"));
        Assert.That(reason.QuerySelector("p.whitespace-pre-line")!.TextContent,
            Is.EqualTo("Tábor je určen pro starší děti.\nZkuste prosím příští rok."), "line breaks are kept");
        Assert.That(cut.FindAll("[data-completion-request]"), Is.Empty);
    }

    // D-128: a substitute holds no place, so the header says there is nothing to approve yet and where the place is offered from.
    [Test]
    public void WaitingApplication_SaysItHoldsNoPlace_AndLinksToTheWaitlistOfTheEvent()
    {
        _apiClient.ApplicationsResult = CreateApplication(a =>
        {
            a.Status = ApplicationStatus.Waitlisted;
            a.WaitlistPosition = 4;
        });

        var cut = Render();

        Assert.That(cut.Find("span.rounded-full").TextContent.Trim(), Is.EqualTo("Náhradník — pořadí 4"));
        var note = cut.Find("[data-waitlist-note]");
        Assert.That(note.TextContent, Does.Contain("nedrží místo").And.Contain("po přijetí nabídnutého místa"));
        Assert.That(note.QuerySelector("[data-waitlist-link]")!.GetAttribute("href"), Does.EndWith("?tab=waitlist"));
        Assert.That(cut.FindAll("[data-approve-application]"), Is.Empty, "there is no approval before the parent accepts a place");
    }

    [Test]
    public void ApplicationThatIsNotWaiting_HasNoWaitlistNote()
    {
        _apiClient.ApplicationsResult = CreateApplication(a => a.Status = ApplicationStatus.New);

        var cut = Render();

        Assert.That(cut.FindAll("[data-waitlist-note]"), Is.Empty);
    }

    [Test]
    public void RejectedApplicationWithoutAStoredReason_ShowsNoReasonBox()
    {
        _apiClient.ApplicationsResult = CreateApplication(a => a.Status = ApplicationStatus.Rejected);

        var cut = Render();

        Assert.That(cut.FindAll("[data-rejection-reason]"), Is.Empty);
    }

    [Test]
    public void PendingCompletion_ShowsWhatWasAskedAndWhen()
    {
        _apiClient.ApplicationsResult = CreateApplication(a =>
        {
            a.Status = ApplicationStatus.PendingCompletion;
            a.CompletionMessage = "Doplňte prosím kartičku pojišťovny.";
            a.CompletionRequestedAt = RequestedAt;
        });

        var cut = Render();

        var request = cut.Find("[data-completion-request]");
        Assert.That(request.TextContent, Does.Contain("Žádost o doplnění z 20.11.2026"));
        Assert.That(request.QuerySelector("[data-completion-message]")!.TextContent, Is.EqualTo("Doplňte prosím kartičku pojišťovny."));
        Assert.That(request.QuerySelector("[data-completion-resubmitted]"), Is.Null, "the parent has not answered yet");
    }

    [Test]
    public void PendingCompletionWithoutAMessage_SaysTheOrganizerWroteNone()
    {
        _apiClient.ApplicationsResult = CreateApplication(a =>
        {
            a.Status = ApplicationStatus.PendingCompletion;
            a.CompletionRequestedAt = RequestedAt;
        });

        var cut = Render();

        Assert.That(cut.Find("[data-completion-request]").TextContent, Does.Contain("Bez zprávy pro rodiče."));
    }

    // The parent resubmitted: the application is New again and the organizer sees what was asked and that it came back.
    [Test]
    public void ResubmittedApplication_ShowsTheRequestAndTheResubmission()
    {
        _apiClient.ApplicationsResult = CreateApplication(a =>
        {
            a.Status = ApplicationStatus.New;
            a.CompletionMessage = "Doplňte prosím kartičku pojišťovny.";
            a.CompletionRequestedAt = RequestedAt;
            a.ResubmittedAt = ResubmittedAt;
        });

        var cut = Render();

        var request = cut.Find("[data-completion-request]");
        Assert.That(request.TextContent, Does.Contain("Doplňte prosím kartičku pojišťovny."));
        Assert.That(request.QuerySelector("[data-completion-resubmitted]")!.TextContent.Trim(),
            Is.EqualTo("Rodič přihlášku doplnil a znovu odeslal 21.11.2026."));
    }

    // A resubmission older than a new request answered the previous one: the parent has not answered this one yet.
    [Test]
    public void RequestAfterAnEarlierResubmission_IsNotAnsweredYet()
    {
        _apiClient.ApplicationsResult = CreateApplication(a =>
        {
            a.Status = ApplicationStatus.PendingCompletion;
            a.CompletionRequestedAt = ResubmittedAt.AddDays(1);
            a.ResubmittedAt = ResubmittedAt;
        });

        var cut = Render();

        Assert.That(cut.Find("[data-completion-request]").QuerySelector("[data-completion-resubmitted]"), Is.Null);
    }

    // After the decision the request is history; before it was stored (old data) there is nothing to show.
    [TestCase(ApplicationStatus.Approved, true)]
    [TestCase(ApplicationStatus.Cancelled, true)]
    [TestCase(ApplicationStatus.PendingCompletion, false)]
    public void CompletionRequest_IsNotShown_AfterTheDecisionOrWhenNotStored(ApplicationStatus status, bool stored)
    {
        _apiClient.ApplicationsResult = CreateApplication(a =>
        {
            a.Status = status;
            if (stored)
            {
                a.CompletionMessage = "Doplňte prosím kartičku pojišťovny.";
                a.CompletionRequestedAt = RequestedAt;
            }
        });

        var cut = Render();

        Assert.That(cut.FindAll("[data-completion-request]"), Is.Empty);
    }

    // The organizer's text is shown as text, never as markup.
    [Test]
    public void CompletionMessage_IsRenderedAsText()
    {
        _apiClient.ApplicationsResult = CreateApplication(a =>
        {
            a.Status = ApplicationStatus.PendingCompletion;
            a.CompletionMessage = "<b>tučně</b>";
            a.CompletionRequestedAt = RequestedAt;
        });

        var cut = Render();

        var message = cut.Find("[data-completion-message]");
        Assert.That(message.TextContent, Is.EqualTo("<b>tučně</b>"));
        Assert.That(message.QuerySelector("b"), Is.Null);
    }
}
