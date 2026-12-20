using ApplicationWizardSteps = Tabormat.Frontend.Components.Parent.ApplicationWizard.ApplicationWizardSteps;
using Bunit;
using Microsoft.Extensions.Time.Testing;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Parent.ApplicationWizard;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.ApplicationWizard;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using Fluxor;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using System.Linq;
using static Tabormat.Frontend.Tests.TestDoubles.ApplicationWizardTestData;
using ApplicationWizardPage = Tabormat.Frontend.Pages.Parent.ApplicationWizard;

namespace Tabormat.Frontend.Tests.Components.Parent.ApplicationWizard;

/// <summary>Step „Dokumenty“ (WizardDocumentsStep), through the page.</summary>
[TestFixture]
public class WizardDocumentsStepTests : ApplicationWizardTestBase
{
    [Test]
    public void Step5_RendersRequiredDocumentsFromApi()
    {
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 4 }));
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Dokumenty"));
        Assert.That(cut.Markup, Does.Contain("Souhlas zákonného zástupce"));
        Assert.That(cut.Markup, Does.Contain("Kopie kartičky pojištěnce"));
        Assert.That(cut.Markup, Does.Contain("Povinný"));
        Assert.That(cut.Markup, Does.Contain("Volitelné – lze doplnit později"));
    }

    [Test]
    public void Step5_RendersFileUploadForEachDocument()
    {
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 4 }));
        var cut = Render();

        var uploadInputs = cut.FindAll("[data-required-document-id] input[type='file']:not([capture])");
        Assert.That(uploadInputs.Count, Is.EqualTo(2));
        Assert.That(cut.FindAll("[data-required-document-id] input[capture='environment']"), Has.Count.EqualTo(2));
        foreach (var article in cut.FindAll("[data-required-document-id]"))
        {
            var name = article.QuerySelector("h2")!.TextContent.Trim();
            Assert.That(article.QuerySelector("input[capture]")!.GetAttribute("aria-label"), Is.EqualTo($"Vyfotit dokument: {name}"));
            Assert.That(article.QuerySelector("[data-dropzone-input]")!.GetAttribute("aria-label"), Is.EqualTo($"Vybrat soubor: {name}"));
        }
    }

    // UX review w2: the allowed types and the size limit are said once, in each drop zone's hint.
    [Test]
    public void Step5_SaysTheAllowedTypesOnlyInTheDropZone()
    {
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 4 }));
        var cut = Render();

        foreach (var card in cut.FindAll("[data-required-document-id]"))
        {
            Assert.That(card.QuerySelector("[data-upload-hint]")!.TextContent, Does.Contain("(max. 20 MB)"));
            Assert.That(card.TextContent, Does.Not.Contain("Typy souborů").And.Not.Contain("Maximální velikost"));
        }
    }

    [Test]
    public void Step5_SkipButton_RequiredDocumentUploaded_PostponesOptionalAndAdvances()
    {
        _wizardState.SetState(CreateValidState(s => s with
        {
            CurrentStep = 4,
            UploadedDocuments = new Dictionary<Guid, ApplicationWizardUploadedDocument>
            {
                [ConsentDocumentId] = new(ConsentDocumentId, Guid.NewGuid(), "souhlas.pdf", ApplicationDocumentStatus.PendingReview, TestClock.PragueJustAfterMidnight.UtcDateTime)
            }
        }));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("button[data-skip-documents]").Click();

        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<ClearApplicationWizardValidationErrorsAction>());
        Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardStepAction>().Any(a => a.Step == ApplicationWizardSteps.Review), Is.True);
    }

    // The step of the transport needs the draft on the server: postponing the optional documents led to a step without any content.
    [Test]
    public void Step5_SkipButton_OfACampWithTransport_LeadsToTheStepOfTheTransport()
    {
        _apiClient.CampDetailResult = CreateCamp(c => c.HasTransportOptions = true);
        var onDocuments = CreateValidState(s => s with
        {
            CurrentStep = ApplicationWizardSteps.Documents,
            UploadedDocuments = new Dictionary<Guid, ApplicationWizardUploadedDocument>
            {
                [ConsentDocumentId] = new(ConsentDocumentId, Guid.NewGuid(), "souhlas.pdf", ApplicationDocumentStatus.PendingReview, TestClock.PragueJustAfterMidnight.UtcDateTime)
            }
        });
        _wizardState.SetState(onDocuments);
        var cut = Render();

        cut.Find("button[data-skip-documents]").Click();
        Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardStepAction>().Last().Step, Is.EqualTo(ApplicationWizardSteps.Logistics));
        _wizardState.SetState(onDocuments with { CurrentStep = ApplicationWizardSteps.Logistics });
        cut.Render();

        Assert.That(cut.FindComponents<WizardLogisticsStep>(), Has.Count.EqualTo(1));
    }

    // B-204: the organizer rejected the document required for the submission (completing an application): uploading it
    // again is the way on, "Nahrát později" (about optional documents) is not offered.
    [Test]
    public void Step5_SkipCard_HiddenWhileTheRequiredDocumentIsRejected()
    {
        _wizardState.SetState(CreateValidState(s => s with
        {
            CurrentStep = 4,
            UploadedDocuments = new Dictionary<Guid, ApplicationWizardUploadedDocument>
            {
                [ConsentDocumentId] = new(ConsentDocumentId, Guid.NewGuid(), "souhlas.pdf", ApplicationDocumentStatus.Rejected, TestClock.PragueJustAfterMidnight.UtcDateTime)
            }
        }));
        var cut = Render();

        Assert.That(cut.FindAll("[data-skip-documents]"), Is.Empty);
    }

    // UX review 2026-11: with every document uploaded the card only repeated "Další".
    [Test]
    public void Step5_SkipCard_HiddenWhenNothingIsLeftToPostpone()
    {
        var uploadedAt = TestClock.PragueJustAfterMidnight.UtcDateTime;
        _wizardState.SetState(CreateValidState(s => s with
        {
            CurrentStep = 4,
            UploadedDocuments = new Dictionary<Guid, ApplicationWizardUploadedDocument>
            {
                [ConsentDocumentId] = new(ConsentDocumentId, Guid.NewGuid(), "souhlas.pdf", ApplicationDocumentStatus.PendingReview, uploadedAt),
                [InsuranceCardDocumentId] = new(InsuranceCardDocumentId, Guid.NewGuid(), "karticka.png", ApplicationDocumentStatus.PendingReview, uploadedAt)
            }
        }));
        var cut = Render();

        Assert.That(cut.FindAll("[data-skip-documents]"), Is.Empty);
    }

    // Regression: "Nahrát později" skipped a document required for submission and the server then rejected the
    // submission with 400 "Nahrajte povinné dokumenty: …". B-082/B-204: while a document required for the submission is
    // missing there is no "Nahrát později" (its text speaks of optional documents and it could only repeat the error);
    // "Další" names the document and stays on the step.
    [Test]
    public void Step5_RequiredDocumentMissing_NoSkipCard_NextStaysOnDocumentsWithMessageNamingIt()
    {
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 4 }));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        Assert.That(cut.FindAll("[data-skip-documents]"), Is.Empty);
        cut.Find("[data-wizard-next]").Click();

        var errors = _dispatcher.DispatchedActions.OfType<SetApplicationWizardValidationErrorsAction>().Single().Errors;
        Assert.That(errors, Is.EqualTo(new Dictionary<string, string>
        {
            [$"Document_{ConsentDocumentId}"] = "Dokument „Souhlas zákonného zástupce“ je povinný pro odeslání přihlášky."
        }));
        Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardStepAction>(), Is.Empty);
    }

    [Test]
    public async Task ConcurrentDraftPreparation_WaitsForTheSameCreateAndProfileSave()
    {
        _apiClient.CreateGate = new TaskCompletionSource();
        _apiClient.ChildPutGate = new TaskCompletionSource();
        _wizardState.SetState(CreateValidState(s => s with
        {
            CurrentStep = 4,
            Profile = new() { ChildProfileId = Guid.NewGuid() }
        }));
        var cut = Render();
        var method = typeof(ApplicationWizardPage).GetMethod("EnsureDraftApplicationIdAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        Task<Guid?> Prepare() => (Task<Guid?>)method.Invoke(cut.Instance, null)!;
        Task<Guid?> first = null!, second = null!;
        await cut.InvokeAsync(() => { first = Prepare(); second = Prepare(); });
        Assert.That(_apiClient.CreateApplicationCallCount, Is.EqualTo(1));
        await cut.InvokeAsync(() => _apiClient.CreateGate.SetResult());
        cut.WaitForAssertion(() => Assert.That(_apiClient.ChildPutCalled, Is.True));
        Task<Guid?> third = null!;
        await cut.InvokeAsync(() => { third = Prepare(); });
        Assert.That(second.IsCompleted || third.IsCompleted, Is.False);
        Assert.That(_apiClient.CreateApplicationCallCount, Is.EqualTo(1));
        await cut.InvokeAsync(() => _apiClient.ChildPutGate.SetResult());
        Assert.That(await first, Is.EqualTo(await second).And.EqualTo(await third));
        Assert.That(_apiClient.ApiCallSequence.Count(x => x == "ChildPUTAsync"), Is.EqualTo(1));
    }

    [Test]
    public async Task DraftPreparation_AfterForgetStartsANewOperation()
    {
        _apiClient.CreateGate = new TaskCompletionSource();
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 4 }));
        var cut = Render();
        var wizard = cut.FindComponent<WizardDocumentsStep>().Instance.Wizard;
        var method = typeof(ApplicationWizardPage).GetMethod("EnsureDraftApplicationIdAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        Task<Guid?> Prepare() => (Task<Guid?>)method.Invoke(cut.Instance, null)!;
        Task<Guid?> first = null!, second = null!;
        await cut.InvokeAsync(() =>
        {
            first = Prepare();
            wizard.ForgetDraftFiles();
            second = Prepare();
        });
        Assert.That(_apiClient.CreateApplicationCallCount, Is.EqualTo(2));
        await cut.InvokeAsync(() => _apiClient.CreateGate.SetResult());
        Assert.That(await first, Is.Null);
        Assert.That(await second, Is.EqualTo(_apiClient.CreateApplicationResult.ApplicationId));
    }

    [Test]
    public void Step5_DocumentUpload_CreatesDraftAndUploadsImmediately()
    {
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 4 }));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        BrowserFiles.Select(cut, $"article[data-required-document-id='{ConsentDocumentId}']",
            new FakeBrowserFile("souhlas.pdf", "application/pdf", 1024));

        Assert.That(_apiClient.CreateApplicationCalled, Is.True);
        Assert.That(_apiClient.DocumentUploadCalled, Is.True);
        Assert.That(_apiClient.LastUploadDraftOnly, Is.True);
        Assert.That(_apiClient.LastDocumentApplicationId, Is.EqualTo(_apiClient.CreateApplicationResult.ApplicationId));
        Assert.That(_apiClient.LastRequiredDocumentId, Is.EqualTo(ConsentDocumentId));
        // B-147: no toast in the wizard (it outlived the step); the step's status region announces the upload.
        Assert.That(_notificationService.LastSuccessMessage, Is.Null);
        Assert.That(cut.Find("[data-upload-announcement]").TextContent,
            Is.EqualTo("Dokument „Souhlas zákonného zástupce“ je nahraný: souhlas.pdf."));
        Assert.That(cut.Find("[data-upload-announcement]").GetAttribute("role"), Is.EqualTo("status"));
        Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardDraftApplicationIdAction>().Any(), Is.True);
        Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardUploadedDocumentAction>().Any(), Is.True);
    }

    // ---- "Použít dokument z {akce}" (D-140) ----

    private static ReusableDocumentResponse Offer(Guid? requiredDocumentId = null) => new()
    {
        SourceDocumentId = Guid.Parse("99999999-9999-9999-9999-999999999999"),
        RequiredDocumentId = requiredDocumentId ?? ConsentDocumentId,
        SourceCampName = "Zimní tábor",
        FileName = "posudek-2025.pdf",
        UploadedAt = new DateTime(2025, 11, 25, 9, 0, 0, DateTimeKind.Utc),
        IssuedOn = new DateTime(2025, 11, 20, 0, 0, 0, DateTimeKind.Utc),
        ValidUntil = new DateTime(2027, 11, 20, 0, 0, 0, DateTimeKind.Utc)
    };

    [Test]
    public void Step5_AsksForTheOffers_WithTheChildOfTheFirstStep_AndNoDraftYet()
    {
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 4 }));

        Render();

        var request = _apiClient.ReusableRequests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(request.CampId, Is.EqualTo(TestCampId));
            Assert.That(request.ChildFirstName, Is.EqualTo("Jan"));
            Assert.That(request.ChildDateOfBirth, Is.EqualTo(new DateTime(2014, 5, 10)));
            Assert.That(request.ApplicationId, Is.Null, "nothing is created just to ask");
        });
        Assert.That(_apiClient.CreateApplicationCalled, Is.False);
    }

    [Test]
    public void Step5_ShowsTheOffer_OnTheCardOfTheDocumentItFits_Only()
    {
        _apiClient.ReusableResult = [Offer()];
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 4 }));
        var cut = Render();

        var fitting = cut.Find($"article[data-required-document-id='{ConsentDocumentId}']");
        Assert.Multiple(() =>
        {
            Assert.That(fitting.QuerySelector("[data-use-reusable-document]")!.TextContent, Does.Contain("Použít dokument z Zimní tábor"));
            Assert.That(cut.FindAll("[data-reusable-document-offer]"), Has.Count.EqualTo(1));
        });
    }

    [Test]
    public void Step5_DoesNotOffer_ADocumentThatIsAlreadyUploaded_ButDoesForARejectedOne()
    {
        _apiClient.ReusableResult = [Offer()];
        _wizardState.SetState(CreateValidState(s => s with
        {
            CurrentStep = 4,
            UploadedDocuments = new Dictionary<Guid, ApplicationWizardUploadedDocument>
            {
                [ConsentDocumentId] = new(ConsentDocumentId, Guid.NewGuid(), "souhlas.pdf", ApplicationDocumentStatus.PendingReview, TestClock.PragueJustAfterMidnight.UtcDateTime)
            }
        }));
        Assert.That(Render().FindAll("[data-reusable-document-offer]"), Is.Empty);

        _wizardState.SetState(CreateValidState(s => s with
        {
            CurrentStep = 4,
            UploadedDocuments = new Dictionary<Guid, ApplicationWizardUploadedDocument>
            {
                [ConsentDocumentId] = new(ConsentDocumentId, Guid.NewGuid(), "souhlas.pdf", ApplicationDocumentStatus.Rejected, TestClock.PragueJustAfterMidnight.UtcDateTime)
            }
        }));
        Assert.That(Render().FindAll("[data-reusable-document-offer]"), Has.Count.EqualTo(1));
    }

    [Test]
    public void Step5_UsingAnOffer_CreatesTheDraft_SavesTheChild_ThenCopiesTheDocument()
    {
        _apiClient.ReusableResult = [Offer()];
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 4 }));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();
        _apiClient.ApiCallSequence.Clear();

        cut.Find("[data-use-reusable-document]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.ApiCallSequence, Is.EqualTo(new[] { "ApplicationsPOSTAsync", "ChildPUTAsync", "ReusePOSTAsync" }),
                "the server decides by the saved child, so the draft gets it before the copy");
            Assert.That(_apiClient.LastReuseDraftOnly, Is.True);
            Assert.That(_apiClient.Reuses.Single(), Is.EqualTo((_apiClient.CreateApplicationResult.ApplicationId, ConsentDocumentId, Offer().SourceDocumentId)));
            Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardUploadedDocumentAction>().Single().Document.FileName, Is.EqualTo("posudek-2025.pdf"));
            Assert.That(cut.Find("[data-upload-announcement]").TextContent, Does.Contain("je nahraný: posudek-2025.pdf"));
            Assert.That(cut.FindAll("[data-reusable-document-offer]"), Is.Empty, "the offer is spent");
        });
    }

    [Test]
    public void Step5_UsingAnOffer_WhenTheServerRefuses_SaysWhy_AndUploadsNothing()
    {
        _apiClient.ReusableResult = [Offer()];
        _apiClient.ReuseException = ApiErrorResponses.ServiceError(400, "Dokument patří k jinému dítěti.");
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 4 }));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("[data-use-reusable-document]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-reusable-error]").TextContent, Is.EqualTo("Dokument patří k jinému dítěti."));
            Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardUploadedDocumentAction>(), Is.Empty);
            Assert.That(cut.FindAll("[data-use-reusable-document]"), Has.Count.EqualTo(1));
        });
    }

    [Test]
    public void Step5_OffersThatCannotBeLoaded_LeaveTheUploadWorking()
    {
        _apiClient.ReusableException = new HttpRequestException("down");
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 4 }));

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-reusable-document-offer]"), Is.Empty);
            Assert.That(cut.FindAll("[data-required-document-id] input[type='file']:not([capture])"), Has.Count.EqualTo(2));
        });
    }

    // A4 split: the documents step hands the picked file to the page, which uploads it; the page (its "Další") and the
    // step both follow the upload while it runs and once it finished.
    [Test]
    public void Step5_DocumentUpload_DisablesNextWhileItRuns()
    {
        _apiClient.DocumentUploadGate = new TaskCompletionSource();
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 4 }));
        var cut = Render();
        var inputId = cut.Find($"article[data-required-document-id='{ConsentDocumentId}'] input[type='file']").Id;
        var input = cut.FindComponents<InputFile>().Single(i =>
            i.Instance.AdditionalAttributes != null
            && i.Instance.AdditionalAttributes.TryGetValue("id", out var id)
            && Equals(id?.ToString(), inputId));

        // Not awaited: the upload waits for the gate.
        _ = cut.InvokeAsync(() => input.Instance.OnChange.InvokeAsync(
            new InputFileChangeEventArgs(new[] { new FakeBrowserFile("souhlas.pdf", "application/pdf", 1024) })));

        cut.WaitForAssertion(() =>
        {
            Assert.That(cut.Find("[data-wizard-next]").HasAttribute("disabled"), Is.True);
            Assert.That(cut.FindAll($"[data-uploading-document='{ConsentDocumentId}']"), Has.Count.EqualTo(1));
        });

        cut.InvokeAsync(() => _apiClient.DocumentUploadGate.SetResult());
        cut.WaitForAssertion(() =>
        {
            Assert.That(cut.Find("[data-upload-announcement]").TextContent, Does.Contain("souhlas.pdf"));
            Assert.That(cut.Find("[data-wizard-next]").HasAttribute("disabled"), Is.False);
            Assert.That(cut.FindAll("[data-uploading-document]"), Is.Empty);
        });
    }

    [Test]
    public void Step5_DocumentUpload_UsesExistingDraftApplication_WhenPresent()
    {
        var existingApplicationId = Guid.Parse("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee");
        _wizardState.SetState(CreateValidState(s => s with
        {
            CurrentStep = 4,
            DraftApplicationId = existingApplicationId
        }));

        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        BrowserFiles.Select(cut, $"article[data-required-document-id='{InsuranceCardDocumentId}']",
            new FakeBrowserFile("pojistenec.png", "image/png", 2048));

        Assert.That(_apiClient.CreateApplicationCallCount, Is.EqualTo(0));
        Assert.That(_apiClient.DocumentUploadCalled, Is.True);
        Assert.That(_apiClient.LastDocumentApplicationId, Is.EqualTo(existingApplicationId));
        Assert.That(_apiClient.LastRequiredDocumentId, Is.EqualTo(InsuranceCardDocumentId));
    }

    // Audit P4: a mistaken upload could neither be removed nor replaced; the server now replaces the earlier document of
    // an unsent draft (D-048), so the wizard says so and the upload area is labelled as a replacement.
    [Test]
    public void Step5_UploadedDocument_OffersReplacingIt()
    {
        _wizardState.SetState(CreateValidState(s => s with
        {
            CurrentStep = 4,
            UploadedDocuments = new Dictionary<Guid, ApplicationWizardUploadedDocument>
            {
                [ConsentDocumentId] = new(ConsentDocumentId, Guid.NewGuid(), "souhlas.pdf", ApplicationDocumentStatus.PendingReview, TestClock.PragueJustAfterMidnight.UtcDateTime)
            }
        }));
        var cut = Render();

        var uploaded = cut.Find($"article[data-required-document-id='{ConsentDocumentId}']");
        Assert.That(uploaded.TextContent, Does.Contain("souhlas.pdf"));
        Assert.That(uploaded.QuerySelector("[data-replace-document-hint]")!.TextContent, Does.Contain("původní se nahradí"));
        Assert.That(uploaded.TextContent, Does.Contain("Nahradit jiným souborem"));

        var notUploaded = cut.Find($"article[data-required-document-id='{InsuranceCardDocumentId}']");
        Assert.That(notUploaded.QuerySelector("[data-replace-document-hint]"), Is.Null);
        Assert.That(notUploaded.TextContent, Does.Contain("Nahrát dokument"));
        Assert.That(notUploaded.TextContent, Does.Not.Contain("Nahradit jiným souborem"));
    }

    [Test]
    public void Step5_SelectingAnotherFile_ForAnUploadedDocument_UploadsItAndRecordsTheReplacement()
    {
        _wizardState.SetState(CreateValidState(s => s with
        {
            CurrentStep = 4,
            DraftApplicationId = Guid.Parse("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee"),
            UploadedDocuments = new Dictionary<Guid, ApplicationWizardUploadedDocument>
            {
                [ConsentDocumentId] = new(ConsentDocumentId, Guid.NewGuid(), "souhlas.pdf", ApplicationDocumentStatus.PendingReview, TestClock.PragueJustAfterMidnight.UtcDateTime)
            }
        }));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        BrowserFiles.Select(cut, $"article[data-required-document-id='{ConsentDocumentId}']",
            new FakeBrowserFile("spravny-souhlas.pdf", "application/pdf", 1024));

        Assert.That(_apiClient.LastRequiredDocumentId, Is.EqualTo(ConsentDocumentId));
        Assert.That(_apiClient.LastDocumentFileName, Is.EqualTo("spravny-souhlas.pdf"));
        Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardUploadedDocumentAction>().Single().Document.RequiredDocumentId,
            Is.EqualTo(_apiClient.UploadDocumentResult.RequiredDocumentId));
    }

    // Kept here as the step's "Další" → errors test; the rule itself is also a unit test (ApplicationWizardValidatorTests).
    [Test]
    public void ValidateStep5_BlocksNext_WhenRequiredDocumentNotUploaded()
    {
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 4 }));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        // Click Next without uploading the required document
        cut.Find("button.bg-primary").Click();

        // Should show validation errors, not advance
        var errorAction = _dispatcher.DispatchedActions.OfType<SetApplicationWizardValidationErrorsAction>().FirstOrDefault();
        Assert.That(errorAction, Is.Not.Null);
        Assert.That(errorAction!.Errors.Any(e => e.Key.Contains(ConsentDocumentId.ToString())), Is.True);
        Assert.That(errorAction.Errors.Any(e => e.Value.Contains("povinný")), Is.True);
    }

    [Test]
    public void ValidateStep5_AllowsNext_WhenRequiredDocumentUploaded()
    {
        _wizardState.SetState(CreateValidState(s => s with
        {
            CurrentStep = 4,
            UploadedDocuments = new Dictionary<Guid, ApplicationWizardUploadedDocument>
            {
                [ConsentDocumentId] = new(ConsentDocumentId, Guid.NewGuid(), "souhlas.pdf", ApplicationDocumentStatus.PendingReview, TestClock.PragueJustAfterMidnight.UtcDateTime)
            }
        }));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("button.bg-primary").Click();

        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<ClearApplicationWizardValidationErrorsAction>());
        Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardStepAction>().Any(a => a.Step == ApplicationWizardSteps.Review), Is.True);
    }

    [Test]
    public void ValidateStep5_AllowsNext_WhenOnlyOptionalDocumentsNotUploaded()
    {
        // Only optional document (InsuranceCard) not uploaded - should still advance
        _apiClient.RequiredDocumentsResult = new List<RequiredDocumentResponse>
        {
            new()
            {
                Id = InsuranceCardDocumentId,
                CampId = TestCampId,
                Name = "Kopie kartičky pojištěnce",
                SubmissionRequired = false,
                AllowedFileTypes = ["png", "jpg", "pdf"]
            }
        };
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 4 }));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("button.bg-primary").Click();

        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<ClearApplicationWizardValidationErrorsAction>());
        Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardStepAction>().Any(a => a.Step == ApplicationWizardSteps.Review), Is.True);
    }
    // ---- B-066: removing an uploaded document of the unsent draft ----

    private static readonly Guid DraftId = Guid.Parse("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee");
    private static readonly Guid UploadedConsentId = Guid.Parse("12121212-1212-1212-1212-121212121212");

    private void SetDraftWithUploadedConsent() =>
        _wizardState.SetState(CreateValidState(s => s with
        {
            CurrentStep = 4,
            DraftApplicationId = DraftId,
            UploadedDocuments = new Dictionary<Guid, ApplicationWizardUploadedDocument>
            {
                [ConsentDocumentId] = new(ConsentDocumentId, UploadedConsentId, "souhlas.pdf", ApplicationDocumentStatus.PendingReview, TestClock.PragueJustAfterMidnight.UtcDateTime)
            }
        }));

    [Test]
    public void Step5_UploadedDocument_OffersRemovingIt_ANotUploadedOneDoesNot()
    {
        SetDraftWithUploadedConsent();
        var cut = Render();

        var remove = cut.Find($"[data-remove-document='{ConsentDocumentId}']");
        Assert.That(remove.TextContent, Does.Contain("Odebrat"));
        Assert.That(remove.TextContent, Does.Contain("dokument Souhlas zákonného zástupce"), "the screen reader hears which document");
        Assert.That(remove.HasAttribute("disabled"), Is.False);
        Assert.That(cut.FindAll($"[data-remove-document='{InsuranceCardDocumentId}']"), Is.Empty);
    }

    [Test]
    public void Step5_Remove_DeletesTheDocumentOfTheDraft_AndForgetsTheUpload()
    {
        SetDraftWithUploadedConsent();
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find($"[data-remove-document='{ConsentDocumentId}']").Click();

        Assert.That(_apiClient.DeletedDocuments, Is.EqualTo(new[] { (DraftId, UploadedConsentId) }));
        Assert.That(_dispatcher.DispatchedActions.OfType<RemoveApplicationWizardUploadedDocumentAction>().Single().RequiredDocumentId,
            Is.EqualTo(ConsentDocumentId));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void Step5_RemovingAFileFromANewlyLinkedDraft_FirstSavesTheConfirmedProfile(bool saveSucceeds)
    {
        SetDraftWithUploadedConsent();
        _wizardState.SetState(_wizardState.Value with
        {
            Profile = new() { ChildProfileId = Guid.NewGuid(), DocumentsConfirmed = true, ConfirmedDraftVersion = 2 }
        });
        if (!saveSucceeds) _apiClient.ChildPutException = ApiErrorResponses.ServiceError(409, "Přihláška se změnila.");
        var cut = Render();

        cut.Find($"[data-remove-document='{ConsentDocumentId}']").Click();

        Assert.That(_apiClient.ChildPutCalled, Is.True);
        Assert.That(_apiClient.DeletedDocuments, Has.Count.EqualTo(saveSucceeds ? 1 : 0));
    }

    [Test]
    public async Task Step5_CannotSkipWhileTheRequiredDocumentIsBeingRemoved()
    {
        SetDraftWithUploadedConsent();
        _apiClient.DeleteDocumentGate = new TaskCompletionSource();
        var cut = Render();
        var step = cut.FindComponent<WizardDocumentsStep>().Instance;
        var removing = cut.InvokeAsync(() => step.OnRemoveDocument.InvokeAsync(ConsentDocumentId));
        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-wizard-next]").HasAttribute("disabled"), Is.True));
        _dispatcher.DispatchedActions.Clear();

        await cut.InvokeAsync(() => step.OnSkip.InvokeAsync());
        Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardStepAction>(), Is.Empty);
        _apiClient.DeleteDocumentGate.SetResult();
        await removing;
    }

    [Test]
    public void Step5_RemoveFailure_KeepsTheDocumentAndSaysWhy()
    {
        _apiClient.DeleteDocumentException = new ApiException<ProblemDetails>(
            "Conflict", 409, "", null!, new ProblemDetails { Detail = "Dokument odeslané přihlášky nelze odebrat." }, null!);
        SetDraftWithUploadedConsent();
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find($"[data-remove-document='{ConsentDocumentId}']").Click();

        Assert.That(_dispatcher.DispatchedActions.OfType<RemoveApplicationWizardUploadedDocumentAction>(), Is.Empty);
        cut.WaitForAssertion(() => Assert.That(
            cut.Find($"article[data-required-document-id='{ConsentDocumentId}']").TextContent,
            Does.Contain("Dokument odeslané přihlášky nelze odebrat.")));
    }

    [Test]
    public void Step5_WhileRemoving_TheButtonAndNextAreDisabled()
    {
        _apiClient.DeleteDocumentGate = new TaskCompletionSource();
        SetDraftWithUploadedConsent();
        var cut = Render();

        cut.Find($"[data-remove-document='{ConsentDocumentId}']").Click();

        cut.WaitForAssertion(() =>
        {
            var remove = cut.Find($"[data-remove-document='{ConsentDocumentId}']");
            Assert.That(remove.HasAttribute("disabled"), Is.True);
            Assert.That(remove.TextContent, Does.Contain("Odebírání…"));
            Assert.That(cut.Find("button.bg-primary").HasAttribute("disabled"), Is.True, "„Další“ waits for the removal");
        });
    }
    // ---- the issue date of a type with a validity (D-138) ----

    private void ConsentNeedsAnIssueDate(int? validityMonths = 12)
    {
        var documents = RequiredDocuments();
        documents[0].RequiresIssueDate = true;
        documents[0].ValidityMonths = validityMonths;
        _apiClient.RequiredDocumentsResult = documents;
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 4 }));
    }

    [Test]
    public void Step5_ATypeWithAValidity_AsksForTheDateFirst_AndOffersTheFileOnlyAfterIt()
    {
        ConsentNeedsAnIssueDate();
        var cut = Render();

        var consent = cut.Find($"article[data-required-document-id='{ConsentDocumentId}']");
        Assert.Multiple(() =>
        {
            Assert.That(consent.QuerySelector($"[data-issue-date-required-document-id='{ConsentDocumentId}']"), Is.Not.Null);
            Assert.That(consent.QuerySelector("input[type='file']"), Is.Null, "the date decides whether the document is valid, so it comes before the file");
            Assert.That(consent.TextContent, Does.Contain("Platnost počítáme 12 měsíců od data vystavení."));
            Assert.That(cut.Find($"article[data-required-document-id='{InsuranceCardDocumentId}'] input[type='file']"), Is.Not.Null, "a type without a validity is as before");
        });

        cut.Find($"[data-issue-date-required-document-id='{ConsentDocumentId}'] input[type='date']").Change("2026-02-01");

        Assert.That(cut.Find($"article[data-required-document-id='{ConsentDocumentId}'] input[type='file']"), Is.Not.Null);
    }

    [Test]
    public void Step5_TheIssueDate_GoesWithTheUpload_AsThePlainDay()
    {
        ConsentNeedsAnIssueDate();
        var cut = Render();
        cut.Find($"[data-issue-date-required-document-id='{ConsentDocumentId}'] input[type='date']").Change("2026-02-01");

        BrowserFiles.Select(cut, $"article[data-required-document-id='{ConsentDocumentId}']",
            new FakeBrowserFile("souhlas.pdf", "application/pdf", 1024));

        Assert.That(_apiClient.DocumentUploadCalled, Is.True);
        Assert.That(_apiClient.LastDocumentIssuedOn!.Value.ToString("s"), Is.EqualTo("2026-02-01T00:00:00"));
    }

    [Test]
    public void Step5_ATypeWithoutAValidity_SendsNoDate()
    {
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 4 }));
        var cut = Render();

        BrowserFiles.Select(cut, $"article[data-required-document-id='{ConsentDocumentId}']",
            new FakeBrowserFile("souhlas.pdf", "application/pdf", 1024));

        Assert.That(_apiClient.DocumentUploadCalled, Is.True);
        Assert.That(_apiClient.LastDocumentIssuedOn, Is.Null);
    }

    [Test]
    public async Task CustomFieldUpload_DoesNotTakeTheNextFileFromAnotherDraft()
    {
        var context = new ApplicationWizardContext(_apiClient, _dispatcher);
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        context.CustomFields.Add(new() { Id = first, FieldType = CustomFieldType.File });
        context.CustomFields.Add(new() { Id = second, FieldType = CustomFieldType.File });
        context.SelectedCustomFieldFiles[first] = new([1], "first.pdf", "application/pdf");
        _apiClient.CustomFieldUploadGate = new TaskCompletionSource();
        var upload = context.UploadCustomFieldFilesAsync(DraftId);
        Assert.That(_apiClient.CustomFieldFileUploadCalled, Is.True);
        Assert.That(_apiClient.LastCustomFieldDraftOnly, Is.True);
        context.ForgetDraftFiles();
        context.SelectedCustomFieldFiles[second] = new([2], "second.pdf", "application/pdf");
        _apiClient.CustomFieldUploadGate.SetResult();
        await upload;
        Assert.That(_apiClient.ApiCallSequence.Count(call => call == "FilePOSTAsync"), Is.EqualTo(1));
    }

    [Test]
    public async Task DocumentWritesInOneWizard_DoNotRaceForTheSameDraftVersion()
    {
        var context = new Tabormat.Frontend.Components.Parent.ApplicationWizard.ApplicationWizardContext(_apiClient, _dispatcher);
        context.RequiredDocuments.AddRange(RequiredDocuments());
        _apiClient.DocumentUploadGate = new TaskCompletionSource();
        var upload = context.UploadDocumentAsync(ConsentDocumentId, [new FakeBrowserFile("souhlas.pdf", "application/pdf", 1024)],
            () => Task.FromResult<Guid?>(DraftId), _ => { });
        var removal = context.RemoveDocumentAsync(Guid.NewGuid(), DraftId, UploadedConsentId, () => Task.FromResult<Guid?>(DraftId), () => { });
        Assert.That(_apiClient.DocumentUploadCalled, Is.True);
        Assert.That(_apiClient.DeletedDocuments, Is.Empty);
        _apiClient.DocumentUploadGate.SetResult();
        await Task.WhenAll(upload, removal);
        Assert.That(_apiClient.DeletedDocuments, Is.EqualTo(new[] { (DraftId, UploadedConsentId) }));
    }

    [Test]
    public async Task QueuedUpload_KeepsTheSelectedFileWhenTheStepLeavesTheDom()
    {
        var context = new ApplicationWizardContext(_apiClient, _dispatcher);
        context.RequiredDocuments.AddRange(RequiredDocuments());
        _apiClient.DeleteDocumentGate = new TaskCompletionSource();
        var removal = context.RemoveDocumentAsync(ConsentDocumentId, DraftId, UploadedConsentId, () => Task.FromResult<Guid?>(DraftId), () => { });
        var file = new FakeBrowserFile("soubor.pdf", "application/pdf", 1024);
        var upload = context.UploadDocumentAsync(InsuranceCardDocumentId, [file], () => Task.FromResult<Guid?>(DraftId), _ => { });
        Assert.That(_apiClient.DocumentUploadCalled, Is.False);
        file.Detached = true;
        _apiClient.DeleteDocumentGate.SetResult();
        await Task.WhenAll(removal, upload);
        Assert.That(_apiClient.DocumentUploadCalled, Is.True);
    }

    [Test]
    public async Task StartingAnotherDraft_IgnoresLateUploadAndRemovalOfTheFirstChild()
    {
        var context = new Tabormat.Frontend.Components.Parent.ApplicationWizard.ApplicationWizardContext(_apiClient, _dispatcher);
        context.RequiredDocuments.AddRange(RequiredDocuments());
        var uploaded = new List<ApplicationWizardUploadedDocument>();
        var removed = false;
        _apiClient.DocumentUploadGate = new TaskCompletionSource();
        _apiClient.DeleteDocumentGate = new TaskCompletionSource();
        var upload = context.UploadDocumentAsync(ConsentDocumentId, [new FakeBrowserFile("souhlas.pdf", "application/pdf", 1024)],
            () => Task.FromResult<Guid?>(DraftId), uploaded.Add);
        var removal = context.RemoveDocumentAsync(Guid.NewGuid(), DraftId, UploadedConsentId, () => Task.FromResult<Guid?>(DraftId), () => removed = true);
        Assert.That(upload.IsCompleted || removal.IsCompleted, Is.False);

        context.ForgetDraftFiles();
        context.DocumentIssueDates[ConsentDocumentId] = new DateOnly(2026, 2, 1);
        _apiClient.DocumentUploadGate.SetResult();
        _apiClient.DeleteDocumentGate.SetResult();
        await Task.WhenAll(upload, removal);

        Assert.Multiple(() =>
        {
            Assert.That(uploaded, Is.Empty);
            Assert.That(removed, Is.False);
            Assert.That(context.DocumentIssueDates.ContainsKey(ConsentDocumentId), Is.True);
        });
    }

    [Test]
    public async Task TheContext_RefusesAFileOfATypeThatAsksForTheDate_WhenNoDateIsEntered()
    {
        // The step hides the file input until the date is in; the context is the second line of defence if a file arrives anyway.
        var documents = RequiredDocuments();
        documents[0].RequiresIssueDate = true;
        documents[0].ValidityMonths = 12;
        var context = new Tabormat.Frontend.Components.Parent.ApplicationWizard.ApplicationWizardContext(_apiClient, _dispatcher);
        context.RequiredDocuments.AddRange(documents);
        var uploaded = new List<ApplicationWizardUploadedDocument>();

        await context.UploadDocumentAsync(
            ConsentDocumentId, [new FakeBrowserFile("souhlas.pdf", "application/pdf", 1024)], () => Task.FromResult<Guid?>(Guid.NewGuid()), uploaded.Add);

        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.DocumentUploadCalled, Is.False);
            Assert.That(uploaded, Is.Empty);
            Assert.That(context.DocumentUploadErrors[ConsentDocumentId], Is.EqualTo("Nejdřív zadejte datum vystavení dokumentu."));
        });
    }

    [Test]
    public void Step5_AnUploadedDocumentWhoseValidityEndsBeforeTheEvent_SaysSo_AndAsksForANewerOne()
    {
        ConsentNeedsAnIssueDate();
        _wizardState.SetState(CreateValidState(s => s with
        {
            CurrentStep = 4,
            UploadedDocuments = new Dictionary<Guid, ApplicationWizardUploadedDocument>
            {
                [ConsentDocumentId] = new(ConsentDocumentId, Guid.NewGuid(), "souhlas.pdf", ApplicationDocumentStatus.PendingReview,
                    TestClock.PragueJustAfterMidnight.UtcDateTime, IssuedOn: new DateTime(2025, 1, 1), Validity: DocumentValidityState.Expired)
            }
        }));
        var cut = Render();

        var consent = cut.Find($"article[data-required-document-id='{ConsentDocumentId}']");
        Assert.Multiple(() =>
        {
            Assert.That(consent.QuerySelector($"[data-document-expired='{ConsentDocumentId}']")!.TextContent, Does.Contain("Platnost tohoto dokumentu končí před koncem akce. Nahrajte novější."));
            Assert.That(consent.QuerySelector($"[data-issue-date-required-document-id='{ConsentDocumentId}']"), Is.Not.Null, "the newer document has its own date");
        });
    }
}
