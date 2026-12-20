using Bunit;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Auth;
using Tabormat.Frontend.Pages.Auth;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Shared;

namespace Tabormat.Frontend.Tests.Pages.Auth;

[TestFixture]
public class ChangePasswordTests
{
    private BunitContext _ctx = null!;
    private FakeInstanceFeatures _features = null!;
    private FakeApiClient _apiClient = null!;
    private FakeNotificationService _notificationService = null!;
    private FakeBrowserStorage _browserStorage = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _features = new FakeInstanceFeatures();
        _ctx.Services.AddSingleton<IInstanceFeatures>(_features);
        _apiClient = new FakeApiClient();
        _notificationService = new FakeNotificationService();
        _browserStorage = new FakeBrowserStorage();

        _ctx.Services.AddSingleton<ITabormatApiClient>(_apiClient);
        _ctx.Services.AddSingleton<INotificationService>(_notificationService);
        _ctx.Services.AddSingleton<IBrowserStorage>(_browserStorage);
        _ctx.Services.AddSingleton<IConsentRequestStash>(new FakeConsentRequestStash());
        _ctx.Services.AddScoped<TabormatAuthStateProvider>();
    }

    [TearDown]
    public void TearDown()
    {
        _ctx.Dispose();
    }

    [TestCase("Leader")]
    [TestCase("Viewer")]
    public void TeamMember_ChangesPasswordWithoutLoadingOtherSignInMethods(string role)
    {
        var auth = _ctx.AddAuthorization();
        auth.SetAuthorized("Člen týmu");
        auth.SetRoles("Organizer");
        auth.SetClaims(new System.Security.Claims.Claim("teamRole", role));

        FillAndSubmit(Render());

        Assert.That(_apiClient.LastChangePasswordRequest, Is.Not.Null);
        Assert.That(_apiClient.SignInMethodsAsked, Is.False);
    }

    // A13: browsers and password managers need the purpose of the inputs (WCAG 1.3.5).
    [Test]
    public void PasswordInputs_DeclareCurrentAndNewPassword()
    {
        var cut = Render();

        Assert.That(cut.FindAll("input[type='password']").Select(i => i.GetAttribute("autocomplete")),
            Is.EqualTo(new[] { "current-password", "new-password", "new-password" }));
    }

    private IRenderedComponent<ChangePassword> Render()
    {
        return _ctx.Render<ChangePassword>();
    }

    private void FillAndSubmit(
        IRenderedComponent<ChangePassword> cut,
        string currentPassword = "StareHeslo123",
        string newPassword = "NoveHeslo456",
        string confirmPassword = "NoveHeslo456")
    {
        var inputs = cut.FindAll("input[type='password']");
        inputs[0].Input(currentPassword);
        inputs[1].Input(newPassword);
        inputs[2].Input(confirmPassword);
        cut.Find("form").Submit();
    }

    // ============================================================
    // RENDERING & STRUCTURE
    // ============================================================

    [Test]
    public void PageHeading_IsLevelOne()
    {
        var cut = Render();

        Assert.That(cut.Find("h1").TextContent.Trim(), Is.EqualTo("Změna hesla"));
    }

    [Test]
    public void RendersHeading()
    {
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Změna hesla"));
    }

    [Test]
    public void RendersSubheading()
    {
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Zadejte aktuální heslo a poté nové heslo"));
    }

    [Test]
    public void RendersCurrentPasswordInput()
    {
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Aktuální heslo"));
        Assert.That(cut.Markup, Does.Contain("Zadejte aktuální heslo"));
    }

    [Test]
    public void RendersNewPasswordInput()
    {
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Nové heslo"));
        Assert.That(cut.Markup, Does.Contain("Minimálně 8 znaků"));
    }

    [Test]
    public void RendersConfirmPasswordInput()
    {
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Potvrzení nového hesla"));
        Assert.That(cut.Markup, Does.Contain("Zopakujte nové heslo"));
    }

    [Test]
    public void RendersThreePasswordInputs()
    {
        var cut = Render();

        var passwordInputs = cut.FindAll("input[type='password']");
        Assert.That(passwordInputs.Count, Is.EqualTo(3));
    }

    [Test]
    public void RendersSubmitButton()
    {
        var cut = Render();

        var button = cut.Find("button[type='submit']");
        Assert.That(button, Is.Not.Null);
        Assert.That(button.TextContent, Does.Contain("Změnit heslo"));
    }

    // ============================================================
    // FORM SUBMISSION - SUCCESS
    // ============================================================

    [Test]
    public void CallsApiWithCorrectData_OnValidSubmit()
    {
        var cut = Render();

        FillAndSubmit(cut, "MojeStareHeslo1", "MojeNoveHeslo2", "MojeNoveHeslo2");

        Assert.That(_apiClient.LastChangePasswordRequest, Is.Not.Null);
        Assert.That(_apiClient.LastChangePasswordRequest!.CurrentPassword, Is.EqualTo("MojeStareHeslo1"));
        Assert.That(_apiClient.LastChangePasswordRequest.NewPassword, Is.EqualTo("MojeNoveHeslo2"));
    }

    [Test]
    public void ShowsSuccessToast_OnSuccess()
    {
        var cut = Render();

        FillAndSubmit(cut);

        Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Heslo úspěšně změněno"));
    }

    // A new password does not revoke the keys of the REST API: the owner learns it on the page, which waits for him, and the session goes on.
    [TestCase(1, "Dál platí 1 klíč REST API")]
    [TestCase(2, "Dál platí 2 klíče REST API")]
    [TestCase(5, "Dál platí 5 klíčů REST API")]
    public async Task WithWorkingApiKeys_ThePageStays_AndSaysThatTheyStillWork(int keys, string title)
    {
        _apiClient.ChangePasswordResponse = new ChangePasswordResponse { Token = "novy-access-token", RefreshToken = "novy-refresh-token", WorkingApiKeys = keys };
        var navigation = _ctx.Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("/auth/change-password");
        var cut = Render();

        FillAndSubmit(cut);

        var notice = cut.Find("[data-working-api-keys]");
        Assert.Multiple(() =>
        {
            Assert.That(notice.QuerySelector("h2")!.TextContent, Is.EqualTo("Heslo je změněné"));
            Assert.That(notice.QuerySelector("h3")!.TextContent, Is.EqualTo(title));
            Assert.That(notice.QuerySelector("[data-check-api-keys]")!.GetAttribute("href"), Is.EqualTo("/organizer/api"));
            Assert.That(notice.QuerySelector("[data-continue]")!.GetAttribute("href"), Is.EqualTo("/"));
            Assert.That(cut.FindAll("form"), Is.Empty);
            Assert.That(navigation.Uri, Does.EndWith("/auth/change-password"));
            Assert.That(_notificationService.LastSuccessMessage, Is.Null);
        });
        Assert.That(await _browserStorage.GetAsync("authToken"), Is.EqualTo("novy-access-token"));
    }

    [Test]
    public void WithoutAWorkingApiKey_ThePageGoesOn_AsBefore()
    {
        var navigation = _ctx.Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("/auth/change-password");
        var cut = Render();

        FillAndSubmit(cut);

        Assert.That(cut.FindAll("[data-working-api-keys]"), Is.Empty);
        Assert.That(new Uri(navigation.Uri).AbsolutePath, Is.EqualTo("/"));
    }

    // Review security#6: změna hesla na serveru odvolá všechny refresh tokeny včetně toho, který má prohlížeč.
    // Stránka proto musí uložit nový pár z odpovědi, jinak by uživatele první refresh (do 60 minut) odhlásil.
    [Test]
    public async Task StoresFreshTokensFromResponse_OnSuccess()
    {
        _browserStorage.Seed("authToken", "stary-access-token");
        _browserStorage.Seed("refreshToken", "stary-refresh-token");
        _apiClient.ChangePasswordResponse = new ChangePasswordResponse { Token = "novy-access-token", RefreshToken = "novy-refresh-token" };
        var cut = Render();

        FillAndSubmit(cut);

        Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Heslo úspěšně změněno"));
        Assert.That(await _browserStorage.GetAsync("authToken"), Is.EqualTo("novy-access-token"));
        Assert.That(await _browserStorage.GetAsync("refreshToken"), Is.EqualTo("novy-refresh-token"));
    }

    [Test]
    public async Task KeepsStoredTokens_OnError()
    {
        _browserStorage.Seed("authToken", "stary-access-token");
        _browserStorage.Seed("refreshToken", "stary-refresh-token");
        _apiClient.ChangePasswordException = new HttpRequestException("Connection refused");
        var cut = Render();

        FillAndSubmit(cut);

        Assert.That(await _browserStorage.GetAsync("authToken"), Is.EqualTo("stary-access-token"));
        Assert.That(await _browserStorage.GetAsync("refreshToken"), Is.EqualTo("stary-refresh-token"));
    }

    [Test]
    public void RedirectsToHome_OnSuccess()
    {
        var cut = Render();

        FillAndSubmit(cut);

        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        Assert.That(nav.Uri, Does.Contain("/"));
    }

    [Test]
    public void DoesNotSendConfirmPassword_ToApi()
    {
        var cut = Render();

        FillAndSubmit(cut, "StareHeslo123", "NoveHeslo456", "NoveHeslo456");

        // ChangePasswordRequest only has CurrentPassword and NewPassword, no ConfirmPassword
        Assert.That(_apiClient.LastChangePasswordRequest, Is.Not.Null);
        Assert.That(_apiClient.LastChangePasswordRequest!.CurrentPassword, Is.EqualTo("StareHeslo123"));
        Assert.That(_apiClient.LastChangePasswordRequest.NewPassword, Is.EqualTo("NoveHeslo456"));
    }

    // ============================================================
    // API ERRORS - WRONG CURRENT PASSWORD
    // ============================================================

    [Test]
    public void ShowsWrongPasswordError_On400()
    {
        _apiClient.ChangePasswordException = new ApiException<ProblemDetails>(
            "Bad Request", 400, "",
            new Dictionary<string, IEnumerable<string>>(),
            new ProblemDetails { Detail = "Aktuální heslo je nesprávné." },
            null!);

        var cut = Render();
        FillAndSubmit(cut);

        Assert.That(cut.Markup, Does.Contain("Aktuální heslo je nesprávné."));
    }

    [Test]
    public void ShowsCustomProblemDetail_On400()
    {
        _apiClient.ChangePasswordException = new ApiException<ProblemDetails>(
            "Bad Request", 400, "",
            new Dictionary<string, IEnumerable<string>>(),
            new ProblemDetails { Detail = "Heslo nelze změnit." },
            null!);

        var cut = Render();
        FillAndSubmit(cut);

        Assert.That(cut.Markup, Does.Contain("Heslo nelze změnit."));
    }

    [Test]
    public void ShowsDefaultWrongPasswordError_WhenProblemDetailsNull_On400()
    {
        _apiClient.ChangePasswordException = new ApiException<ProblemDetails>(
            "Bad Request", 400, "",
            new Dictionary<string, IEnumerable<string>>(),
            null!,
            null!);

        var cut = Render();
        FillAndSubmit(cut);

        Assert.That(cut.Markup, Does.Contain("Aktuální heslo je nesprávné."));
    }

    [Test]
    public void ShowsDefaultWrongPasswordError_OnPlainApiException400()
    {
        _apiClient.ChangePasswordException = new ApiException(
            "Bad Request", 400, "",
            new Dictionary<string, IEnumerable<string>>(),
            null!);

        var cut = Render();
        FillAndSubmit(cut);

        Assert.That(cut.Markup, Does.Contain("Aktuální heslo je nesprávné."));
    }

    private static IEnumerable<TestCaseData> SubmitFailures()
    {
        yield return new TestCaseData(new ApiException<ProblemDetails>("Bad Request", 400, "",
            new Dictionary<string, IEnumerable<string>>(), new ProblemDetails { Detail = "Chyba" }, null!)).SetArgDisplayNames("400");
        yield return new TestCaseData(new ApiException<ProblemDetails>("Server Error", 500, "",
            new Dictionary<string, IEnumerable<string>>(), new ProblemDetails { Detail = "Chyba" }, null!)).SetArgDisplayNames("500");
        yield return new TestCaseData(new HttpRequestException("Connection refused")).SetArgDisplayNames("network error");
    }

    // After a failed change the form stays with an enabled submit, so the user can correct it and retry.
    [TestCaseSource(nameof(SubmitFailures))]
    public void Failure_KeepsTheFormReadyForRetry(Exception error)
    {
        _apiClient.ChangePasswordException = error;

        var cut = Render();
        FillAndSubmit(cut);

        Assert.That(cut.FindAll("form input[type='password']"), Has.Count.EqualTo(3));
        var submit = cut.Find("button[type='submit']");
        Assert.That(submit.HasAttribute("disabled"), Is.False);
        Assert.That(submit.TextContent.Trim(), Is.EqualTo("Změnit heslo"));
        Assert.That(_notificationService.SuccessMessages, Is.Empty);
    }

    // ============================================================
    // API ERRORS - UNAUTHORIZED
    // ============================================================

    [Test]
    public void ShowsUnauthorizedError_On401_ProblemDetails()
    {
        _apiClient.ChangePasswordException = new ApiException<ProblemDetails>(
            "Unauthorized", 401, "",
            new Dictionary<string, IEnumerable<string>>(),
            new ProblemDetails { Detail = "Unauthorized" },
            null!);

        var cut = Render();
        FillAndSubmit(cut);

        Assert.That(cut.Markup, Does.Contain("Pro změnu hesla se musíte přihlásit."));
    }

    // Too many wrong attempts (the lockout of the password checks, audit B3): the page shows the server's message, not
    // the generic "unexpected error"; the rate limiter's bodyless 429 gets the Czech fallback.
    [TestCase("{\"error\":\"Příliš mnoho neúspěšných pokusů o ověření hesla. Zkuste to znovu za 15 minut.\"}",
        "Příliš mnoho neúspěšných pokusů o ověření hesla. Zkuste to znovu za 15 minut.")]
    [TestCase("", "Příliš mnoho pokusů o ověření hesla. Zkuste to znovu za 15 minut.")]
    public void ShowsTheServerMessage_On429_PlainApiException(string responseBody, string expectedMessage)
    {
        _apiClient.ChangePasswordException = new ApiException(
            "Too Many Requests", 429, responseBody,
            new Dictionary<string, IEnumerable<string>>(),
            null!);

        var cut = Render();
        FillAndSubmit(cut);

        Assert.That(cut.Markup, Does.Contain(expectedMessage));
        Assert.That(cut.Markup, Does.Not.Contain("neočekávaná chyba"));
    }

    [Test]
    public void ShowsTheServerMessage_On429_ProblemDetails()
    {
        const string message = "Příliš mnoho neúspěšných pokusů o ověření hesla. Zkuste to znovu za 15 minut.";
        _apiClient.ChangePasswordException = new ApiException<ProblemDetails>(
            "Too Many Requests", 429, "",
            new Dictionary<string, IEnumerable<string>>(),
            new ProblemDetails { Detail = message },
            null!);

        var cut = Render();
        FillAndSubmit(cut);

        Assert.That(cut.Markup, Does.Contain(message));
    }

    [Test]
    public void ShowsUnauthorizedError_On401_PlainApiException()
    {
        _apiClient.ChangePasswordException = new ApiException(
            "Unauthorized", 401, "",
            new Dictionary<string, IEnumerable<string>>(),
            null!);

        var cut = Render();
        FillAndSubmit(cut);

        Assert.That(cut.Markup, Does.Contain("Pro změnu hesla se musíte přihlásit."));
    }

    // ============================================================
    // API ERRORS - SERVER / CONNECTION / GENERIC
    // ============================================================

    [Test]
    public void ShowsServerError_On500()
    {
        _apiClient.ChangePasswordException = new ApiException<ProblemDetails>(
            "Server Error", 500, "",
            new Dictionary<string, IEnumerable<string>>(),
            new ProblemDetails { Detail = "Interní chyba serveru." },
            null!);

        var cut = Render();
        FillAndSubmit(cut);

        Assert.That(cut.Markup, Does.Contain("Interní chyba serveru."));
    }

    [Test]
    public void ShowsDefaultError_On500_WhenDetailNull()
    {
        _apiClient.ChangePasswordException = new ApiException<ProblemDetails>(
            "Server Error", 500, "",
            new Dictionary<string, IEnumerable<string>>(),
            null!,
            null!);

        var cut = Render();
        FillAndSubmit(cut);

        Assert.That(cut.Markup, Does.Contain("Nastala neočekávaná chyba. Zkuste to prosím znovu."));
    }

    [Test]
    public void ShowsDefaultError_OnPlainApiException500()
    {
        _apiClient.ChangePasswordException = new ApiException(
            "Server Error", 500, "",
            new Dictionary<string, IEnumerable<string>>(),
            null!);

        var cut = Render();
        FillAndSubmit(cut);

        Assert.That(cut.Markup, Does.Contain("Nastala neočekávaná chyba. Zkuste to prosím znovu."));
    }

    [Test]
    public void ShowsConnectionError_OnHttpRequestException()
    {
        _apiClient.ChangePasswordException = new HttpRequestException("Connection refused");

        var cut = Render();
        FillAndSubmit(cut);

        Assert.That(cut.Markup, Does.Contain("Nepodařilo se připojit k serveru."));
    }

    [Test]
    public void ShowsDefaultError_OnGenericException()
    {
        _apiClient.ChangePasswordException = new InvalidOperationException("Unknown");

        var cut = Render();
        FillAndSubmit(cut);

        Assert.That(cut.Markup, Does.Contain("Nastala neočekávaná chyba. Zkuste to prosím znovu."));
    }

    [Test]
    public void DoesNotShowSuccessToast_OnError()
    {
        _apiClient.ChangePasswordException = new HttpRequestException("Connection refused");

        var cut = Render();
        FillAndSubmit(cut);

        Assert.That(_notificationService.LastSuccessMessage, Is.Null);
    }

    // ============================================================
    // VALIDATION - REQUIRED FIELDS
    // ============================================================

    [Test]
    public void DoesNotSubmit_WhenAllFieldsEmpty()
    {
        var cut = Render();

        cut.Find("form").Submit();

        Assert.That(_apiClient.LastChangePasswordRequest, Is.Null);
    }

    [Test]
    public void DoesNotSubmit_WhenCurrentPasswordEmpty()
    {
        var cut = Render();

        var inputs = cut.FindAll("input[type='password']");
        inputs[1].Input("NoveHeslo456");
        inputs[2].Input("NoveHeslo456");
        cut.Find("form").Submit();

        Assert.That(_apiClient.LastChangePasswordRequest, Is.Null);
    }

    [Test]
    public void DoesNotSubmit_WhenNewPasswordEmpty()
    {
        var cut = Render();

        var inputs = cut.FindAll("input[type='password']");
        inputs[0].Input("StareHeslo123");
        inputs[2].Input("NoveHeslo456");
        cut.Find("form").Submit();

        Assert.That(_apiClient.LastChangePasswordRequest, Is.Null);
    }

    [Test]
    public void DoesNotSubmit_WhenConfirmPasswordEmpty()
    {
        var cut = Render();

        var inputs = cut.FindAll("input[type='password']");
        inputs[0].Input("StareHeslo123");
        inputs[1].Input("NoveHeslo456");
        cut.Find("form").Submit();

        Assert.That(_apiClient.LastChangePasswordRequest, Is.Null);
    }

    [Test]
    public void ShowsRequiredError_WhenCurrentPasswordEmpty()
    {
        var cut = Render();

        var inputs = cut.FindAll("input[type='password']");
        inputs[1].Input("NoveHeslo456");
        inputs[2].Input("NoveHeslo456");
        cut.Find("form").Submit();

        Assert.That(cut.Markup, Does.Contain("Aktuální heslo je povinné."));
    }

    [Test]
    public void ShowsRequiredError_WhenNewPasswordEmpty()
    {
        var cut = Render();

        var inputs = cut.FindAll("input[type='password']");
        inputs[0].Input("StareHeslo123");
        inputs[2].Input("NoveHeslo456");
        cut.Find("form").Submit();

        Assert.That(cut.Markup, Does.Contain("Nové heslo je povinné."));
    }

    [Test]
    public void ShowsRequiredError_WhenConfirmPasswordEmpty()
    {
        var cut = Render();

        var inputs = cut.FindAll("input[type='password']");
        inputs[0].Input("StareHeslo123");
        inputs[1].Input("NoveHeslo456");
        cut.Find("form").Submit();

        Assert.That(cut.Markup, Does.Contain("Potvrzení hesla je povinné."));
    }

    // ============================================================
    // VALIDATION - PASSWORD LENGTH
    // ============================================================

    [Test]
    public void DoesNotSubmit_WhenNewPasswordTooShort()
    {
        var cut = Render();

        FillAndSubmit(cut, "StareHeslo123", "short", "short");

        Assert.That(_apiClient.LastChangePasswordRequest, Is.Null);
    }

    [Test]
    public void ShowsMinLengthError()
    {
        var cut = Render();

        FillAndSubmit(cut, "StareHeslo123", "short", "short");

        Assert.That(cut.Markup, Does.Contain("Heslo musí mít alespoň 8 znaků."));
    }

    // ============================================================
    // VALIDATION - PASSWORD MISMATCH
    // ============================================================

    [Test]
    public void DoesNotSubmit_WhenPasswordsDontMatch()
    {
        var cut = Render();

        FillAndSubmit(cut, "StareHeslo123", "NoveHeslo456", "JineHeslo789");

        Assert.That(_apiClient.LastChangePasswordRequest, Is.Null);
    }

    [Test]
    public void ShowsPasswordMismatchError()
    {
        var cut = Render();

        FillAndSubmit(cut, "StareHeslo123", "NoveHeslo456", "JineHeslo789");

        Assert.That(cut.Markup, Does.Contain("Hesla se neshodují."));
    }

    // ============================================================
    // VALIDATION - NEW == CURRENT
    // ============================================================

    [Test]
    public void DoesNotSubmit_WhenNewPasswordSameAsCurrent()
    {
        var cut = Render();

        FillAndSubmit(cut, "StejneHeslo1", "StejneHeslo1", "StejneHeslo1");

        Assert.That(_apiClient.LastChangePasswordRequest, Is.Null);
    }

    [Test]
    public void ShowsSamePasswordError()
    {
        var cut = Render();

        FillAndSubmit(cut, "StejneHeslo1", "StejneHeslo1", "StejneHeslo1");

        Assert.That(cut.Markup, Does.Contain("Nové heslo se nesmí shodovat s aktuálním heslem."));
    }

    // ============================================================
    // VALIDATION - NO ERRORS INITIALLY
    // ============================================================

    [Test]
    public void DoesNotShowValidationErrors_Initially()
    {
        var cut = Render();

        Assert.That(cut.Markup, Does.Not.Contain("je povinné"));
        Assert.That(cut.Markup, Does.Not.Contain("neshodují"));
        Assert.That(cut.Markup, Does.Not.Contain("alespoň 8 znaků"));
    }

    // ============================================================
    // RETRY
    // ============================================================

    [Test]
    public void CanRetryAfterConnectionError()
    {
        _apiClient.ChangePasswordException = new HttpRequestException("Connection refused");

        var cut = Render();
        FillAndSubmit(cut);

        Assert.That(cut.Markup, Does.Contain("Nepodařilo se připojit k serveru."));

        // Fix the connection
        _apiClient.ChangePasswordException = null;

        cut.Find("form").Submit();

        Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Heslo úspěšně změněno"));
    }

    [Test]
    public void CanRetryAfterWrongPassword()
    {
        _apiClient.ChangePasswordException = new ApiException<ProblemDetails>(
            "Bad Request", 400, "",
            new Dictionary<string, IEnumerable<string>>(),
            new ProblemDetails { Detail = "Aktuální heslo je nesprávné." },
            null!);

        var cut = Render();
        FillAndSubmit(cut);

        Assert.That(cut.Markup, Does.Contain("Aktuální heslo je nesprávné."));

        // Fix the password
        _apiClient.ChangePasswordException = null;

        cut.Find("form").Submit();

        Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Heslo úspěšně změněno"));
    }

    [Test]
    public void ErrorClears_OnRetrySuccess()
    {
        _apiClient.ChangePasswordException = new HttpRequestException("Connection refused");

        var cut = Render();
        FillAndSubmit(cut);

        Assert.That(cut.Markup, Does.Contain("Nepodařilo se připojit k serveru."));

        // Fix
        _apiClient.ChangePasswordException = null;
        cut.Find("form").Submit();

        Assert.That(cut.Markup, Does.Not.Contain("Nepodařilo se připojit k serveru."));
    }

    // ============================================================
    // FAKES
    // ============================================================

    private class FakeApiClient : FakeTabormatApiClientBase
    {
        public bool SignInMethodsAsked { get; private set; }

        public override Task<SignInMethodsResponse> GetSignInMethodsAsync(CancellationToken cancellationToken = default)
        {
            SignInMethodsAsked = true;
            return base.GetSignInMethodsAsync(cancellationToken);
        }

        public Exception? ChangePasswordException { get; set; }
        public ChangePasswordRequest? LastChangePasswordRequest { get; private set; }
        public ChangePasswordResponse ChangePasswordResponse { get; set; } = new() { Token = "access-token", RefreshToken = "refresh-token" };

        public override Task<ChangePasswordResponse> ChangePasswordAsync(ChangePasswordRequest body, CancellationToken ct = default)
        {
            LastChangePasswordRequest = body;
            if (ChangePasswordException != null) throw ChangePasswordException;
            return Task.FromResult(ChangePasswordResponse);
        }
    }

    // ============================================================
    // THE PUBLIC DEMO: the API refuses it, the page says so first
    // ============================================================

    [Test]
    public void OnTheDemo_TheFormIsDisabled_WithTheReason_AndChangesNoPassword()
    {
        _features.Demo = new DemoInfoResponse();
        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-demo-notice]").TextContent, Does.Contain(DemoTexts.Accounts));
            Assert.That(cut.Find("button[type='submit']").Closest("fieldset[disabled]"), Is.Not.Null, "the submit button is disabled");
        });

        FillAndSubmit(cut);

        Assert.That(_apiClient.LastChangePasswordRequest, Is.Null);
    }

    [Test]
    public void AnOrdinaryInstance_HasNoDemoNotice_AndAnEnabledForm()
    {
        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-demo-notice]"), Is.Empty);
            Assert.That(cut.Find("button[type='submit']").Closest("fieldset[disabled]"), Is.Null);
        });
    }
}
