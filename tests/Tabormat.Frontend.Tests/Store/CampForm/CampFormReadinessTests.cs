using Tabormat.Frontend.Store.CampForm;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using R = Tabormat.Frontend.Store.CampForm.CampFormReducers;

namespace Tabormat.Frontend.Tests.Store.CampForm;

/// <summary>
/// B-027: the last step of the camp form lists what still blocks opening the registration. Create asks for the
/// organizer (no camp yet), edit for its camp; an answer meant for another form is dropped.
/// </summary>
[TestFixture]
public class CampFormReadinessTests
{
    private static readonly Guid CampId = Guid.NewGuid();
    private static readonly Guid OrganizerId = Guid.NewGuid();

    private FakeApi _api = null!;
    private RecordingDispatcher _dispatcher = null!;
    private CampFormEffects _sut = null!;

    [SetUp]
    public void SetUp()
    {
        _api = new FakeApi();
        _dispatcher = new RecordingDispatcher();
        _sut = new CampFormEffects(_api);
    }

    [Test]
    public async Task Create_AsksForTheOrganizersReadiness()
    {
        await _sut.HandleLoadCampFormReadinessAction(new LoadCampFormReadinessAction(null, OrganizerId), _dispatcher);

        Assert.That(_api.Asked, Is.EqualTo(new[] { $"organizer {OrganizerId}" }));
        Assert.That(_dispatcher.Actions, Is.EqualTo(new object[] { new LoadCampFormReadinessSuccessAction(null, _api.Readiness) }));
    }

    [Test]
    public async Task Edit_AsksForTheCampsReadiness()
    {
        await _sut.HandleLoadCampFormReadinessAction(new LoadCampFormReadinessAction(CampId, null), _dispatcher);

        Assert.That(_api.Asked, Is.EqualTo(new[] { $"camp {CampId}" }));
        Assert.That(_dispatcher.Actions, Is.EqualTo(new object[] { new LoadCampFormReadinessSuccessAction(CampId, _api.Readiness) }));
    }

    // The readiness is a hint on the last step: without it the step has no box, no error.
    [Test]
    public async Task Failure_DispatchesNothing()
    {
        _api.Failure = new HttpRequestException("offline");

        await _sut.HandleLoadCampFormReadinessAction(new LoadCampFormReadinessAction(CampId, null), _dispatcher);

        Assert.That(_dispatcher.Actions, Is.Empty);
    }

    [Test]
    public void Success_ForTheSameForm_IsStored()
    {
        var readiness = new RegistrationReadinessResponse();

        Assert.That(R.ReduceLoadCampFormReadinessSuccessAction(new CampFormState { CampId = CampId },
            new LoadCampFormReadinessSuccessAction(CampId, readiness)).Readiness, Is.SameAs(readiness));
        Assert.That(R.ReduceLoadCampFormReadinessSuccessAction(new CampFormState(),
            new LoadCampFormReadinessSuccessAction(null, readiness)).Readiness, Is.SameAs(readiness));
    }

    // The organizer left the create page for an edit (or one edit for another) before the answer came.
    [Test]
    public void Success_ForAnotherForm_IsDropped()
    {
        var readiness = new RegistrationReadinessResponse();

        Assert.That(R.ReduceLoadCampFormReadinessSuccessAction(new CampFormState { CampId = CampId },
            new LoadCampFormReadinessSuccessAction(null, readiness)).Readiness, Is.Null, "the create page's answer on an edit");
        Assert.That(R.ReduceLoadCampFormReadinessSuccessAction(new CampFormState(),
            new LoadCampFormReadinessSuccessAction(CampId, readiness)).Readiness, Is.Null, "an edit's answer on the create page");
        Assert.That(R.ReduceLoadCampFormReadinessSuccessAction(new CampFormState { CampId = Guid.NewGuid() },
            new LoadCampFormReadinessSuccessAction(CampId, readiness)).Readiness, Is.Null, "another camp's answer");
    }

    [Test]
    public void Reset_ClearsTheReadiness()
    {
        Assert.That(R.ReduceResetCampFormAction(new CampFormState { Readiness = new RegistrationReadinessResponse() }).Readiness, Is.Null);
    }

    private sealed class FakeApi : FakeTabormatApiClientBase
    {
        public RegistrationReadinessResponse Readiness { get; } = new() { CanOpen = true };
        public Exception? Failure { get; set; }
        public List<string> Asked { get; } = new();

        public override Task<RegistrationReadinessResponse> GetRegistrationReadinessAsync(Guid campId, CancellationToken cancellationToken = default)
        {
            Asked.Add($"camp {campId}");
            return Failure is null ? Task.FromResult(Readiness) : Task.FromException<RegistrationReadinessResponse>(Failure);
        }

        public override Task<RegistrationReadinessResponse> GetNewCampRegistrationReadinessAsync(Guid organizerId, CancellationToken cancellationToken = default)
        {
            Asked.Add($"organizer {organizerId}");
            return Failure is null ? Task.FromResult(Readiness) : Task.FromException<RegistrationReadinessResponse>(Failure);
        }
    }
}
