using Bunit;
using Tabormat.Frontend.Store.ApplicationWizard;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using static Tabormat.Frontend.Tests.TestDoubles.ApplicationWizardTestData;
using ApplicationWizardSteps = Tabormat.Frontend.Components.Parent.ApplicationWizard.ApplicationWizardSteps;

namespace Tabormat.Frontend.Tests.Components.Parent.ApplicationWizard;

[TestFixture]
public class WizardChildProfileTests : ApplicationWizardTestBase
{
    private static ChildProfileDto Child(string name) => new()
    {
        Id = Guid.NewGuid(), FirstName = name, LastName = "Testovací", Nationality = "SK", Gender = Gender.Other,
        DateOfBirth = new DateTime(2016, 3, 10)
    };

    private static ApplicationWizardState WithDocument()
    {
        var id = Guid.NewGuid();
        return new ApplicationWizardState
        {
            DraftApplicationId = Guid.NewGuid(), DraftVersion = 42,
            UploadedDocuments = new() { [id] = new(id, Guid.NewGuid(), "test.pdf", ApplicationDocumentStatus.PendingReview, DateTime.UtcNow) }
        };
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task SensitiveProfileResponse_IsIgnoredAfterLeavingOrForgettingDraft(bool dispose)
    {
        var child = Child("Jana");
        _apiClient.Children.Profiles.Add(child);
        _apiClient.Prefill = new() { SourceApplicationId = Guid.NewGuid(), AvailableSensitiveFields = [ApplicationFieldCatalog.ChildHealthRestrictions] };
        _apiClient.SensitivePrefillGate = new TaskCompletionSource();
        var cut = Render();
        cut.Find("[data-profile-picker] select").Change(child.Id.ToString());
        cut.Find("[role=dialog] input[type=checkbox]").Change(true);
        var component = cut.FindComponent<Tabormat.Frontend.Components.Parent.ApplicationWizard.WizardChildProfiles>();
        var pending = cut.Find("[data-confirm]").ClickAsync(new());
        if (dispose)
        {
            _wizardState.SetState(_wizardState.Value with { CurrentStep = ApplicationWizardSteps.Guardians });
            cut.Render();
        }
        else await cut.InvokeAsync(() => component.Instance.Wizard.ForgetDraftFiles());
        await cut.InvokeAsync(() => _apiClient.SensitivePrefillGate.SetResult());
        await pending;
        Assert.That(_dispatcher.DispatchedActions.OfType<ChooseChildProfileAction>(), Is.Empty);
    }

    [Test]
    public void DocumentOnlyDraftRequiresConfirmationEvenForTheFirstChoice()
    {
        var first = Child("Jana");
        var second = Child("Petr");
        _apiClient.Children.Profiles.AddRange([first, second]);
        var state = WithDocument();
        _wizardState.SetState(state);
        var cut = Render();
        cut.Find("[data-profile-picker] select").Change(second.Id.ToString());
        Assert.That(cut.Find("[data-confirm]").HasAttribute("disabled"), Is.True);
        cut.Find("[role=dialog] input[type=checkbox]").Change(true);
        cut.Find("[data-confirm]").Click();
        var action = _dispatcher.DispatchedActions.OfType<ChooseChildProfileAction>().Single();
        Assert.That(ApplicationWizardProfile.Apply(state, action with { DocumentsConfirmed = false }), Is.SameAs(state));
        var chosen = ApplicationWizardProfile.Apply(state, action);
        Assert.That(chosen.Profile!.ChildProfileId, Is.EqualTo(second.Id));
        Assert.That(chosen.Profile.ConfirmedDraftVersion, Is.EqualTo(42));
        Assert.That(chosen.UploadedDocuments, Has.Count.EqualTo(1));
        Assert.That(ApplicationWizardProfile.Apply(chosen, action with { Child = first }), Is.SameAs(chosen));
        var other = ApplicationWizardDraft.StartOver(chosen);
        Assert.That(other.DraftApplicationId, Is.Null);
        Assert.That(other.UploadedDocuments, Is.Empty);
        Assert.That(ApplicationWizardProfile.Apply(other, action with { Child = first }).FirstName, Is.EqualTo(first.FirstName));
    }

    [Test]
    public void ProfileFillsVisibleFieldsOnlyAndNeverOverwritesAnAnswerOrConsent()
    {
        var hidden = ApplicationFieldModes.FromResponse(new Dictionary<string, ApplicationFieldMode>
        {
            [ApplicationFieldCatalog.ChildGender] = ApplicationFieldMode.Hidden,
            [ApplicationFieldCatalog.ChildHealthRestrictions] = ApplicationFieldMode.Hidden
        });
        var answered = Guid.NewGuid();
        var blank = Guid.NewGuid();
        var source = Guid.NewGuid();
        var state = new ApplicationWizardState
        {
            CustomFieldValues = new() { [answered] = new(answered, CustomFieldType.ShortText, "vlastní"), [blank] = new(blank, CustomFieldType.Number) },
            DataProcessingConsent = true, CampTermsConsent = true, OrganizerPrivacyPolicyConsent = true
        };
        var action = new ChooseChildProfileAction(Child("Jana"), new ChildPrefillResponse
        {
            SourceApplicationId = source,
            Sensitive = new() { HealthInsuranceCompanyOther = "Union", HealthRestrictions = "nepřenášet" },
            Answers = [new() { CustomFieldId = answered, FieldType = CustomFieldType.ShortText, StringValue = "staré" },
                new() { CustomFieldId = blank, FieldType = CustomFieldType.Number, NumberValue = 15 }]
        }, hidden, [new() { Id = answered, FieldType = CustomFieldType.ShortText }, new() { Id = blank, FieldType = CustomFieldType.Number }], false);
        var selected = ApplicationWizardProfile.Apply(state, action);
        var child = ApplicationWizardRequests.ChildInfo(selected, hidden);
        Assert.That(child.FirstName, Is.EqualTo("Jana"));
        Assert.That(child.Gender, Is.Null);
        Assert.That(child.Nationality, Is.EqualTo("SK"));
        Assert.That(child.HealthInsuranceCompanyOther, Is.EqualTo("Union"));
        Assert.That(child.HealthRestrictions, Is.Null);
        Assert.That(child.Profile!.SourceApplicationId, Is.EqualTo(source));
        Assert.That(selected.CustomFieldValues[answered].StringValue, Is.EqualTo("vlastní"));
        Assert.That(selected.CustomFieldValues[blank].NumberValue, Is.EqualTo(15));
        Assert.That(selected.ImportedAnswers, Is.EquivalentTo(new[] { blank }));
        Assert.That(selected.DataProcessingConsent || selected.CampTermsConsent || selected.OrganizerPrivacyPolicyConsent, Is.False);
        var confirmed = ApplicationWizardReducers.ConfirmProfile(selected, new(true));
        Assert.That(confirmed.NeedsProfileConfirmation, Is.False);
        Assert.That(ApplicationWizardReducers.ReduceSetChildFirstNameAction(confirmed, new("Jan")).NeedsProfileConfirmation, Is.True);
        Assert.That(ApplicationWizardReducers.ReduceRemoveApplicationWizardCustomFieldValueAction(confirmed, new(blank)).NeedsProfileConfirmation, Is.True);
    }

    [Test]
    public void DraftWithUnavailableProfiles_RetriesBeforeRestoringTheLinkedChild()
    {
        var draft = Guid.NewGuid();
        var saved = Child("Jana");
        _apiClient.MyApplications = [new() { ApplicationId = draft, CampId = TestCampId, Status = ApplicationStatus.New }];
        _apiClient.Children.Profiles.Add(saved);
        _apiClient.Children.Applications.Add(new() { ApplicationId = draft, ChildProfileId = saved.Id });
        _apiClient.ChildrenException = new HttpRequestException();
        var cut = Render();
        Assert.That(_dispatcher.DispatchedActions.OfType<RestoreApplicationWizardDraftAction>(), Is.Empty);
        Assert.That(cut.FindAll("[data-wizard-next]"), Is.Empty);

        _apiClient.ChildrenException = null;
        cut.Find("[data-retry-button]").Click();
        var restored = _dispatcher.DispatchedActions.OfType<RestoreApplicationWizardDraftAction>().Single().Restored;
        Assert.That(restored.Profile?.ChildProfileId, Is.EqualTo(saved.Id));
        Assert.That(restored.NeedsProfileConfirmation, Is.True);
    }

    [Test]
    public void DraftStillRequiresConfirmationAfterProfileDeletion()
    {
        var draft = Guid.NewGuid();
        var deleted = Guid.NewGuid();
        _apiClient.MyApplications = [new() { ApplicationId = draft, CampId = TestCampId, Status = ApplicationStatus.New }];
        _apiClient.DraftChild = new() { FirstName = "Uložená", LastName = "Testovací" };
        _apiClient.Children.Applications.Add(new() { ApplicationId = draft, DraftProfileId = deleted });
        Render();
        var state = _dispatcher.DispatchedActions.OfType<RestoreApplicationWizardDraftAction>().Single().Restored;
        Assert.That(state.Profile?.ChildProfileId, Is.EqualTo(deleted));
        Assert.That(state.NeedsProfileConfirmation, Is.True);
    }

    [Test]
    public void DraftUsesItsOwnLinkAndSnapshotEvenAfterProfileEdit()
    {
        var saved = Child("Změněná");
        var draft = Guid.NewGuid();
        var source = Guid.NewGuid();
        _apiClient.MyApplications = [new() { ApplicationId = draft, CampId = TestCampId, Status = ApplicationStatus.New }];
        _apiClient.DraftChild = new() { FirstName = "Uložená", LastName = "Testovací" };
        _apiClient.Children.Profiles.AddRange([Child("Jana"), saved]);
        _apiClient.Children.Applications.Add(new() { ApplicationId = draft, ChildProfileId = saved.Id, SourceApplicationId = source });
        Render();
        var state = _dispatcher.DispatchedActions.OfType<RestoreApplicationWizardDraftAction>().Single().Restored;
        Assert.That(state.FirstName, Is.EqualTo("Uložená"));
        Assert.That(state.Profile!.ChildProfileId, Is.EqualTo(saved.Id));
        Assert.That(state.Profile.SourceApplicationId, Is.EqualTo(source));
        Assert.That(state.NeedsProfileConfirmation, Is.True);
    }

    [Test]
    public void RestoredChildKeepsTheSavedCopyAndNeedsANewConfirmation()
    {
        var child = Child("Eva");
        var saved = new ApplicationWizardDraft.Saved(Guid.NewGuid(), new() { FirstName = "Původní", HealthInsuranceCompanyOther = "Union" },
            new(), new(), [], [], new() { ChildProfileId = child.Id });
        var restored = ApplicationWizardDraft.Restore(new() { ProfileConfirmed = true }, saved, []);
        Assert.That(ApplicationWizardProfile.CanChoose(restored), Is.False);
        Assert.That(restored.FirstName, Is.EqualTo("Původní"));
        Assert.That(restored.HealthInsuranceCompanyOther, Is.EqualTo("Union"));
        Assert.That(restored.Profile!.ChildProfileId, Is.EqualTo(child.Id));
        Assert.That(restored.NeedsProfileConfirmation, Is.True);
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = ApplicationWizardSteps.Review, Profile = restored.Profile }));
        var cut = Render();
        Assert.That(cut.Find("[data-wizard-next]").HasAttribute("disabled"), Is.True);
        cut.Find("[data-profile-confirmation] input[type=checkbox]").Change(true);
        Assert.That(_dispatcher.DispatchedActions.OfType<ConfirmChildProfileAction>().Single().Confirmed, Is.True);
    }
}
