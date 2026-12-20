using Bunit;
using Bunit.TestDoubles;
using Fluxor;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Pages.Auth;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Shared.DTOs;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared;

namespace Tabormat.Frontend.Tests.Pages.Auth;

[TestFixture]
public class ResetPasswordTests
{
    private BunitContext _ctx = null!;
    private FakeInstanceFeatures _features = null!;
    private FakeApiClient _apiClient = null!;
    private FakeNotificationService _notificationService = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _features = new FakeInstanceFeatures();
        _ctx.Services.AddSingleton<IInstanceFeatures>(_features);
        _apiClient = new FakeApiClient();
        _notificationService = new FakeNotificationService();

        _ctx.Services.AddSingleton<ITabormatApiClient>(_apiClient);
        _ctx.Services.AddSingleton<INotificationService>(_notificationService);
        // The card of the demo accounts.
        _ctx.Services.AddSingleton<IState<AuthState>>(new FakeState<AuthState>(new()));
        _ctx.Services.AddSingleton<IDispatcher>(new RecordingDispatcher());
    }

    [TearDown]
    public void TearDown()
    {
        _ctx.Dispose();
    }

    // A13: browsers and password managers need the purpose of the inputs (WCAG 1.3.5).
    [Test]
    public void PasswordInputs_AreNewPasswords()
    {
        var cut = RenderWithToken();

        Assert.That(cut.FindAll("input[type='password']").Select(i => i.GetAttribute("autocomplete")),
            Is.EqualTo(new[] { "new-password", "new-password" }));
    }

    /// <summary>The link of the e-mail: the token is in the fragment (B-155); null is the address without it.</summary>
    private void SetToken(string? token)
    {
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo(token is null ? "/auth/reset-password" : $"/auth/reset-password#token={Uri.EscapeDataString(token)}");
    }

    private IRenderedComponent<ResetPassword> RenderWithToken(string? token = "valid-token-123")
    {
        SetToken(token);
        return _ctx.Render<ResetPassword>();
    }

    // ============================================================
    // RENDERING & STRUCTURE
    // ============================================================

    [Test]
    public void RendersHeading()
    {
        var cut = RenderWithToken();

        Assert.That(cut.Markup, Does.Contain("Nastavení nového hesla"));
    }

    [Test]
    public void RendersSubheading()
    {
        var cut = RenderWithToken();

        Assert.That(cut.Markup, Does.Contain("Zadejte své nové heslo"));
    }

    [Test]
    public void Subheading_SaysHowLongTheLinkIsValid()
    {
        var cut = RenderWithToken();

        // A valid link opens the form; before typing two passwords the user learns the link's limits
        // (AuthService: 24 h, all of the user's reset tokens are revoked after a successful reset).
        Assert.That(cut.Find("[data-reset-validity]").TextContent,
            Is.EqualTo("Zadejte své nové heslo. Odkaz z e-mailu platí 24 hodin a lze ho použít jen jednou."));
    }

    [Test]
    public void RendersNewPasswordInput()
    {
        var cut = RenderWithToken();

        Assert.That(cut.Markup, Does.Contain("Nové heslo"));
        Assert.That(cut.Markup, Does.Contain("Minimálně 8 znaků"));
    }

    [Test]
    public void RendersConfirmPasswordInput()
    {
        var cut = RenderWithToken();

        Assert.That(cut.Markup, Does.Contain("Potvrzení hesla"));
        Assert.That(cut.Markup, Does.Contain("Zopakujte heslo"));
    }

    [Test]
    public void RendersPasswordInputsAsTypePassword()
    {
        var cut = RenderWithToken();

        var passwordInputs = cut.FindAll("input[type='password']");
        Assert.That(passwordInputs.Count, Is.EqualTo(2));
    }

    [Test]
    public void RendersSubmitButton()
    {
        var cut = RenderWithToken();

        var button = cut.Find("button[type='submit']");
        Assert.That(button, Is.Not.Null);
        Assert.That(button.TextContent, Does.Contain("Nastavit nové heslo"));
    }

    [Test]
    public void RendersBackToLoginLink()
    {
        var cut = RenderWithToken();

        var link = cut.Find("a[href='/auth/login']");
        Assert.That(link, Is.Not.Null);
        Assert.That(link.TextContent, Does.Contain("Zpět na přihlášení"));
    }

    // ============================================================
    // TOKEN HANDLING
    // ============================================================

    [Test]
    public void ShowsError_WhenTokenMissing()
    {
        var cut = _ctx.Render<ResetPassword>();

        Assert.That(cut.Markup, Does.Contain("Odkaz pro nastavení hesla je neúplný. Otevřete ho z e-mailu celý, nebo požádejte o nový."));
    }

    // The form's instructions ("Zadejte své nové heslo. Odkaz platí 24 hodin…") do not stand above the error.
    [Test]
    public void HidesTheFormInstructions_WhenTokenMissing()
    {
        var cut = _ctx.Render<ResetPassword>();

        Assert.That(cut.FindAll("[data-reset-validity]"), Is.Empty);
    }

    [Test]
    public void HidesForm_WhenTokenMissing()
    {
        var cut = _ctx.Render<ResetPassword>();

        var forms = cut.FindAll("form");
        Assert.That(forms.Count, Is.EqualTo(0));
    }

    [Test]
    public void ShowsNewResetLink_WhenTokenMissing()
    {
        var cut = _ctx.Render<ResetPassword>();

        var link = cut.Find("a[href='/auth/forgot-password']");
        Assert.That(link, Is.Not.Null);
        Assert.That(link.TextContent, Does.Contain("Požádat o nový odkaz"));
    }

    [Test]
    public void ShowsForm_WhenTokenPresent()
    {
        var cut = RenderWithToken();

        Assert.That(cut.FindAll("form input[type='password']"), Has.Count.EqualTo(2));
        Assert.That(cut.Markup, Does.Not.Contain("Odkaz pro nastavení hesla je neúplný. Otevřete ho z e-mailu celý, nebo požádejte o nový."));
    }

    [Test]
    public void DoesNotShowTokenError_WhenTokenPresent()
    {
        var cut = RenderWithToken();

        Assert.That(cut.Markup, Does.Not.Contain("Odkaz pro nastavení hesla je neúplný. Otevřete ho z e-mailu celý, nebo požádejte o nový."));
    }

    [Test]
    public void ShowsError_WhenTokenEmpty()
    {
        SetToken("");
        var cut = _ctx.Render<ResetPassword>();

        Assert.That(cut.Markup, Does.Contain("Odkaz pro nastavení hesla je neúplný. Otevřete ho z e-mailu celý, nebo požádejte o nový."));
    }

    // ============================================================
    // FORM SUBMISSION - SUCCESS
    // ============================================================

    [Test]
    public void CallsApiWithCorrectData_OnValidSubmit()
    {
        var cut = RenderWithToken("my-reset-token");

        var inputs = cut.FindAll("input[type='password']");
        inputs[0].Input("NoweHeslo123");
        inputs[1].Input("NoweHeslo123");
        cut.Find("form").Submit();

        Assert.That(_apiClient.LastResetPasswordRequest, Is.Not.Null);
        Assert.That(_apiClient.LastResetPasswordRequest!.Token, Is.EqualTo("my-reset-token"));
        Assert.That(_apiClient.LastResetPasswordRequest.NewPassword, Is.EqualTo("NoweHeslo123"));
    }

    [Test]
    public void ShowsSuccessToast_OnSuccess()
    {
        var cut = RenderWithToken();

        var inputs = cut.FindAll("input[type='password']");
        inputs[0].Input("NoweHeslo123");
        inputs[1].Input("NoweHeslo123");
        cut.Find("form").Submit();

        Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Heslo bylo změněno"));
    }

    // A reset does not revoke the keys of the REST API: the page stays and says so (the link to them leads through the login).
    [Test]
    public void WithWorkingApiKeys_ThePageStays_AndSaysThatTheyStillWork()
    {
        _apiClient.WorkingApiKeys = 2;
        var cut = RenderWithToken();

        var inputs = cut.FindAll("input[type='password']");
        inputs[0].Input("NoweHeslo123");
        inputs[1].Input("NoweHeslo123");
        cut.Find("form").Submit();

        var notice = cut.Find("[data-working-api-keys]");
        Assert.Multiple(() =>
        {
            Assert.That(notice.TextContent, Does.Contain("Heslo je změněné").And.Contain("Dál platí 2 klíče REST API"));
            Assert.That(notice.QuerySelector("[data-check-api-keys]")!.GetAttribute("href"), Is.EqualTo("/organizer/api"));
            Assert.That(notice.QuerySelector("[data-continue]")!.GetAttribute("href"), Is.EqualTo("/auth/login"));
            Assert.That(cut.FindAll("form"), Is.Empty);
            Assert.That(cut.FindAll("[data-reset-validity]"), Is.Empty);
            Assert.That(_ctx.Services.GetRequiredService<NavigationManager>().Uri, Does.EndWith("/auth/reset-password"));
            Assert.That(_notificationService.LastSuccessMessage, Is.Null);
        });
    }

    [Test]
    public void RedirectsToLogin_OnSuccess()
    {
        var cut = RenderWithToken();

        var inputs = cut.FindAll("input[type='password']");
        inputs[0].Input("NoweHeslo123");
        inputs[1].Input("NoweHeslo123");
        cut.Find("form").Submit();

        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        Assert.That(nav.Uri, Does.Contain("/auth/login"));
    }

    // ============================================================
    // LINK CHECKED WHEN THE PAGE OPENS (B-030)
    // ============================================================

    // A used or expired link used to be found out only after both passwords were typed and sent.
    [Test]
    public void InvalidLink_ShowsTheExpiredLinkStateAtOnce_WithoutTheForm()
    {
        _apiClient.LinkIsValid = false;

        var cut = RenderWithToken("pouzity-token");

        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.ValidatedTokens, Is.EqualTo(new[] { "pouzity-token" }));
            Assert.That(cut.Find("[role='alert'] p").TextContent.Trim(), Is.EqualTo("Odkaz vypršel nebo už byl použit – požádejte o nový."));
            Assert.That(cut.Find("a[href='/auth/forgot-password']").TextContent.Trim(), Is.EqualTo("Požádat o nový odkaz"));
            Assert.That(cut.FindAll("form"), Is.Empty);
            Assert.That(cut.FindAll("[data-reset-validity]"), Is.Empty, "no instructions above a link that cannot be used");
            Assert.That(_apiClient.LastResetPasswordRequest, Is.Null);
        });
    }

    [Test]
    public void ValidLink_ShowsTheForm()
    {
        var cut = RenderWithToken("platny-token");

        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.ValidatedTokens, Is.EqualTo(new[] { "platny-token" }));
            Assert.That(cut.FindAll("form"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("[role='alert']"), Is.Empty);
        });
    }

    // While the link is being checked there is no form to fill in yet (it could still turn out to be invalid).
    [Test]
    public void WhileTheLinkIsChecked_ShowsALoadingStateInsteadOfTheForm()
    {
        _apiClient.ValidateGate = new TaskCompletionSource<PasswordResetTokenStatusResponse>();

        var cut = RenderWithToken();

        Assert.That(cut.FindAll("[data-reset-link-checking]"), Has.Count.EqualTo(1));
        Assert.That(cut.FindAll("form"), Is.Empty);

        cut.InvokeAsync(() => _apiClient.ValidateGate.SetResult(new PasswordResetTokenStatusResponse { IsValid = true }));

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("form"), Has.Count.EqualTo(1)));
        Assert.That(cut.FindAll("[data-reset-link-checking]"), Is.Empty);
    }

    // Only an answer "invalid" closes the form: without an answer (rate limit, server error, no connection) the user can
    // still set the password, and the reset checks the link itself.
    [Test]
    public void LinkCheckWithoutAnAnswer_LeavesTheFormUsable()
    {
        _apiClient.ValidateException = new HttpRequestException("Connection refused");

        var cut = RenderWithToken();
        var inputs = cut.FindAll("input[type='password']");
        inputs[0].Input("NoweHeslo123");
        inputs[1].Input("NoweHeslo123");
        cut.Find("form").Submit();

        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.LastResetPasswordRequest?.Token, Is.EqualTo("valid-token-123"));
            Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Heslo bylo změněno"));
        });
    }

    [Test]
    public void MissingToken_IsNotChecked()
    {
        var cut = _ctx.Render<ResetPassword>();

        Assert.That(_apiClient.ValidatedTokens, Is.Empty);
        Assert.That(cut.Markup, Does.Contain("Odkaz pro nastavení hesla je neúplný."));
    }

    // ============================================================
    // THE TOKEN TRAVELS IN THE FRAGMENT (B-155)
    // ============================================================

    // The token was in the query string of the link and of the check, so the access log of a proxy kept a usable reset link. It is in the fragment now,
    // which the browser never sends: the page reads it, removes it from the address (the history keeps no token) and sends it in the body of the check.
    [Test]
    public void TheTokenOfTheFragment_IsCheckedOnce_AndRemovedFromTheAddress()
    {
        var cut = RenderWithToken("Ab_9-xY");
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();

        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.ValidatedTokens, Is.EqualTo(new[] { "Ab_9-xY" }));
            Assert.That(nav.Uri, Is.EqualTo(nav.BaseUri + "auth/reset-password"), "the address keeps no token");
            Assert.That(cut.FindAll("form"), Has.Count.EqualTo(1));
        });

        // The router renders the page again for the address without the fragment: nothing is checked again and the token read stays.
        cut.Render();
        var inputs = cut.FindAll("input[type='password']");
        inputs[0].Input("NoweHeslo123");
        inputs[1].Input("NoweHeslo123");
        cut.Find("form").Submit();

        Assert.That(_apiClient.ValidatedTokens, Has.Count.EqualTo(1));
        Assert.That(_apiClient.LastResetPasswordRequest?.Token, Is.EqualTo("Ab_9-xY"));
    }

    [Test]
    public void TheRemovalOfTheFragment_ReplacesTheEntryOfTheHistory()
    {
        var nav = (BunitNavigationManager)_ctx.Services.GetRequiredService<NavigationManager>();
        RenderWithToken();

        var last = nav.History.First();
        Assert.That(last.Uri, Is.EqualTo("/auth/reset-password"));
        Assert.That(last.Options.ReplaceHistoryEntry, Is.True);
    }

    [Test]
    public void ATokenInTheQueryString_IsNotTaken()
    {
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo(nav.GetUriWithQueryParameter("token", "z-query"));

        var cut = _ctx.Render<ResetPassword>();

        Assert.That(_apiClient.ValidatedTokens, Is.Empty);
        Assert.That(cut.Markup, Does.Contain("Odkaz pro nastavení hesla je neúplný."));
    }

    [Test]
    public void TeamInvitationOpenedOverResetPage_LeavesTheLinkForTheInvitationPage()
    {
        RenderWithToken("reset-link");
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        const string invitation = "auth/accept-invitation#token=invitation-link";

        nav.NavigateTo("/" + invitation);

        Assert.Multiple(() =>
        {
            Assert.That(nav.Uri, Is.EqualTo(nav.BaseUri + invitation));
            Assert.That(_apiClient.ValidatedTokens, Is.EqualTo(new[] { "reset-link" }));
        });
    }

    // A second link opened over the page already open only changes the fragment, so the page is not created again: it takes the new token.
    // Only the navigation happens, no render from outside: the router sets no parameter of a page that has none, so the page renders again
    // only because it listens to the address itself (the test called Render here and passed while the browser kept the error of the old link).
    [Test]
    public void ANewLinkOverTheOpenPage_IsChecked()
    {
        _apiClient.LinkIsValid = false;
        var cut = RenderWithToken("stary-token");
        _apiClient.LinkIsValid = true;

        SetToken("novy-token");

        cut.WaitForAssertion(() => Assert.Multiple(() =>
        {
            Assert.That(_apiClient.ValidatedTokens, Is.EqualTo(new[] { "stary-token", "novy-token" }));
            Assert.That(cut.FindAll("form"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("[role='alert']"), Is.Empty);
        }));
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        Assert.That(nav.Uri, Is.EqualTo(nav.BaseUri + "auth/reset-password"), "the address keeps no token of the new link either");
    }

    // A check of an older link that answers after the new link was taken does not decide about the new one.
    [Test]
    public void TheAnswerForAnOlderLink_DoesNotOverwriteTheNewOne()
    {
        _apiClient.ValidateGate = new TaskCompletionSource<PasswordResetTokenStatusResponse>();
        var oldCheck = _apiClient.ValidateGate;
        var cut = RenderWithToken("stary-token");

        _apiClient.ValidateGate = null;
        SetToken("novy-token");
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("form"), Has.Count.EqualTo(1)));

        cut.InvokeAsync(() => oldCheck.SetResult(new PasswordResetTokenStatusResponse { IsValid = false }));

        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.ValidatedTokens, Is.EqualTo(new[] { "stary-token", "novy-token" }));
            Assert.That(cut.FindAll("form"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("[role='alert']"), Is.Empty);
        });
    }

    // ============================================================
    // INVALID TOKEN - API ERRORS
    // ============================================================

    // The invalid-token layout ("Požádat o nový odkaz", no form) is only about the token, so it always shows the page's
    // own text. Regression: the API answers { "error": "Neplatný nebo expirovaný token pro reset hesla." } and the real
    // client puts it into ProblemDetails.Extensions – the page showed that server text instead of its own.
    [Test]
    public void ShowsTokenInvalidError_On400ServiceError()
    {
        _apiClient.ResetPasswordException = TestDoubles.ApiErrorResponses.ServiceError(400, "Neplatný nebo expirovaný token pro reset hesla.");

        var cut = RenderWithToken();

        var inputs = cut.FindAll("input[type='password']");
        inputs[0].Input("NoweHeslo123");
        inputs[1].Input("NoweHeslo123");
        cut.Find("form").Submit();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[role='alert'] p").TextContent.Trim(), Is.EqualTo("Odkaz vypršel nebo už byl použit – požádejte o nový."));
            Assert.That(cut.FindAll("form"), Is.Empty);
            Assert.That(cut.Find("a[href='/auth/forgot-password']").TextContent.Trim(), Is.EqualTo("Požádat o nový odkaz"));
        });
    }

    [Test]
    public void ShowsTokenInvalidError_On404()
    {
        _apiClient.ResetPasswordException = new ApiException<ProblemDetails>(
            "Not Found", 404, "",
            new Dictionary<string, IEnumerable<string>>(),
            new ProblemDetails { Detail = "Token nebyl nalezen." },
            null!);

        var cut = RenderWithToken();

        var inputs = cut.FindAll("input[type='password']");
        inputs[0].Input("NoweHeslo123");
        inputs[1].Input("NoweHeslo123");
        cut.Find("form").Submit();

        Assert.That(cut.Find("[role='alert'] p").TextContent.Trim(), Is.EqualTo("Odkaz vypršel nebo už byl použit – požádejte o nový."));
    }

    [Test]
    public void HidesForm_OnInvalidToken()
    {
        _apiClient.ResetPasswordException = new ApiException<ProblemDetails>(
            "Bad Request", 400, "",
            new Dictionary<string, IEnumerable<string>>(),
            new ProblemDetails { Detail = "Token neplatný." },
            null!);

        var cut = RenderWithToken();

        var inputs = cut.FindAll("input[type='password']");
        inputs[0].Input("NoweHeslo123");
        inputs[1].Input("NoweHeslo123");
        cut.Find("form").Submit();

        var forms = cut.FindAll("form");
        Assert.That(forms.Count, Is.EqualTo(0));
    }

    [Test]
    public void ShowsNewResetLink_OnInvalidToken()
    {
        _apiClient.ResetPasswordException = new ApiException<ProblemDetails>(
            "Bad Request", 400, "",
            new Dictionary<string, IEnumerable<string>>(),
            new ProblemDetails { Detail = "Token neplatný." },
            null!);

        var cut = RenderWithToken();

        var inputs = cut.FindAll("input[type='password']");
        inputs[0].Input("NoweHeslo123");
        inputs[1].Input("NoweHeslo123");
        cut.Find("form").Submit();

        var link = cut.Find("a[href='/auth/forgot-password']");
        Assert.That(link, Is.Not.Null);
        Assert.That(link.TextContent, Does.Contain("Požádat o nový odkaz"));
    }

    [Test]
    public void ShowsDefaultTokenError_WhenProblemDetailsNull_On400()
    {
        _apiClient.ResetPasswordException = new ApiException<ProblemDetails>(
            "Bad Request", 400, "",
            new Dictionary<string, IEnumerable<string>>(),
            null!,
            null!);

        var cut = RenderWithToken();

        var inputs = cut.FindAll("input[type='password']");
        inputs[0].Input("NoweHeslo123");
        inputs[1].Input("NoweHeslo123");
        cut.Find("form").Submit();

        Assert.That(cut.Markup, Does.Contain("Odkaz vypršel nebo už byl použit – požádejte o nový."));
    }

    [Test]
    public void ShowsDefaultTokenError_OnPlainApiException400()
    {
        _apiClient.ResetPasswordException = new ApiException(
            "Bad Request", 400, "",
            new Dictionary<string, IEnumerable<string>>(),
            null!);

        var cut = RenderWithToken();

        var inputs = cut.FindAll("input[type='password']");
        inputs[0].Input("NoweHeslo123");
        inputs[1].Input("NoweHeslo123");
        cut.Find("form").Submit();

        Assert.That(cut.Markup, Does.Contain("Odkaz vypršel nebo už byl použit – požádejte o nový."));
    }

    // ============================================================
    // OTHER API ERRORS
    // ============================================================

    [Test]
    public void ShowsServerError_On500()
    {
        _apiClient.ResetPasswordException = new ApiException<ProblemDetails>(
            "Server Error", 500, "",
            new Dictionary<string, IEnumerable<string>>(),
            new ProblemDetails { Detail = "Interní chyba serveru." },
            null!);

        var cut = RenderWithToken();

        var inputs = cut.FindAll("input[type='password']");
        inputs[0].Input("NoweHeslo123");
        inputs[1].Input("NoweHeslo123");
        cut.Find("form").Submit();

        Assert.That(cut.Markup, Does.Contain("Interní chyba serveru."));
    }

    [Test]
    public void KeepsForm_OnServerError()
    {
        _apiClient.ResetPasswordException = new ApiException<ProblemDetails>(
            "Server Error", 500, "",
            new Dictionary<string, IEnumerable<string>>(),
            new ProblemDetails { Detail = "Chyba" },
            null!);

        var cut = RenderWithToken();

        var inputs = cut.FindAll("input[type='password']");
        inputs[0].Input("NoweHeslo123");
        inputs[1].Input("NoweHeslo123");
        cut.Find("form").Submit();

        AssertFormReadyForRetry(cut);
    }

    // The form stays with an enabled submit, so the user can retry.
    private void AssertFormReadyForRetry(IRenderedComponent<ResetPassword> cut)
    {
        Assert.That(cut.FindAll("form input[type='password']"), Has.Count.EqualTo(2));
        Assert.That(cut.Find("button[type='submit']").HasAttribute("disabled"), Is.False);
        Assert.That(_notificationService.SuccessMessages, Is.Empty);
    }

    [Test]
    public void ShowsConnectionError_OnHttpRequestException()
    {
        _apiClient.ResetPasswordException = new HttpRequestException("Connection refused");

        var cut = RenderWithToken();

        var inputs = cut.FindAll("input[type='password']");
        inputs[0].Input("NoweHeslo123");
        inputs[1].Input("NoweHeslo123");
        cut.Find("form").Submit();

        Assert.That(cut.Markup, Does.Contain("Nepodařilo se připojit k serveru."));
    }

    [Test]
    public void KeepsForm_OnConnectionError()
    {
        _apiClient.ResetPasswordException = new HttpRequestException("Connection refused");

        var cut = RenderWithToken();

        var inputs = cut.FindAll("input[type='password']");
        inputs[0].Input("NoweHeslo123");
        inputs[1].Input("NoweHeslo123");
        cut.Find("form").Submit();

        AssertFormReadyForRetry(cut);
    }

    [Test]
    public void ShowsDefaultError_OnGenericException()
    {
        _apiClient.ResetPasswordException = new InvalidOperationException("Unknown");

        var cut = RenderWithToken();

        var inputs = cut.FindAll("input[type='password']");
        inputs[0].Input("NoweHeslo123");
        inputs[1].Input("NoweHeslo123");
        cut.Find("form").Submit();

        Assert.That(cut.Markup, Does.Contain("Nastala neočekávaná chyba. Zkuste to prosím znovu."));
    }

    [Test]
    public void DoesNotShowSuccessToast_OnError()
    {
        _apiClient.ResetPasswordException = new HttpRequestException("Connection refused");

        var cut = RenderWithToken();

        var inputs = cut.FindAll("input[type='password']");
        inputs[0].Input("NoweHeslo123");
        inputs[1].Input("NoweHeslo123");
        cut.Find("form").Submit();

        Assert.That(_notificationService.LastSuccessMessage, Is.Null);
    }

    // ============================================================
    // VALIDATION
    // ============================================================

    [Test]
    public void DoesNotSubmit_WhenPasswordsEmpty()
    {
        var cut = RenderWithToken();

        cut.Find("form").Submit();

        Assert.That(_apiClient.LastResetPasswordRequest, Is.Null);
    }

    [Test]
    public void DoesNotSubmit_WhenPasswordTooShort()
    {
        var cut = RenderWithToken();

        var inputs = cut.FindAll("input[type='password']");
        inputs[0].Input("short");
        inputs[1].Input("short");
        cut.Find("form").Submit();

        Assert.That(_apiClient.LastResetPasswordRequest, Is.Null);
    }

    [Test]
    public void DoesNotSubmit_WhenPasswordsDontMatch()
    {
        var cut = RenderWithToken();

        var inputs = cut.FindAll("input[type='password']");
        inputs[0].Input("NoweHeslo123");
        inputs[1].Input("JineHeslo456");
        cut.Find("form").Submit();

        Assert.That(_apiClient.LastResetPasswordRequest, Is.Null);
    }

    [Test]
    public void ShowsPasswordMismatchError()
    {
        var cut = RenderWithToken();

        var inputs = cut.FindAll("input[type='password']");
        inputs[0].Input("NoweHeslo123");
        inputs[1].Input("JineHeslo456");
        cut.Find("form").Submit();

        Assert.That(cut.Markup, Does.Contain("Hesla se neshodují."));
    }

    [Test]
    public void ShowsMinLengthError()
    {
        var cut = RenderWithToken();

        var inputs = cut.FindAll("input[type='password']");
        inputs[0].Input("short");
        inputs[1].Input("short");
        cut.Find("form").Submit();

        Assert.That(cut.Markup, Does.Contain("Heslo musí mít alespoň 8 znaků."));
    }

    [Test]
    public void ShowsRequiredError_WhenNewPasswordEmpty()
    {
        var cut = RenderWithToken();

        var inputs = cut.FindAll("input[type='password']");
        inputs[1].Input("SomePassword123");
        cut.Find("form").Submit();

        Assert.That(cut.Markup, Does.Contain("Heslo je povinné."));
    }

    [Test]
    public void ShowsRequiredError_WhenConfirmPasswordEmpty()
    {
        var cut = RenderWithToken();

        var inputs = cut.FindAll("input[type='password']");
        inputs[0].Input("NoweHeslo123");
        cut.Find("form").Submit();

        Assert.That(cut.Markup, Does.Contain("Potvrzení hesla je povinné."));
    }

    [Test]
    public void DoesNotShowErrorAlert_Initially()
    {
        var cut = RenderWithToken();

        Assert.That(cut.Markup, Does.Not.Contain("role=\"alert\""));
    }

    // ============================================================
    // LOADING STATE
    // ============================================================

    [Test]
    public void ShowsSubmitText_WhenNotLoading()
    {
        var cut = RenderWithToken();

        var button = cut.Find("button[type='submit']");
        Assert.That(button.TextContent, Does.Contain("Nastavit nové heslo"));
    }

    // ============================================================
    // NAVIGATION
    // ============================================================

    [Test]
    public void BackToLoginLink_PointsToLoginPage()
    {
        var cut = RenderWithToken();

        var link = cut.Find("a[href='/auth/login']");
        Assert.That(link.GetAttribute("href"), Is.EqualTo("/auth/login"));
    }

    [Test]
    public void NewResetLink_PointsToForgotPasswordPage()
    {
        var cut = _ctx.Render<ResetPassword>();

        var link = cut.Find("a[href='/auth/forgot-password']");
        Assert.That(link.GetAttribute("href"), Is.EqualTo("/auth/forgot-password"));
    }

    // ============================================================
    // RETRY
    // ============================================================

    [Test]
    public void CanRetryAfterConnectionError()
    {
        _apiClient.ResetPasswordException = new HttpRequestException("Connection refused");

        var cut = RenderWithToken();

        var inputs = cut.FindAll("input[type='password']");
        inputs[0].Input("NoweHeslo123");
        inputs[1].Input("NoweHeslo123");
        cut.Find("form").Submit();

        Assert.That(cut.Markup, Does.Contain("Nepodařilo se připojit k serveru."));

        // Fix the connection
        _apiClient.ResetPasswordException = null;

        cut.Find("form").Submit();

        Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Heslo bylo změněno"));
    }

    // ============================================================
    // FAKES
    // ============================================================

    private class FakeApiClient : FakeTabormatApiClientBase
    {
        public Exception? ResetPasswordException { get; set; }
        public ResetPasswordRequest? LastResetPasswordRequest { get; private set; }
        public int WorkingApiKeys { get; set; }

        // The check of the link when the page opens (B-030): valid unless a test says otherwise.
        public bool LinkIsValid { get; set; } = true;
        public Exception? ValidateException { get; set; }
        public TaskCompletionSource<PasswordResetTokenStatusResponse>? ValidateGate { get; set; }
        public List<string?> ValidatedTokens { get; } = new();

        public override Task<PasswordResetTokenStatusResponse> ValidateResetPasswordTokenAsync(ValidateResetPasswordTokenRequest body, CancellationToken cancellationToken = default)
        {
            ValidatedTokens.Add(body.Token);
            if (ValidateException != null) throw ValidateException;
            if (ValidateGate != null) return ValidateGate.Task;
            return Task.FromResult(new PasswordResetTokenStatusResponse { IsValid = LinkIsValid });
        }

        public override Task<ResetPasswordResponse> ResetPasswordAsync(ResetPasswordRequest body, CancellationToken ct = default)
        {
            LastResetPasswordRequest = body;
            if (ResetPasswordException != null) throw ResetPasswordException;
            return Task.FromResult(new ResetPasswordResponse { Message = "Heslo bylo úspěšně resetováno.", WorkingApiKeys = WorkingApiKeys });
        }
    }

    // ============================================================
    // THE PUBLIC DEMO: the API refuses it, the page says so first
    // ============================================================

    // No link of a demo comes by e-mail: the page gives the reason, checks no link and offers no form.
    [Test]
    public void OnTheDemo_ThePageGivesTheReason_ChecksNoLink_AndHasNoForm()
    {
        _features.Demo = DemoTestAccounts.Info();

        var cut = RenderWithToken("odkaz-z-ukazky");

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-demo-notice]").TextContent, Does.Contain(DemoTexts.Accounts));
            Assert.That(cut.FindAll("form"), Is.Empty);
            Assert.That(cut.FindAll("[data-reset-validity]"), Is.Empty);
            Assert.That(_apiClient.ValidatedTokens, Is.Empty);
            Assert.That(cut.FindAll("a[data-demo-use]").Select(a => a.GetAttribute("href")), Does.Contain("/auth/login?demoAccount=poradatel%40tabormat.test"));
            Assert.That(cut.Find("a[href='/auth/login']").TextContent, Does.Contain("Zpět na přihlášení"));
        });
    }

    /// <summary>What the instance offers, answered when the test says so (the real one comes over the network).</summary>
    private sealed class GatedInstanceFeatures : IInstanceFeatures
    {
        public TaskCompletionSource<InstanceFeaturesResponse> Gate { get; } = new();

        public Task<InstanceFeaturesResponse> GetAsync() => Gate.Task;

        public void Invalidate() { }
    }

    // B-030 still holds while the answer about the instance is on its way: the page shows the check of the link, no form and no error of a
    // missing link, and checks the link once the answer is there.
    [TestCase("platny-token")]
    [TestCase(null)]
    public void WhileTheInstanceIsAsked_ThePageShowsTheCheck_NeverTheForm(string? token)
    {
        var features = new GatedInstanceFeatures();
        _ctx.Services.AddSingleton<IInstanceFeatures>(features);

        var cut = RenderWithToken(token);

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("form"), Is.Empty);
            Assert.That(cut.FindAll("[data-reset-link-checking]"), Has.Count.EqualTo(1));
            Assert.That(_apiClient.ValidatedTokens, Is.Empty);
        });

        cut.InvokeAsync(() => features.Gate.SetResult(new InstanceFeaturesResponse { McpAvailable = true }));

        if (token is null)
        {
            cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("Odkaz pro nastavení hesla je neúplný")));
        }
        else
        {
            cut.WaitForAssertion(() => Assert.That(cut.FindAll("form"), Has.Count.EqualTo(1)));
            Assert.That(_apiClient.ValidatedTokens, Is.EqualTo(new[] { token }));
        }
    }

    [Test]
    public void AnOrdinaryInstance_HasNoDemoNotice()
    {
        var cut = RenderWithToken();

        Assert.That(cut.FindAll("[data-demo-notice], [data-demo-accounts]"), Is.Empty);
    }
}
