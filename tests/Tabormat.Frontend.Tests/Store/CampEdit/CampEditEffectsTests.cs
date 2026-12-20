using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Store.CampEdit;
using Tabormat.Frontend.Store.CampForm;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Store.CampEdit;

[TestFixture]
public class CampEditEffectsTests
{
    private static readonly Guid CampId = Guid.Parse("99999999-9999-9999-9999-999999999999");

    private FakeCampApi _api = null!;
    private FakeNotificationService _notifications = null!;
    private RecordingNavigationManager _navigation = null!;
    private FakeState<CampFormState> _state = null!;
    private RecordingDispatcher _dispatcher = null!;
    private FakeEventTypesRefresher _eventTypes = null!;
    private CampEditEffects _sut = null!;

    [SetUp]
    public void SetUp()
    {
        _api = new FakeCampApi();
        _notifications = new FakeNotificationService();
        _navigation = new RecordingNavigationManager();
        // The organizer is on the edit page of the camp.
        _navigation.NavigateTo($"/organizer/camps/{CampId}/edit");
        _navigation.Navigations.Clear();
        _state = new FakeState<CampFormState>();
        _dispatcher = new RecordingDispatcher();
        _eventTypes = new FakeEventTypesRefresher();
        _sut = new CampEditEffects(_api, _notifications, _navigation, _state, _eventTypes);
    }

    // The state the store reaches: the load starts (LoadCampEditAction) and its answer fills the form.
    private static CampFormState Loaded(CampDetailResponse camp) =>
        CampEditReducers.ReduceLoadCampEditSuccessAction(
            CampEditReducers.ReduceLoadCampEditAction(new CampFormState(), new LoadCampEditAction(camp.Id)),
            new LoadCampEditSuccessAction(camp));

    // ===== Load =====

    [Test]
    public async Task Load_Success_DispatchesTheCamp()
    {
        var camp = new CampDetailResponse { Id = CampId, Name = "Letní tábor" };
        _api.Camp = camp;

        await _sut.HandleLoadCampEditAction(new LoadCampEditAction(CampId), _dispatcher);

        Assert.That(_dispatcher.Actions, Is.EqualTo(new object[] { new LoadCampEditSuccessAction(camp) }));
    }

    private static IEnumerable<TestCaseData> LoadFailures()
    {
        yield return new TestCaseData(ApiErrorResponses.ServiceError(404, "Tábor nebyl nalezen."), "Tábor nebyl nalezen.").SetArgDisplayNames("service error");
        yield return new TestCaseData(PlainApiException(500), "Nepodařilo se načíst tábor.").SetArgDisplayNames("ApiException");
        yield return new TestCaseData(new HttpRequestException("offline"), "Nepodařilo se připojit k serveru.").SetArgDisplayNames("network");
        yield return new TestCaseData(new InvalidOperationException("boom"), "Nastala neočekávaná chyba. Zkuste to prosím znovu.").SetArgDisplayNames("unexpected");
    }

    [TestCaseSource(nameof(LoadFailures))]
    public async Task Load_Failure_DispatchesTheCzechMessage(Exception failure, string expected)
    {
        _api.LoadException = failure;

        await _sut.HandleLoadCampEditAction(new LoadCampEditAction(CampId), _dispatcher);

        Assert.That(_dispatcher.Actions, Is.EqualTo(new object[] { new LoadCampEditFailureAction(expected) }));
    }

    // ===== Photo refresh after an upload =====

    [Test]
    public async Task RefreshPhoto_DispatchesOnlyTheNewPhotoUrl()
    {
        _api.Camp = new CampDetailResponse { Id = CampId, Name = "Letní tábor", PhotoUrl = "/api/camps/photo-v2" };

        await _sut.HandleRefreshCampEditPhotoAction(new RefreshCampEditPhotoAction(CampId), _dispatcher);

        Assert.That(_dispatcher.Actions, Is.EqualTo(new object[] { new SetEditCampPhotoUrlAction("/api/camps/photo-v2", _api.Camp.Media, CampId) }));
    }

    // The photo is uploaded; only its preview could not be refreshed – the form with unsaved edits stays as it is.
    [Test]
    public async Task RefreshPhoto_LoadFails_DispatchesNothing()
    {
        _api.LoadException = new HttpRequestException("offline");

        await _sut.HandleRefreshCampEditPhotoAction(new RefreshCampEditPhotoAction(CampId), _dispatcher);

        Assert.That(_dispatcher.Actions, Is.Empty);
    }

    // ===== Update =====

    [Test]
    public async Task Update_SendsTheEditedForm_ThenConfirmsAndOpensTheCamp()
    {
        var loaded = Loaded(new CampDetailResponse
        {
            Id = CampId, Name = "Letní tábor 2027", Description = "Popis", WebsiteUrl = "https://tabor.cz", EventType = EventType.Other,
            StartDate = new DateTime(2027, 7, 1), EndDate = new DateTime(2027, 7, 14), Location = "Sázava", Capacity = 30,
            MinAge = 7, MaxAge = 15, Price = 4990.50m, Currency = "CZK", ShowCapacity = true,
            FieldSettings = new() { [ApplicationFieldCatalog.ChildBirthNumber] = ApplicationFieldMode.Hidden, [ApplicationFieldCatalog.ParentNote] = ApplicationFieldMode.Required },
            TermsEnabled = true, TermsText = "Podmínky"
        });
        // The save started (UpdateCampAction sets IsSubmitting before the effect runs).
        _state.Value = CampEditReducers.ReduceUpdateCampAction(
            CampFormReducers.ReduceSetCampNameAction(loaded, new SetCampNameAction("Letní tábor 2027 – Sázava")));

        await _sut.HandleUpdateCampAction(new UpdateCampAction(CampId), _dispatcher);

        var sent = _api.LastUpdate!;
        Assert.Multiple(() =>
        {
            Assert.That(_api.LastUpdateCampId, Is.EqualTo(CampId));
            Assert.That(sent.Name, Is.EqualTo("Letní tábor 2027 – Sázava"));
            Assert.That(sent.Description, Is.EqualTo("Popis"));
            Assert.That(sent.WebsiteUrl, Is.EqualTo("https://tabor.cz"));
            Assert.That(sent.EventType, Is.EqualTo(EventType.Other));
            Assert.That(sent.StartDate, Is.EqualTo(new DateTime(2027, 7, 1)));
            Assert.That(sent.EndDate, Is.EqualTo(new DateTime(2027, 7, 14)));
            Assert.That(sent.Location, Is.EqualTo("Sázava"));
            Assert.That(sent.Capacity, Is.EqualTo(30));
            Assert.That(sent.MinAge, Is.EqualTo(7));
            Assert.That(sent.MaxAge, Is.EqualTo(15));
            Assert.That(sent.Price, Is.EqualTo(4990.50m));
            Assert.That(sent.Currency, Is.EqualTo("CZK"));
            Assert.That(sent.RequireBirthNumber, Is.False);
            Assert.That(sent.FieldSettings![ApplicationFieldCatalog.ChildBirthNumber], Is.EqualTo(ApplicationFieldMode.Hidden));
            Assert.That(sent.FieldSettings[ApplicationFieldCatalog.ParentNote], Is.EqualTo(ApplicationFieldMode.Required));
            Assert.That(sent.ShowCapacity, Is.True);
            Assert.That(sent.TermsEnabled, Is.True);
            Assert.That(sent.TermsText, Is.EqualTo("Podmínky"));
            Assert.That(_dispatcher.Actions, Is.EqualTo(new object[] { new UpdateCampSuccessAction(CampId) }));
            Assert.That(_notifications.SuccessMessages, Is.EqualTo(new[] { "Akce aktualizována" }));
            Assert.That(_navigation.Navigations, Is.EqualTo(new[] { $"/organizer/camps/{CampId}" }));
        });
    }

    // D-092: the type of the event may have changed, so the types of the organizer's events are read again before the
    // success is reported and the camp detail opens.
    [Test]
    public async Task Update_Success_ReadsTheEventTypesAgainBeforeItReportsSuccess()
    {
        _state.Value = CampEditReducers.ReduceUpdateCampAction(Loaded(new CampDetailResponse { Id = CampId, Name = "Soustředění", EventType = EventType.Training }));

        await _sut.HandleUpdateCampAction(new UpdateCampAction(CampId), _dispatcher);

        Assert.Multiple(() =>
        {
            Assert.That(_eventTypes.Calls, Is.EqualTo(1));
            Assert.That(_eventTypes.DispatchedBeforeTheLastCall, Is.EqualTo(0), "before UpdateCampSuccessAction and the navigation");
        });
    }

    [Test]
    public async Task Delete_Success_ReadsTheEventTypesAgainBeforeItReportsSuccess()
    {
        _state.Value = CampEditReducers.ReduceDeleteCampAction(
            Loaded(new CampDetailResponse { Id = CampId, Name = "Soustředění", EventType = EventType.Training }));

        await _sut.HandleDeleteCampAction(new DeleteCampAction(CampId), _dispatcher);

        Assert.Multiple(() =>
        {
            Assert.That(_eventTypes.Calls, Is.EqualTo(1));
            Assert.That(_eventTypes.DispatchedBeforeTheLastCall, Is.EqualTo(0), "before DeleteCampSuccessAction and the navigation");
        });
    }

    // Regression: the edit form has no schedule fields and the PUT left RegistrationOpenFrom/To out, so
    // CampService.UpdateCampAsync overwrote a planned opening/closing with null on every save.
    [Test]
    public async Task Update_SendsTheLoadedRegistrationScheduleUnchanged()
    {
        var openFrom = new DateTime(2026, 11, 2, 7, 0, 0, DateTimeKind.Utc);
        var openTo = new DateTime(2027, 5, 31, 21, 59, 0, DateTimeKind.Utc);
        _state.Value = Loaded(new CampDetailResponse
        {
            Id = CampId, Name = "Letní tábor 2027", StartDate = new DateTime(2027, 7, 1), EndDate = new DateTime(2027, 7, 14),
            Capacity = 30, RegistrationOpenFrom = openFrom, RegistrationOpenTo = openTo
        });

        await _sut.HandleUpdateCampAction(new UpdateCampAction(CampId), _dispatcher);

        Assert.Multiple(() =>
        {
            Assert.That(_api.LastUpdate!.RegistrationOpenFrom, Is.EqualTo(openFrom));
            Assert.That(_api.LastUpdate.RegistrationOpenTo, Is.EqualTo(openTo));
        });
    }

    [Test]
    public async Task Update_CampWithoutSchedule_SendsNoSchedule()
    {
        _state.Value = Loaded(new CampDetailResponse
        {
            Id = CampId, Name = "Příměstský tábor", StartDate = new DateTime(2027, 8, 2), EndDate = new DateTime(2027, 8, 6), Capacity = 20
        });

        await _sut.HandleUpdateCampAction(new UpdateCampAction(CampId), _dispatcher);

        Assert.Multiple(() =>
        {
            Assert.That(_api.LastUpdate!.RegistrationOpenFrom, Is.Null);
            Assert.That(_api.LastUpdate.RegistrationOpenTo, Is.Null);
        });
    }

    private static IEnumerable<TestCaseData> UpdateFailures()
    {
        yield return new TestCaseData(ApiErrorResponses.ServiceError(400, "Kapacita nesmí být menší než počet přihlášek."),
            "Kapacita nesmí být menší než počet přihlášek.").SetArgDisplayNames("service error");
        yield return new TestCaseData(PlainApiException(500), "Nepodařilo se aktualizovat tábor.").SetArgDisplayNames("ApiException");
        yield return new TestCaseData(new HttpRequestException("offline"), "Nepodařilo se připojit k serveru.").SetArgDisplayNames("network");
    }

    // A failed save keeps the form (no navigation) so the unsaved edits are not lost.
    [TestCaseSource(nameof(UpdateFailures))]
    public async Task Update_Failure_DispatchesTheCzechMessage_AndStaysOnTheForm(Exception failure, string expected)
    {
        _state.Value = Loaded(new CampDetailResponse { Id = CampId, Name = "Letní tábor", Capacity = 30 });
        _api.UpdateException = failure;

        await _sut.HandleUpdateCampAction(new UpdateCampAction(CampId), _dispatcher);

        Assert.Multiple(() =>
        {
            Assert.That(_dispatcher.Actions, Is.EqualTo(new object[] { new UpdateCampFailureAction(CampId, expected) }));
            Assert.That(_navigation.Navigations, Is.Empty);
            Assert.That(_notifications.History, Is.Empty);
        });
    }

    // O2: a server validation problem names the field. The wizard goes to its step and shows the message there,
    // instead of a generic "could not update" the organizer cannot act on.
    [Test]
    public async Task Update_ServerValidationProblem_ShowsTheMessageAtTheFieldOfItsStep()
    {
        _state.Value = Loaded(new CampDetailResponse { Id = CampId, Name = "Letní tábor", Capacity = 30 });
        _api.UpdateException = ApiErrorResponses.ValidationProblem(
            ("Price", "Cena nesmí být záporná"), ("WebsiteUrl", "URL webu musí být platná URL adresa"));

        await _sut.HandleUpdateCampAction(new UpdateCampAction(CampId), _dispatcher);

        Assert.Multiple(() =>
        {
            // One action with the earliest failing step (WebsiteUrl is on step 0) and the messages, for this camp (D-065:
            // its reducer drops it for another form; separate step and error actions landed in whatever form was open).
            var failure = _dispatcher.Actions.Cast<UpdateCampFailureAction>().Single();
            Assert.That(failure.CampId, Is.EqualTo(CampId));
            Assert.That(failure.ErrorMessage, Is.EqualTo("Zkontrolujte zvýrazněná pole."));
            Assert.That(failure.Step, Is.EqualTo(0));
            Assert.That(failure.FieldErrors, Is.EqualTo(new Dictionary<string, string>
            {
                ["WebsiteUrl"] = "URL webu musí být platná URL adresa",
                ["Price"] = "Cena nesmí být záporná"
            }));
            Assert.That(_navigation.Navigations, Is.Empty);
        });
    }

    // ===== Delete =====

    [Test]
    public async Task Delete_Success_ConfirmsAndOpensTheCampList()
    {
        // The delete started (DeleteCampAction sets IsDeleting before the effect runs).
        _state.Value = CampEditReducers.ReduceDeleteCampAction(
            Loaded(new CampDetailResponse { Id = CampId, Name = "Soustředění", EventType = EventType.Training }));

        await _sut.HandleDeleteCampAction(new DeleteCampAction(CampId), _dispatcher);

        Assert.Multiple(() =>
        {
            Assert.That(_api.DeletedCampIds, Is.EqualTo(new[] { CampId }));
            Assert.That(_dispatcher.Actions, Is.EqualTo(new object[] { new DeleteCampSuccessAction(CampId) }));
            Assert.That(_notifications.SuccessMessages, Is.EqualTo(new[] { "Soustředění smazáno" }));
            Assert.That(_navigation.Navigations, Is.EqualTo(new[] { "/organizer/camps" }));
        });
    }

    private static IEnumerable<TestCaseData> DeleteFailures()
    {
        yield return new TestCaseData(PlainApiException(409), "Tábor nelze smazat, protože má přihlášky.").SetArgDisplayNames("409 has applications");
        yield return new TestCaseData(ApiErrorResponses.ServiceError(409, "Tábor má zaplacené přihlášky."), "Tábor má zaplacené přihlášky.").SetArgDisplayNames("service error");
        yield return new TestCaseData(PlainApiException(500), "Nepodařilo se smazat tábor.").SetArgDisplayNames("ApiException");
        yield return new TestCaseData(new HttpRequestException("offline"), "Nepodařilo se připojit k serveru.").SetArgDisplayNames("network");
    }

    [TestCaseSource(nameof(DeleteFailures))]
    public async Task Delete_Failure_DispatchesTheCzechMessage_AndStays(Exception failure, string expected)
    {
        _state.Value = Loaded(new CampDetailResponse { Id = CampId, Name = "Letní tábor" });
        _api.DeleteException = failure;

        await _sut.HandleDeleteCampAction(new DeleteCampAction(CampId), _dispatcher);

        Assert.Multiple(() =>
        {
            Assert.That(_dispatcher.Actions, Is.EqualTo(new object[] { new DeleteCampFailureAction(CampId, expected) }));
            Assert.That(_navigation.Navigations, Is.Empty);
        });
    }

    // ===== D-065: answers after the organizer left the edit =====

    // The save or the delete is done (the toast says so) but the organizer went elsewhere meanwhile: the effect does not
    // take him away from there.
    [Test]
    public async Task Update_Success_AfterTheOrganizerLeft_DoesNotNavigate()
    {
        _state.Value = CampEditReducers.ReduceUpdateCampAction(Loaded(new CampDetailResponse { Id = CampId, Name = "Letní tábor", Capacity = 30 }));
        _navigation.NavigateTo("/organizer/dashboard");
        _navigation.Navigations.Clear();

        await _sut.HandleUpdateCampAction(new UpdateCampAction(CampId), _dispatcher);

        Assert.That(_dispatcher.Actions, Is.EqualTo(new object[] { new UpdateCampSuccessAction(CampId) }));
        Assert.That(_navigation.Navigations, Is.Empty);
        Assert.That(_notifications.SuccessMessages, Has.Count.EqualTo(1));
    }

    // He opened another camp's edit (reset + load): that form is not saving this camp, so no navigation either.
    [Test]
    public async Task Update_Success_WhileAnotherCampsEditIsOpen_DoesNotNavigate()
    {
        var other = Guid.NewGuid();
        _state.Value = CampEditReducers.ReduceLoadCampEditAction(new CampFormState(), new LoadCampEditAction(other));
        _navigation.NavigateTo($"/organizer/camps/{other}/edit");
        _navigation.Navigations.Clear();

        await _sut.HandleUpdateCampAction(new UpdateCampAction(CampId), _dispatcher);

        Assert.That(_navigation.Navigations, Is.Empty);
    }

    [Test]
    public async Task Delete_Success_AfterTheOrganizerLeft_DoesNotNavigate()
    {
        _state.Value = CampEditReducers.ReduceDeleteCampAction(Loaded(new CampDetailResponse { Id = CampId, Name = "Letní tábor" }));
        _navigation.NavigateTo("/organizer/camps/create");
        _navigation.Navigations.Clear();

        await _sut.HandleDeleteCampAction(new DeleteCampAction(CampId), _dispatcher);

        Assert.That(_dispatcher.Actions, Is.EqualTo(new object[] { new DeleteCampSuccessAction(CampId) }));
        Assert.That(_navigation.Navigations, Is.Empty);
    }

    private static ApiException PlainApiException(int status) =>
        new("error", status, "", new Dictionary<string, IEnumerable<string>>(), null!);

    private sealed class FakeCampApi : FakeTabormatApiClientBase
    {
        public CampDetailResponse? Camp { get; set; }
        public Exception? LoadException { get; set; }
        public Exception? UpdateException { get; set; }
        public Exception? DeleteException { get; set; }
        public UpdateCampRequest? LastUpdate { get; private set; }
        public Guid? LastUpdateCampId { get; private set; }
        public List<Guid> DeletedCampIds { get; } = new();

        public override Task<CampDetailResponse> GetCampDetailAsync(Guid campId, CancellationToken cancellationToken = default) =>
            LoadException is null ? Task.FromResult(Camp!) : Task.FromException<CampDetailResponse>(LoadException);

        public override Task<UpdateCampResponse> UpdateCampAsync(Guid campId, UpdateCampRequest body, CancellationToken cancellationToken = default)
        {
            LastUpdateCampId = campId;
            LastUpdate = body;
            return UpdateException is null
                ? Task.FromResult(new UpdateCampResponse { CampId = campId, Name = body.Name })
                : Task.FromException<UpdateCampResponse>(UpdateException);
        }

        public override Task DeleteCampAsync(Guid campId, CancellationToken cancellationToken = default)
        {
            DeletedCampIds.Add(campId);
            return DeleteException is null ? Task.CompletedTask : Task.FromException(DeleteException);
        }
    }
}
