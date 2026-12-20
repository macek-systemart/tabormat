using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Store.CampDetail;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Store.CampDetail;

[TestFixture]
public class CampDetailEffectsTests
{
    private static readonly Guid CampId = Guid.Parse("88888888-8888-8888-8888-888888888888");

    private FakeCampApi _api = null!;
    private FakeNotificationService _notifications = null!;
    private RecordingDispatcher _dispatcher = null!;
    private CampDetailEffects _sut = null!;

    [SetUp]
    public void SetUp()
    {
        _api = new FakeCampApi();
        _notifications = new FakeNotificationService();
        _dispatcher = new RecordingDispatcher();
        _sut = new CampDetailEffects(_api, _notifications, new ApiErrorHandler(_notifications), new FakeState<AuthState>(new()));
    }

    // ===== Load =====

    [Test]
    public async Task Load_Success_DispatchesTheCamp()
    {
        var camp = new CampDetailResponse { Id = CampId, Name = "Letní tábor" };
        _api.Camp = camp;

        await _sut.HandleLoadCampDetailAction(new LoadCampDetailAction(CampId), _dispatcher);

        Assert.Multiple(() =>
        {
            Assert.That(_api.LoadedCampIds, Is.EqualTo(new[] { CampId }));
            Assert.That(_dispatcher.Actions, Is.EqualTo(new object[] { new LoadCampDetailSuccessAction(camp) }));
        });
    }

    private static IEnumerable<TestCaseData> LoadFailures()
    {
        yield return new TestCaseData(new ApiException("Not Found", 404, "", new Dictionary<string, IEnumerable<string>>(), null!),
            "Požadovaný záznam nebyl nalezen.").SetArgDisplayNames("404");
        yield return new TestCaseData(ApiErrorResponses.ServiceError(403, "Tábor patří jinému pořadateli."),
            "Tábor patří jinému pořadateli.").SetArgDisplayNames("service error");
        yield return new TestCaseData(new HttpRequestException("offline"),
            "Nepodařilo se připojit k serveru.").SetArgDisplayNames("network");
    }

    // The page shows the failure inline (ErrorState), so no toast.
    [TestCaseSource(nameof(LoadFailures))]
    public async Task Load_Failure_DispatchesTheCzechMessage_WithoutToast(Exception failure, string expected)
    {
        _api.LoadException = failure;

        await _sut.HandleLoadCampDetailAction(new LoadCampDetailAction(CampId), _dispatcher);

        Assert.Multiple(() =>
        {
            Assert.That(_dispatcher.Actions, Is.EqualTo(new object[] { new LoadCampDetailFailureAction(expected) }));
            Assert.That(_notifications.History, Is.Empty);
        });
    }

    // ===== Quiet refresh (Přehled shown again) =====

    [Test]
    public async Task Refresh_Success_DispatchesTheFreshCamp()
    {
        var camp = new CampDetailResponse { Id = CampId, Name = "Letní tábor", PendingApplicationCount = 0 };
        _api.Camp = camp;

        await _sut.HandleRefreshCampDetailAction(new RefreshCampDetailAction(CampId), _dispatcher);

        Assert.Multiple(() =>
        {
            Assert.That(_api.LoadedCampIds, Is.EqualTo(new[] { CampId }));
            Assert.That(_dispatcher.Actions, Is.EqualTo(new object[] { new RefreshCampDetailSuccessAction(camp) }));
        });
    }

    // A background refresh that fails keeps the camp the page shows: no page-level error, no toast.
    [TestCaseSource(nameof(LoadFailures))]
    public async Task Refresh_Failure_KeepsThePageAsItIs(Exception failure, string _)
    {
        _api.LoadException = failure;

        await _sut.HandleRefreshCampDetailAction(new RefreshCampDetailAction(CampId), _dispatcher);

        Assert.Multiple(() =>
        {
            Assert.That(_dispatcher.Actions, Is.Empty);
            Assert.That(_notifications.History, Is.Empty);
        });
    }

    // ===== Registration toggle =====

    // Regression: the server clears a passed RegistrationOpenTo on a manual open (a passed RegistrationOpenFrom on a
    // close), but the toggle response carries only the flag – the page kept showing "Registrace do <past date>".
    [TestCase(true, "Registrace otevřena")]
    [TestCase(false, "Registrace uzavřena")]
    public async Task ToggleRegistration_Success_ReloadsTheCampWithTheServerSchedule_AndConfirms(bool open, string expectedToast)
    {
        var reloaded = new CampDetailResponse { Id = CampId, Name = "Letní tábor", IsRegistrationOpen = open, RegistrationOpenTo = null };
        _api.Camp = reloaded;

        await _sut.HandleToggleCampRegistrationAction(new ToggleCampRegistrationAction(CampId, open), _dispatcher);

        Assert.Multiple(() =>
        {
            Assert.That(_api.LastToggle?.IsOpen, Is.EqualTo(open));
            Assert.That(_dispatcher.Actions, Is.EqualTo(new object[] { new ToggleCampRegistrationSuccessAction(CampId, open, reloaded) }));
            Assert.That(_notifications.SuccessMessages, Is.EqualTo(new[] { expectedToast }));
        });
    }

    // The toggle itself succeeded: a failed reload must not turn it into an error.
    [Test]
    public async Task ToggleRegistration_ReloadFails_StillReportsTheToggle()
    {
        _api.LoadException = new HttpRequestException("offline");

        await _sut.HandleToggleCampRegistrationAction(new ToggleCampRegistrationAction(CampId, true), _dispatcher);

        Assert.Multiple(() =>
        {
            Assert.That(_dispatcher.Actions, Is.EqualTo(new object[] { new ToggleCampRegistrationSuccessAction(CampId, true, null) }));
            Assert.That(_notifications.ErrorMessages, Is.Empty);
        });
    }

    // A refused opening whose readiness has nothing unmet (another request took the last free camp in between, or the
    // readiness cannot be read) is shown exactly once, as a toast with the server's message (audit A1). The refusal with
    // unmet conditions lists them instead (B-027, below).
    [TestCase("Před otevřením registrace vyplňte zásady ochrany osobních údajů.")]
    [TestCase("V předplatném nemáte volné místo pro další akci. Upgradujte na vyšší tarif.")]
    public async Task ToggleRegistration_ApiRejects_WithNothingUnmet_ReportsTheErrorOnceAsToast(string error)
    {
        _api.ToggleException = new ApiException<ProblemDetails>("Bad Request", 400, "", null!, new ProblemDetails { Detail = error }, null!);
        _api.Readiness = Readiness(allMet: true);

        await _sut.HandleToggleCampRegistrationAction(new ToggleCampRegistrationAction(CampId, true), _dispatcher);

        Assert.Multiple(() =>
        {
            Assert.That(_notifications.ErrorMessages, Is.EqualTo(new[] { error }));
            Assert.That(_dispatcher.Actions, Is.EqualTo(new object[] { new ToggleCampRegistrationFailureAction(error) }));
        });
    }

    // ===== Readiness (B-027) =====

    private static RegistrationReadinessResponse Readiness(bool allMet) => new()
    {
        CanOpen = allMet,
        Conditions =
        [
            new() { Condition = Tabormat.Shared.Enums.RegistrationCondition.PrivacyPolicy, IsMet = allMet, Message = "Vyplňte zásady." }
        ]
    };

    [Test]
    public async Task Load_Success_ThenLoadsTheReadinessOfTheCamp()
    {
        var camp = new CampDetailResponse { Id = CampId, Name = "Letní tábor" };
        _api.Camp = camp;
        _api.Readiness = Readiness(allMet: false);

        await _sut.HandleLoadCampDetailAction(new LoadCampDetailAction(CampId), _dispatcher);

        Assert.That(_dispatcher.Actions, Is.EqualTo(new object[]
        {
            new LoadCampDetailSuccessAction(camp),
            new LoadCampRegistrationReadinessSuccessAction(CampId, _api.Readiness)
        }));
        Assert.That(_api.ReadinessCampIds, Is.EqualTo(new[] { CampId }));
    }

    // The readiness is extra information: without it the page is the camp as before, no error and no toast.
    [Test]
    public async Task Load_ReadinessFails_KeepsTheCampWithoutABox()
    {
        var camp = new CampDetailResponse { Id = CampId, Name = "Letní tábor" };
        _api.Camp = camp;
        _api.ReadinessException = new HttpRequestException("offline");

        await _sut.HandleLoadCampDetailAction(new LoadCampDetailAction(CampId), _dispatcher);

        Assert.That(_dispatcher.Actions, Is.EqualTo(new object[] { new LoadCampDetailSuccessAction(camp) }));
        Assert.That(_notifications.History, Is.Empty);
    }

    [Test]
    public async Task Load_Failure_DoesNotAskForTheReadiness()
    {
        _api.LoadException = new HttpRequestException("offline");

        await _sut.HandleLoadCampDetailAction(new LoadCampDetailAction(CampId), _dispatcher);

        Assert.That(_api.ReadinessCampIds, Is.Empty);
    }

    // Back on Přehled the readiness is read again too (the organizer may have filled in the policy meanwhile).
    [Test]
    public async Task Refresh_Success_ReloadsTheReadiness()
    {
        var camp = new CampDetailResponse { Id = CampId, Name = "Letní tábor" };
        _api.Camp = camp;
        _api.Readiness = Readiness(allMet: true);

        await _sut.HandleRefreshCampDetailAction(new RefreshCampDetailAction(CampId), _dispatcher);

        Assert.That(_dispatcher.Actions, Is.EqualTo(new object[]
        {
            new RefreshCampDetailSuccessAction(camp),
            new LoadCampRegistrationReadinessSuccessAction(CampId, _api.Readiness)
        }));
    }

    // B-027: a refused opening used to be one toast with the first unmet condition; it is the list of every unmet
    // condition next to the toggle, without a toast.
    [Test]
    public async Task ToggleRegistration_OpeningRefusedForUnmetConditions_ListsThemInsteadOfAToast()
    {
        const string error = "Před otevřením registrace musíte vyplnit zásady ochrany osobních údajů.";
        _api.ToggleException = new ApiException<ProblemDetails>("Bad Request", 400, "", null!, new ProblemDetails { Detail = error }, null!);
        _api.Readiness = Readiness(allMet: false);

        await _sut.HandleToggleCampRegistrationAction(new ToggleCampRegistrationAction(CampId, true), _dispatcher);

        Assert.Multiple(() =>
        {
            Assert.That(_dispatcher.Actions, Is.EqualTo(new object[] { new ToggleCampRegistrationFailureAction(error, CampId, _api.Readiness) }));
            Assert.That(_notifications.History, Is.Empty);
        });
    }

    // Only a refused opening (400) is about the conditions: another failure, and a failed close, stay a toast and do not
    // ask for the readiness.
    [TestCase(true, 403)]
    [TestCase(true, 500)]
    [TestCase(false, 400)]
    public async Task ToggleRegistration_OtherFailure_IsAToast_WithoutReadiness(bool open, int status)
    {
        _api.ToggleException = ApiErrorResponses.ServiceError(status, "Nelze.");
        _api.Readiness = Readiness(allMet: false);

        await _sut.HandleToggleCampRegistrationAction(new ToggleCampRegistrationAction(CampId, open), _dispatcher);

        Assert.Multiple(() =>
        {
            Assert.That(_dispatcher.Actions.OfType<ToggleCampRegistrationFailureAction>().Single().Readiness, Is.Null);
            Assert.That(_notifications.ErrorMessages, Has.Count.EqualTo(1));
            Assert.That(_api.ReadinessCampIds, Is.Empty);
        });
    }

    // After a toggle the conditions may have changed: read them again.
    [Test]
    public async Task ToggleRegistration_Success_ReloadsTheReadiness()
    {
        var reloaded = new CampDetailResponse { Id = CampId, Name = "Letní tábor", IsRegistrationOpen = false };
        _api.Camp = reloaded;
        _api.Readiness = Readiness(allMet: true);

        await _sut.HandleToggleCampRegistrationAction(new ToggleCampRegistrationAction(CampId, false), _dispatcher);

        Assert.That(_dispatcher.Actions, Is.EqualTo(new object[]
        {
            new ToggleCampRegistrationSuccessAction(CampId, false, reloaded),
            new LoadCampRegistrationReadinessSuccessAction(CampId, _api.Readiness)
        }));
    }

    [Test]
    public async Task Leader_LoadRefreshAndRefusedOpeningNeverAskForOwnerReadiness()
    {
        var auth = new FakeState<AuthState>(new AuthState { TeamRole = TeamRole.Leader });
        _sut = new CampDetailEffects(_api, _notifications, new ApiErrorHandler(_notifications), auth);
        _api.Camp = new CampDetailResponse { Id = CampId };
        await _sut.HandleLoadCampDetailAction(new LoadCampDetailAction(CampId), _dispatcher);
        await _sut.HandleRefreshCampDetailAction(new RefreshCampDetailAction(CampId), _dispatcher);
        _api.ToggleException = ApiErrorResponses.ServiceError(400, "Registraci nelze otevřít.");
        await _sut.HandleToggleCampRegistrationAction(new ToggleCampRegistrationAction(CampId, true), _dispatcher);

        Assert.That(_api.ReadinessCampIds, Is.Empty);
        Assert.That(_api.LoadedCampIds, Has.Count.EqualTo(2));
    }

    private sealed class FakeCampApi : FakeTabormatApiClientBase
    {
        public RegistrationReadinessResponse? Readiness { get; set; }
        public Exception? ReadinessException { get; set; }
        public List<Guid> ReadinessCampIds { get; } = new();

        // Without a readiness set up the call fails like an unreachable server (the effects then show no box).
        public override Task<RegistrationReadinessResponse> GetRegistrationReadinessAsync(Guid campId, CancellationToken cancellationToken = default)
        {
            ReadinessCampIds.Add(campId);
            if (ReadinessException is not null) return Task.FromException<RegistrationReadinessResponse>(ReadinessException);
            return Readiness is null
                ? Task.FromException<RegistrationReadinessResponse>(new HttpRequestException("no readiness in this test"))
                : Task.FromResult(Readiness);
        }

        public CampDetailResponse? Camp { get; set; }
        public Exception? LoadException { get; set; }
        public Exception? ToggleException { get; set; }
        public List<Guid> LoadedCampIds { get; } = new();
        public ToggleRegistrationRequest? LastToggle { get; private set; }

        public override Task<CampDetailResponse> GetCampDetailAsync(Guid campId, CancellationToken cancellationToken = default)
        {
            LoadedCampIds.Add(campId);
            return LoadException is null ? Task.FromResult(Camp!) : Task.FromException<CampDetailResponse>(LoadException);
        }

        public override Task<ToggleRegistrationResponse> ToggleRegistrationAsync(Guid campId, ToggleRegistrationRequest body, CancellationToken cancellationToken = default)
        {
            LastToggle = body;
            return ToggleException is null
                ? Task.FromResult(new ToggleRegistrationResponse { CampId = campId, IsRegistrationOpen = body.IsOpen })
                : Task.FromException<ToggleRegistrationResponse>(ToggleException);
        }
    }
}
