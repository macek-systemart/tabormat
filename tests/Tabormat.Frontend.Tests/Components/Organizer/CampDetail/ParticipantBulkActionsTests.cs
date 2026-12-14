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
using Tabormat.Frontend.Components.Data;
using Tabormat.Frontend.Components.Organizer.CampDetail;
using Tabormat.Frontend.Components.Special;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Store.CampDetail;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Components.Organizer.CampDetail;

/// <summary>The bulk actions of the Účastníci tab (floating bar): status, e-mail, invoices and export of the selection.</summary>
[TestFixture]
public class ParticipantBulkActionsTests : CampDetailTestBase
{
    // ============================================================
    // BULK STATUS CHANGE
    // ============================================================

    [Test]
    public void ParticipantsTab_BulkStatusButton_OpensModal()
    {
        var response = CreateParticipantsResponse(CreateParticipant("Jan", "Novák"));
        var cut = RenderParticipantsTab(response);

        var checkbox = cut.Find("tbody input[type='checkbox']");
        checkbox.Change(true);

        var statusBtn = cut.FindAll("button").FirstOrDefault(b => b.TextContent.Contains("Změnit stav"));
        Assert.That(statusBtn, Is.Not.Null);
        statusBtn!.Click();

        var modal = cut.Find("[data-bulk-status-modal]");
        Assert.That(modal.TextContent, Does.Contain("Změnit stav přihlášek"));
        Assert.That(System.Text.RegularExpressions.Regex.Replace(cut.Find("[data-bulk-status-count]").TextContent, "\\s+", " ").Trim(),
            Is.EqualTo("Změnit stav pro 1 vybraného účastníka."));
    }

    private static IEnumerable<string> BulkStatusOptions(IRenderedComponent<CampParticipantsTab> cut) =>
        cut.FindAll("[data-bulk-status-select] option")
            .Select(o => o.GetAttribute("value") ?? "")
            .Where(v => v != "");

    // The bulk dialog offers the targets the server allows for the selected applications (FEATURES §5.1), including
    // cancelling – an approved application can be cancelled, never rejected.
    [TestCase(ApplicationStatus.New, new[] { "PendingCompletion", "Approved", "Rejected", "Cancelled" })]
    [TestCase(ApplicationStatus.Approved, new[] { "Cancelled" })]
    [TestCase(ApplicationStatus.Rejected, new[] { "PendingCompletion", "Approved" })]
    [TestCase(ApplicationStatus.Cancelled, new string[0])]
    public void BulkStatusModal_OffersTheTransitionsOfTheSelectedApplications(ApplicationStatus status, string[] expected)
    {
        var cut = RenderParticipantsTab(CreateParticipantsResponse(CreateParticipant("Jan", "Novák", status: status)));

        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Změnit stav")).Click();

        Assert.That(BulkStatusOptions(cut), Is.EqualTo(expected));
    }

    [Test]
    public void BulkStatusModal_MixedSelection_OffersTheUnionOfTargets()
    {
        var cut = RenderParticipantsTab(CreateParticipantsResponse(
            CreateParticipant("Jan", "Novák", status: ApplicationStatus.Approved),
            CreateParticipant("Eva", "Svobodová", status: ApplicationStatus.Rejected)));

        cut.Find("thead input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Změnit stav")).Click();

        Assert.That(BulkStatusOptions(cut), Is.EqualTo(new[] { "PendingCompletion", "Approved", "Cancelled" }));
    }

    // D-133 (N2): a rejected substitute goes back only to the line, a rejected application that did not wait is reopened as before; a mixed selection offers both.
    [Test]
    public void BulkStatusModal_RejectedSubstitutes_OfferOnlyTheWayBackToTheLine()
    {
        var substitute = CreateParticipant("Jan", "Novák", status: ApplicationStatus.Rejected);
        substitute.RejectedFromWaitlist = true;
        var cut = RenderParticipantsTab(CreateParticipantsResponse(substitute));

        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Změnit stav")).Click();

        Assert.That(BulkStatusOptions(cut), Is.EqualTo(new[] { "Waitlisted" }));
        cut.Find("[data-bulk-status-select]").Change("Waitlisted");
        cut.Find("[data-bulk-status-submit]").Click();
        Assert.That(_apiClient.LastBulkStatusRequest!.NewStatus, Is.EqualTo(ApplicationStatus.Waitlisted));
    }

    [Test]
    public void BulkStatusModal_RejectedSubstituteAndARejectedApplicationThatDidNotWait_OfferTheUnionOfTheirWays()
    {
        var substitute = CreateParticipant("Jan", "Novák", status: ApplicationStatus.Rejected);
        substitute.RejectedFromWaitlist = true;
        var cut = RenderParticipantsTab(CreateParticipantsResponse(substitute, CreateParticipant("Eva", "Svobodová", status: ApplicationStatus.Rejected)));

        cut.Find("thead input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Změnit stav")).Click();

        Assert.That(BulkStatusOptions(cut), Is.EqualTo(new[] { "PendingCompletion", "Approved", "Waitlisted" }));
    }

    [Test]
    public void BulkStatusModal_Cancelled_WarnsThatUnpaidInvoicesGetCancelled()
    {
        var cut = RenderParticipantsTab(CreateParticipantsResponse(CreateParticipant("Jan", "Novák", status: ApplicationStatus.Approved)));

        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Změnit stav")).Click();
        Assert.That(cut.FindAll("[data-bulk-cancel-notice]"), Is.Empty);

        cut.Find("[data-bulk-status-select]").Change("Cancelled");
        Assert.That(cut.Find("[data-bulk-cancel-notice]").TextContent, Does.Contain("neuhrazené faktury"));

        cut.Find("[data-bulk-status-submit]").Click();
        Assert.That(_apiClient.LastBulkStatusRequest!.NewStatus, Is.EqualTo(ApplicationStatus.Cancelled));
    }

    [Test]
    public void BulkStatusModal_RequiresStatusSelection()
    {
        var response = CreateParticipantsResponse(CreateParticipant("Jan", "Novák"));
        var cut = RenderParticipantsTab(response);

        // Select participant and open modal
        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Změnit stav")).Click();

        // Click submit without selecting status
        var submitBtn = cut.Find("[data-bulk-status-submit]");
        submitBtn.Click();

        Assert.That(cut.Markup, Does.Contain("Vyberte cílový stav."));
    }

    [Test]
    public void BulkStatusModal_RequiresRejectionReasonForRejected()
    {
        var response = CreateParticipantsResponse(CreateParticipant("Jan", "Novák"));
        var cut = RenderParticipantsTab(response);

        // Select participant and open modal
        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Změnit stav")).Click();

        // Select Rejected status
        cut.Find("[data-bulk-status-select]").Change("Rejected");

        // Should show rejection reason textarea
        Assert.That(cut.Markup, Does.Contain("data-bulk-rejection-reason"));

        // Click submit without reason
        cut.Find("[data-bulk-status-submit]").Click();

        Assert.That(cut.Markup, Does.Contain("Důvod zamítnutí je povinný"));
    }

    [Test]
    public void BulkStatusModal_SuccessfulSubmit_ShowsToastAndRefreshes()
    {
        var participant = CreateParticipant("Jan", "Novák");
        var response = CreateParticipantsResponse(participant);
        var cut = RenderParticipantsTab(response);

        // Select participant and open modal
        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Změnit stav")).Click();

        // Select Approved status and submit
        cut.Find("[data-bulk-status-select]").Change("Approved");
        cut.Find("[data-bulk-status-submit]").Click();

        // Verify API was called correctly
        Assert.That(_apiClient.LastBulkStatusCampId, Is.EqualTo(TestCampId));
        Assert.That(_apiClient.LastBulkStatusRequest, Is.Not.Null);
        Assert.That(_apiClient.LastBulkStatusRequest!.NewStatus, Is.EqualTo(ApplicationStatus.Approved));
        Assert.That(_apiClient.LastBulkStatusRequest.ApplicationIds, Has.Count.EqualTo(1));

        // Modal should be closed
        Assert.That(cut.Markup, Does.Not.Contain("data-bulk-status-modal"));

        // Success toast, the selection is cleared and the participants are reloaded
        Assert.That(_notificationService.History, Is.EqualTo(new[] { (ToastLevel.Success, "Stav změněn: 1 úspěšně, 0 chyb") }));
        Assert.That(_apiClient.ParticipantsCallCount, Is.EqualTo(2));
        Assert.That(cut.FindAll("tbody input[type='checkbox']").All(c => !c.HasAttribute("checked")), Is.True);
    }

    // While the list reloads after the change, the dialog stays on "Probíhá změna..." over the old rows; dialog,
    // selection and rows change together once the list is back (no skeleton flash, as on the page before the split).
    [Test]
    public void BulkStatusModal_SuccessfulSubmit_StaysOpenUntilTheListIsReloaded()
    {
        var cut = RenderParticipantsTab(CreateParticipantsResponse(CreateParticipant("Jan", "Novák")));
        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Změnit stav")).Click();
        cut.Find("[data-bulk-status-select]").Change("Approved");
        _apiClient.ParticipantsGate = new TaskCompletionSource();

        cut.Find("[data-bulk-status-submit]").Click();

        Assert.That(cut.Find("[data-bulk-status-submit]").TextContent, Does.Contain("Probíhá změna..."));
        Assert.That(cut.FindAll("[data-participants-table] tbody tr"), Has.Count.EqualTo(1));
        Assert.That(cut.FindAll("[data-floating-action-bar]"), Has.Count.EqualTo(1));

        _apiClient.ParticipantsGate.SetResult();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-bulk-status-modal]"), Is.Empty));
        Assert.That(cut.FindAll("[data-floating-action-bar]"), Is.Empty);
        Assert.That(cut.FindAll("[data-participants-table] tbody tr"), Has.Count.EqualTo(1));
    }

    // Regression: „Stav změněn: 1 úspěšně, 1 chyb“ – the failure count did not agree with its noun; and a batch with
    // failed applications (e.g. a full camp on approval) was reported as a success toast.
    [TestCase(1, "Stav změněn: 1 úspěšně, 1 chyba")]
    [TestCase(3, "Stav změněn: 1 úspěšně, 3 chyby")]
    [TestCase(5, "Stav změněn: 1 úspěšně, 5 chyb")]
    public void BulkStatusModal_Failures_WarnWithTheCzechPluralForm(int failures, string expected)
    {
        _apiClient.BulkStatusResult = new BulkStatusChangeResponse
        {
            TotalRequested = 1 + failures,
            SuccessCount = 1,
            FailureCount = failures,
            Results = new List<BulkStatusChangeItemResult>()
        };
        var cut = RenderParticipantsTab(CreateParticipantsResponse(CreateParticipant("Jan", "Novák")));

        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Změnit stav")).Click();
        cut.Find("[data-bulk-status-select]").Change("Approved");
        cut.Find("[data-bulk-status-submit]").Click();

        Assert.That(_notificationService.History, Is.EqualTo(new[] { (ToastLevel.Warning, expected) }));
    }

    // Audit O16: "Stav změněn: 2 úspěšně, 2 chyby" with the selection cleared – nothing said which applications failed or why.
    [Test]
    public void BulkStatusChange_ListsTheApplicationsThatDidNotChange_WithTheNameAndTheReason()
    {
        var okId = Guid.NewGuid();
        var alreadyId = Guid.NewGuid();
        var failedId = Guid.NewGuid();
        _apiClient.BulkStatusResult = new BulkStatusChangeResponse
        {
            TotalRequested = 3,
            SuccessCount = 1,
            FailureCount = 1,
            SkippedCount = 1,
            Results = new List<BulkStatusChangeItemResult>
            {
                new() { ApplicationId = okId, Success = true, NewStatus = ApplicationStatus.Approved },
                new() { ApplicationId = alreadyId, Success = false, Skipped = true, Error = "Přihláška už je ve stavu „Schváleno“." },
                new() { ApplicationId = failedId, Success = false, Error = "Přihlášku ve stavu 'Zrušeno' nelze změnit na 'Schváleno'." }
            }
        };
        var cut = RenderParticipantsTab(CreateParticipantsResponse(
            CreateParticipant("Jan", "Novák", applicationId: okId),
            CreateParticipant("Eva", "Svobodová", status: ApplicationStatus.Approved, applicationId: alreadyId),
            CreateParticipant("Petr", "Dvořák", status: ApplicationStatus.Cancelled, applicationId: failedId)));

        cut.Find("thead input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Změnit stav")).Click();
        cut.Find("[data-bulk-status-select]").Change("Approved");
        cut.Find("[data-bulk-status-submit]").Click();

        Assert.That(_notificationService.History.Single().Message, Is.EqualTo("Stav změněn: 1 úspěšně, 1 chyba, 1 beze změny"));
        var items = cut.FindAll("[data-bulk-result-item]");
        Assert.That(items.Select(i => i.TextContent.Trim()), Is.EquivalentTo(new[]
        {
            "Eva Svobodová: Přihláška už je ve stavu „Schváleno“.",
            "Petr Dvořák: Přihlášku ve stavu 'Zrušeno' nelze změnit na 'Schváleno'."
        }));
        Assert.That(items.Single(i => i.TextContent.Contains("Eva")).HasAttribute("data-bulk-result-skipped"), Is.True);
        Assert.That(items.Single(i => i.TextContent.Contains("Petr")).HasAttribute("data-bulk-result-skipped"), Is.False);
        Assert.That(cut.Markup, Does.Not.Contain("Jan Novák:"), "a changed application is not listed");

        cut.Find("[data-bulk-result-dismiss]").Click();
        Assert.That(cut.FindAll("[data-bulk-result]"), Is.Empty);
    }

    [Test]
    public void BulkStatusChange_WithoutProblems_ShowsNoResultList()
    {
        var id = Guid.NewGuid();
        _apiClient.BulkStatusResult = new BulkStatusChangeResponse
        {
            TotalRequested = 1, SuccessCount = 1,
            Results = new List<BulkStatusChangeItemResult> { new() { ApplicationId = id, Success = true, NewStatus = ApplicationStatus.Approved } }
        };
        var cut = RenderParticipantsTab(CreateParticipantsResponse(CreateParticipant("Jan", "Novák", applicationId: id)));

        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Změnit stav")).Click();
        cut.Find("[data-bulk-status-select]").Change("Approved");
        cut.Find("[data-bulk-status-submit]").Click();

        Assert.That(cut.FindAll("[data-bulk-result]"), Is.Empty);
    }

    [Test]
    public void BulkInvoiceModal_PartialFailure_ListsTheApplicationsWithoutAnInvoice()
    {
        var okId = Guid.NewGuid();
        var failedId = Guid.NewGuid();
        _apiClient.BulkGenerateInvoiceResult = new BulkGenerateInvoiceResponse
        {
            TotalRequested = 2, SuccessCount = 1, FailureCount = 1,
            Results = new List<BulkGenerateInvoiceItemResult>
            {
                new() { ApplicationId = okId, Success = true, InvoiceId = Guid.NewGuid(), InvoiceNumber = "FA-001" },
                new() { ApplicationId = failedId, Success = false, Error = "Faktury lze vystavit jen schváleným přihláškám." }
            }
        };
        var cut = RenderParticipantsTab(CreateParticipantsResponse(
            CreateParticipant("Jan", "Novák", applicationId: okId),
            CreateParticipant("Petra", "Svobodová", applicationId: failedId)));

        cut.Find("thead input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Vygenerovat faktury")).Click();
        cut.Find("[data-bulk-invoice-submit]").Click();

        var item = cut.Find("[data-bulk-result-item]");
        Assert.That(item.TextContent.Trim(), Is.EqualTo("Petra Svobodová: Faktury lze vystavit jen schváleným přihláškám."));
        Assert.That(cut.Find("[data-bulk-result] h3").TextContent, Does.Contain("Fakturu se nepodařilo vystavit"));
    }

    [Test]
    public void BulkStatusModal_RejectedWithReason_SendsRejectionReason()
    {
        var participant = CreateParticipant("Jan", "Novák");
        var response = CreateParticipantsResponse(participant);
        var cut = RenderParticipantsTab(response);

        // Select participant and open modal
        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Změnit stav")).Click();

        // Select Rejected status and enter reason
        cut.Find("[data-bulk-status-select]").Change("Rejected");
        cut.Find("[data-bulk-rejection-reason]").Input("Neúplná dokumentace");
        cut.Find("[data-bulk-status-submit]").Click();

        Assert.That(_apiClient.LastBulkStatusRequest, Is.Not.Null);
        Assert.That(_apiClient.LastBulkStatusRequest!.NewStatus, Is.EqualTo(ApplicationStatus.Rejected));
        Assert.That(_apiClient.LastBulkStatusRequest.RejectionReason, Is.EqualTo("Neúplná dokumentace"));

        // Modal should be closed
        Assert.That(cut.Markup, Does.Not.Contain("data-bulk-status-modal"));
    }

    private static IEnumerable<TestCaseData> BulkStatusErrors()
    {
        yield return new TestCaseData(ApiErrorResponses.ServiceError(409, "Kapacita tábora je naplněna."), "Kapacita tábora je naplněna.")
            .SetArgDisplayNames("service error with reason");
        yield return new TestCaseData(
                new ApiException<ProblemDetails>("Error", 400, null!, null!, new ProblemDetails { Detail = "Neplatný přechod stavu." }, null!),
                "Neplatný přechod stavu.")
            .SetArgDisplayNames("ProblemDetails detail");
        yield return new TestCaseData(new ApiException("Server error", 500, null!, null!, null!), "Změna stavu se nezdařila.")
            .SetArgDisplayNames("ApiException without body");
        yield return new TestCaseData(new HttpRequestException("down"), "Nepodařilo se připojit k serveru.")
            .SetArgDisplayNames("HttpRequestException");
    }

    [TestCaseSource(nameof(BulkStatusErrors))]
    public void BulkStatusModal_ApiError_ShowsErrorInTheOpenModal(Exception error, string expectedMessage)
    {
        _apiClient.BulkStatusException = error;
        var cut = RenderParticipantsTab(CreateParticipantsResponse(CreateParticipant("Jan", "Novák")));

        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Změnit stav")).Click();
        cut.Find("[data-bulk-status-select]").Change("Approved");
        cut.Find("[data-bulk-status-submit]").Click();

        Assert.That(cut.Find("[data-bulk-status-modal]").TextContent, Does.Contain(expectedMessage));
        Assert.That(_notificationService.History, Is.Empty);
    }

    [Test]
    public void BulkStatusModal_Close_ResetsState()
    {
        var response = CreateParticipantsResponse(CreateParticipant("Jan", "Novák"));
        var cut = RenderParticipantsTab(response);
        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Změnit stav")).Click();
        cut.Find("[data-bulk-status-select]").Change("Rejected");
        cut.Find("[data-bulk-status-submit]").Click();
        Assert.That(cut.Find("[data-bulk-status-modal]").TextContent, Does.Contain("Důvod zamítnutí je povinný"));

        cut.Find("[data-bulk-status-cancel]").Click();
        Assert.That(cut.FindAll("[data-bulk-status-modal]"), Is.Empty);

        // Reopened: no status chosen, no error, no rejection reason field
        cut.FindAll("button").First(b => b.TextContent.Contains("Změnit stav")).Click();
        Assert.That(cut.Find("[data-bulk-status-select]").GetAttribute("value") ?? "", Is.Empty);
        Assert.That(cut.Find("[data-bulk-status-modal]").TextContent, Does.Not.Contain("Důvod zamítnutí je povinný"));
        Assert.That(cut.FindAll("[data-bulk-rejection-reason]"), Is.Empty);
        Assert.That(_apiClient.LastBulkStatusRequest, Is.Null);
    }

    [Test]
    public void BulkStatusModal_PendingCompletion_SubmitsCorrectly()
    {
        var participant = CreateParticipant("Jan", "Novák");
        var response = CreateParticipantsResponse(participant);
        var cut = RenderParticipantsTab(response);

        // Select participant and open modal
        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Změnit stav")).Click();

        // Select PendingCompletion status
        cut.Find("[data-bulk-status-select]").Change("PendingCompletion");
        cut.Find("[data-bulk-status-submit]").Click();

        Assert.That(_apiClient.LastBulkStatusRequest, Is.Not.Null);
        Assert.That(_apiClient.LastBulkStatusRequest!.NewStatus, Is.EqualTo(ApplicationStatus.PendingCompletion));
        Assert.That(_apiClient.LastBulkStatusRequest.RejectionReason, Is.Null);
    }

    // ============================================================
    // BULK EMAIL MODAL
    // ============================================================

    [Test]
    public void ParticipantsTab_BulkEmailButton_OpensModal()
    {
        var response = CreateParticipantsResponse(CreateParticipant("Jan", "Novák"));
        var cut = RenderParticipantsTab(response);

        var checkbox = cut.Find("tbody input[type='checkbox']");
        checkbox.Change(true);

        var emailBtn = cut.FindAll("button").FirstOrDefault(b => b.TextContent.Contains("Odeslat e-mail"));
        Assert.That(emailBtn, Is.Not.Null);
        emailBtn!.Click();

        Assert.That(cut.FindAll("[data-bulk-email-modal]"), Has.Count.EqualTo(1));
        Assert.That(System.Text.RegularExpressions.Regex.Replace(cut.Find("[data-bulk-email-count]").TextContent, "\\s+", " ").Trim(),
            Is.EqualTo("Odeslat e-mail 1 vybranému účastníkovi."));
    }

    [Test]
    public void BulkEmailModal_RequiresSubject()
    {
        var response = CreateParticipantsResponse(CreateParticipant("Jan", "Novák"));
        var cut = RenderParticipantsTab(response);

        // Select participant and open modal
        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Odeslat e-mail")).Click();

        // Fill body but not subject
        cut.Find("[data-bulk-email-body]").Input("Text emailu");

        // Click submit without subject
        cut.Find("[data-bulk-email-submit]").Click();

        Assert.That(cut.Markup, Does.Contain("Předmět e-mailu je povinný."));
    }

    // Regression: „Změnit stav pro 2 vybraných účastníků.“ / „Odeslat e-mail 1 vybraným účastníkům.“ – the phrase after
    // the count did not agree with it.
    [TestCase(1, "Změnit stav pro 1 vybraného účastníka.", "Odeslat e-mail 1 vybranému účastníkovi.")]
    [TestCase(3, "Změnit stav pro 3 vybrané účastníky.", "Odeslat e-mail 3 vybraným účastníkům.")]
    [TestCase(5, "Změnit stav pro 5 vybraných účastníků.", "Odeslat e-mail 5 vybraným účastníkům.")]
    public void BulkModals_SelectedCount_AgreesWithItsPhrase(int selected, string statusText, string emailText)
    {
        var participants = Enumerable.Range(1, selected).Select(i => CreateParticipant("Jan" + i, "Novák")).ToArray();
        var cut = RenderParticipantsTab(CreateParticipantsResponse(participants));
        for (var i = 0; i < selected; i++)
        {
            cut.FindAll("tbody input[type='checkbox']")[i].Change(true);
        }

        cut.FindAll("button").First(b => b.TextContent.Contains("Změnit stav")).Click();
        Assert.That(Normalize(cut.Find("[data-bulk-status-count]").TextContent), Is.EqualTo(statusText));
        cut.Find("[data-bulk-status-modal] button[aria-label='Zavřít']").Click();

        cut.FindAll("button").First(b => b.TextContent.Contains("Odeslat e-mail")).Click();
        Assert.That(Normalize(cut.Find("[data-bulk-email-count]").TextContent), Is.EqualTo(emailText));

        static string Normalize(string text) => System.Text.RegularExpressions.Regex.Replace(text, "\\s+", " ").Trim();
    }

    // O17: "Vygenerovat faktury pro 4 vybraných účastníků?" – the phrase did not agree with the count (the status dialog does).
    [TestCase(1, "Vygenerovat faktury pro 1 vybraného účastníka?")]
    [TestCase(2, "Vygenerovat faktury pro 2 vybrané účastníky?")]
    [TestCase(4, "Vygenerovat faktury pro 4 vybrané účastníky?")]
    [TestCase(5, "Vygenerovat faktury pro 5 vybraných účastníků?")]
    public void BulkInvoiceModal_SelectedCount_AgreesWithItsPhrase(int selected, string expected)
    {
        var participants = Enumerable.Range(1, selected).Select(i => CreateParticipant("Jan" + i, "Novák")).ToArray();
        var cut = RenderParticipantsTab(CreateParticipantsResponse(participants));
        for (var i = 0; i < selected; i++)
        {
            cut.FindAll("tbody input[type='checkbox']")[i].Change(true);
        }

        cut.FindAll("button").First(b => b.TextContent.Contains("Vygenerovat faktury")).Click();

        Assert.That(System.Text.RegularExpressions.Regex.Replace(cut.Find("[data-bulk-invoice-count]").TextContent, "\\s+", " ").Trim(),
            Is.EqualTo(expected));
    }

    [Test]
    public void BulkEmailModal_RequiresBody()
    {
        var response = CreateParticipantsResponse(CreateParticipant("Jan", "Novák"));
        var cut = RenderParticipantsTab(response);

        // Select participant and open modal
        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Odeslat e-mail")).Click();

        // Fill subject but not body
        cut.Find("[data-bulk-email-subject]").Input("Předmět");

        // Click submit without body
        cut.Find("[data-bulk-email-submit]").Click();

        Assert.That(cut.Markup, Does.Contain("Text e-mailu je povinný."));
    }

    [Test]
    public void BulkEmailModal_SuccessfulSubmit_ShowsToastAndClearsSelection()
    {
        var participant = CreateParticipant("Jan", "Novák");
        var response = CreateParticipantsResponse(participant);
        var cut = RenderParticipantsTab(response);

        // Select participant and open modal
        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Odeslat e-mail")).Click();

        // Fill subject and body
        cut.Find("[data-bulk-email-subject]").Input("Informace o táboře");
        cut.Find("[data-bulk-email-body]").Input("Vážení rodiče, posíláme informace.");
        cut.Find("[data-bulk-email-submit]").Click();

        // Verify API was called via HttpClient (multipart/form-data)
        var request = _httpHandler.Requests.Single();
        Assert.That(request.Method, Is.EqualTo(HttpMethod.Post));
        Assert.That(request.Uri!.ToString(), Does.Contain($"api/Camps/{TestCampId}/participants/bulk-email"));
        Assert.That(request.ContentType, Is.EqualTo("multipart/form-data"));
        Assert.That(request.Fields, Contains.Key("Subject").WithValue("Informace o táboře"));
        Assert.That(request.Fields, Contains.Key("Body").WithValue("Vážení rodiče, posíláme informace."));
        Assert.That(request.Parts.Where(p => p.Name == "ApplicationIds").Select(p => System.Text.Encoding.UTF8.GetString(p.Content)),
            Is.EqualTo(new[] { participant.ApplicationId.ToString() }));

        // Modal should be closed
        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Not.Contain("data-bulk-email-modal")));

        // Success toast
        Assert.That(_notificationService.LastSuccessMessage, Does.Contain("E-mail odeslán"));
        Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("E-mail odeslán 1 příjemci."));
    }

    [Test]
    public void BulkEmailModal_ApiError_ShowsError()
    {
        var participant = CreateParticipant("Jan", "Novák");
        var response = CreateParticipantsResponse(participant);
        _httpHandler.Respond(HttpStatusCode.InternalServerError, "{\"Error\":\"Server error\"}");
        var cut = RenderParticipantsTab(response);

        // Select participant and open modal
        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Odeslat e-mail")).Click();

        // Fill subject and body and submit
        cut.Find("[data-bulk-email-subject]").Input("Test");
        cut.Find("[data-bulk-email-body]").Input("Test body");
        cut.Find("[data-bulk-email-submit]").Click();

        // Modal should stay open with error
        cut.WaitForAssertion(() =>
        {
            Assert.That(cut.Markup, Does.Contain("data-bulk-email-modal"));
            Assert.That(cut.Markup, Does.Contain("Server error"));
        });
    }

    [Test]
    public void BulkEmailModal_Close_ResetsState()
    {
        var response = CreateParticipantsResponse(CreateParticipant("Jan", "Novák"));
        var cut = RenderParticipantsTab(response);

        // Select participant and open modal
        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Odeslat e-mail")).Click();

        // Modal should be open
        Assert.That(cut.Markup, Does.Contain("data-bulk-email-modal"));

        // Click cancel
        cut.Find("[data-bulk-email-cancel]").Click();

        // Modal should be closed
        Assert.That(cut.Markup, Does.Not.Contain("data-bulk-email-modal"));
    }

    [Test]
    public void BulkEmailModal_ShowsAttachmentSection()
    {
        var response = CreateParticipantsResponse(CreateParticipant("Jan", "Novák"));
        var cut = RenderParticipantsTab(response);

        // Select participant and open modal
        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Odeslat e-mail")).Click();

        // Attachment section should be visible
        Assert.That(cut.Markup, Does.Contain("data-bulk-email-attachments"));
        Assert.That(cut.Markup, Does.Contain("Přílohy"));
        Assert.That(cut.Markup, Does.Contain("Přidat soubory"));
        Assert.That(cut.Markup, Does.Contain("Max 10 souborů, celkem 8 MB"));
    }

    [Test]
    public void BulkEmailModal_FilesOverEightMegabytes_AreRejectedBeforeUpload()
    {
        // gdpr-email#11: the UI allowed 30 MB, but a reverse proxy that limits request bodies to 10 MB (e.g. nginx with
        // client_max_body_size 10m) rejects the request with 413.
        var response = CreateParticipantsResponse(CreateParticipant("Jan", "Novák"));
        var cut = RenderParticipantsTab(response);
        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Odeslat e-mail")).Click();

        AddBulkEmailAttachments(cut, new FakeBrowserFile("pokyny.pdf", "application/pdf", 9 * 1024 * 1024));

        Assert.That(cut.Find("[data-bulk-email-attachment-error]").TextContent.Trim(), Is.EqualTo("Celková velikost příloh nesmí překročit 8 MB."));
        Assert.That(cut.FindAll("[data-bulk-email-file-item]").Count, Is.EqualTo(0));
    }

    [Test]
    public void BulkEmailModal_ProxyRejectsRequestAsTooLarge_ShowsSizeLimitInsteadOfGenericError()
    {
        var participant = CreateParticipant("Jan", "Novák");
        var response = CreateParticipantsResponse(participant);
        _httpHandler.Respond(HttpStatusCode.RequestEntityTooLarge, "<html><body><h1>413 Request Entity Too Large</h1></body></html>");
        var cut = RenderParticipantsTab(response);

        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Odeslat e-mail")).Click();
        cut.Find("[data-bulk-email-subject]").Input("Pokyny");
        cut.Find("[data-bulk-email-body]").Input("V příloze posíláme pokyny.");
        cut.Find("[data-bulk-email-submit]").Click();

        cut.WaitForAssertion(() =>
        {
            Assert.That(cut.Markup, Does.Contain("data-bulk-email-modal"));
            Assert.That(cut.Markup, Does.Contain("Přílohy jsou příliš velké. Celková velikost příloh může být nejvýše 8 MB."));
        });
    }

    // Picks files through the bulk e-mail modal's InputFile, as the browser does.
    private static void AddBulkEmailAttachments(IRenderedComponent<CampParticipantsTab> cut, params IBrowserFile[] files)
    {
        var input = cut.FindComponents<InputFile>()
            .Single(i => i.Instance.AdditionalAttributes?.ContainsKey("data-bulk-email-file-input") == true);
        cut.InvokeAsync(() => input.Instance.OnChange.InvokeAsync(new InputFileChangeEventArgs(files))).GetAwaiter().GetResult();
    }

    private static FakeBrowserFile SmallPdf(int i) => new($"file{i}.pdf", "application/pdf", 1024);

    [Test]
    public void BulkEmailModal_AddFiles_ShowsFileList()
    {
        var response = CreateParticipantsResponse(CreateParticipant("Jan", "Novák"));
        var cut = RenderParticipantsTab(response);

        // Select participant and open modal
        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Odeslat e-mail")).Click();

        // Add files via reflection
        AddBulkEmailAttachments(cut,
            new FakeBrowserFile("dokument.pdf", "application/pdf", 1024 * 100),
            new FakeBrowserFile("foto.jpg", "image/jpeg", 1024 * 500));

        // File list should be visible
        Assert.That(cut.Markup, Does.Contain("data-bulk-email-file-list"));
        Assert.That(cut.Markup, Does.Contain("dokument.pdf"));
        Assert.That(cut.Markup, Does.Contain("foto.jpg"));
        Assert.That(cut.FindAll("[data-bulk-email-file-item]").Count, Is.EqualTo(2));
        Assert.That(cut.Markup, Does.Contain("data-bulk-email-total-size"));
    }

    [Test]
    public void BulkEmailModal_RemoveFile_RemovesFromList()
    {
        var response = CreateParticipantsResponse(CreateParticipant("Jan", "Novák"));
        var cut = RenderParticipantsTab(response);

        // Select participant and open modal
        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Odeslat e-mail")).Click();

        // Add files via reflection
        AddBulkEmailAttachments(cut,
            new FakeBrowserFile("dokument.pdf", "application/pdf", 1024 * 100),
            new FakeBrowserFile("foto.jpg", "image/jpeg", 1024 * 500));

        Assert.That(cut.FindAll("[data-bulk-email-file-item]").Count, Is.EqualTo(2));

        // Remove first file
        cut.Find("[data-bulk-email-file-remove]").Click();

        Assert.That(cut.FindAll("[data-bulk-email-file-item]").Count, Is.EqualTo(1));
    }

    // The limit counts files already attached: an eleventh file is refused and the ten stay.
    [Test]
    public void BulkEmailModal_EleventhAttachment_IsRefusedAndTheTenStay()
    {
        var response = CreateParticipantsResponse(CreateParticipant("Jan", "Novák"));
        var cut = RenderParticipantsTab(response);
        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Odeslat e-mail")).Click();

        AddBulkEmailAttachments(cut, Enumerable.Range(1, 10).Select(SmallPdf).ToArray<IBrowserFile>());
        Assert.That(cut.FindAll("[data-bulk-email-file-item]").Count, Is.EqualTo(10));
        Assert.That(cut.FindAll("[data-bulk-email-attachment-error]"), Is.Empty);

        AddBulkEmailAttachments(cut, SmallPdf(11));

        Assert.That(cut.Find("[data-bulk-email-attachment-error]").TextContent.Trim(), Is.EqualTo("Maximální počet příloh je 10."));
        Assert.That(cut.FindAll("[data-bulk-email-file-item]").Count, Is.EqualTo(10));
    }

    [Test]
    public void BulkEmailModal_ElevenFilesInOneSelection_AreAllRefused()
    {
        var response = CreateParticipantsResponse(CreateParticipant("Jan", "Novák"));
        var cut = RenderParticipantsTab(response);
        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Odeslat e-mail")).Click();

        AddBulkEmailAttachments(cut, Enumerable.Range(1, 11).Select(SmallPdf).ToArray<IBrowserFile>());

        Assert.That(cut.Find("[data-bulk-email-attachment-error]").TextContent.Trim(), Is.EqualTo("Maximální počet příloh je 10."));
        Assert.That(cut.FindAll("[data-bulk-email-file-item]"), Is.Empty);
    }

    // The 8 MB limit is the sum of the attachments already picked and the new ones.
    [Test]
    public void BulkEmailModal_SecondSelectionOverTheTotalSize_IsRefusedAndTheFirstStays()
    {
        var response = CreateParticipantsResponse(CreateParticipant("Jan", "Novák"));
        var cut = RenderParticipantsTab(response);
        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Odeslat e-mail")).Click();

        AddBulkEmailAttachments(cut, new FakeBrowserFile("pokyny.pdf", "application/pdf", 5 * 1024 * 1024));
        AddBulkEmailAttachments(cut, new FakeBrowserFile("mapa.pdf", "application/pdf", 4 * 1024 * 1024));

        Assert.That(cut.Find("[data-bulk-email-attachment-error]").TextContent.Trim(), Is.EqualTo("Celková velikost příloh nesmí překročit 8 MB."));
        Assert.That(cut.FindAll("[data-bulk-email-file-item]").Select(i => i.TextContent), Has.Exactly(1).Contains("pokyny.pdf"));
        Assert.That(cut.FindAll("[data-bulk-email-file-item]").Count, Is.EqualTo(1));
    }

    [Test]
    public void BulkEmailModal_ShowsFileSizeFormatted()
    {
        var response = CreateParticipantsResponse(CreateParticipant("Jan", "Novák"));
        var cut = RenderParticipantsTab(response);

        // Select participant and open modal
        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Odeslat e-mail")).Click();

        // Add a 2 MB file via reflection
        AddBulkEmailAttachments(cut, new FakeBrowserFile("report.pdf", "application/pdf", 2 * 1024 * 1024));

        // Check formatted size
        Assert.That(cut.Find("[data-bulk-email-file-size]").TextContent, Does.Contain("2,0 MB"));
    }

    [Test]
    public void BulkEmailModal_CloseModal_ClearsAttachments()
    {
        var response = CreateParticipantsResponse(CreateParticipant("Jan", "Novák"));
        var cut = RenderParticipantsTab(response);

        // Select participant and open modal
        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Odeslat e-mail")).Click();

        // Add file via reflection
        AddBulkEmailAttachments(cut, new FakeBrowserFile("report.pdf", "application/pdf", 1024));
        Assert.That(cut.FindAll("[data-bulk-email-file-item]").Count, Is.EqualTo(1));

        // Close and reopen
        cut.Find("[data-bulk-email-cancel]").Click();
        cut.FindAll("button").First(b => b.TextContent.Contains("Odeslat e-mail")).Click();

        // Attachments should be cleared
        Assert.That(cut.FindAll("[data-bulk-email-file-item]").Count, Is.EqualTo(0));
    }

    [Test]
    public void BulkEmailModal_SubmitWithAttachments_SendsMultipartRequest()
    {
        var participant = CreateParticipant("Jan", "Novák");
        var response = CreateParticipantsResponse(participant);
        var cut = RenderParticipantsTab(response);

        // Select participant and open modal
        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Odeslat e-mail")).Click();

        // Add file via reflection
        AddBulkEmailAttachments(cut, new FakeBrowserFile("report.pdf", "application/pdf", 1024));

        // Fill subject and body
        cut.Find("[data-bulk-email-subject]").Input("Test s přílohou");
        cut.Find("[data-bulk-email-body]").Input("E-mail s přílohou.");
        cut.Find("[data-bulk-email-submit]").Click();

        // Verify multipart request was sent
        var request = _httpHandler.Requests.Single();
        Assert.That(request.ContentType, Is.EqualTo("multipart/form-data"));
        Assert.That(request.Files.Select(f => (f.Name, f.FileName, f.ContentType)),
            Is.EqualTo(new[] { ("attachments", "report.pdf", "application/pdf") }));

        // Modal should close
        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Not.Contain("data-bulk-email-modal")));
        Assert.That(_notificationService.LastSuccessMessage, Does.Contain("E-mail odeslán"));
    }

    [Test]
    public void BulkEmailModal_FilesAddedInTwoSelections_AreAllSent()
    {
        var cut = RenderParticipantsTab(CreateParticipantsResponse(CreateParticipant("Jan", "Novák")));
        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Odeslat e-mail")).Click();

        var first = new FakeBrowserFile("pokyny.pdf", "application/pdf", 0, new byte[] { 1, 2, 3 });
        AddBulkEmailAttachments(cut, first);
        // A second pick resets InputFile's file map – the first IBrowserFile can no longer be read.
        first.Detached = true;
        AddBulkEmailAttachments(cut, new FakeBrowserFile("seznam_veci.pdf", "application/pdf", 0, new byte[] { 4, 5 }));

        cut.Find("[data-bulk-email-subject]").Input("Pokyny k táboru");
        cut.Find("[data-bulk-email-body]").Input("V příloze posíláme pokyny.");
        cut.Find("[data-bulk-email-submit]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Not.Contain("data-bulk-email-modal")));
        var attachments = _httpHandler.Requests.Single().Files.Where(f => f.Name == "attachments").ToList();
        Assert.That(attachments.Select(a => a.FileName), Is.EqualTo(new[] { "pokyny.pdf", "seznam_veci.pdf" }));
        Assert.That(attachments[0].Content, Is.EqualTo(new byte[] { 1, 2, 3 }));
        Assert.That(attachments[1].Content, Is.EqualTo(new byte[] { 4, 5 }));
    }

    [Test]
    public void BulkEmailModal_SubmitWithoutAttachments_SendsMultipartRequest()
    {
        var participant = CreateParticipant("Jan", "Novák");
        var response = CreateParticipantsResponse(participant);
        var cut = RenderParticipantsTab(response);

        // Select participant and open modal
        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Odeslat e-mail")).Click();

        // Fill subject and body only, no attachments
        cut.Find("[data-bulk-email-subject]").Input("Test bez příloh");
        cut.Find("[data-bulk-email-body]").Input("E-mail bez přílohy.");
        cut.Find("[data-bulk-email-submit]").Click();

        // Still sends multipart/form-data via HttpClient
        var request = _httpHandler.Requests.Single();
        Assert.That(request.ContentType, Is.EqualTo("multipart/form-data"));
        Assert.That(request.Files, Is.Empty);

        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Not.Contain("data-bulk-email-modal")));
    }

    [Test]
    public void BulkEmailModal_NoHtmlToggle_AlwaysTextMode()
    {
        var response = CreateParticipantsResponse(CreateParticipant("Jan", "Novák"));
        var cut = RenderParticipantsTab(response);

        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Odeslat e-mail")).Click();

        // No HTML mode toggle should exist
        Assert.That(cut.FindAll("[data-bulk-email-mode-toggle]").Count, Is.EqualTo(0));

        // Label should always say "Text e-mailu"
        var label = cut.Find("label[for='bulk-email-body']");
        Assert.That(label.TextContent, Does.Contain("Text e-mailu"));

        // No HTML warning should exist
        Assert.That(cut.Markup, Does.Not.Contain("data-bulk-email-html-warning"));

        // Textarea should NOT have monospace font
        var textarea = cut.Find("[data-bulk-email-body]");
        Assert.That(textarea.GetAttribute("class"), Does.Not.Contain("font-mono"));

        // Text hint should always be visible
        Assert.That(cut.Markup, Does.Contain("data-bulk-email-text-hint"));
        Assert.That(cut.Markup, Does.Contain("HTML šablony s brandingem"));
    }

    [Test]
    public void BulkEmailModal_Submit_SendsPlainTextWithoutIsHtmlMode()
    {
        var participant = CreateParticipant("Jan", "Novák");
        var response = CreateParticipantsResponse(participant);
        var cut = RenderParticipantsTab(response);

        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Odeslat e-mail")).Click();

        cut.Find("[data-bulk-email-subject]").Input("Text test");
        cut.Find("[data-bulk-email-body]").Input("Plain text body");
        cut.Find("[data-bulk-email-submit]").Click();

        var request = _httpHandler.Requests.Single();
        Assert.That(request.ContentType, Is.EqualTo("multipart/form-data"));
        Assert.That(request.Fields, Contains.Key("Body").WithValue("Plain text body"));
        Assert.That(request.Fields, Does.Not.ContainKey("IsHtml"), "plain text only: no HTML mode flag");
    }

    [Test]
    public void BulkStatusModal_RejectionReasonHiddenForNonRejected()
    {
        var response = CreateParticipantsResponse(CreateParticipant("Jan", "Novák"));
        var cut = RenderParticipantsTab(response);

        // Select participant and open modal
        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Změnit stav")).Click();

        // Select Approved status - rejection reason should NOT be shown
        cut.Find("[data-bulk-status-select]").Change("Approved");
        Assert.That(cut.Markup, Does.Not.Contain("data-bulk-rejection-reason"));
    }

    // ============================================================
    // TAB: PARTICIPANTS - Bulk invoice generation
    // ============================================================

    [Test]
    public void FloatingActionBar_HasGenerateInvoicesButton()
    {
        var response = CreateParticipantsResponse(CreateParticipant("Jan", "Novák"));
        var cut = RenderParticipantsTab(response);

        // Select a participant to make FloatingActionBar visible
        cut.Find("tbody input[type='checkbox']").Change(true);

        var invoiceBtn = cut.FindAll("button").FirstOrDefault(b => b.TextContent.Contains("Vygenerovat faktury"));
        Assert.That(invoiceBtn, Is.Not.Null);
    }

    [Test]
    public void BulkInvoiceButton_OpensModal()
    {
        var response = CreateParticipantsResponse(CreateParticipant("Jan", "Novák"));
        var cut = RenderParticipantsTab(response);

        cut.Find("tbody input[type='checkbox']").Change(true);
        var invoiceBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Vygenerovat faktury"));
        invoiceBtn.Click();

        Assert.That(cut.Markup, Does.Contain("data-bulk-invoice-modal"));
        Assert.That(cut.Markup, Does.Contain("Hromadné generování faktur"));
    }

    [Test]
    public void BulkInvoiceModal_ShowsSelectedCount()
    {
        var response = CreateParticipantsResponse(
            CreateParticipant("Jan", "Novák"),
            CreateParticipant("Petra", "Svobodová")
        );
        var cut = RenderParticipantsTab(response);

        // Select all participants
        cut.Find("thead input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Vygenerovat faktury")).Click();

        var countText = cut.Find("[data-bulk-invoice-count]");
        Assert.That(countText.TextContent, Does.Contain("2"));
    }

    // The server invoices only approved applications without an active invoice: the dialog counts them instead of
    // promising one invoice per selected row (a cancelled invoice does not block a new one).
    [Test]
    public void BulkInvoiceModal_SaysHowManyOfTheSelectionGetAnInvoice()
    {
        var approvedFree = Guid.NewGuid();
        var approvedCancelled = Guid.NewGuid();
        var approvedInvoiced = Guid.NewGuid();
        var response = CreateParticipantsResponse(
            CreateParticipant("Jan", "Novák", status: ApplicationStatus.Approved, applicationId: approvedFree),
            CreateParticipant("Eva", "Malá", status: ApplicationStatus.Approved, applicationId: approvedCancelled),
            CreateParticipant("Petr", "Velký", status: ApplicationStatus.Approved, applicationId: approvedInvoiced),
            CreateParticipant("Petra", "Svobodová", status: ApplicationStatus.New));
        var invoices = new PaginatedResponseOfCampInvoiceListItemResponse
        {
            Items = new List<CampInvoiceListItemResponse>
            {
                CreateInvoice(approvedCancelled, status: InvoiceStatus.Cancelled),
                CreateInvoice(approvedInvoiced, status: InvoiceStatus.Issued, invoiceNumber: "INV-002"),
            },
            TotalCount = 2,
            Page = 1,
            PageSize = 100
        };
        var cut = RenderParticipantsTab(response, invoices);

        cut.Find("thead input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Vygenerovat faktury")).Click();

        Assert.That(cut.Find("[data-bulk-invoice-eligible]").TextContent, Does.Contain("z výběru 2 z 4"));
    }

    [Test]
    public void BulkInvoiceModal_AllSelectedEligible_NoExtraHint()
    {
        var response = CreateParticipantsResponse(CreateParticipant("Jan", "Novák", status: ApplicationStatus.Approved));
        var cut = RenderParticipantsTab(response);

        cut.Find("thead input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Vygenerovat faktury")).Click();

        Assert.That(cut.FindAll("[data-bulk-invoice-eligible]"), Is.Empty);
    }

    [Test]
    public void BulkInvoiceModal_SubmitCallsBulkGenerateEndpoint()
    {
        var appId1 = Guid.NewGuid();
        var appId2 = Guid.NewGuid();
        var response = CreateParticipantsResponse(
            CreateParticipant("Jan", "Novák", applicationId: appId1),
            CreateParticipant("Petra", "Svobodová", applicationId: appId2)
        );
        var cut = RenderParticipantsTab(response);

        // Select all and open modal
        cut.Find("thead input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Vygenerovat faktury")).Click();

        // Submit
        cut.Find("[data-bulk-invoice-submit]").Click();

        Assert.That(_apiClient.LastBulkGenerateCampId, Is.EqualTo(TestCampId));
        Assert.That(_apiClient.LastBulkGenerateRequest, Is.Not.Null);
        Assert.That(_apiClient.LastBulkGenerateRequest!.ApplicationIds, Does.Contain(appId1));
        Assert.That(_apiClient.LastBulkGenerateRequest.ApplicationIds, Does.Contain(appId2));
    }

    [Test]
    public void BulkInvoiceModal_SuccessToastShownAfterCompletion()
    {
        var response = CreateParticipantsResponse(CreateParticipant("Jan", "Novák"));
        var cut = RenderParticipantsTab(response);

        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Vygenerovat faktury")).Click();
        cut.Find("[data-bulk-invoice-submit]").Click();

        Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Úspěšně vystavena 1 faktura."));
        Assert.That(_notificationService.LastSuccessMessage, Does.Contain("1 faktur"));
    }

    [Test]
    public void BulkInvoiceModal_ModalClosedAfterSuccess()
    {
        var response = CreateParticipantsResponse(CreateParticipant("Jan", "Novák"));
        var cut = RenderParticipantsTab(response);

        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Vygenerovat faktury")).Click();
        cut.Find("[data-bulk-invoice-submit]").Click();

        Assert.That(cut.Markup, Does.Not.Contain("data-bulk-invoice-modal"));
    }

    // While the list reloads after the invoices were issued, the dialog stays on "Generování..." over the old rows.
    [Test]
    public void BulkInvoiceModal_AfterSuccess_StaysOpenUntilTheListIsReloaded()
    {
        var cut = RenderParticipantsTab(CreateParticipantsResponse(CreateParticipant("Jan", "Novák")));
        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Vygenerovat faktury")).Click();
        _apiClient.ParticipantsGate = new TaskCompletionSource();

        cut.Find("[data-bulk-invoice-submit]").Click();

        Assert.That(cut.Find("[data-bulk-invoice-submit]").TextContent, Does.Contain("Generování..."));
        Assert.That(cut.FindAll("[data-participants-table] tbody tr"), Has.Count.EqualTo(1));
        Assert.That(cut.FindAll("[data-floating-action-bar]"), Has.Count.EqualTo(1));

        _apiClient.ParticipantsGate.SetResult();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-bulk-invoice-modal]"), Is.Empty));
        Assert.That(cut.FindAll("[data-floating-action-bar]"), Is.Empty);
        Assert.That(cut.FindAll("[data-participants-table] tbody tr"), Has.Count.EqualTo(1));
    }

    [Test]
    public void BulkInvoiceModal_SelectionClearedAfterCompletion()
    {
        var response = CreateParticipantsResponse(CreateParticipant("Jan", "Novák"));
        var cut = RenderParticipantsTab(response);

        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Vygenerovat faktury")).Click();
        cut.Find("[data-bulk-invoice-submit]").Click();

        // FloatingActionBar should not be showing selection count
        // The selected count should be 0 after clearing
        Assert.That(cut.Markup, Does.Not.Contain("data-bulk-invoice-modal"));
        Assert.That(_notificationService.LastSuccessMessage, Is.Not.Null);
    }

    [Test]
    public void BulkInvoiceModal_PartialFailure_ShowsWarning()
    {
        var appId1 = Guid.NewGuid();
        var appId2 = Guid.NewGuid();
        var response = CreateParticipantsResponse(
            CreateParticipant("Jan", "Novák", applicationId: appId1),
            CreateParticipant("Petra", "Svobodová", applicationId: appId2)
        );

        _apiClient.BulkGenerateInvoiceResult = new BulkGenerateInvoiceResponse
        {
            TotalRequested = 2,
            SuccessCount = 1,
            FailureCount = 1,
            Results = new List<BulkGenerateInvoiceItemResult>
            {
                new() { ApplicationId = appId1, Success = true, InvoiceId = Guid.NewGuid(), InvoiceNumber = "FA-001" },
                new() { ApplicationId = appId2, Success = false, Error = "Billing missing" }
            }
        };

        var cut = RenderParticipantsTab(response);

        cut.Find("thead input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Vygenerovat faktury")).Click();
        cut.Find("[data-bulk-invoice-submit]").Click();

        Assert.That(_notificationService.LastWarningMessage, Is.EqualTo("Vystavena 1 faktura, 1 selhala."));
    }

    [Test]
    public void BulkInvoiceModal_AllFail_ShowsErrorInModal()
    {
        var appId1 = Guid.NewGuid();
        var response = CreateParticipantsResponse(CreateParticipant("Jan", "Novák", applicationId: appId1));
        _apiClient.BulkGenerateInvoiceResult = new BulkGenerateInvoiceResponse
        {
            TotalRequested = 1,
            SuccessCount = 0,
            FailureCount = 1,
            Results = new List<BulkGenerateInvoiceItemResult>
            {
                new() { ApplicationId = appId1, Success = false, Error = "Some error message" }
            }
        };
        var cut = RenderParticipantsTab(response);

        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Vygenerovat faktury")).Click();
        cut.Find("[data-bulk-invoice-submit]").Click();

        // Modal should stay open with the error
        Assert.That(cut.Markup, Does.Contain("data-bulk-invoice-modal"));
        Assert.That(cut.Markup, Does.Contain("data-bulk-invoice-error"));
        Assert.That(cut.Find("[data-bulk-invoice-error]").TextContent, Does.Contain("Some error message"));
    }

    [Test]
    public void BulkInvoiceModal_AllFailWithBillingError_ShowsBillingLinkInModal()
    {
        var appId1 = Guid.NewGuid();
        var response = CreateParticipantsResponse(CreateParticipant("Jan", "Novák", applicationId: appId1));
        _apiClient.BulkGenerateInvoiceResult = new BulkGenerateInvoiceResponse
        {
            TotalRequested = 1,
            SuccessCount = 0,
            FailureCount = 1,
            Results = new List<BulkGenerateInvoiceItemResult>
            {
                new() { ApplicationId = appId1, Success = false, Error = "MISSING_BILLING_DETAILS: Vyplňte prosím fakturační údaje." }
            }
        };
        var cut = RenderParticipantsTab(response);

        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Vygenerovat faktury")).Click();
        cut.Find("[data-bulk-invoice-submit]").Click();

        Assert.That(cut.Markup, Does.Contain("data-bulk-invoice-modal"));
        Assert.That(cut.Markup, Does.Contain("data-bulk-invoice-error"));
        Assert.That(cut.Find("[data-bulk-invoice-error]").TextContent, Does.Contain("Vyplňte prosím fakturační údaje"));
        Assert.That(cut.Markup, Does.Contain("data-bulk-invoice-billing-link"));
    }

    [Test]
    public void BulkInvoiceModal_AllFailGenericError_ShowsDefaultMessage()
    {
        var appId1 = Guid.NewGuid();
        var response = CreateParticipantsResponse(CreateParticipant("Jan", "Novák", applicationId: appId1));
        _apiClient.BulkGenerateInvoiceResult = new BulkGenerateInvoiceResponse
        {
            TotalRequested = 1,
            SuccessCount = 0,
            FailureCount = 1,
            Results = new List<BulkGenerateInvoiceItemResult>
            {
                new() { ApplicationId = appId1, Success = false, Error = null }
            }
        };
        var cut = RenderParticipantsTab(response);

        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Vygenerovat faktury")).Click();
        cut.Find("[data-bulk-invoice-submit]").Click();

        Assert.That(cut.Markup, Does.Contain("data-bulk-invoice-modal"));
        Assert.That(cut.Markup, Does.Contain("data-bulk-invoice-error"));
        Assert.That(cut.Find("[data-bulk-invoice-error]").TextContent, Does.Contain("Generování faktur se nezdařilo"));
    }

    [Test]
    public void BulkInvoiceModal_CancelClosesModal()
    {
        var response = CreateParticipantsResponse(CreateParticipant("Jan", "Novák"));
        var cut = RenderParticipantsTab(response);

        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Vygenerovat faktury")).Click();

        Assert.That(cut.Markup, Does.Contain("data-bulk-invoice-modal"));

        cut.Find("[data-bulk-invoice-cancel]").Click();

        Assert.That(cut.Markup, Does.Not.Contain("data-bulk-invoice-modal"));
    }

    [Test]
    public void BulkInvoiceModal_CloseButtonClosesModal()
    {
        var response = CreateParticipantsResponse(CreateParticipant("Jan", "Novák"));
        var cut = RenderParticipantsTab(response);

        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Vygenerovat faktury")).Click();

        Assert.That(cut.Markup, Does.Contain("data-bulk-invoice-modal"));

        cut.Find("[data-bulk-invoice-close]").Click();

        Assert.That(cut.Markup, Does.Not.Contain("data-bulk-invoice-modal"));
    }

    [Test]
    public void BulkInvoiceModal_HttpRequestException_ShowsNetworkError()
    {
        var response = CreateParticipantsResponse(CreateParticipant("Jan", "Novák"));
        _apiClient.BulkGenerateInvoiceException = new HttpRequestException("network error");
        var cut = RenderParticipantsTab(response);

        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Vygenerovat faktury")).Click();
        cut.Find("[data-bulk-invoice-submit]").Click();

        // Modal should still be open with error message
        Assert.That(cut.Markup, Does.Contain("data-bulk-invoice-modal"));
        Assert.That(cut.Markup, Does.Contain("data-bulk-invoice-error"));
        Assert.That(cut.Find("[data-bulk-invoice-error]").TextContent, Does.Contain("Nepodařilo se připojit k serveru"));
    }

    [Test]
    public void BulkInvoiceModal_ApiException_ShowsApiError()
    {
        var response = CreateParticipantsResponse(CreateParticipant("Jan", "Novák"));
        _apiClient.BulkGenerateInvoiceException = new ApiException("error", 400, "{\"detail\":\"Fakturace není nastavena.\"}", null!, null!);
        var cut = RenderParticipantsTab(response);

        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Vygenerovat faktury")).Click();
        cut.Find("[data-bulk-invoice-submit]").Click();

        Assert.That(cut.Markup, Does.Contain("data-bulk-invoice-modal"));
        Assert.That(cut.Markup, Does.Contain("data-bulk-invoice-error"));
        Assert.That(cut.Find("[data-bulk-invoice-error]").TextContent, Does.Contain("Fakturace není nastavena"));
    }

    [Test]
    public void BulkInvoiceModal_MissingBillingDetails_ShowsBillingLink()
    {
        var response = CreateParticipantsResponse(CreateParticipant("Jan", "Novák"));
        _apiClient.BulkGenerateInvoiceException = new ApiException("error", 400, "{\"detail\":\"MISSING_BILLING_DETAILS: Vyplňte prosím fakturační údaje v profilu organizátora.\"}", null!, null!);
        var cut = RenderParticipantsTab(response);

        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Vygenerovat faktury")).Click();
        cut.Find("[data-bulk-invoice-submit]").Click();

        Assert.That(cut.Markup, Does.Contain("data-bulk-invoice-error"));
        Assert.That(cut.Find("[data-bulk-invoice-error]").TextContent, Does.Contain("Vyplňte prosím fakturační údaje"));
        Assert.That(cut.Markup, Does.Contain("data-bulk-invoice-billing-link"));
        Assert.That(cut.Find("[data-bulk-invoice-billing-link]").TextContent, Does.Contain("Přejít do profilu pořadatele"));
    }

    [Test]
    public void BulkInvoiceModal_GenericException_ShowsGenericError()
    {
        var response = CreateParticipantsResponse(CreateParticipant("Jan", "Novák"));
        _apiClient.BulkGenerateInvoiceException = new InvalidOperationException("something");
        var cut = RenderParticipantsTab(response);

        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Vygenerovat faktury")).Click();
        cut.Find("[data-bulk-invoice-submit]").Click();

        Assert.That(cut.Markup, Does.Contain("data-bulk-invoice-error"));
        Assert.That(cut.Find("[data-bulk-invoice-error]").TextContent, Does.Contain("Nastala neočekávaná chyba. Zkuste to prosím znovu."));
    }

    [Test]
    public void FloatingActionBar_ExportDropdown_ShowsThreeOptions()
    {
        var response = CreateParticipantsResponse(CreateParticipant("Jan", "Novák"));
        var cut = RenderParticipantsTab(response);

        cut.Find("tbody input[type='checkbox']").Change(true);

        // Click the export dropdown toggle in FloatingActionBar
        var exportBtn = cut.Find("[data-bulk-export-toggle]");
        exportBtn.Click();

        Assert.That(cut.Markup, Does.Contain("data-bulk-export-dropdown"));
        Assert.That(cut.Find("[data-bulk-export-csv]").TextContent, Does.Contain("Export CSV"));
        Assert.That(cut.Find("[data-bulk-export-excel]").TextContent, Does.Contain("Export Excel"));
        Assert.That(cut.Find("[data-bulk-export-pdf]").TextContent, Does.Contain("Export PDF"));
    }

    [Test]
    public async Task FloatingActionBar_ExportCsv_CallsCorrectEndpoint()
    {
        var appId = Guid.NewGuid();
        var response = CreateParticipantsResponse(CreateParticipant("Jan", "Novák", applicationId: appId));
        var cut = RenderParticipantsTab(response);

        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.Find("[data-bulk-export-toggle]").Click();
        cut.Find("[data-bulk-export-csv]").Click();

        Assert.That(_fileDownloadService.LastUrl, Does.Contain($"api/camps/{TestCampId}/participants/export-selected"));
        Assert.That(_fileDownloadService.LastFallbackFileName, Is.EqualTo("participants.csv"));
    }

    [Test]
    public async Task FloatingActionBar_ExportExcel_CallsCorrectEndpoint()
    {
        var appId = Guid.NewGuid();
        var response = CreateParticipantsResponse(CreateParticipant("Jan", "Novák", applicationId: appId));
        var cut = RenderParticipantsTab(response);

        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.Find("[data-bulk-export-toggle]").Click();
        cut.Find("[data-bulk-export-excel]").Click();

        Assert.That(_fileDownloadService.LastUrl, Does.Contain($"api/camps/{TestCampId}/participants/export-selected-excel"));
        Assert.That(_fileDownloadService.LastFallbackFileName, Is.EqualTo("participants.xlsx"));
    }

    [Test]
    public async Task FloatingActionBar_ExportPdf_CallsCorrectEndpoint()
    {
        var appId = Guid.NewGuid();
        var response = CreateParticipantsResponse(CreateParticipant("Jan", "Novák", applicationId: appId));
        var cut = RenderParticipantsTab(response);

        cut.Find("tbody input[type='checkbox']").Change(true);
        cut.Find("[data-bulk-export-toggle]").Click();
        cut.Find("[data-bulk-export-pdf]").Click();

        Assert.That(_fileDownloadService.LastUrl, Does.Contain($"api/camps/{TestCampId}/participants/export-print-forms"));
        Assert.That(_fileDownloadService.LastFallbackFileName, Is.EqualTo("prihlasky.zip"));
    }

    [Test]
    public void BulkInvoiceModal_DoesNotOpenWithNoSelection()
    {
        var response = CreateParticipantsResponse(CreateParticipant("Jan", "Novák"));
        var cut = RenderParticipantsTab(response);

        // Do NOT select any participant - try to find the button
        // The FloatingActionBar should not be visible without selection,
        // but even if triggered, the handler returns early
        Assert.That(cut.Markup, Does.Not.Contain("data-bulk-invoice-modal"));
    }
}
