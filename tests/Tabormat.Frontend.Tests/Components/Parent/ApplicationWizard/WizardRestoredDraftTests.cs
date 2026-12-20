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

namespace Tabormat.Frontend.Tests.Components.Parent.ApplicationWizard;

/// <summary>
/// B-023 through the page: the wizard continues the parent's unsent draft of the camp (WizardRestoredDraft says so on the
/// first step) and „Začít znovu“ deletes it.
/// </summary>
[TestFixture]
public class WizardRestoredDraftTests : ApplicationWizardTestBase
{
    private static readonly Guid DraftId = Guid.Parse("d1d1d1d1-0000-0000-0000-000000000001");

    private static ParentApplicationListItemResponse Mine(Guid id, ApplicationStatus status = ApplicationStatus.New, DateTime? submittedAt = null) =>
        new() { ApplicationId = id, CampId = TestCampId, Status = status, SubmittedAt = submittedAt };

    private void GiveTheParentADraft()
    {
        _apiClient.MyApplications = [Mine(DraftId)];
        _apiClient.MyApplications[0].DraftVersion = 73;
        _apiClient.DraftChild = new GetChildInfoResponse { FirstName = "Jan", LastName = "Novák" };
        _apiClient.DraftDocuments =
        [
            new ApplicationDocumentListItemResponse
            {
                Id = Guid.NewGuid(), RequiredDocumentId = ConsentDocumentId, FileName = "souhlas.pdf", Status = ApplicationDocumentStatus.PendingReview,
            },
        ];
    }

    private RestoreApplicationWizardDraftAction? Restored()
        => _dispatcher.DispatchedActions.OfType<RestoreApplicationWizardDraftAction>().SingleOrDefault();

    [Test]
    public void WithoutADraft_TheWizardStartsEmpty()
    {
        var cut = Render();

        Assert.That(_apiClient.MyApplicationsQuery, Is.EqualTo(((Guid?)TestCampId, "createdAt")), "the camp's applications, newest first");
        Assert.That(Restored(), Is.Null);
        Assert.That(cut.FindAll("[data-restored-draft]"), Is.Empty);
    }

    [Test]
    public void AnOpenDraft_IsRestoredIntoTheStore_AndTheFirstStepSaysSo()
    {
        GiveTheParentADraft();

        var cut = Render();

        var restored = Restored()!.Restored;
        Assert.Multiple(() =>
        {
            Assert.That(restored.DraftApplicationId, Is.EqualTo(DraftId), "uploads and the submission go into the draft");
            Assert.That(restored.DraftVersion, Is.EqualTo(73));
            Assert.That(restored.FirstName, Is.EqualTo("Jan"));
            Assert.That(restored.UploadedDocuments.Keys, Is.EqualTo(new[] { ConsentDocumentId }));
            Assert.That(restored.CurrentStep, Is.EqualTo(0));
        });
        var notice = cut.Find("[data-restored-draft]");
        Assert.That(notice.TextContent, Does.Contain("Pokračujete v rozpracované přihlášce"));
        Assert.That(notice.QuerySelector("[data-start-over]")!.TextContent, Does.Contain("Začít znovu"));
        Assert.That(_apiClient.CreateApplicationCalled, Is.False, "no new draft is started");
    }

    [Test]
    public void SubmittedAndCancelledApplications_AreNotContinued()
    {
        _apiClient.MyApplications =
        [
            Mine(Guid.NewGuid(), ApplicationStatus.New, new DateTime(2026, 5, 1, 8, 0, 0, DateTimeKind.Utc)),
            Mine(Guid.NewGuid(), ApplicationStatus.Cancelled),
        ];

        var cut = Render();

        Assert.That(Restored(), Is.Null);
        Assert.That(_apiClient.DraftReads, Is.Empty);
        Assert.That(cut.FindAll("[data-restored-draft]"), Is.Empty);
    }

    // „Pokračovat v přihlášce“ in the detail of an older draft opens that one, not the newest.
    [Test]
    public void TheDraftOfTheLink_IsTheOneContinued()
    {
        var older = Guid.NewGuid();
        _apiClient.MyApplications = [Mine(DraftId), Mine(older)];
        _ctx.Services.GetRequiredService<NavigationManager>().NavigateTo($"/parent/camps/{TestCampId}/apply?draft={older}");

        Render();

        Assert.That(_apiClient.DraftReads, Is.EqualTo(new[] { older }));
        Assert.That(Restored()!.Restored.DraftApplicationId, Is.EqualTo(older));
    }

    [Test]
    public void AClosedCamp_DoesNotLookForADraft()
    {
        GiveTheParentADraft();
        _apiClient.CampDetailResult = CreateCamp(c => c.IsRegistrationOpen = false);

        Render();

        Assert.That(_apiClient.MyApplicationsQuery, Is.Null);
        Assert.That(Restored(), Is.Null);
    }

    // The draft cannot be read: the wizard starts empty as before B-023 instead of failing.
    [Test]
    public void ADraftThatCannotBeRead_LeavesTheWizardEmpty()
    {
        GiveTheParentADraft();
        _apiClient.DraftChildException = new HttpRequestException("offline");

        var cut = Render();

        Assert.That(Restored(), Is.Null);
        Assert.That(cut.FindAll("[data-restored-draft]"), Is.Empty);
        Assert.That(cut.FindAll("[data-wizard-load-error]"), Is.Empty);
    }

    [Test]
    public void StartOver_AsksFirst_ThenDeletesTheDraftAndEmptiesTheWizard()
    {
        GiveTheParentADraft();
        var cut = Render();

        cut.Find("[data-start-over]").Click();
        var dialog = cut.Find("[role='dialog']");
        Assert.That(dialog.TextContent, Does.Contain("Začít znovu?"));
        Assert.That(dialog.TextContent, Does.Contain("smaže i s nahranými dokumenty"));
        Assert.That(_apiClient.DeletedDrafts, Is.Empty, "nothing is deleted before the confirmation");

        cut.FindAll("[role='dialog'] button").First(b => b.TextContent.Trim() == "Smazat a začít znovu").Click();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-restored-draft]"), Is.Empty));
        Assert.That(_apiClient.DeletedDrafts, Is.EqualTo(new[] { DraftId }));
        Assert.That(_dispatcher.DispatchedActions.OfType<StartApplicationWizardOverAction>().Count(), Is.EqualTo(1));
    }

    [Test]
    public void StartOver_Kept_DeletesNothing()
    {
        GiveTheParentADraft();
        var cut = Render();

        cut.Find("[data-start-over]").Click();
        cut.FindAll("[role='dialog'] button").First(b => b.TextContent.Trim() == "Ponechat").Click();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[role='dialog']"), Is.Empty));
        Assert.That(_apiClient.DeletedDrafts, Is.Empty);
        Assert.That(cut.FindAll("[data-restored-draft]"), Has.Count.EqualTo(1));
    }

    [Test]
    public void StartOver_Failing_KeepsTheDraftAndSaysWhy()
    {
        GiveTheParentADraft();
        _apiClient.DeleteDraftException = new HttpRequestException("offline");
        var cut = Render();

        cut.Find("[data-start-over]").Click();
        cut.FindAll("[role='dialog'] button").First(b => b.TextContent.Trim() == "Smazat a začít znovu").Click();

        cut.WaitForAssertion(() => Assert.That(_notificationService.LastErrorMessage, Is.EqualTo("Nepodařilo se připojit k serveru.")));
        Assert.That(_dispatcher.DispatchedActions.OfType<StartApplicationWizardOverAction>(), Is.Empty);
        Assert.That(cut.FindAll("[data-restored-draft]"), Has.Count.EqualTo(1));
    }

    // Already gone (deleted or sent from another tab): nothing to delete, the wizard starts over.
    [Test]
    public void StartOver_DraftAlreadyGone_StartsOver()
    {
        GiveTheParentADraft();
        _apiClient.DeleteDraftException = new ApiException("Not Found", 404, "", null!, null);
        var cut = Render();

        cut.Find("[data-start-over]").Click();
        cut.FindAll("[role='dialog'] button").First(b => b.TextContent.Trim() == "Smazat a začít znovu").Click();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-restored-draft]"), Is.Empty));
        Assert.That(_notificationService.ErrorMessages, Is.Empty);
        Assert.That(_dispatcher.DispatchedActions.OfType<StartApplicationWizardOverAction>().Count(), Is.EqualTo(1));
    }
}
