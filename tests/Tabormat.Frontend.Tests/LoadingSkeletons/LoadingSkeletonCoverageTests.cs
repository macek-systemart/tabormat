using Bunit;
using Fluxor;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.Components.Special;
using Tabormat.Frontend.Pages.Organizer;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Store.CampForm;
using Tabormat.Frontend.Tests.TestDoubles;

namespace Tabormat.Frontend.Tests.LoadingSkeletons;

/// <summary>
/// While the camp loads, the edit page shows skeletons and none of the form: an empty form would invite typing that the
/// loaded camp then overwrites. (Skeleton presence on both camp pages is in Pages/Organizer/CampDetailTests and CampEditTests.)
/// </summary>
[TestFixture]
public class LoadingSkeletonCoverageTests
{
    private BunitContext _ctx = null!;
    private FakeState<CampFormState> _state = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _state = new FakeState<CampFormState>();
        var api = new StubHttpMessageHandler();
        api.Respond(System.Net.HttpStatusCode.NotFound);
        _ctx.Services.AddSingleton<IState<CampFormState>>(_state);
        _ctx.Services.AddSingleton<IState<AuthState>>(new FakeState<AuthState>(new AuthState { OrganizerId = Guid.NewGuid() }));
        _ctx.Services.AddSingleton<IDispatcher>(new RecordingDispatcher());
        _ctx.Services.AddSingleton<INotificationService>(new FakeNotificationService());
        _ctx.Services.AddSingleton<IFileUploadService>(new NoUploads());
        _ctx.Services.AddSingleton<IActionSubscriber>(new FakeActionSubscriber());
        _ctx.Services.AddSingleton(new ApiUrlProvider("http://localhost:5269"));
        _ctx.Services.AddSingleton<TimeProvider>(TestClock.InPrague());
        _ctx.Services.AddSingleton(new HttpClient(api) { BaseAddress = new Uri("http://localhost/") });
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    [Test]
    public void CampEdit_Loading_ShowsSkeletonsAndNoFormControls()
    {
        _state.Value = new CampFormState { IsLoading = true };

        var cut = _ctx.Render<CampEdit>(p => p.Add(x => x.CampId, Guid.NewGuid()));

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindComponents<LoadingSkeleton>(), Is.Not.Empty);
            Assert.That(cut.FindAll("input, textarea, select"), Is.Empty);
            Assert.That(cut.FindAll("button").Select(b => b.TextContent), Has.None.Contains("Smazat"));
        });
    }

    [Test]
    public void CampEdit_Loaded_ShowsTheFormWithoutSkeletons()
    {
        var campId = Guid.NewGuid();
        _state.Value = new CampFormState
        {
            CampId = campId, Name = "Letní tábor Sázava", StartDate = new DateOnly(2027, 7, 1), EndDate = new DateOnly(2027, 7, 14), Capacity = 30
        };

        var cut = _ctx.Render<CampEdit>(p => p.Add(x => x.CampId, campId));

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindComponents<LoadingSkeleton>(), Is.Empty);
            Assert.That(cut.Find("input[type='text']").GetAttribute("value"), Is.EqualTo("Letní tábor Sázava"));
        });
    }

    private sealed class NoUploads : IFileUploadService
    {
        public Task<FileUploadResult> UploadLogoAsync(Guid organizerId, IBrowserFile file) => throw new NotSupportedException();
        public Task<FileUploadResult> UploadLogoAsync(Guid organizerId, byte[] data, string fileName, string contentType) => throw new NotSupportedException();
        public Task<FileUploadResult> UploadCampPhotoAsync(Guid campId, IBrowserFile file) => throw new NotSupportedException();
        public Task<FileUploadResult> UploadCampPhotoAsync(Guid campId, byte[] data, string fileName, string contentType) => throw new NotSupportedException();
        public string? ValidateFile(IBrowserFile file, FileUploadType uploadType) => throw new NotSupportedException();
    }
}
