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

namespace Tabormat.Frontend.Tests.Components.Parent.ApplicationDetail;

/// <summary>The header of the parent's application detail (ParentApplicationHeader, ApplicationNextStepNotice): status, draft notice, next step, Zrušit přihlášku.</summary>
[TestFixture]
public class ParentApplicationHeaderTests : ParentApplicationDetailTestBase
{
    [Test]
    public void RendersHeaderWithCampChildAndStatus()
    {
        var cut = Render();

        var header = cut.Find("[data-application-header]");
        Assert.That(header.QuerySelector("h1")!.TextContent.Trim(), Is.EqualTo("Jarní tábor"));
        Assert.That(header.TextContent, Does.Contain("Eva Nováková"));
        Assert.That(HeaderStatus(cut), Is.EqualTo("Čeká na doplnění"));
        Assert.That(header.TextContent, Does.Contain("Podáno 10.02.2026"));
    }

    // Regression: a never-submitted draft looked like a sent „Nová“ application with only „Zrušit přihlášku“ – a dead
    // end. It says it was not sent and (B-023) continues exactly this draft in the wizard.
    [Test]
    public void Draft_ExplainsItWasNotSentAndContinuesItInTheWizard()
    {
        var application = CreateApplication(status: ApplicationStatus.New, withInvoice: false);
        application.SubmittedAt = null;
        _apiClient.ApplicationResult = application;

        var cut = Render();

        Assert.That(cut.Find("[data-application-header] span.rounded-full").TextContent.Trim(), Is.EqualTo("Neodeslaná"));
        Assert.That(cut.Find("[data-draft-notice]").TextContent, Does.Contain("nebyla odeslána"));
        var resume = cut.Find("[data-draft-reapply]");
        Assert.That(resume.GetAttribute("href"), Is.EqualTo($"/parent/camps/{TestCampId}/apply?draft={application.ApplicationId}"));
        Assert.That(resume.TextContent, Does.Contain("Pokračovat v přihlášce"));
        Assert.That(cut.Markup, Does.Not.Contain(">Nová<"));
    }

    [Test]
    public void SubmittedApplication_HasNoDraftNotice()
    {
        var cut = Render();

        Assert.That(cut.FindAll("[data-draft-notice]"), Is.Empty);
    }

    // Regression: the pill said „Schváleno“ while the overview row said „Schválená“ for the same status. The status
    // is now said once, by the pill.
    [Test]
    public void Status_IsSaidOnceByThePill()
    {
        _apiClient.ApplicationResult = CreateApplication(status: ApplicationStatus.Approved);

        var cut = Render();

        Assert.That(cut.Markup, Does.Not.Contain("Schválená"));
        Assert.That(HeaderStatus(cut), Is.EqualTo("Schváleno"));
        Assert.That(cut.FindAll("[data-tab-content='overview'] p").Any(p => p.TextContent.Trim() == "Stav přihlášky"), Is.False);
    }

    // UX review 2026-11: "Čeká na doplnění" said nothing about what to do; the rejected document was in another tab.
    // B-056: the parent completes the whole application in the wizard (documents included) and resubmits it, so the
    // action is "Doplnit přihlášku" (it used to open the Dokumenty tab).
    [Test]
    public void NextStep_PendingCompletion_NamesTheRejectedDocumentAndOffersToCompleteTheApplication()
    {
        _apiClient.ApplicationResult = CreateApplication(status: ApplicationStatus.PendingCompletion);
        _apiClient.DocumentsResult = [CreateDocument(status: ApplicationDocumentStatus.Rejected)];
        var cut = Render();

        var notice = cut.Find("[data-next-step]");
        Assert.That(notice.GetAttribute("data-next-step"), Is.EqualTo("completion"));
        Assert.That(notice.TextContent, Does.Contain("Pořadatel žádá o doplnění přihlášky."));
        Assert.That(notice.TextContent, Does.Contain("„Potvrzení lékaře“"));
        var action = cut.Find("[data-next-step-action]");
        Assert.That(action.TagName, Is.EqualTo("A"));
        Assert.That(action.TextContent, Does.Contain("Doplnit přihlášku"));
        Assert.That(action.GetAttribute("href"), Is.EqualTo($"/parent/camps/{TestCampId}/apply?completion={TestApplicationId}"));
    }

    // After the parent re-uploaded the rejected document the notice said it was the organizer's turn ("completion-sent");
    // a new document alone does not hand the application back, the parent still resubmits it (B-056). The notice no
    // longer asks for the document.
    [Test]
    public void NextStep_PendingCompletion_AfterReupload_StillAsksToResubmit()
    {
        _apiClient.ApplicationResult = CreateApplication(status: ApplicationStatus.PendingCompletion);
        _apiClient.DocumentsResult = [CreateDocument(status: ApplicationDocumentStatus.PendingReview)];
        var cut = Render();

        var notice = cut.Find("[data-next-step]");
        Assert.That(notice.GetAttribute("data-next-step"), Is.EqualTo("completion"));
        Assert.That(notice.TextContent, Does.Not.Contain("„Potvrzení lékaře“"));
        Assert.That(cut.Find("[data-next-step-action]").TextContent, Does.Contain("Doplnit přihlášku"));
    }

    // B-056: the organizer's message used to be only in the e-mail; it is quoted with its date.
    [Test]
    public void NextStep_PendingCompletion_QuotesTheOrganizersMessageWithItsDate()
    {
        var application = CreateApplication(status: ApplicationStatus.PendingCompletion);
        application.CompletionMessage = "Doplňte prosím kartičku pojišťovny.\nStačí fotka.";
        application.CompletionRequestedAt = new DateTime(2026, 2, 12, 9, 0, 0, DateTimeKind.Utc);
        _apiClient.ApplicationResult = application;
        _apiClient.DocumentsResult = [CreateDocument(status: ApplicationDocumentStatus.Approved)];
        var cut = Render();

        var message = cut.Find("[data-next-step] [data-next-step-message]");
        Assert.That(message.TextContent, Does.Contain("Zpráva od pořadatele (12.02.2026)"));
        Assert.That(message.QuerySelector("p.whitespace-pre-line")!.TextContent, Is.EqualTo("Doplňte prosím kartičku pojišťovny.\nStačí fotka."));
        Assert.That(cut.Find("[data-next-step]").TextContent, Does.Not.Contain("napsal e-mailem"));
    }

    [Test]
    public void NextStep_PendingCompletionWithoutAMessage_SaysTheOrganizerWroteNone()
    {
        var application = CreateApplication(status: ApplicationStatus.PendingCompletion);
        application.CompletionRequestedAt = new DateTime(2026, 2, 12, 9, 0, 0, DateTimeKind.Utc);
        _apiClient.ApplicationResult = application;
        _apiClient.DocumentsResult = [CreateDocument(status: ApplicationDocumentStatus.Approved)];
        var cut = Render();

        var notice = cut.Find("[data-next-step]");
        Assert.That(notice.QuerySelector("[data-next-step-message]"), Is.Null);
        Assert.That(notice.TextContent, Does.Contain("Pořadatel k žádosti nepřipsal zprávu."));
    }

    // A request from before the messages were stored: the message is only in the e-mail.
    [Test]
    public void NextStep_PendingCompletionWithoutAStoredRequest_PointsToTheEmail()
    {
        _apiClient.ApplicationResult = CreateApplication(status: ApplicationStatus.PendingCompletion);
        _apiClient.DocumentsResult = [CreateDocument(status: ApplicationDocumentStatus.Approved)];
        var cut = Render();

        var notice = cut.Find("[data-next-step]");
        Assert.That(notice.QuerySelector("[data-next-step-message]"), Is.Null);
        Assert.That(notice.TextContent, Does.Contain("Co doplnit, vám pořadatel napsal e-mailem."));
        Assert.That(cut.Find("[data-next-step-action]").TextContent, Does.Contain("Doplnit přihlášku"));
    }

    // B-022: the rejection reason used to be only in the e-mail.
    [Test]
    public void NextStep_Rejected_QuotesTheReason()
    {
        var application = CreateApplication(status: ApplicationStatus.Rejected, withInvoice: false);
        application.RejectionReason = "Tábor je určen pro starší děti.";
        _apiClient.ApplicationResult = application;
        _apiClient.DocumentsResult = [CreateDocument(status: ApplicationDocumentStatus.Approved)];
        var cut = Render();

        var notice = cut.Find("[data-next-step]");
        Assert.That(notice.GetAttribute("data-next-step"), Is.EqualTo("rejected"));
        Assert.That(notice.QuerySelector("[data-next-step-message]")!.TextContent, Does.Contain("Důvod zamítnutí"));
        Assert.That(notice.QuerySelector("[data-next-step-message]")!.TextContent, Does.Contain("Tábor je určen pro starší děti."));
        Assert.That(notice.TextContent, Does.Not.Contain("Důvod vám poslal e-mailem."));
        Assert.That(cut.FindAll("[data-next-step-action]"), Is.Empty);
    }

    [Test]
    public void NextStep_RejectedWithoutAStoredReason_PointsToTheEmail()
    {
        _apiClient.ApplicationResult = CreateApplication(status: ApplicationStatus.Rejected, withInvoice: false);
        _apiClient.DocumentsResult = [CreateDocument(status: ApplicationDocumentStatus.Approved)];
        var cut = Render();

        Assert.That(cut.Find("[data-next-step]").TextContent, Does.Contain("Důvod vám poslal e-mailem."));
    }

    // The organizer's text is shown as text, never as markup.
    [Test]
    public void NextStep_OrganizersMessage_IsRenderedAsText()
    {
        var application = CreateApplication(status: ApplicationStatus.PendingCompletion);
        application.CompletionMessage = "<b>tučně</b>";
        application.CompletionRequestedAt = new DateTime(2026, 2, 12, 9, 0, 0, DateTimeKind.Utc);
        _apiClient.ApplicationResult = application;
        var cut = Render();

        var message = cut.Find("[data-next-step-message] p.whitespace-pre-line");
        Assert.That(message.TextContent, Is.EqualTo("<b>tučně</b>"));
        Assert.That(message.QuerySelector("b"), Is.Null);
    }

    [Test]
    public void NextStep_ApprovedWithSentInvoice_AsksToPayAndOpensTheInvoice()
    {
        var application = CreateApplication(status: ApplicationStatus.Approved);
        application.Invoice!.Status = InvoiceStatus.Sent;
        _apiClient.ApplicationResult = application;
        _apiClient.DocumentsResult = [CreateDocument(status: ApplicationDocumentStatus.Approved)];
        var cut = Render();

        var notice = cut.Find("[data-next-step]");
        Assert.That(notice.GetAttribute("data-next-step"), Is.EqualTo("payment"));
        Assert.That(notice.TextContent.Replace("\u00a0", " "), Does.Contain("Uhraďte 4 500,00 Kč do 01.03.2026."));

        cut.Find("[data-next-step-action]").Click();

        Assert.That(cut.FindAll("[data-tab-content='invoice']"), Has.Count.EqualTo(1));
    }

    // D-053: after an advance the next step asks for the rest, also once the invoice is overdue.
    [TestCase(InvoiceStatus.PartiallyPaid, "Doplaťte zbývajících 3 000,00 Kč do 01.03.2026.")]
    [TestCase(InvoiceStatus.Overdue, "Doplaťte zbývajících 3 000,00 Kč co nejdříve.")]
    public void NextStep_ApprovedWithPartiallyPaidInvoice_AsksForTheRest(InvoiceStatus status, string expected)
    {
        var application = CreateApplication(status: ApplicationStatus.Approved);
        application.Invoice!.Status = status;
        application.Invoice.PaidAmount = 1500;
        application.Invoice.AmountDue = 3000;
        _apiClient.ApplicationResult = application;
        _apiClient.DocumentsResult = [CreateDocument(status: ApplicationDocumentStatus.Approved)];
        var cut = Render();

        var notice = cut.Find("[data-next-step]");
        Assert.That(notice.GetAttribute("data-next-step"), Is.EqualTo("payment"));
        Assert.That(notice.TextContent.Replace("\u00a0", " "), Does.Contain(expected));
    }

    // D-052/D-068: a free event gets no invoice, so its approval must not promise one.
    [Test]
    public void NextStep_ApprovedFreeEvent_SaysThereIsNothingToPay()
    {
        _apiClient.ApplicationResult = CreateApplication(status: ApplicationStatus.Approved, withInvoice: false);
        _apiClient.DocumentsResult = [CreateDocument(status: ApplicationDocumentStatus.Approved)];
        _apiClient.CampResult.Price = 0;
        var cut = Render();

        var notice = cut.Find("[data-next-step]");
        Assert.That(notice.GetAttribute("data-next-step"), Is.EqualTo("done"));
        Assert.That(notice.TextContent, Does.Contain("Účast je zdarma, nic neplatíte."));
        Assert.That(notice.TextContent, Does.Not.Contain("Fakturu"));
    }

    // D-068: an invoice issued before the price became 0 Kč and then cancelled does not bring the invoice promise back.
    [Test]
    public void NextStep_ApprovedFreeEventWithCancelledInvoice_SaysThereIsNothingToPay()
    {
        var application = CreateApplication(status: ApplicationStatus.Approved);
        application.Invoice!.Status = InvoiceStatus.Cancelled;
        _apiClient.ApplicationResult = application;
        _apiClient.DocumentsResult = [CreateDocument(status: ApplicationDocumentStatus.Approved)];
        _apiClient.CampResult.Price = 0;
        var cut = Render();

        var notice = cut.Find("[data-next-step]");
        Assert.That(notice.GetAttribute("data-next-step"), Is.EqualTo("done"));
        Assert.That(notice.TextContent, Does.Contain("Účast je zdarma, nic neplatíte."));
    }

    // The camp could not be loaded: the page reads as before, for a paid camp.
    [Test]
    public void NextStep_ApprovedWithoutInvoice_CampNotLoaded_StillSaysTheInvoiceComes()
    {
        _apiClient.ApplicationResult = CreateApplication(status: ApplicationStatus.Approved, withInvoice: false);
        _apiClient.DocumentsResult = [CreateDocument(status: ApplicationDocumentStatus.Approved)];
        _apiClient.CampException = new HttpRequestException("down");
        var cut = Render();

        var notice = cut.Find("[data-next-step]");
        Assert.That(notice.GetAttribute("data-next-step"), Is.EqualTo("approved"));
        Assert.That(notice.TextContent, Does.Contain("Fakturu vám pořadatel pošle e-mailem."));
    }

    [TestCase(ApplicationStatus.New, "waiting")]
    [TestCase(ApplicationStatus.Rejected, "rejected")]
    public void NextStep_WithNothingToDo_SaysSoWithoutAnAction(ApplicationStatus status, string kind)
    {
        _apiClient.ApplicationResult = CreateApplication(status: status, withInvoice: false);
        _apiClient.DocumentsResult = [CreateDocument(status: ApplicationDocumentStatus.Approved)];
        var cut = Render();

        Assert.That(cut.Find("[data-next-step]").GetAttribute("data-next-step"), Is.EqualTo(kind));
        Assert.That(cut.FindAll("[data-next-step-action]"), Is.Empty);
    }

    [Test]
    public void NextStep_NoneForACancelledApplication()
    {
        _apiClient.ApplicationResult = CreateApplication(status: ApplicationStatus.Cancelled);
        var cut = Render();

        Assert.That(cut.FindAll("[data-next-step]"), Is.Empty);
    }

    // A parent can withdraw an application until it is rejected or already cancelled.
    [TestCase(ApplicationStatus.New, true)]
    [TestCase(ApplicationStatus.PendingCompletion, true)]
    [TestCase(ApplicationStatus.Approved, true)]
    [TestCase(ApplicationStatus.Rejected, false)]
    [TestCase(ApplicationStatus.Cancelled, false)]
    public void CancelButton_IsOfferedOnlyWhileTheApplicationCanBeWithdrawn(ApplicationStatus status, bool expectVisible)
    {
        _apiClient.ApplicationResult = CreateApplication(status: status);

        var cut = Render();

        Assert.That(cut.FindAll("[data-cancel-application]"), Has.Count.EqualTo(expectVisible ? 1 : 0));
    }
}
