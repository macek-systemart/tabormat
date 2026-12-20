using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Store.ApplicationWizard;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using static Tabormat.Frontend.Tests.TestDoubles.ApplicationWizardTestData;
using Tabormat.Shared.Enums;
using ApplicationWizardSteps = Tabormat.Frontend.Components.Parent.ApplicationWizard.ApplicationWizardSteps;

namespace Tabormat.Frontend.Tests.Components.Parent.ApplicationWizard;

/// <summary>
/// B-056 through the page: "Doplnit přihlášku" opens the wizard with <c>?completion=</c> for a submitted application the
/// organizer returned. The wizard restores what the application holds, quotes the organizer's message, keeps the
/// documents the organizer has, and resubmits the same application; anything else is a load error, never a new
/// application.
/// </summary>
[TestFixture]
public class WizardCompletionTests : ApplicationWizardTestBase
{
    private static readonly Guid ApplicationId = Guid.Parse("c0c0c0c0-0000-0000-0000-000000000001");
    private static readonly Guid RejectedDocumentId = Guid.Parse("c0c0c0c0-0000-0000-0000-0000000000d1");

    private static ApplicationDetailResponse Detail(ApplicationStatus status = ApplicationStatus.PendingCompletion, Guid? campId = null) => new()
    {
        ApplicationId = ApplicationId,
        Status = status,
        SubmittedAt = new DateTime(2026, 2, 10, 9, 0, 0, DateTimeKind.Utc),
        CompletionMessage = "Doplňte prosím kartičku pojišťovny.\nStačí fotka.",
        CompletionRequestedAt = new DateTime(2026, 2, 12, 9, 0, 0, DateTimeKind.Utc),
        Camp = new ApplicationDetailCampSummary { Id = campId ?? TestCampId, Name = "Letní dobrodružství" },
    };

    private void OpenCompletion(ApplicationDetailResponse? detail = null)
    {
        _apiClient.ApplicationDetailResult = detail ?? Detail();
        _apiClient.DraftChild = new GetChildInfoResponse { FirstName = "Jan", LastName = "Novák" };
        _apiClient.DraftDocuments =
        [
            // The organizer rejected the first upload; the second one is newer and waits for review.
            new ApplicationDocumentListItemResponse
            {
                Id = RejectedDocumentId, RequiredDocumentId = ConsentDocumentId, FileName = "stary-souhlas.pdf", Status = ApplicationDocumentStatus.Rejected,
                ReviewComment = "Chybí podpis.", UploadedAt = new DateTime(2026, 2, 10, 8, 0, 0, DateTimeKind.Utc),
            },
            new ApplicationDocumentListItemResponse
            {
                Id = Guid.NewGuid(), RequiredDocumentId = ConsentDocumentId, FileName = "souhlas.pdf", Status = ApplicationDocumentStatus.PendingReview,
                UploadedAt = new DateTime(2026, 2, 11, 8, 0, 0, DateTimeKind.Utc),
            },
        ];
        _ctx.Services.GetRequiredService<NavigationManager>()
            .NavigateTo($"/parent/camps/{TestCampId}/apply?completion={ApplicationId}");
    }

    private RestoreApplicationWizardDraftAction? Restored()
        => _dispatcher.DispatchedActions.OfType<RestoreApplicationWizardDraftAction>().SingleOrDefault();

    // A completed application: the steps as the parent left them in the store, the consent document rejected.
    private static ApplicationWizardState CompletionState(int step, ApplicationDocumentStatus documentStatus = ApplicationDocumentStatus.Rejected) =>
        CreateReviewReadyState(s => s with
        {
            CurrentStep = step,
            DraftApplicationId = ApplicationId,
            UploadedDocuments = new Dictionary<Guid, ApplicationWizardUploadedDocument>
            {
                [ConsentDocumentId] = new(ConsentDocumentId, RejectedDocumentId, "stary-souhlas.pdf", documentStatus,
                    new DateTime(2026, 2, 10, 8, 0, 0, DateTimeKind.Utc), documentStatus == ApplicationDocumentStatus.Rejected ? "Chybí podpis." : null),
                [InsuranceCardDocumentId] = new(InsuranceCardDocumentId, Guid.NewGuid(), "karticka.png", ApplicationDocumentStatus.Approved,
                    new DateTime(2026, 2, 10, 8, 0, 0, DateTimeKind.Utc)),
            },
        });

    [Test]
    public void TheApplication_IsRestored_AndTheFirstStepQuotesTheOrganizer()
    {
        OpenCompletion();

        var cut = Render();

        var restored = Restored()!.Restored;
        Assert.Multiple(() =>
        {
            Assert.That(restored.DraftApplicationId, Is.EqualTo(ApplicationId), "uploads and the resubmission go into this application");
            Assert.That(restored.FirstName, Is.EqualTo("Jan"));
            Assert.That(restored.UploadedDocuments[ConsentDocumentId].Status, Is.EqualTo(ApplicationDocumentStatus.PendingReview), "the newest upload counts");
            Assert.That(restored.DataProcessingConsent, Is.False, "the consents are given again (D-024)");
            Assert.That(_apiClient.MyApplicationsQuery, Is.Null, "no draft is looked for");
            Assert.That(_apiClient.CreateApplicationCalled, Is.False);
        });
        var request = cut.Find("[data-completion-request]");
        Assert.That(request.TextContent, Does.Contain("Doplňujete přihlášku, kterou vám pořadatel vrátil"));
        Assert.That(request.QuerySelector("[data-completion-message]")!.TextContent, Does.Contain("Zpráva od pořadatele (12.02.2026)"));
        Assert.That(request.QuerySelector("[data-completion-message] p.whitespace-pre-line")!.TextContent,
            Is.EqualTo("Doplňte prosím kartičku pojišťovny.\nStačí fotka."));
        Assert.That(request.TextContent, Does.Contain("Souhlasy před odesláním potvrdíte znovu."));
        Assert.That(cut.FindAll("[data-restored-draft]"), Is.Empty, "no „Začít znovu“: the application is submitted");
        Assert.That(cut.FindAll("h2").Select(h => h.TextContent.Trim()), Does.Contain("Doplnění přihlášky na tábor"));
        Assert.That(cut.Find("[data-wizard-cancel]").GetAttribute("href"), Is.EqualTo($"/parent/applications/{ApplicationId}"));
    }

    [Test]
    public void WithoutAMessage_TheRequestSaysWhatToDo()
    {
        var detail = Detail();
        detail.CompletionMessage = null;
        OpenCompletion(detail);

        var cut = Render();

        var request = cut.Find("[data-completion-request]");
        Assert.That(request.QuerySelector("[data-completion-message]"), Is.Null);
        Assert.That(request.TextContent, Does.Contain("Upravte údaje, nahrajte chybějící nebo zamítnuté dokumenty"));
    }

    // The place is held already and the server takes the resubmission after the registration closed or filled up.
    [TestCase(false, false)]
    [TestCase(true, true)]
    public void AClosedOrFullCamp_StillOffersTheForm(bool isRegistrationOpen, bool isFull)
    {
        OpenCompletion();
        _apiClient.CampDetailResult = CreateCamp(c => { c.IsRegistrationOpen = isRegistrationOpen; c.IsFull = isFull; });

        var cut = Render();

        Assert.That(cut.FindAll("[data-registration-closed]"), Is.Empty);
        Assert.That(Restored(), Is.Not.Null);
        Assert.That(cut.FindAll("[data-completion-request]"), Has.Count.EqualTo(1));
    }

    // Until the application is known the page keeps loading: no empty form and no closed-registration screen flashes.
    [Test]
    public void WhileTheApplicationLoads_TheWizardKeepsLoading()
    {
        OpenCompletion();
        _apiClient.CampDetailResult = CreateCamp(c => c.IsRegistrationOpen = false);
        _apiClient.ApplicationDetailGate = new TaskCompletionSource();
        var cut = Render();

        Assert.That(cut.FindAll("[role='status'][aria-label='Načítání']"), Is.Not.Empty);
        Assert.That(cut.FindAll("[data-registration-closed]"), Is.Empty);
        Assert.That(cut.FindAll("[data-step]"), Is.Empty);

        _apiClient.ApplicationDetailGate.SetResult();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-completion-request]"), Has.Count.EqualTo(1)));
        Assert.That(cut.FindAll("[data-registration-closed]"), Is.Empty);
    }

    [Test]
    public async Task LeavingTheWizardWhileLoadingADetail_DoesNotRestoreItIntoTheNextWizard()
    {
        OpenCompletion();
        var cut = Render();
        _apiClient.ApplicationDetailGate = new TaskCompletionSource();
        _dispatcher.DispatchedActions.Clear();
        var loading = cut.InvokeAsync(() => cut.Instance.SetParametersAsync(ParameterView.Empty));
        cut.WaitForAssertion(() => Assert.That(_apiClient.ApplicationDetailReads, Has.Count.EqualTo(2)));

        await cut.InvokeAsync(cut.Instance.Dispose);
        _apiClient.ApplicationDetailGate.SetResult();
        await loading;

        Assert.That(Restored(), Is.Null);
    }

    // Already resubmitted, approved, or another camp's: the wizard must not start a second application of the child.
    [TestCase(ApplicationStatus.New)]
    [TestCase(ApplicationStatus.Approved)]
    [TestCase(ApplicationStatus.Rejected)]
    public void AnApplicationThatDoesNotWaitForCompletion_IsALoadError_WithAWayBack(ApplicationStatus status)
    {
        OpenCompletion(Detail(status));

        var cut = Render();

        Assert.That(cut.Find("[data-wizard-load-error]").TextContent, Does.Contain("Tato přihláška teď nečeká na doplnění."));
        Assert.That(cut.Find("[data-back-to-application]").GetAttribute("href"), Is.EqualTo($"/parent/applications/{ApplicationId}"));
        Assert.That(cut.FindAll("[data-error-state] button"), Is.Empty, "a retry would not help");
        Assert.That(Restored(), Is.Null);
        Assert.That(_apiClient.MyApplicationsQuery, Is.Null);
        Assert.That(cut.FindAll("[data-step]"), Is.Empty);
    }

    [Test]
    public void AnApplicationOfAnotherCamp_IsALoadError()
    {
        OpenCompletion(Detail(campId: Guid.NewGuid()));

        var cut = Render();

        Assert.That(cut.Find("[data-wizard-load-error]").TextContent, Does.Contain("Tato přihláška teď nečeká na doplnění."));
        Assert.That(Restored(), Is.Null);
        Assert.That(_apiClient.DraftReads, Is.Empty);
    }

    // Another parent's application (403) or one that does not exist (404).
    [TestCase(403)]
    [TestCase(404)]
    public void AnApplicationTheParentCannotRead_IsALoadError(int statusCode)
    {
        OpenCompletion();
        _apiClient.ApplicationDetailException = new ApiException("Refused", statusCode, "", null!, null);

        var cut = Render();

        Assert.That(cut.Find("[data-wizard-load-error]").TextContent, Does.Contain("Přihlášku k doplnění jsme mezi vašimi přihláškami nenašli."));
        Assert.That(Restored(), Is.Null);
        Assert.That(_apiClient.MyApplicationsQuery, Is.Null, "never falls back to a draft or an empty wizard");
    }

    [Test]
    public void ANetworkFailure_CanBeRetried()
    {
        OpenCompletion();
        _apiClient.ApplicationDetailException = new HttpRequestException("offline");
        var cut = Render();
        Assert.That(cut.Find("[data-wizard-load-error]").TextContent, Does.Contain("Nepodařilo se připojit k serveru."));

        _apiClient.ApplicationDetailException = null;
        cut.Find("[data-error-state] button").Click();

        cut.WaitForAssertion(() => Assert.That(Restored(), Is.Not.Null));
        Assert.That(cut.FindAll("[data-wizard-load-error]"), Is.Empty);
    }

    // The organizer has the documents of a submitted application: the server neither removes nor replaces them, only a
    // rejected one is uploaded again.
    [Test]
    public void Documents_ARejectedOneShowsWhy_AndIsUploadedAgain_TheOthersStayAsTheyAre()
    {
        OpenCompletion();
        _wizardState.SetState(CompletionState(step: 4));
        var cut = Render();

        var rejected = cut.Find($"article[data-required-document-id='{ConsentDocumentId}']");
        Assert.That(rejected.QuerySelector("[data-rejected-document]")!.TextContent, Does.Contain("Pořadatel dokument zamítl"));
        Assert.That(rejected.QuerySelector("[data-review-comment]")!.TextContent, Is.EqualTo("Chybí podpis."));
        Assert.That(rejected.QuerySelector("input[type='file']"), Is.Not.Null);
        Assert.That(rejected.TextContent, Does.Contain("Nahrát znovu"));

        var kept = cut.Find($"article[data-required-document-id='{InsuranceCardDocumentId}']");
        Assert.That(kept.QuerySelector("[data-uploaded-document]")!.TextContent, Does.Contain("karticka.png").And.Contain("Schváleno"));
        Assert.That(kept.QuerySelector("input[type='file']"), Is.Null, "the server refuses to replace it");
        Assert.That(cut.FindAll("[data-remove-document]"), Is.Empty, "the server refuses to remove it");
        Assert.That(cut.FindAll("[data-replace-document-hint]"), Is.Empty);

        BrowserFiles.Select(cut, $"article[data-required-document-id='{ConsentDocumentId}']",
            new FakeBrowserFile("souhlas-podepsany.pdf", "application/pdf", 1024));

        Assert.That(_apiClient.LastUploadDraftOnly, Is.False);
        Assert.That(_apiClient.LastDocumentApplicationId, Is.EqualTo(ApplicationId));
        Assert.That(_apiClient.CreateApplicationCalled, Is.False);
    }

    [Test]
    public void Documents_ARejectedRequiredOne_BlocksNext()
    {
        OpenCompletion();
        _wizardState.SetState(CompletionState(step: 4));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("button.bg-primary").Click();

        var errors = _dispatcher.DispatchedActions.OfType<SetApplicationWizardValidationErrorsAction>().Last().Errors;
        Assert.That(errors[$"Document_{ConsentDocumentId}"], Is.EqualTo("Dokument „Souhlas zákonného zástupce“ pořadatel zamítl, nahrajte ho znovu."));
        Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardStepAction>(), Is.Empty);
    }

    // UX review w2e: the organizer's message stays in view on the later steps (what to fix may be on any of them).
    [Test]
    public void ALaterStep_KeepsTheOrganizersMessageInView()
    {
        OpenCompletion();
        _wizardState.SetState(CompletionState(step: 4));
        var cut = Render();

        Assert.That(cut.FindAll("[data-completion-request]"), Is.Empty, "the full request is on the first step");
        var reminder = cut.Find("[data-completion-reminder]");
        Assert.That(reminder.TextContent, Does.Contain("Zpráva od pořadatele (12.02.2026)"));
        Assert.That(reminder.QuerySelector("p.whitespace-pre-line")!.TextContent, Is.EqualTo("Doplňte prosím kartičku pojišťovny.\nStačí fotka."));
    }

    [Test]
    public void ALaterStep_WithoutAMessage_HasNoReminder()
    {
        var detail = Detail();
        detail.CompletionMessage = null;
        OpenCompletion(detail);
        _wizardState.SetState(CompletionState(step: 4));
        var cut = Render();

        Assert.That(cut.FindAll("[data-completion-reminder]"), Is.Empty);
        Assert.That(cut.FindAll("[data-step='documents']"), Has.Count.EqualTo(1));
    }

    [Test]
    public void Review_SaysARejectedDocumentIsToBeUploadedAgain()
    {
        OpenCompletion();
        _wizardState.SetState(CompletionState(step: ApplicationWizardSteps.Review));
        var cut = Render();

        Assert.That(cut.Find($"[data-review-document='{ConsentDocumentId}']").TextContent, Does.Contain("Zamítnuto, nahrajte znovu"));
        Assert.That(cut.Find($"[data-review-document='{InsuranceCardDocumentId}']").TextContent, Does.Contain("Nahráno"));
    }

    [Test]
    public void Submit_ResubmitsTheSameApplication_WithTheConsentsGivenAgain()
    {
        OpenCompletion();
        _wizardState.SetState(CompletionState(step: ApplicationWizardSteps.Review, documentStatus: ApplicationDocumentStatus.PendingReview));
        _apiClient.SubmitResult = new SubmitApplicationResponse
        {
            ApplicationId = ApplicationId, CampId = TestCampId, Status = ApplicationStatus.New, SubmittedAt = new DateTime(2026, 2, 10, 9, 0, 0, DateTimeKind.Utc),
        };
        var cut = Render();

        cut.Find("button.bg-primary").Click();
        var dialog = cut.Find("[role='dialog']");
        Assert.That(dialog.TextContent, Does.Contain("Doplněnou přihlášku pošleme pořadateli, který ji znovu posoudí."));
        cut.FindAll("[role='dialog'] button").First(b => b.TextContent.Trim() == "Odeslat doplněnou přihlášku").Click();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-submit-success]"), Has.Count.EqualTo(1)));
        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.CreateApplicationCalled, Is.False, "no second application");
            Assert.That(_apiClient.ApiCallSequence, Is.EqualTo(new[]
            {
                "ChildPUTAsync", "GuardiansPUTAsync", "ConsentsPUTAsync", "CustomFieldsPUTAsync", "SubmitAsync",
            }), "the restored File answer is on the server already and is not uploaded again");
            Assert.That(_apiClient.LastConsentsRequest!.DataProcessingConsent, Is.True);
        });
        var success = cut.Find("[data-submit-success]");
        Assert.That(success.QuerySelector("h1")!.TextContent, Is.EqualTo("Doplněná přihláška byla odeslána"));
        Assert.That(success.TextContent, Does.Contain("Pořadatel přihlášku znovu posoudí"));
        Assert.That(success.TextContent, Does.Not.Contain("Odesláno"), "SubmittedAt is the first submission, not this one");
        Assert.That(cut.Find("[data-application-detail-button]").GetAttribute("href"), Is.EqualTo($"/parent/applications/{ApplicationId}"));
        Assert.That(cut.FindAll("[data-my-applications-button]"), Is.Empty);
    }

    // Leaving with the restored data asks first also when the registration is closed (the form is shown then).
    [Test]
    public void LeavingTheCompletion_OfAClosedCamp_AsksFirst()
    {
        OpenCompletion();
        _apiClient.CampDetailResult = CreateCamp(c => c.IsRegistrationOpen = false);
        _wizardState.SetState(CompletionState(step: 0));
        var navigation = _ctx.Services.GetRequiredService<NavigationManager>();
        var cut = Render();
        var start = navigation.Uri;

        cut.InvokeAsync(() => navigation.NavigateTo($"/parent/applications/{ApplicationId}"));

        cut.WaitForAssertion(() => Assert.That(cut.Find("[role='dialog']").TextContent,
            Does.Contain("Změny údajů se neuloží a přihláška dál čeká na doplnění.")));
        Assert.That(navigation.Uri, Is.EqualTo(start));
    }
}
