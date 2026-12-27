using System.Text.Json;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Organizer.CampForm;
using Tabormat.Frontend.Store.CampCreate;
using Tabormat.Frontend.Store.CampEdit;
using Tabormat.Frontend.Store.CampForm;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using static Tabormat.Shared.Enums.ApplicationFieldMode;
using R = Tabormat.Frontend.Store.CampForm.CampFormReducers;

namespace Tabormat.Frontend.Tests.Store.CampForm;

/// <summary>
/// The step „Přihláška“ of the camp form in the store: the modes of the built-in fields, the organizer's questions of a
/// new camp, what of them goes to the API and back, and whether leaving the form would lose something.
/// </summary>
[TestFixture]
public class CampFormApplicationTests
{
    private static CampFormState Set(CampFormState state, string key, ApplicationFieldMode mode) =>
        R.ReduceSetCampFieldModeAction(state, new SetCampFieldModeAction(key, mode));

    private static CreateCustomFieldRequest Question(string label) => new() { FieldType = CustomFieldType.ShortText, Label = label };

    private static CampFormState WithQuestions(params string[] labels) =>
        labels.Aggregate(new CampFormState(), (state, label) => R.ReduceAddCampCustomFieldAction(state, new AddCampCustomFieldAction(Question(label))));

    private static string[] Labels(CampFormState state) => state.CustomFields.Select(q => q.Label).ToArray();

    // ===== Steps =====

    // The wizard frame, the store and the pages count the same steps: none is hard-coded anywhere else.
    [Test]
    public void EveryStepOfTheForm_HasItsPlaceInTheWizard()
    {
        Assert.That(CampFormSteps.WizardSteps, Has.Count.EqualTo(CampFormStep.Last + 1));
        Assert.That(CampFormSteps.WizardSteps[CampFormStep.Application].Title, Is.EqualTo("Přihláška"));
        Assert.That(CampFormSteps.WizardSteps[CampFormStep.Pricing].Title, Is.EqualTo("Cena"));
    }

    // ===== Modes =====

    [Test]
    public void NewCamp_StartsWithTheDefaultsOfTheCatalog_WithoutTheLockedFields()
    {
        var modes = new CampFormState().FieldModes;

        Assert.That(modes.Keys, Is.EquivalentTo(ApplicationFieldCatalog.All.Where(f => !f.IsLocked).Select(f => f.Key)));
        Assert.That(modes.All(m => ApplicationFieldCatalog.Find(m.Key)!.DefaultMode == m.Value), Is.True);
    }

    [Test]
    public void SettingAMode_ChangesOnlyThatField_AndNotThePreviousState()
    {
        var before = new CampFormState();

        var after = Set(before, ApplicationFieldCatalog.ChildGender, Hidden);

        Assert.Multiple(() =>
        {
            Assert.That(after.FieldModes.Where(m => before.FieldModes[m.Key] != m.Value).Select(m => m.Key), Is.EqualTo(new[] { ApplicationFieldCatalog.ChildGender }));
            Assert.That(before.FieldModes[ApplicationFieldCatalog.ChildGender], Is.EqualTo(Required));
        });
    }

    // Hiding the guardian and showing them again must not lose what the organizer set to the phone.
    [Test]
    public void AHiddenSection_HidesItsFields_AndShownAgainHasTheirModesBack()
    {
        var withPhone = Set(new CampFormState(), ApplicationFieldCatalog.PrimaryGuardianPhone, Optional);

        var hidden = Set(withPhone, ApplicationFieldCatalog.PrimaryGuardian, Hidden);
        var shown = Set(hidden, ApplicationFieldCatalog.PrimaryGuardian, Required);

        Assert.Multiple(() =>
        {
            Assert.That(hidden.Fields.IsHidden(ApplicationFieldCatalog.PrimaryGuardianPhone), Is.True);
            Assert.That(shown.Fields[ApplicationFieldCatalog.PrimaryGuardianPhone], Is.EqualTo(Optional));
        });
    }

    [Test]
    public void Consents_RoundTripEveryModeAndKeepTheSelectedRevisionUntilRemoved()
    {
        var settings = new CampConsentSettings
        {
            DataProcessing = Hidden, PrivacyPolicy = Optional, Terms = Required,
            Custom = [new(Guid.NewGuid(), Hidden), new(Guid.NewGuid(), Optional)]
        };
        var form = new CampFormState().WithCamp(new CampDetailResponse { ConsentSettings = settings, TermsText = "Podmínky" });
        form = form with { Saved = form.Input() };
        Assert.That(form.HasUnsavedChanges, Is.False);
        foreach (var request in new[] { form.ToCreateRequest().ConsentSettings!, form.ToUpdateRequest().ConsentSettings! })
        {
            Assert.That(request.DataProcessing, Is.EqualTo(Hidden));
            Assert.That(request.PrivacyPolicy, Is.EqualTo(Optional));
            Assert.That(request.Terms, Is.EqualTo(Required));
            Assert.That(request.Custom, Is.EqualTo(settings.Custom));
        }
        var changed = R.ReduceSetCampCustomConsentsAction(form, new([]));
        Assert.That(changed.HasUnsavedChanges, Is.True);
        Assert.That(changed.ToUpdateRequest().ConsentSettings!.Custom, Is.Empty);
        Assert.That(R.ReduceSetCampCustomConsentsAction(changed, new(settings.Custom!.ToList())).HasUnsavedChanges, Is.False);
        Assert.That((form with { TermsMode = Hidden }).ToUpdateRequest().TermsText, Is.EqualTo("Podmínky"));
    }

    [TestCase(Required, Hidden, true)]
    [TestCase(Optional, Hidden, true)]
    [TestCase(Hidden, Optional, false)]
    [TestCase(Hidden, Hidden, true)]
    public void OpeningReadiness_UsesOnlyEnabledWording_NotTheSelfDepartureText(ApplicationFieldMode processing, ApplicationFieldMode policy, bool ready)
    {
        var form = new CampFormState
        {
            DataProcessingMode = processing, PrivacyPolicyMode = policy,
            ConsentTexts = new() { DataProcessingText = "Ukázkové znění" },
            Readiness = new() { Conditions = [new() { Condition = RegistrationCondition.ConsentTexts }] }
        };
        Assert.That(form.OpeningReadiness!.CanOpen, Is.EqualTo(ready));
        form.Readiness.Conditions.Add(new() { Condition = RegistrationCondition.PrivacyPolicy });
        Assert.That(form.OpeningReadiness!.CanOpen, Is.False, "the published policy is always required");
    }

    // ===== To the API =====

    // The API refuses a locked key and forgets the fields of a hidden section.
    [Test]
    public void Requests_CarryEveryModeThatCanBeSet_ButNoLockedFieldAndNoFieldOfAHiddenSection()
    {
        var form = Set(Set(new CampFormState(), ApplicationFieldCatalog.PrimaryGuardian, Hidden), ApplicationFieldCatalog.ParentNote, Required);

        var create = form.ToCreateRequest().FieldSettings!;
        var update = form.ToUpdateRequest().FieldSettings!;

        Assert.Multiple(() =>
        {
            Assert.That(create.Keys, Is.EquivalentTo(ApplicationFieldCatalog.All
                .Where(f => !f.IsLocked && f.Section != ApplicationFieldCatalog.PrimaryGuardian).Select(f => f.Key)));
            Assert.That(create[ApplicationFieldCatalog.PrimaryGuardian], Is.EqualTo(Hidden));
            Assert.That(create[ApplicationFieldCatalog.ParentNote], Is.EqualTo(Required));
            Assert.That(update, Is.EquivalentTo(create));
        });
    }

    // The switch of older clients stays in the contract and must not contradict the mode.
    [TestCase(Required, true)]
    [TestCase(Optional, false)]
    [TestCase(Hidden, false)]
    public void Requests_SayTheBirthNumberIsRequired_OnlyWhenItsModeIs(ApplicationFieldMode mode, bool expected)
    {
        var form = Set(new CampFormState(), ApplicationFieldCatalog.ChildBirthNumber, mode);

        Assert.That((form.ToCreateRequest().RequireBirthNumber, form.ToUpdateRequest().RequireBirthNumber), Is.EqualTo((expected, expected)));
    }

    [Test]
    public void CreateRequest_CarriesTheQuestionsWhole_InTheOrderOfTheList()
    {
        var question = new CreateCustomFieldRequest
        {
            FieldType = CustomFieldType.MultiSelect, Label = "Jídlo", Description = "Co dítě jí", IsRequired = true, IsSensitive = true,
            EditableAfterSubmit = true, SortOrder = 99, ValidationMinLength = 1, ValidationMaxLength = 2, ValidationRegex = "^a$",
            ValidationMinValue = 3, ValidationMaxValue = 4, ValidationMinDate = new DateTime(2027, 1, 1), ValidationMaxDate = new DateTime(2027, 2, 1),
            ValidationMaxSelectCount = 2, ValidationAllowedFileTypes = [".pdf"], ValidationMaxFileSizeMB = 5,
            Options = [new CustomFieldOptionDto { Value = "maso", Label = "Maso", SortOrder = 1 }]
        };
        var form = R.ReduceAddCampCustomFieldAction(WithQuestions("Tričko"), new AddCampCustomFieldAction(question));

        var sent = form.ToCreateRequest().CustomFields!;

        question.SortOrder = 2;
        Assert.Multiple(() =>
        {
            Assert.That(sent.Select(q => (q.Label, q.SortOrder)), Is.EqualTo(new[] { ("Tričko", 1), ("Jídlo", 2) }));
            Assert.That(JsonSerializer.Serialize(sent[1]), Is.EqualTo(JsonSerializer.Serialize(question)), "nothing of the question is lost");
        });
    }

    // ===== From the API =====

    [Test]
    public void LoadedCamp_ShowsItsModes_AndTheFieldsOfAHiddenSectionFromTheDefaults()
    {
        var camp = new CampDetailResponse
        {
            Id = Guid.NewGuid(),
            FieldSettings = new()
            {
                [ApplicationFieldCatalog.ChildBirthNumber] = Optional,
                [ApplicationFieldCatalog.SecondaryGuardian] = Hidden,
                [ApplicationFieldCatalog.SecondaryGuardianPhone] = Hidden
            }
        };

        var form = new CampFormState().WithCamp(camp);

        Assert.Multiple(() =>
        {
            Assert.That(form.FieldModes[ApplicationFieldCatalog.ChildBirthNumber], Is.EqualTo(Optional));
            Assert.That(form.FieldModes[ApplicationFieldCatalog.SecondaryGuardian], Is.EqualTo(Hidden));
            Assert.That(form.FieldModes[ApplicationFieldCatalog.SecondaryGuardianPhone], Is.EqualTo(Required), "shown again it starts from the default");
            Assert.That(form.Fields.IsHidden(ApplicationFieldCatalog.SecondaryGuardianPhone), Is.True);
        });
    }

    // ===== The questions of a new camp =====

    [Test]
    public void Questions_AreAddedChangedAndRemovedByTheirPlace()
    {
        var state = WithQuestions("Tričko", "Plavec", "Jídlo");

        state = R.ReduceChangeCampCustomFieldAction(state, new ChangeCampCustomFieldAction(1, Question("Umí plavat?")));
        Assert.That(Labels(state), Is.EqualTo(new[] { "Tričko", "Umí plavat?", "Jídlo" }));

        state = R.ReduceRemoveCampCustomFieldAction(state, new RemoveCampCustomFieldAction(0));
        Assert.That(Labels(state), Is.EqualTo(new[] { "Umí plavat?", "Jídlo" }));
    }

    [TestCase(2, 1, "A C B")]
    [TestCase(0, 1, "B A C")]
    [TestCase(0, 2, "B C A")]
    [TestCase(0, -1, "A B C")]
    [TestCase(2, 3, "A B C")]
    [TestCase(3, 0, "A B C")]
    public void MovingAQuestion_PutsItInThePlace_AndOutOfTheListDoesNothing(int index, int to, string expected)
    {
        var state = R.ReduceMoveCampCustomFieldAction(WithQuestions("A", "B", "C"), new MoveCampCustomFieldAction(index, to));

        Assert.That(string.Join(' ', Labels(state)), Is.EqualTo(expected));
    }

    // The questions are kept while the organizer walks the steps, and every change answers the server's error.
    [Test]
    public void Questions_StayOnOtherSteps_AndTheirChangeClearsTheServersError()
    {
        var state = R.ReduceCampFormPreviousStepAction(R.ReduceCampFormNextStepAction(WithQuestions("Tričko")));
        Assert.That(Labels(state), Is.EqualTo(new[] { "Tričko" }));

        var refused = state with { ValidationErrors = new() { ["CustomFields"] = "Vlastní pole „Tričko“: …", ["Name"] = "e" } };
        Assert.That(R.ReduceRemoveCampCustomFieldAction(refused, new RemoveCampCustomFieldAction(0)).ValidationErrors.Keys, Is.EqualTo(new[] { "Name" }));
    }

    // ===== The server's errors =====

    private static ProblemDetails Problem(string json) => JsonSerializer.Deserialize<ProblemDetails>(json, JsonSerializerOptions.Web)!;

    // The API refuses a question with one sentence and no field: it opens the step with the list, not a toast on "Cena".
    [Test]
    public void RefusedQuestion_OpensTheApplicationStep_WithTheSentence()
    {
        const string sentence = "Vlastní pole „Tričko“: Možnosti výběru se opakují.";

        var fromSentence = CampFormServerErrors.From(Problem($$"""{ "error": "{{sentence}}" }"""));
        var fromField = CampFormServerErrors.From(Problem("""{ "errors": { "CustomFields[1].Label": ["Název je povinný"], "Price": ["Cena"] } }"""));

        Assert.Multiple(() =>
        {
            Assert.That(fromSentence!.Value.Step, Is.EqualTo(CampFormStep.Application));
            Assert.That(fromSentence.Value.Errors, Is.EqualTo(new Dictionary<string, string> { ["CustomFields"] = sentence }));
            Assert.That(fromField!.Value.Step, Is.EqualTo(CampFormStep.Application));
            Assert.That(fromField.Value.Errors, Is.EqualTo(new Dictionary<string, string> { ["CustomFields"] = "Název je povinný", ["Price"] = "Cena" }));
            Assert.That(CampFormServerErrors.From(Problem("""{ "error": "Akci nelze vytvořit." }""")), Is.Null);
        });
    }

    // ===== Leaving the form =====

    [Test]
    public void NewCamp_HasSomethingToLose_OnceTheOrganizerEntersAnything()
    {
        var empty = new CampFormState();

        Assert.Multiple(() =>
        {
            Assert.That(empty.HasUnsavedChanges, Is.False);
            Assert.That((empty with { CurrentStep = 3, ValidationErrors = new() { ["Name"] = "e" }, ErrorMessage = "x", Readiness = new() }).HasUnsavedChanges, Is.False);
            Assert.That((empty with { EventType = EventType.Training }).HasUnsavedChanges, Is.False, "the page picks the type");
            Assert.That((empty with { Name = "Bobři" }).HasUnsavedChanges, Is.True);
            Assert.That(WithQuestions("Tričko").HasUnsavedChanges, Is.True);

            var changed = Set(empty, ApplicationFieldCatalog.ChildGender, Hidden);
            Assert.That(changed.HasUnsavedChanges, Is.True);
            Assert.That(Set(changed, ApplicationFieldCatalog.ChildGender, Required).HasUnsavedChanges, Is.False, "set back");
        });
    }

    // After a save or a deletion the page leaves by itself: the guard must not ask then.
    [Test]
    public void EditedCamp_HasSomethingToLose_OnlyUntilItIsSavedOrDeleted()
    {
        var camp = new CampDetailResponse { Id = Guid.NewGuid(), Name = "Bobři", Capacity = 30, StartDate = new DateTime(2027, 7, 1), EndDate = new DateTime(2027, 7, 8) };
        var loading = CampEditReducers.ReduceLoadCampEditAction(new CampFormState(), new LoadCampEditAction(camp.Id));
        var loaded = CampEditReducers.ReduceLoadCampEditSuccessAction(loading, new LoadCampEditSuccessAction(camp));
        var changed = R.ReduceSetCampNameAction(loaded, new SetCampNameAction("Bobři 2"));

        Assert.Multiple(() =>
        {
            Assert.That(loading.HasUnsavedChanges, Is.False);
            Assert.That(loaded.HasUnsavedChanges, Is.False);
            Assert.That(CampEditReducers.ReduceSetEditCampPhotoUrlAction(loaded, new SetEditCampPhotoUrlAction("/nova.jpg")).HasUnsavedChanges, Is.False, "the photo is uploaded");
            Assert.That(changed.HasUnsavedChanges, Is.True);

            var saving = CampEditReducers.ReduceUpdateCampAction(changed);
            Assert.That(CampEditReducers.ReduceUpdateCampSuccessAction(saving, new UpdateCampSuccessAction(camp.Id)).HasUnsavedChanges, Is.False);
            Assert.That(CampEditReducers.ReduceUpdateCampFailureAction(saving, new UpdateCampFailureAction(camp.Id, "Nelze.")).HasUnsavedChanges, Is.True);

            var deleting = CampEditReducers.ReduceDeleteCampAction(changed);
            Assert.That(CampEditReducers.ReduceDeleteCampSuccessAction(deleting, new DeleteCampSuccessAction(camp.Id)).HasUnsavedChanges, Is.False);
        });
    }

    // The created camp is reset before the page moves on to it.
    [Test]
    public void CreatedCamp_LeavesNothingToLose()
    {
        var submitting = CampCreateReducers.ReduceSubmitCampAction(WithQuestions("Tričko") with { Name = "Bobři" });
        var created = CampCreateReducers.ReduceSubmitCampSuccessAction(submitting, new SubmitCampSuccessAction(Guid.NewGuid()));

        Assert.That(R.ReduceResetCampFormAction(created).HasUnsavedChanges, Is.False);
    }
}
