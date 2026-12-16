using AngleSharp.Dom;
using Bunit;
using Fluxor;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Pages.Demo;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Store.UI;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Pages.Demo;

/// <summary>
/// „Vyzkoušejte si vlastního pořadatele“: outside a demo one sentence and no call; on it the name, the brand with its preview, one request whatever the visitor
/// clicks, the sign-in of the new organizer (the account before it ends first), the logo uploaded as him, and the sign-in to come back with.
/// </summary>
[TestFixture]
public class DemoOrganizerTests
{
    private static readonly byte[] Logo = [0x89, 0x50, 0x4E, 0x47];

    private BunitContext _ctx = null!;
    private FakeInstanceFeatures _features = null!;
    private Api _api = null!;
    private FakeState<AuthState> _authState = null!;
    private RecordingDispatcher _dispatcher = null!;
    private FakeFileUploadService _uploads = null!;
    private FakeBrandStyles _styles = null!;

    private sealed class Api : FakeTabormatApiClientBase
    {
        public List<CreateDemoOrganizerRequest> Requests { get; } = [];
        public Exception? Failure { get; set; }
        public TaskCompletionSource? Gate { get; set; }
        public CancellationToken LastToken { get; private set; }

        public static CreateDemoOrganizerResponse Answer { get; } = new()
        {
            Session = new LoginResponse
            {
                Token = "token", RefreshToken = "refresh", UserId = Guid.NewGuid(), OrganizerId = Guid.NewGuid(), Role = UserRole.Organizer,
                Email = "zkouska-ab12cd34@tabormat.test", FullName = "Skauti od Řeky, z.s.",
            },
            Password = "abcd-efgh-jkmn",
            ParentEmail = "zkouska-ab12cd34-rodic1@tabormat.test",
            CampId = Guid.NewGuid(),
            CampName = "Letní tábor",
        };

        public override async Task<CreateDemoOrganizerResponse> CreateDemoOrganizerAsync(CreateDemoOrganizerRequest body, CancellationToken cancellationToken = default)
        {
            Requests.Add(body);
            LastToken = cancellationToken;
            if (Gate is not null)
            {
                await Gate.Task;
            }

            return Failure is null ? Answer : throw Failure;
        }
    }

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _features = new FakeInstanceFeatures { Demo = DemoTestAccounts.Info() };
        _api = new Api();
        _authState = new FakeState<AuthState>(new AuthState { IsStoreInitialized = true });
        _uploads = new FakeFileUploadService();
        _styles = new FakeBrandStyles();
        // The effects: the tokens are stored, then the state says who is signed in.
        _dispatcher = new RecordingDispatcher();
        _dispatcher.OnDispatch = action =>
        {
            switch (action)
            {
                case LogoutAction:
                    _authState.SetState(new AuthState { IsStoreInitialized = true });
                    break;
                case EmailVerifiedAction { Response: var session }:
                    _authState.SetState(new AuthState
                    {
                        IsStoreInitialized = true, IsAuthenticated = true, UserId = session.UserId, OrganizerId = session.OrganizerId,
                        Email = session.Email, Role = session.Role.ToString(),
                    });
                    break;
            }
        };

        _ctx.Services.AddSingleton<IInstanceFeatures>(_features);
        _ctx.Services.AddSingleton<ITabormatApiClient>(_api);
        _ctx.Services.AddSingleton<IState<AuthState>>(_authState);
        _ctx.Services.AddSingleton<IDispatcher>(_dispatcher);
        _ctx.Services.AddSingleton<IFileUploadService>(_uploads);
        _ctx.Services.AddSingleton<IBrandStyles>(_styles);
        _ctx.Services.AddSingleton<INotificationService>(new FakeNotificationService());
        // The frame of the sign-in pages has the theme toggle.
        _ctx.Services.AddSingleton<IState<UIState>>(new FakeState<UIState>(new()));
        _ctx.Services.AddSingleton<IThemeService>(new FakeThemeService());
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private static IElement Field(IRenderedComponent<DemoOrganizer> cut, string label)
    {
        var found = cut.FindAll("label").Single(l => l.TextContent.Trim().StartsWith(label, StringComparison.Ordinal));
        return cut.Find($"#{found.GetAttribute("for")}");
    }

    private static string StepOf(IRenderedComponent<DemoOrganizer> cut) => cut.Find("[data-demo-organizer-step]").GetAttribute("data-demo-organizer-step")!;

    private IRenderedComponent<DemoOrganizer> AtTheBrand(string name = "Skauti od Řeky, z.s.", string shortName = "Skauti")
    {
        var cut = _ctx.Render<DemoOrganizer>();
        Field(cut, "Název organizace").Input(name);
        Field(cut, "Zkrácený název").Input(shortName);
        cut.Find("[data-demo-organizer-form='organization']").Submit();
        Assert.That(StepOf(cut), Is.EqualTo("Brand"));
        return cut;
    }

    private static void PickLogo(IRenderedComponent<DemoOrganizer> cut) =>
        BrowserFiles.Select(cut, "[data-demo-organizer-form='brand']", new FakeBrowserFile("logo.png", "image/png", 0, Logo));

    [Test]
    public void OutsideADemo_SaysSo_AndOffersNothing()
    {
        _features.Demo = null;

        var cut = _ctx.Render<DemoOrganizer>();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-demo-organizer-not-demo]").TextContent, Does.Contain("Tato stránka je jen v ukázce").And.Contain(DemoTexts.OnlyOnTheDemo));
            Assert.That(cut.FindAll("form"), Is.Empty);
        });
    }

    [TestCase("", "Název organizace je povinný.")]
    [TestCase(" A ", "Název organizace musí mít 2 až 120 znaků.")]
    public void WithoutAName_StaysAtTheFirstStep(string name, string message)
    {
        var cut = _ctx.Render<DemoOrganizer>();
        Field(cut, "Název organizace").Input(name);

        cut.Find("[data-demo-organizer-form='organization']").Submit();

        Assert.That(StepOf(cut), Is.EqualTo("Organization"));
        Assert.That(cut.Markup, Does.Contain(message));
    }

    [Test]
    public void ThePreview_ShowsTheName_TheLogoAndTheColour_AndSurvivesAStepBack()
    {
        var cut = AtTheBrand();
        Assert.That(cut.FindAll("[data-demo-organizer-preview] [data-brand-icon]"), Has.Count.EqualTo(1), "the tent without a logo");

        PickLogo(cut);
        Field(cut, "Barva organizace").Input("#1a7f4b");
        cut.Find("[data-demo-organizer-back]").Click();
        cut.Find("[data-demo-organizer-form='organization']").Submit();

        var preview = cut.Find("[data-demo-organizer-preview]");
        Assert.Multiple(() =>
        {
            Assert.That(preview.QuerySelector("[data-brand-name]")!.TextContent, Is.EqualTo("Skauti od Řeky, z.s."));
            Assert.That(preview.QuerySelector("[data-brand-logo]")!.GetAttribute("src"), Is.EqualTo($"data:image/png;base64,{Convert.ToBase64String(Logo)}"));
            Assert.That(preview.QuerySelector("[data-demo-organizer-title]")!.TextContent, Is.EqualTo("Přehled – Skauti"));
            Assert.That(_styles.Previews, Is.EqualTo(new[] { "#1a7f4b" }));
            Assert.That(Field(cut, "Barva organizace").GetAttribute("value"), Is.EqualTo("#1a7f4b"));
            Assert.That(_api.Requests, Is.Empty, "nothing is made before the visitor says so");
        });

        cut.Find("[data-demo-organizer-remove-logo]").Click();
        Assert.That(cut.FindAll("[data-demo-organizer-preview] [data-brand-logo]"), Is.Empty);
    }

    [TestCase("logo.gif", "image/gif", 1024, "má nepodporovaný typ")]
    [TestCase("logo.png", "image/png", 3 * 1024 * 1024, "překračuje maximální velikost 2 MB")]
    public void ALogoThePageRefuses_IsSaidAtTheField_AndTheOneBeforeIsDropped(string name, string type, long size, string message)
    {
        var cut = AtTheBrand();
        PickLogo(cut);

        BrowserFiles.Select(cut, "[data-demo-organizer-form='brand']", new FakeBrowserFile(name, type, size));

        Assert.That(cut.Find("[data-demo-organizer-form='brand']").TextContent, Does.Contain(message));
        Assert.That(cut.FindAll("[data-upload-previews], [data-demo-organizer-preview] [data-brand-logo]"), Is.Empty);
    }

    // The button goes with the logo: without this the keyboard would start over at the top of the page.
    [Test]
    public void RemovingTheLogo_KeepsTheFocusAtThePreview()
    {
        var cut = AtTheBrand();
        PickLogo(cut);
        var focused = _ctx.JSInterop.Invocations["Blazor._internal.domWrapper.focus"].Count;

        cut.Find("[data-demo-organizer-remove-logo]").Click();

        _ctx.JSInterop.VerifyFocusAsyncInvoke(focused + 1);
        Assert.That(cut.FindAll("[data-demo-organizer-remove-logo]"), Is.Empty);
    }

    [Test]
    public void AColourThatIsNotOne_IsSaidAtTheField_WithoutARequest()
    {
        var cut = AtTheBrand();
        Field(cut, "Barva organizace").Input("#12");

        cut.Find("[data-demo-organizer-form='brand']").Submit();

        Assert.That(cut.Find("[data-brand-color-field]").TextContent, Does.Contain(BrandColor.InvalidMessage));
        Assert.That(_api.Requests, Is.Empty);
    }

    [Test]
    public void TheOrganization_IsMadeOnce_SignedIn_WithItsLogo_AndTheSignInIsShown()
    {
        _api.Gate = new TaskCompletionSource();
        var cut = AtTheBrand();
        PickLogo(cut);
        Field(cut, "Barva organizace").Input("#1a7f4b");

        cut.Find("[data-demo-organizer-form='brand']").Submit();
        cut.Find("[data-demo-organizer-form='brand']").Submit();
        Assert.That(cut.Find("[data-demo-organizer-create]").HasAttribute("disabled"), Is.True);
        _api.Gate.SetResult();
        cut.WaitForState(() => StepOf(cut) == "Done");

        var request = _api.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That((request.OrganizationName, request.ShortName, request.BrandColor), Is.EqualTo(("Skauti od Řeky, z.s.", "Skauti", "#1A7F4B")));
            Assert.That(_dispatcher.Actions.Select(a => a.GetType()), Is.EqualTo(new[] { typeof(EmailVerifiedAction) }));
            Assert.That(_uploads.UploadLogoCount, Is.EqualTo(1));
            Assert.That((_uploads.LastUploadLogoOrganizerId, _uploads.LastUploadLogoData), Is.EqualTo((Api.Answer.Session.OrganizerId, Logo)));
            Assert.That(_styles.AccountBrands, Is.EqualTo(new[] { true }));
            Assert.That(_styles.PreviewsCleared, Is.EqualTo(1));
            Assert.That(cut.Find("h2").TextContent, Is.EqualTo("Organizace Skauti od Řeky, z.s. je založená"));
            Assert.That(cut.FindAll("[data-demo-organizer-sign-in] [data-copy-text]").Select(p => p.TextContent),
                Is.EqualTo(new[] { "zkouska-ab12cd34@tabormat.test", "abcd-efgh-jkmn", "zkouska-ab12cd34-rodic1@tabormat.test" }));
            Assert.That(cut.Find("[data-demo-organizer-open-app]").GetAttribute("href"), Is.EqualTo("/organizer/dashboard"));
            Assert.That(cut.Find("[data-demo-organizer-open-event]").GetAttribute("href"), Is.EqualTo($"/parent/camps/{Api.Answer.CampId}"));
            Assert.That(cut.Find("[data-demo-organizer-setup]").TextContent, Does.Contain("/setup").And.Contain("setup token").And.Contain("SMTP"));
        });
    }

    [Test]
    public void SomebodySignedIn_IsToldSo_AndSignedOutFirst()
    {
        _authState.SetStateWithoutNotify(new AuthState
        {
            IsStoreInitialized = true, IsAuthenticated = true, UserId = Guid.NewGuid(), Email = DemoTestAccounts.PaidParent, Role = "Parent",
        });
        var cut = _ctx.Render<DemoOrganizer>();
        Assert.That(cut.Find("[data-demo-organizer-signs-out]").TextContent, Does.Contain(DemoTestAccounts.PaidParent));

        cut = AtTheBrand();
        cut.Find("[data-demo-organizer-form='brand']").Submit();
        cut.WaitForState(() => StepOf(cut) == "Done");

        Assert.That(_dispatcher.Actions.Select(a => a.GetType()), Is.EqualTo(new[] { typeof(LogoutAction), typeof(EmailVerifiedAction) }));
        Assert.That(_uploads.UploadLogoCount, Is.Zero);
    }

    [Test]
    public void ARefusal_IsSaid_AndTheVisitorMayTryAgain()
    {
        _api.Failure = ApiErrorResponses.ServiceError(409, "Ukázka je plná.");
        var cut = AtTheBrand();
        cut.Find("[data-demo-organizer-form='brand']").Submit();

        Assert.That(cut.Find("[data-demo-organizer-error]").TextContent, Does.Contain("Ukázka je plná."));
        Assert.That(_dispatcher.Actions, Is.Empty);

        _api.Failure = null;
        cut.Find("[data-demo-organizer-form='brand']").Submit();
        cut.WaitForState(() => StepOf(cut) == "Done");
        Assert.That(_api.Requests, Has.Count.EqualTo(2));
    }

    // The organization is made by then: a logo the server refuses is said beside the sign-in, and nothing makes another one.
    [Test]
    public void ALogoThatFails_IsSaid_BesideTheOrganization()
    {
        _uploads.UploadLogoResult = new FileUploadResult { Success = false, ErrorMessage = "Soubor není obrázek." };
        var cut = AtTheBrand();
        PickLogo(cut);

        cut.Find("[data-demo-organizer-form='brand']").Submit();
        cut.WaitForState(() => StepOf(cut) == "Done");

        Assert.That(cut.Find("[data-demo-organizer-logo-failed]").TextContent, Does.Contain("Soubor není obrázek.").And.Contain("v jejím profilu"));
        Assert.That(_api.Requests, Has.Count.EqualTo(1));
    }

    // The answer may be on its way when the request is cancelled, so it comes here in spite of that: the visitor elsewhere keeps the account he is signed in to.
    [TestCase(false)]
    [TestCase(true)]
    public async Task LeavingWhileTheOrganizationIsBeingMade_CancelsIt_AndSignsNobodyInOrOut(bool aborted)
    {
        _authState.SetStateWithoutNotify(new AuthState
        {
            IsStoreInitialized = true, IsAuthenticated = true, UserId = Guid.NewGuid(), Email = DemoTestAccounts.PaidParent, Role = "Parent",
        });
        _api.Gate = new TaskCompletionSource();
        _api.Failure = aborted ? new OperationCanceledException() : null;
        var cut = AtTheBrand();
        PickLogo(cut);
        var submit = cut.Find("[data-demo-organizer-form='brand']").SubmitAsync();
        Assert.That(_api.LastToken.IsCancellationRequested, Is.False);

        await _ctx.DisposeComponentsAsync();
        _api.Gate.SetResult();
        await submit;

        Assert.Multiple(() =>
        {
            Assert.That(_api.LastToken.IsCancellationRequested, Is.True);
            Assert.That(_dispatcher.Actions, Is.Empty);
            Assert.That(_uploads.UploadLogoCount, Is.Zero);
            Assert.That(_styles.AccountBrands, Is.Empty);
        });
    }

    [Test]
    public async Task AColourNobodySaved_DoesNotOutliveThePage()
    {
        var cut = AtTheBrand();
        Field(cut, "Barva organizace").Input("#1a7f4b");

        await _ctx.DisposeComponentsAsync();

        Assert.That(_styles.PreviewsCleared, Is.EqualTo(1));
    }
}
