using Bunit;
using Fluxor;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.ApplicationWizard;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Tests.TestDoubles;
using static Tabormat.Frontend.Tests.TestDoubles.ApplicationWizardTestData;
using ApplicationWizardPage = Tabormat.Frontend.Pages.Parent.ApplicationWizard;

namespace Tabormat.Frontend.Tests.Components.Parent.ApplicationWizard;

/// <summary>
/// The setup shared by the tests of the application wizard page (Pages/Parent/ApplicationWizardTests) and of its step
/// components: a signed-in parent, fake stores, dispatcher and API. The steps are tested through the page, which hands
/// them the camp context and routes their changes (most step tests click „Další“).
/// </summary>
public abstract class ApplicationWizardTestBase
{
    protected BunitContext _ctx = null!;
    protected FakeTimeProvider _clock = null!;
    protected FakeState<ApplicationWizardState> _wizardState = null!;
    protected FakeState<AuthState> _authState = null!;
    protected RecordingDispatcher _dispatcher = null!;
    protected FakeApplicationWizardApiClient _apiClient = null!;
    protected FakeNotificationService _notificationService = null!;
    protected FakeInstanceFeatures _features = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _clock = TestClock.InPrague();
        _ctx.Services.AddSingleton<TimeProvider>(_clock);
        _wizardState = new FakeState<ApplicationWizardState>(new());
        _authState = new FakeState<AuthState>(new());
        _dispatcher = new RecordingDispatcher();
        _apiClient = new FakeApplicationWizardApiClient();
        _notificationService = new FakeNotificationService();
        _features = new FakeInstanceFeatures();

        // Default: authenticated as Parent so existing tests pass
        _authState.SetState(new AuthState
        {
            IsAuthenticated = true,
            UserId = Guid.NewGuid(),
            Email = "parent@example.cz",
            Role = "Parent",
            IsStoreInitialized = true
        });

        _ctx.Services.AddSingleton<IState<ApplicationWizardState>>(_wizardState);
        _ctx.Services.AddSingleton<IState<AuthState>>(_authState);
        _ctx.Services.AddSingleton<IDispatcher>(_dispatcher);
        _ctx.Services.AddSingleton<ITabormatApiClient>(_apiClient);
        _ctx.Services.AddSingleton<INotificationService>(_notificationService);
        _ctx.Services.AddSingleton<IInstanceFeatures>(_features);
        // NavigationLock (ConfirmExternalNavigation) and WizardLayout talk to JS; their calls are not under test here.
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [TearDown]
    public void TearDown()
    {
        _apiClient.CreateGate?.TrySetCanceled();
        _apiClient.ChildPutGate?.TrySetCanceled();
        _apiClient.CustomFieldUploadGate?.TrySetCanceled();
        _apiClient.SensitivePrefillGate?.TrySetCanceled();
        _apiClient.CampDetailGate?.TrySetCanceled();
        _apiClient.DocumentUploadGate?.TrySetCanceled();
        _apiClient.DeleteDocumentGate?.TrySetCanceled();
        _apiClient.ApplicationDetailGate?.TrySetCanceled();
        _ctx.Dispose();
    }

    protected IRenderedComponent<ApplicationWizardPage> Render(Guid? campId = null)
    {
        return _ctx.Render<ApplicationWizardPage>(p => p.Add(x => x.CampId, campId ?? TestCampId));
    }
}
