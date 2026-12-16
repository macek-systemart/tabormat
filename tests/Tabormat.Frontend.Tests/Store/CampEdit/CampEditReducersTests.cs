using Fluxor;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.Store.CampCreate;
using Tabormat.Frontend.Store.CampEdit;
using Tabormat.Frontend.Store.CampForm;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Store.CampEdit;

[TestFixture]
public class CampEditReducersTests
{
    [Test]
    public void SetPhotoUrl_UpdatesOnlyPhoto_KeepsUnsavedFormEdits()
    {
        var state = new CampFormState
        {
            Name = "Letní tábor 2026 – nový název",
            Description = "Neuložený popis",
            EventType = EventType.Training,
            PhotoUrl = "https://api.test/old.jpg",
            CurrentStep = 1
        };

        var result = CampEditReducers.ReduceSetEditCampPhotoUrlAction(state, new SetEditCampPhotoUrlAction("https://api.test/new.jpg"));

        Assert.Multiple(() =>
        {
            Assert.That(result.PhotoUrl, Is.EqualTo("https://api.test/new.jpg"));
            Assert.That(result.Name, Is.EqualTo("Letní tábor 2026 – nový název"));
            Assert.That(result.Description, Is.EqualTo("Neuložený popis"));
            Assert.That(result.EventType, Is.EqualTo(EventType.Training));
            Assert.That(result.CurrentStep, Is.EqualTo(1));
        });
    }

    [Test]
    public void LoadFailure_AfterLoadStarted_MarksTheLoadAsFailed()
    {
        var campId = Guid.NewGuid();
        var loading = CampEditReducers.ReduceLoadCampEditAction(new CampFormState(), new LoadCampEditAction(campId));

        var failed = CampEditReducers.ReduceLoadCampEditFailureAction(loading, new LoadCampEditFailureAction("Nepodařilo se načíst tábor."));

        Assert.Multiple(() =>
        {
            Assert.That(failed.LoadFailed, Is.True);
            Assert.That(failed.IsLoading, Is.False);
            Assert.That(failed.CampId, Is.EqualTo(campId));
            Assert.That(failed.ErrorMessage, Is.EqualTo("Nepodařilo se načíst tábor."));
        });
    }

    [Test]
    public void LoadRetry_ClearsTheFailure()
    {
        var failed = new CampFormState { LoadFailed = true, ErrorMessage = "Nepodařilo se načíst tábor." };

        var retrying = CampEditReducers.ReduceLoadCampEditAction(failed, new LoadCampEditAction(Guid.NewGuid()));

        Assert.That(retrying.LoadFailed, Is.False);
        Assert.That(retrying.IsLoading, Is.True);
    }

    // The form state is shared with the create page: the organizer opened a camp's edit and went to "Vytvořit tábor"
    // before the camp loaded. The late answer must not fill the new camp's form with the other camp.
    [Test]
    public void LoadSuccess_AfterTheCreatePageResetTheForm_IsIgnored()
    {
        var campId = Guid.NewGuid();
        var reset = CampFormReducers.ReduceResetCampFormAction(
            CampEditReducers.ReduceLoadCampEditAction(new CampFormState(), new LoadCampEditAction(campId)));

        var result = CampEditReducers.ReduceLoadCampEditSuccessAction(reset,
            new LoadCampEditSuccessAction(new CampDetailResponse { Id = campId, Name = "Letní tábor", Capacity = 30 }));

        Assert.That(result, Is.SameAs(reset));
    }

    [Test]
    public void LoadFailure_AfterTheCreatePageResetTheForm_IsIgnored()
    {
        var reset = CampFormReducers.ReduceResetCampFormAction(
            CampEditReducers.ReduceLoadCampEditAction(new CampFormState(), new LoadCampEditAction(Guid.NewGuid())));

        var result = CampEditReducers.ReduceLoadCampEditFailureAction(reset, new LoadCampEditFailureAction("Nepodařilo se načíst tábor."));

        Assert.That(result, Is.SameAs(reset));
    }

    // Another camp's edit opened while the first one was still loading: only the camp being loaded fills the form.
    [Test]
    public void LoadSuccess_ForAnotherCampThanTheOneLoading_IsIgnored()
    {
        var loading = CampEditReducers.ReduceLoadCampEditAction(new CampFormState(), new LoadCampEditAction(Guid.NewGuid()));

        var result = CampEditReducers.ReduceLoadCampEditSuccessAction(loading,
            new LoadCampEditSuccessAction(new CampDetailResponse { Id = Guid.NewGuid(), Name = "Jiný tábor" }));

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.SameAs(loading));
            Assert.That(result.IsLoading, Is.True);
            Assert.That(result.Name, Is.Empty);
        });
    }

    [Test]
    public void LoadSuccess_ForTheCampBeingLoaded_FillsTheForm()
    {
        var campId = Guid.NewGuid();
        var loading = CampEditReducers.ReduceLoadCampEditAction(new CampFormState(), new LoadCampEditAction(campId));

        var result = CampEditReducers.ReduceLoadCampEditSuccessAction(loading, new LoadCampEditSuccessAction(new CampDetailResponse
        {
            Id = campId, Name = "Letní tábor", Capacity = 30, PhotoUrl = "/api/camps/photo"
        }));

        Assert.Multiple(() =>
        {
            Assert.That(result.IsLoading, Is.False);
            Assert.That(result.CampId, Is.EqualTo(campId));
            Assert.That(result.Name, Is.EqualTo("Letní tábor"));
            Assert.That(result.Capacity, Is.EqualTo(30));
            Assert.That(result.PhotoUrl, Is.EqualTo("/api/camps/photo"));
        });
    }

    // One form state, reduced by the CampForm, CampCreate and CampEdit reducers: the edit page's own sequence (reset,
    // load, answer) through a real store, and a late answer after the create page reset the form.
    [Test]
    public async Task EditLoad_ThroughTheStore_FillsTheForm_AndALateAnswerAfterAResetDoesNot()
    {
        var services = new ServiceCollection();
        services.AddFluxor(options => options.ScanTypes(
            typeof(CampFormState), typeof(CampFormReducers), typeof(CampCreateReducers), typeof(CampEditReducers)));
        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IStore>().InitializeAsync();
        var dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();
        var form = scope.ServiceProvider.GetRequiredService<IState<CampFormState>>();
        var campId = Guid.NewGuid();
        var camp = new CampDetailResponse { Id = campId, Name = "Letní tábor", Capacity = 30, EventType = EventType.Training };

        dispatcher.Dispatch(new ResetCampFormAction());
        dispatcher.Dispatch(new LoadCampEditAction(campId));
        Assert.That(form.Value.IsLoading, Is.True, "the page shows the skeleton while the camp loads");
        dispatcher.Dispatch(new LoadCampEditSuccessAction(camp));

        Assert.Multiple(() =>
        {
            Assert.That(form.Value.IsLoading, Is.False);
            Assert.That(form.Value.CampId, Is.EqualTo(campId));
            Assert.That(form.Value.Name, Is.EqualTo("Letní tábor"));
            Assert.That(form.Value.Capacity, Is.EqualTo(30));
            Assert.That(form.Value.EventType, Is.EqualTo(EventType.Training));
        });

        // The edit opens again and the organizer leaves for "Vytvořit tábor" before the camp has loaded.
        dispatcher.Dispatch(new ResetCampFormAction());
        dispatcher.Dispatch(new LoadCampEditAction(campId));
        dispatcher.Dispatch(new ResetCampFormAction());
        dispatcher.Dispatch(new LoadCampEditSuccessAction(camp));

        Assert.Multiple(() =>
        {
            Assert.That(form.Value.Name, Is.Empty);
            Assert.That(form.Value.CampId, Is.Null);
            Assert.That(form.Value.IsLoading, Is.False);
            Assert.That(form.Value.EventType, Is.EqualTo(EventType.Camp));
        });
    }

    [Test]
    public void SaveFailure_DoesNotMarkTheLoadAsFailed()
    {
        var campId = Guid.NewGuid();
        var saving = new CampFormState { CampId = campId, Name = "Letní tábor", IsSubmitting = true };

        var result = CampEditReducers.ReduceUpdateCampFailureAction(saving, new UpdateCampFailureAction(campId, "Uložení se nezdařilo."));

        Assert.That(result.LoadFailed, Is.False);
        Assert.That((result.IsSubmitting, result.ErrorMessage), Is.EqualTo((false, (string?)"Uložení se nezdařilo.")));
    }

    // ===== D-065: late answers of a save or a delete =====

    // The organizer left the edit during the save for another camp's edit (reset + load) or for the create page (reset):
    // the shared form is not the one that was saving, so the answer must not touch it.
    private static IEnumerable<TestCaseData> OtherForms()
    {
        yield return new TestCaseData(new CampFormState { CampId = Guid.NewGuid(), Name = "Jiný tábor", IsLoading = true }).SetArgDisplayNames("another camp's edit");
        yield return new TestCaseData(new CampFormState { Name = "Nový tábor" }).SetArgDisplayNames("the create page");
        yield return new TestCaseData(new CampFormState { Name = "Nový tábor", IsSubmitting = true }).SetArgDisplayNames("the create page creating");
    }

    [TestCaseSource(nameof(OtherForms))]
    public void LateSaveOrDeleteResults_DoNotTouchAnotherForm(CampFormState other)
    {
        var campId = Guid.NewGuid();
        var fieldErrors = new Dictionary<string, string> { ["Name"] = "Chyba" };

        Assert.Multiple(() =>
        {
            Assert.That(CampEditReducers.ReduceUpdateCampSuccessAction(other, new UpdateCampSuccessAction(campId)), Is.SameAs(other));
            Assert.That(CampEditReducers.ReduceUpdateCampFailureAction(other, new UpdateCampFailureAction(campId, "Nepodařilo se.", fieldErrors, 2)), Is.SameAs(other));
            Assert.That(CampEditReducers.ReduceDeleteCampSuccessAction(other, new DeleteCampSuccessAction(campId)), Is.SameAs(other));
            Assert.That(CampEditReducers.ReduceDeleteCampFailureAction(other, new DeleteCampFailureAction(campId, "Nepodařilo se.")), Is.SameAs(other));
        });
    }

    // The same camp opened again (reset + load) after a save started: not saving any more, the old answer is dropped.
    [Test]
    public void LateSaveFailure_OfTheSameCampReopened_IsDropped()
    {
        var campId = Guid.NewGuid();
        var reopened = new CampFormState { CampId = campId, Name = "Letní tábor" };

        var result = CampEditReducers.ReduceUpdateCampFailureAction(reopened, new UpdateCampFailureAction(campId, "Nepodařilo se."));

        Assert.That(result, Is.SameAs(reopened));
    }

    // A server validation problem opens the step of the first failing field with the messages (one reducer, so a step
    // change cannot clear them).
    [Test]
    public void SaveFailure_WithFieldErrors_OpensTheirStepWithTheMessages()
    {
        var campId = Guid.NewGuid();
        var saving = new CampFormState { CampId = campId, CurrentStep = CampFormStep.Pricing, IsSubmitting = true };
        var errors = new Dictionary<string, string> { ["WebsiteUrl"] = "URL webu musí být platná URL adresa" };

        var result = CampEditReducers.ReduceUpdateCampFailureAction(saving,
            new UpdateCampFailureAction(campId, "Zkontrolujte zvýrazněná pole.", errors, 0));

        Assert.That((result.CurrentStep, result.ValidationErrors, result.ErrorMessage, result.IsSubmitting),
            Is.EqualTo((0, errors, (string?)"Zkontrolujte zvýrazněná pole.", false)));
    }

    [Test]
    public void DeleteResults_OfTheDeletingCamp_EndTheDelete()
    {
        var campId = Guid.NewGuid();
        var deleting = new CampFormState { CampId = campId, IsDeleting = true };

        Assert.That(CampEditReducers.ReduceDeleteCampSuccessAction(deleting, new DeleteCampSuccessAction(campId)).IsDeleting, Is.False);
        var failed = CampEditReducers.ReduceDeleteCampFailureAction(deleting, new DeleteCampFailureAction(campId, "Nelze."));
        Assert.That((failed.IsDeleting, failed.ErrorMessage), Is.EqualTo((false, (string?)"Nelze.")));
    }
}
