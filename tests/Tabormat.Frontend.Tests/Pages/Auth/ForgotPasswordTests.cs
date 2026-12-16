using Bunit;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Pages.Auth;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Shared.DTOs;
using Fluxor;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Frontend.Services;
using Tabormat.Shared;

namespace Tabormat.Frontend.Tests.Pages.Auth;

[TestFixture]
public class ForgotPasswordTests
{
    private BunitContext _ctx = null!;
    private FakeInstanceFeatures _features = null!;
    private FakeApiClient _apiClient = null!;
    private FakeState<AuthState> _authState = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _features = new FakeInstanceFeatures();
        _ctx.Services.AddSingleton<IInstanceFeatures>(_features);
        _apiClient = new FakeApiClient();
        _authState = new FakeState<AuthState>(new());

        _ctx.Services.AddSingleton<ITabormatApiClient>(_apiClient);
        _ctx.Services.AddSingleton<IState<AuthState>>(_authState);
        _ctx.Services.AddSingleton<IDispatcher>(new RecordingDispatcher());
    }

    // A12: a signed-in user saw the forgot-password form (the login page already sent him home).
    [Test]
    public void SignedInUser_IsSentToTheHomePageOfHisRole()
    {
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        _authState.SetStateWithoutNotify(new AuthState { IsAuthenticated = true, Role = "Parent", UserId = Guid.NewGuid() });

        _ctx.Render<ForgotPassword>();

        Assert.That(nav.Uri, Is.EqualTo(nav.BaseUri + "parent/camps"));
    }

    [Test]
    public void AnonymousVisitor_StaysOnTheForm_UntilTheStoredSessionIsRestored()
    {
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        var start = nav.Uri;

        _ctx.Render<ForgotPassword>();
        Assert.That(nav.Uri, Is.EqualTo(start));

        _authState.SetState(new AuthState { IsAuthenticated = true, Role = "Organizer", UserId = Guid.NewGuid() });

        Assert.That(nav.Uri, Is.EqualTo(nav.BaseUri + "organizer/dashboard"));
    }

    [TearDown]
    public void TearDown()
    {
        _ctx.Dispose();
    }

    // A13: browsers and password managers need the purpose of the inputs (WCAG 1.3.5).
    [Test]
    public void EmailInput_DeclaresItsAutocompletePurpose()
    {
        var cut = _ctx.Render<ForgotPassword>();

        Assert.That(cut.Find("input[type='email']").GetAttribute("autocomplete"), Is.EqualTo("email"));
    }

    // ============================================================
    // RENDERING & STRUCTURE
    // ============================================================

    [Test]
    public void RendersHeading()
    {
        var cut = _ctx.Render<ForgotPassword>();

        Assert.That(cut.Markup, Does.Contain("Zapomenuté heslo"));
    }

    [Test]
    public void RendersSubheading()
    {
        var cut = _ctx.Render<ForgotPassword>();

        Assert.That(cut.Markup, Does.Contain("Zadejte e-mail pro obnovení hesla"));
    }

    [Test]
    public void RendersEmailInput()
    {
        var cut = _ctx.Render<ForgotPassword>();

        Assert.That(cut.Markup, Does.Contain("E-mail"));
        Assert.That(cut.Markup, Does.Contain("vas@email.cz"));
    }

    [Test]
    public void RendersEmailInputAsTypeEmail()
    {
        var cut = _ctx.Render<ForgotPassword>();

        var emailInput = cut.FindAll("input[type='email']");
        Assert.That(emailInput.Count, Is.GreaterThanOrEqualTo(1));
    }

    [Test]
    public void RendersSubmitButton()
    {
        var cut = _ctx.Render<ForgotPassword>();

        var button = cut.Find("button[type='submit']");
        Assert.That(button, Is.Not.Null);
        Assert.That(button.TextContent, Does.Contain("Odeslat odkaz"));
    }

    [Test]
    public void RendersBackToLoginLink()
    {
        var cut = _ctx.Render<ForgotPassword>();

        var link = cut.Find("a[href='/auth/login']");
        Assert.That(link, Is.Not.Null);
        Assert.That(link.TextContent, Does.Contain("Zpět na přihlášení"));
    }

    // ============================================================
    // FORM SUBMISSION - SUCCESS
    // ============================================================

    [Test]
    public void ShowsSuccessMessage_AfterValidSubmit()
    {
        var cut = _ctx.Render<ForgotPassword>();

        cut.Find("input[type='email']").Input("test@example.cz");
        cut.Find("form").Submit();

        Assert.That(cut.Markup, Does.Contain("Pokud účet existuje, odeslali jsme odkaz na reset hesla."));
    }

    // After sending, the page says what to do when the mail does not arrive (spam, 24 h validity).
    [Test]
    public void AfterValidSubmit_SaysWhereToLookForTheMail()
    {
        var cut = _ctx.Render<ForgotPassword>();

        cut.Find("input[type='email']").Input("test@example.cz");
        cut.Find("form").Submit();

        Assert.That(cut.Find("[data-forgot-hint]").TextContent, Does.Contain("nevyžádané pošty").And.Contain("24 hodin"));
    }

    [Test]
    public void HidesForm_AfterSuccessfulSubmit()
    {
        var cut = _ctx.Render<ForgotPassword>();

        cut.Find("input[type='email']").Input("test@example.cz");
        cut.Find("form").Submit();

        var forms = cut.FindAll("form");
        Assert.That(forms.Count, Is.EqualTo(0));
    }

    [Test]
    public void ShowsBackToLoginLink_AfterSuccess()
    {
        var cut = _ctx.Render<ForgotPassword>();

        cut.Find("input[type='email']").Input("test@example.cz");
        cut.Find("form").Submit();

        var link = cut.Find("a[href='/auth/login']");
        Assert.That(link, Is.Not.Null);
        Assert.That(link.TextContent, Does.Contain("Zpět na přihlášení"));
    }

    [Test]
    public void CallsApiWithCorrectEmail()
    {
        var cut = _ctx.Render<ForgotPassword>();

        cut.Find("input[type='email']").Input("uzivatel@email.cz");
        cut.Find("form").Submit();

        Assert.That(_apiClient.LastForgotPasswordRequest?.Email, Is.EqualTo("uzivatel@email.cz"));
    }

    [Test]
    public void AlwaysShowsSuccessMessage_EvenOnApiException()
    {
        _apiClient.ForgotPasswordException = new ApiException("err", 500, "response",
            new Dictionary<string, IEnumerable<string>>(), null!);

        var cut = _ctx.Render<ForgotPassword>();

        cut.Find("input[type='email']").Input("test@example.cz");
        cut.Find("form").Submit();

        // Security: always shows same message regardless of whether email exists
        Assert.That(cut.Markup, Does.Contain("Pokud účet existuje, odeslali jsme odkaz na reset hesla."));
    }

    [Test]
    public void AlwaysShowsSuccessMessage_EvenOnGenericException()
    {
        _apiClient.ForgotPasswordException = new InvalidOperationException("Unexpected");

        var cut = _ctx.Render<ForgotPassword>();

        cut.Find("input[type='email']").Input("test@example.cz");
        cut.Find("form").Submit();

        Assert.That(cut.Markup, Does.Contain("Pokud účet existuje, odeslali jsme odkaz na reset hesla."));
    }

    // Review I4a-auth#2: 503 (žádost se nepodařilo uložit) a 429 (rate limiter) nezávisí na existenci účtu. Žádost
    // nebyla přijata, takže stránka nesmí tvrdit, že odkaz odešel: ukáže chybu a nechá formulář pro další pokus.
    [TestCase(503)]
    [TestCase(429)]
    public void ShowsRetryError_AndKeepsForm_WhenRequestWasNotAccepted(int statusCode)
    {
        _apiClient.ForgotPasswordException = new ApiException("err", statusCode, "",
            new Dictionary<string, IEnumerable<string>>(), null!);

        var cut = _ctx.Render<ForgotPassword>();

        cut.Find("input[type='email']").Input("test@example.cz");
        cut.Find("form").Submit();

        Assert.That(cut.Find("[role='alert'] p").TextContent,
            Is.EqualTo("Žádost o reset hesla se nepodařilo přijmout. Zkuste to prosím za chvíli znovu."));
        Assert.That(cut.Markup, Does.Not.Contain("Pokud účet existuje"));
        Assert.That(cut.FindAll("form"), Has.Count.EqualTo(1));
        Assert.That(cut.Find("button[type='submit']").HasAttribute("disabled"), Is.False);
    }

    // ============================================================
    // NETWORK ERROR
    // ============================================================

    [Test]
    public void ShowsConnectionError_OnHttpRequestException()
    {
        _apiClient.ForgotPasswordException = new HttpRequestException("Connection refused");

        var cut = _ctx.Render<ForgotPassword>();

        cut.Find("input[type='email']").Input("test@example.cz");
        cut.Find("form").Submit();

        Assert.That(cut.Markup, Does.Contain("Nepodařilo se připojit k serveru."));
    }

    [Test]
    public void DoesNotShowSuccessMessage_OnConnectionError()
    {
        _apiClient.ForgotPasswordException = new HttpRequestException("Connection refused");

        var cut = _ctx.Render<ForgotPassword>();

        cut.Find("input[type='email']").Input("test@example.cz");
        cut.Find("form").Submit();

        Assert.That(cut.Markup, Does.Not.Contain("Pokud účet existuje"));
    }

    [Test]
    public void KeepsForm_OnConnectionError()
    {
        _apiClient.ForgotPasswordException = new HttpRequestException("Connection refused");

        var cut = _ctx.Render<ForgotPassword>();

        cut.Find("input[type='email']").Input("test@example.cz");
        cut.Find("form").Submit();

        // The form stays with the e-mail and an enabled submit, so the user can retry.
        Assert.That(cut.Find("input[type='email']").GetAttribute("value"), Is.EqualTo("test@example.cz"));
        Assert.That(cut.Find("button[type='submit']").HasAttribute("disabled"), Is.False);
        Assert.That(cut.Markup, Does.Not.Contain("Pokud účet existuje, odeslali jsme odkaz na reset hesla."));
    }

    [Test]
    public void ShowsErrorAlert_OnConnectionError()
    {
        _apiClient.ForgotPasswordException = new HttpRequestException("Connection refused");

        var cut = _ctx.Render<ForgotPassword>();

        cut.Find("input[type='email']").Input("test@example.cz");
        cut.Find("form").Submit();

        var alert = cut.Find("[role='alert']");
        Assert.That(alert, Is.Not.Null);
        Assert.That(alert.TextContent, Does.Contain("Nepodařilo se připojit k serveru."));
    }

    // ============================================================
    // VALIDATION
    // ============================================================

    [Test]
    public void DoesNotSubmit_WhenEmailEmpty()
    {
        var cut = _ctx.Render<ForgotPassword>();

        cut.Find("form").Submit();

        Assert.That(_apiClient.LastForgotPasswordRequest, Is.Null);
    }

    [Test]
    public void DoesNotSubmit_WhenEmailInvalid()
    {
        var cut = _ctx.Render<ForgotPassword>();

        cut.Find("input[type='email']").Input("not-an-email");
        cut.Find("form").Submit();

        Assert.That(_apiClient.LastForgotPasswordRequest, Is.Null);
    }

    [Test]
    public void DoesNotShowSuccessMessage_WhenNotSubmitted()
    {
        var cut = _ctx.Render<ForgotPassword>();

        Assert.That(cut.Markup, Does.Not.Contain("Pokud účet existuje"));
    }

    [Test]
    public void DoesNotShowErrorAlert_Initially()
    {
        var cut = _ctx.Render<ForgotPassword>();

        Assert.That(cut.Markup, Does.Not.Contain("role=\"alert\""));
    }

    // ============================================================
    // LOADING STATE
    // ============================================================

    [Test]
    public void ShowsSubmitText_WhenNotLoading()
    {
        var cut = _ctx.Render<ForgotPassword>();

        var button = cut.Find("button[type='submit']");
        Assert.That(button.TextContent, Does.Contain("Odeslat odkaz"));
    }

    // ============================================================
    // SECURITY
    // ============================================================

    [Test]
    public void SameMessage_ForExistingAndNonExistingEmail()
    {
        // Submit with one email
        var cut1 = _ctx.Render<ForgotPassword>();
        cut1.Find("input[type='email']").Input("existing@email.cz");
        cut1.Find("form").Submit();

        // Submit with another email (api throws 404)
        _apiClient.ForgotPasswordException = new ApiException("Not found", 404, "",
            new Dictionary<string, IEnumerable<string>>(), null!);

        var ctx2 = new BunitContext();
        var apiClient2 = new FakeApiClient { ForgotPasswordException = new ApiException("Not found", 404, "", new Dictionary<string, IEnumerable<string>>(), null!) };
        ctx2.Services.AddSingleton<ITabormatApiClient>(apiClient2);
        ctx2.Services.AddSingleton<IInstanceFeatures>(new FakeInstanceFeatures());
        ctx2.Services.AddSingleton<IState<AuthState>>(new FakeState<AuthState>(new()));
        ctx2.Services.AddSingleton<IDispatcher>(new RecordingDispatcher());
        var cut2 = ctx2.Render<ForgotPassword>();
        cut2.Find("input[type='email']").Input("nonexistent@email.cz");
        cut2.Find("form").Submit();

        // Both show the same message
        Assert.That(cut1.Markup, Does.Contain("Pokud účet existuje, odeslali jsme odkaz na reset hesla."));
        Assert.That(cut2.Markup, Does.Contain("Pokud účet existuje, odeslali jsme odkaz na reset hesla."));

        ctx2.Dispose();
    }

    // ============================================================
    // CZECH TEXT
    // ============================================================

    [Test]
    public void BackToLoginLink_InCzech()
    {
        var cut = _ctx.Render<ForgotPassword>();

        var link = cut.Find("a[href='/auth/login']");
        Assert.That(link.TextContent, Does.Contain("Zpět na přihlášení"));
    }

    // ============================================================
    // NAVIGATION
    // ============================================================

    [Test]
    public void BackToLoginLink_PointsToLoginPage()
    {
        var cut = _ctx.Render<ForgotPassword>();

        var link = cut.Find("a[href='/auth/login']");
        Assert.That(link.GetAttribute("href"), Is.EqualTo("/auth/login"));
    }

    [Test]
    public void SuccessState_BackToLoginLink_PointsToLoginPage()
    {
        var cut = _ctx.Render<ForgotPassword>();

        cut.Find("input[type='email']").Input("test@example.cz");
        cut.Find("form").Submit();

        var link = cut.Find("a[href='/auth/login']");
        Assert.That(link.GetAttribute("href"), Is.EqualTo("/auth/login"));
    }

    // ============================================================
    // MULTIPLE SUBMISSIONS
    // ============================================================

    [Test]
    public void CanRetryAfterConnectionError()
    {
        _apiClient.ForgotPasswordException = new HttpRequestException("Connection refused");

        var cut = _ctx.Render<ForgotPassword>();

        // First attempt fails with connection error
        cut.Find("input[type='email']").Input("test@example.cz");
        cut.Find("form").Submit();

        Assert.That(cut.Markup, Does.Contain("Nepodařilo se připojit k serveru."));

        // Fix the connection
        _apiClient.ForgotPasswordException = null;

        // Second attempt succeeds
        cut.Find("form").Submit();

        Assert.That(cut.Markup, Does.Contain("Pokud účet existuje, odeslali jsme odkaz na reset hesla."));
    }

    // ============================================================
    // FAKES
    // ============================================================

    private class FakeApiClient : FakeTabormatApiClientBase
    {
        public Exception? ForgotPasswordException { get; set; }
        public ForgotPasswordRequest? LastForgotPasswordRequest { get; private set; }

        public override Task<MessageResponse> ForgotPasswordAsync(ForgotPasswordRequest body, CancellationToken ct = default)
        {
            LastForgotPasswordRequest = body;
            if (ForgotPasswordException != null) throw ForgotPasswordException;
            return Task.FromResult(new MessageResponse { Message = "Pokud účet existuje, odeslali jsme odkaz na reset hesla." });
        }
    }

    // ============================================================
    // THE PUBLIC DEMO: the API refuses it, the page says so first
    // ============================================================

    [Test]
    public void OnTheDemo_TheFormIsDisabled_WithTheReason_AndSendsNoLink()
    {
        _features.Demo = new DemoInfoResponse();
        var cut = _ctx.Render<ForgotPassword>();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-demo-notice]").TextContent, Does.Contain(DemoTexts.Accounts));
            Assert.That(cut.Find("button[type='submit']").Closest("fieldset[disabled]"), Is.Not.Null, "the submit button is disabled");
        });

        cut.Find("input[type='email']").Input("uzivatel@email.cz");
        cut.Find("form").Submit();

        Assert.That(_apiClient.LastForgotPasswordRequest, Is.Null);
    }

    [Test]
    public void OnTheDemo_TheAccountsLeadToTheLogin_WithTheReturnUrl()
    {
        _features.Demo = DemoTestAccounts.Info();
        _ctx.Services.GetRequiredService<NavigationManager>().NavigateTo("/auth/forgot-password?returnUrl=%2Fparent%2Fapplications");

        var cut = _ctx.Render<ForgotPassword>();

        var links = cut.FindAll("a[data-demo-use]");
        Assert.That(links, Has.Count.EqualTo(3));
        Assert.That(links[2].GetAttribute("href"), Is.EqualTo("/auth/login?demoAccount=rodic4%40tabormat.test&returnUrl=%2Fparent%2Fapplications"));
    }

    // Whoever came from a sign-in on the way somewhere goes back to the same sign-in; an address of another site is not passed on.
    [TestCase("?returnUrl=%2Fparent%2Fapplications", "/auth/login?returnUrl=%2Fparent%2Fapplications")]
    [TestCase("?returnUrl=https%3A%2F%2Fevil.example", "/auth/login")]
    [TestCase("", "/auth/login")]
    public void TheWayBackToTheLogin_KeepsASafeReturnUrl(string query, string expected)
    {
        _ctx.Services.GetRequiredService<NavigationManager>().NavigateTo("/auth/forgot-password" + query);

        var cut = _ctx.Render<ForgotPassword>();

        Assert.That(cut.FindAll("a").Single().GetAttribute("href"), Is.EqualTo(expected));
    }

    [Test]
    public void AnOrdinaryInstance_HasNoDemoNotice_AndAnEnabledForm()
    {
        var cut = _ctx.Render<ForgotPassword>();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-demo-notice], [data-demo-accounts]"), Is.Empty);
            Assert.That(cut.Find("button[type='submit']").Closest("fieldset[disabled]"), Is.Null);
        });
    }
}
