using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Security;
using Tabormat.Application.Services;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.GoogleSignIn;
using Tabormat.Infrastructure.Services;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

// The sign-in of parents with Google, from the start to the session, against Google's token endpoint faked in the host (FakeGoogle): which account a person
// gets (new, linked by the subject, linked by an address Google is the authority of, taken over from an unverified registration, or refused), the one-time
// ticket bound to the tab, the linking by a signed-in parent (only the call with the binding of his tab links), and the rules of an account without a password
// (a recent sign-in instead of the password). The database is the tests' own: the Google client is the instance's single setting.
[NonParallelizable]
public class GoogleSignInTests
{
    private const string Callback = "http://localhost:15269/api/auth/google/callback";
    private const string Password = "Heslo-Rodice-123!";

    private IsolatedDatabase _database = null!;
    private TabormatApiFactory _factory = null!;
    private FakeTimeProvider _time = null!;
    private FakeGoogle _google = null!;
    private CapturingLogger<GoogleSignInService> _serviceLogs = null!;
    private CapturingLogger<GoogleTokenClient> _tokenLogs = null!;

    [OneTimeSetUp]
    public async Task SetUp()
    {
        _database = new IsolatedDatabase("google_sign_in");
        _time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        _google = new FakeGoogle(_time);
        _serviceLogs = new CapturingLogger<GoogleSignInService>();
        _tokenLogs = new CapturingLogger<GoogleTokenClient>();
        _factory = new TabormatApiFactory(
            new Dictionary<string, string?> { [_database.Setting.Key] = _database.Setting.Value },
            services =>
            {
                _google.Register(services);
                services.Replace(ServiceDescriptor.Singleton<ILogger<GoogleSignInService>>(_serviceLogs));
                services.Replace(ServiceDescriptor.Singleton<ILogger<GoogleTokenClient>>(_tokenLogs));
            },
            _time);
        await GoogleFlow.SaveClientAsync(await _factory.RegisterOrganizerAsync());
    }

    [OneTimeTearDown]
    public async Task TearDown()
    {
        _factory.Dispose();
        _google.Dispose();
        await _database.DisposeAsync();
    }

    [SetUp]
    public void Reset()
    {
        _google.Status = HttpStatusCode.OK;
        _google.Next = null;
    }

    private static string Gmail() => $"it-parent-{Guid.NewGuid():N}@gmail.com";

    private static string Subject() => "1" + Random.Shared.NextInt64(10_000_000_000, 99_999_999_999).ToString() + Random.Shared.Next(100_000, 999_999);

    private Task<GoogleSignInCompleteResponse> SignInAsync(string subject, string email, string? hostedDomain = null, string? returnUrl = null)
    {
        _google.Answer(subject, email, hostedDomain: hostedDomain);
        return GoogleFlow.SignInAsync(_factory, _google, returnUrl);
    }

    /// <summary>A sign-in that the callback refuses: the code of the reason on the sign-in page.</summary>
    private async Task<(string? Error, Uri Target)> RefusedAsync(string? returnUrl = null)
    {
        var started = await GoogleFlow.StartAsync(_factory.CreateClient(), returnUrl);
        var target = await GoogleFlow.CallbackAsync(_factory, _google, started);
        Assert.That(GoogleFlow.Fragment(target, "ticket"), Is.Null, "no ticket for a refused sign-in");
        return (GoogleFlow.Fragment(target, "google-error"), target);
    }

    private async Task RegisterAsync(string email, UserRole role = UserRole.Parent, string password = Password)
    {
        var request = new RegisterRequest { Email = email, Password = password, Role = role };
        if (role == UserRole.Organizer)
        {
            request.OrganizationName = request.BillingName = "Cizí organizace";
            request.Street = "Testovací 1";
            request.City = "Praha";
            request.PostalCode = "110 00";
        }

        var response = await _factory.CreateClient().PostAsJsonAsync("/api/auth/register", request);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Accepted), await response.Content.ReadAsStringAsync());
    }

    private async Task<ApiSession> VerifiedParentAsync(string email)
    {
        await RegisterAsync(email);
        return await _factory.VerifyEmailAsync(email, Password);
    }

    private async Task<HttpStatusCode> LoginStatusAsync(string email, string password) =>
        (await _factory.CreateClient().PostAsJsonAsync("/api/auth/login", new LoginRequest { Email = email, Password = password })).StatusCode;

    private Task<User> UserAsync(Guid id) => _factory.WithDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == id));

    private Task<List<string>> LinksAsync(Guid userId) =>
        _factory.WithDbAsync(db => db.ExternalLogins.Where(l => l.UserId == userId).Select(l => l.Subject).ToListAsync());

    private static async Task<string?> ErrorOf(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<System.Text.Json.Nodes.JsonObject>())?["error"]?.GetValue<string>();

    private static HttpRequestMessage DeleteAccount(string? password) =>
        new(HttpMethod.Delete, "/api/account") { Content = JsonContent.Create(new DeleteAccountRequest { Password = password }) };

    // --- the request to Google and the exchange of the code ----------------------------------------------------------------------

    [Test]
    public async Task Start_SendsTheBrowserToGoogle_WithPkceStateNonceAndTheCallback_AndTheExchangeCarriesTheVerifierAndTheSecret()
    {
        var started = await GoogleFlow.StartAsync(_factory.CreateClient());
        var query = QueryHelpers.ParseQuery(started.AuthorizationUrl.Query);

        Assert.Multiple(() =>
        {
            Assert.That(started.AuthorizationUrl.GetLeftPart(UriPartial.Path), Is.EqualTo("https://accounts.google.com/o/oauth2/v2/auth"));
            Assert.That(query["client_id"].ToString(), Is.EqualTo(FakeGoogle.ClientId));
            Assert.That(query["redirect_uri"].ToString(), Is.EqualTo(Callback));
            Assert.That(query["response_type"].ToString(), Is.EqualTo("code"));
            Assert.That(query["scope"].ToString(), Is.EqualTo("openid email"), "nothing but who the person is and the e-mail");
            Assert.That(query["code_challenge_method"].ToString(), Is.EqualTo("S256"));
            Assert.That(query["prompt"].ToString(), Is.EqualTo("select_account"));
            Assert.That(started.State, Has.Length.EqualTo(43));
            Assert.That(started.Nonce, Has.Length.EqualTo(43));
            Assert.That(started.Binding, Has.Length.EqualTo(43).And.Not.EqualTo(started.State));
        });

        var stored = await _factory.WithDbAsync(db => db.ExternalSignInRequests.AsNoTracking().SingleAsync(r => r.StateHash == OAuthTokens.Hash(started.State)));
        Assert.That(stored.BindingHash, Is.EqualTo(OAuthTokens.Hash(started.Binding)), "the state and the binding are stored as hashes only");

        _google.Answer(Subject(), Gmail());
        await GoogleFlow.CallbackAsync(_factory, _google, started, code: "4/it-only-exchanged-code");
        var exchange = _google.Exchanges.Last(e => e["code"] == "4/it-only-exchanged-code");

        Assert.Multiple(() =>
        {
            Assert.That(exchange["grant_type"], Is.EqualTo("authorization_code"));
            Assert.That(exchange["redirect_uri"], Is.EqualTo(Callback), "the same redirect URI as at the start");
            Assert.That(exchange["client_id"], Is.EqualTo(FakeGoogle.ClientId));
            Assert.That(exchange["client_secret"], Is.EqualTo(FakeGoogle.ClientSecret), "the secret decrypted from the database");
            Assert.That(OAuthTokens.S256(exchange["code_verifier"]), Is.EqualTo(started.Challenge), "the verifier of the challenge");
        });
    }

    [Test]
    public async Task Start_ReturnAddressOfAnotherSite_IsDropped_AndAPathOfTheApplicationIsKept()
    {
        var kept = await SignInAsync(Subject(), Gmail(), returnUrl: "/parent/applications?tab=2");
        var dropped = await SignInAsync(Subject(), Gmail(), returnUrl: "//evil.example/x");
        var absolute = await SignInAsync(Subject(), Gmail(), returnUrl: "https://evil.example/");

        Assert.That(kept.ReturnUrl, Is.EqualTo("/parent/applications?tab=2"));
        Assert.That(dropped.ReturnUrl, Is.Null);
        Assert.That(absolute.ReturnUrl, Is.Null);
    }

    [Test]
    public async Task Callback_PreventsCachingAndTheReferrer()
    {
        var started = await GoogleFlow.StartAsync(_factory.CreateClient());
        _google.Answer(Subject(), Gmail());
        _google.Nonces["4/it-only-headers"] = started.Nonce;
        var browser = _factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var response = await browser.GetAsync($"/api/auth/google/callback?state={started.State}&code=4%2Fit-only-headers");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(response.Headers.CacheControl?.NoStore, Is.True);
        Assert.That(response.Headers.GetValues("Referrer-Policy"), Is.EqualTo(new[] { "no-referrer" }));
        Assert.That(response.Headers.Location!.GetLeftPart(UriPartial.Path), Is.EqualTo("http://localhost:15081/auth/google"));
        Assert.That(response.Headers.Location.Query, Is.Empty, "the ticket travels in the fragment only");
    }

    // --- which account ----------------------------------------------------------------------------------------------------------------

    [Test]
    public async Task SignIn_NewEmail_MakesAVerifiedParentWithoutAPassword_AndARecentSignIn()
    {
        var email = Gmail();
        var subject = Subject();

        var session = await SignInAsync(subject, email.ToUpperInvariant());

        var user = await UserAsync(session.UserId);
        Assert.Multiple(async () =>
        {
            Assert.That(session.Role, Is.EqualTo(UserRole.Parent));
            Assert.That(session.Email, Is.EqualTo(email), "the address normalized like a registration");
            Assert.That(user.HasPassword, Is.False, "read back from the database: the default true of the column does not win");
            Assert.That(user.EmailVerifiedAt, Is.Not.Null);
            Assert.That(await LinksAsync(session.UserId), Is.EqualTo(new[] { subject }));
            Assert.That(await LoginStatusAsync(email, Password), Is.EqualTo(HttpStatusCode.Unauthorized), "no password signs in");
        });

        var methods = await GoogleFlow.ClientOf(_factory, session.Token).GetFromJsonAsync<SignInMethodsResponse>("/api/account/sign-in-methods");
        Assert.That(methods, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(methods!.HasPassword, Is.False);
            Assert.That(methods.GoogleLinked, Is.True);
            Assert.That(methods.GoogleAvailable, Is.True);
            Assert.That(methods.RecentSignIn, Is.True, "the session of a sign-in with Google says when it was (auth_time)");
        });
    }

    [Test]
    public async Task SignIn_TheSameGoogleAccountAgain_SignsInTheSameAccount_EvenWithAnotherAddress()
    {
        var subject = Subject();
        var first = await SignInAsync(subject, Gmail());

        var second = await SignInAsync(subject, $"it-other-{Guid.NewGuid():N}@example.com");

        Assert.That(second.UserId, Is.EqualTo(first.UserId), "the subject decides, not the address");
    }

    [TestCase(true, null, TestName = "SignIn_ExistingVerifiedParent_Gmail_IsLinked")]
    [TestCase(false, "skola.example", TestName = "SignIn_ExistingVerifiedParent_WorkspaceDomain_IsLinked")]
    public async Task SignIn_ExistingVerifiedParent_WhereGoogleIsTheAuthority_IsLinked(bool gmail, string? hostedDomain)
    {
        var email = gmail ? Gmail() : $"it-parent-{Guid.NewGuid():N}@skola.example";
        var parent = await VerifiedParentAsync(email);
        var subject = Subject();

        var session = await SignInAsync(subject, email, hostedDomain);

        Assert.That(session.UserId, Is.EqualTo(parent.UserId));
        Assert.That(await LinksAsync(parent.UserId), Is.EqualTo(new[] { subject }));
        Assert.That((await UserAsync(parent.UserId)).HasPassword, Is.True, "the password stays");
        Assert.That(await LoginStatusAsync(email, Password), Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task SignIn_ExistingVerifiedParent_AddressGoogleOnlyVouchesFor_IsLinkRequired_AndNothingChanges()
    {
        var email = Sessions.UniqueEmail("parent");
        var parent = await VerifiedParentAsync(email);
        _google.Answer(Subject(), email);

        var (error, target) = await RefusedAsync(returnUrl: "/parent/applications");

        Assert.That(error, Is.EqualTo(GoogleSignInErrors.LinkRequired));
        Assert.That(target.GetLeftPart(UriPartial.Path), Is.EqualTo("http://localhost:15081/auth/login"));
        Assert.That(QueryHelpers.ParseQuery(target.Query)["returnUrl"].ToString(), Is.EqualTo("/parent/applications"), "the next attempt keeps the return address");
        Assert.That(await LinksAsync(parent.UserId), Is.Empty);
        Assert.That(await LoginStatusAsync(email, Password), Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task SignIn_ExistingParentLinkedToAnotherGoogleAccount_IsRefused()
    {
        var email = Gmail();
        var first = await SignInAsync(Subject(), email);
        _google.Answer(Subject(), email);

        var (error, _) = await RefusedAsync();

        Assert.That(error, Is.EqualTo(GoogleSignInErrors.OtherGoogleAccount));
        Assert.That(await LinksAsync(first.UserId), Has.Count.EqualTo(1));
    }

    [Test]
    public async Task SignIn_EmailNotVerifiedByGoogle_IsRefused_AndMakesNoAccount()
    {
        var email = Gmail();
        _google.Answer(Subject(), email, emailVerified: false);

        var (error, _) = await RefusedAsync();

        Assert.That(error, Is.EqualTo(GoogleSignInErrors.EmailNotVerified));
        Assert.That(await _factory.WithDbAsync(db => db.Users.AnyAsync(u => u.Email == email)), Is.False);
    }

    [Test]
    public async Task SignIn_OrganizerAccount_IsRefused_EvenAtAGmailAddress()
    {
        var email = Gmail();
        await RegisterAsync(email, UserRole.Organizer);
        var organizer = await _factory.VerifyEmailAsync(email, Password);
        _google.Answer(Subject(), email);

        var (error, _) = await RefusedAsync();

        Assert.That(error, Is.EqualTo(GoogleSignInErrors.OrganizerAccount));
        Assert.That(GoogleSignInErrors.TextOf(error), Is.EqualTo("Účet pořadatele se přes Google nepřihlašuje. Přihlaste se e-mailem a heslem."));
        Assert.That(await LinksAsync(organizer.UserId), Is.Empty);
    }

    // --- an unverified registration of the address (mirrors EmailVerificationTests.Takeover_*) ---------------------------------------------

    // Somebody registered the owner's address and waits for the owner to verify it; the owner signs in with Google instead: the account is the owner's, the
    // password of the registration does not sign in and its code verifies nothing.
    [Test]
    public async Task Takeover_AnUnverifiedRegistration_IsReplaced_ItsPasswordAndCodeStopWorking()
    {
        var email = Sessions.UniqueEmail("parent");
        await RegisterAsync(email, password: "Utocnikovo-Heslo-1!");
        var code = await _factory.VerificationCodeAsync(email);
        var before = await _factory.WithDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Email == email));
        _time.Advance(TimeSpan.FromMinutes(1));

        var session = await SignInAsync(Subject(), email);

        var after = await UserAsync(session.UserId);
        var verify = await _factory.CreateClient().PostAsJsonAsync("/api/auth/verify-email",
            new VerifyEmailRequest { Email = email, Code = code, Password = "Utocnikovo-Heslo-1!" });
        Assert.Multiple(async () =>
        {
            Assert.That(session.UserId, Is.EqualTo(before.Id), "the row is taken over, not duplicated");
            Assert.That(after.HasPassword, Is.False);
            Assert.That(after.EmailVerifiedAt, Is.Not.Null);
            Assert.That(after.SecurityStamp, Is.Not.EqualTo(before.SecurityStamp));
            Assert.That(after.PasswordHash, Is.Not.EqualTo(before.PasswordHash));
            Assert.That(after.CreatedAt, Is.EqualTo(_time.GetUtcNow().UtcDateTime).Within(TimeSpan.FromSeconds(1)), "made anew, like a newer registration");
            Assert.That(await LoginStatusAsync(email, "Utocnikovo-Heslo-1!"), Is.EqualTo(HttpStatusCode.Unauthorized), "the registration's password does not sign in");
            Assert.That(verify.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), "the registration's code verifies nothing");
            Assert.That(await _factory.WithDbAsync(db => db.EmailVerificationCodes.CountAsync(c => c.UserId == before.Id && c.RevokedAt == null && c.UsedAt == null)),
                Is.Zero, "its open codes are revoked");
        });
    }

    // The first registration of the address asked for an organization; Google gives the owner a parent account and the profile goes, like a newer registration.
    [Test]
    public async Task Takeover_AnUnverifiedOrganizerRegistration_BecomesTheOwnersParentAccount_AndTheProfileGoes()
    {
        var email = Sessions.UniqueEmail("organizer");
        await RegisterAsync(email, UserRole.Organizer, "Utocnikovo-Heslo-1!");

        var session = await SignInAsync(Subject(), email);

        Assert.That(session.Role, Is.EqualTo(UserRole.Parent));
        Assert.That(await _factory.WithDbAsync(db => db.Organizers.CountAsync(o => o.UserId == session.UserId)), Is.Zero);
        Assert.That(await LoginStatusAsync(email, "Utocnikovo-Heslo-1!"), Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    // An unverified account owns nothing a session makes (it never signed in), and the takeover hands over only what a newer registration would. Should it
    // hold anything all the same (a seed, a path to come), Google does not take it over, not even for an address Google vouches for: its owner verifies the
    // address with the code and links Google himself.
    [Test]
    public async Task Takeover_AnUnverifiedAccountThatOwnsAnApplication_IsLinkRequired_AndTheApplicationStaysOutOfReach()
    {
        var email = Gmail();
        var parent = await VerifiedParentAsync(email);
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var draftId = await parent.CreateDraftAsync(await organizer.CreateOpenCampAsync());
        await _factory.WithDbAsync(db => db.Users.Where(u => u.Id == parent.UserId)
            .ExecuteUpdateAsync(set => set.SetProperty(u => u.EmailVerifiedAt, (DateTime?)null)));
        var before = await UserAsync(parent.UserId);
        _google.Answer(Subject(), email);

        var (error, _) = await RefusedAsync();

        var after = await UserAsync(parent.UserId);
        Assert.Multiple(async () =>
        {
            Assert.That(error, Is.EqualTo(GoogleSignInErrors.LinkRequired));
            Assert.That(await LinksAsync(parent.UserId), Is.Empty);
            Assert.That(after.SecurityStamp, Is.EqualTo(before.SecurityStamp), "nothing of the account changed");
            Assert.That(after.PasswordHash, Is.EqualTo(before.PasswordHash));
            Assert.That(after.EmailVerifiedAt, Is.Null);
            Assert.That(await _factory.WithDbAsync(db => db.Applications.Where(a => a.Id == draftId).Select(a => a.ParentId).SingleAsync()),
                Is.EqualTo(parent.UserId));
        });
    }

    // --- the callback and the ticket ---------------------------------------------------------------------------------------------------

    [Test]
    public async Task Complete_TheTicketSignsInOnce()
    {
        var started = await GoogleFlow.StartAsync(_factory.CreateClient());
        _google.Answer(Subject(), Gmail());
        var ticket = GoogleFlow.Fragment(await GoogleFlow.CallbackAsync(_factory, _google, started), "ticket");

        var first = await GoogleFlow.CompleteAsync(_factory.CreateClient(), ticket, started.Binding);
        var second = await GoogleFlow.CompleteAsync(_factory.CreateClient(), ticket, started.Binding);

        Assert.That(first.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(second.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await ErrorOf(second), Is.EqualTo(GoogleSignInService.TicketGoneText));
    }

    // The address with the ticket reached another browser (a shared link, a history synced elsewhere): without the binding the tab that started holds, the ticket
    // signs nobody in, and the wrong binding does not spend it.
    [Test]
    public async Task Complete_WithoutTheBindingOfTheTab_IsRefused_AndTheTicketStaysForTheTab()
    {
        var started = await GoogleFlow.StartAsync(_factory.CreateClient());
        _google.Answer(Subject(), Gmail());
        var ticket = GoogleFlow.Fragment(await GoogleFlow.CallbackAsync(_factory, _google, started), "ticket");
        var other = await GoogleFlow.StartAsync(_factory.CreateClient());

        var foreign = await GoogleFlow.CompleteAsync(_factory.CreateClient(), ticket, other.Binding);
        var own = await GoogleFlow.CompleteAsync(_factory.CreateClient(), ticket, started.Binding);

        Assert.That(foreign.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(own.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task Complete_AfterTheTicketExpired_IsRefused()
    {
        var started = await GoogleFlow.StartAsync(_factory.CreateClient());
        _google.Answer(Subject(), Gmail());
        var ticket = GoogleFlow.Fragment(await GoogleFlow.CallbackAsync(_factory, _google, started), "ticket");
        _time.Advance(ExternalSignInRequest.TicketLifetime + TimeSpan.FromSeconds(1));

        var late = await GoogleFlow.CompleteAsync(_factory.CreateClient(), ticket, started.Binding);

        Assert.That(late.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task Callback_TheSameStateTwice_IsExpiredTheSecondTime_AndExchangesOnce()
    {
        var started = await GoogleFlow.StartAsync(_factory.CreateClient());
        _google.Answer(Subject(), Gmail());
        await GoogleFlow.CallbackAsync(_factory, _google, started, code: "4/it-only-replayed");

        var replay = await GoogleFlow.CallbackAsync(_factory, _google, started, code: "4/it-only-replayed");

        Assert.That(GoogleFlow.Fragment(replay, "google-error"), Is.EqualTo(GoogleSignInErrors.Expired));
        Assert.That(_google.Exchanges.Count(e => e["code"] == "4/it-only-replayed"), Is.EqualTo(1));
    }

    [Test]
    public async Task Callback_UnknownOrMalformedState_IsExpired_WithoutAskingGoogle()
    {
        var browser = _factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var before = _google.Exchanges.Count;

        var unknown = await browser.GetAsync($"/api/auth/google/callback?state={OAuthTokens.NewRequestId()}&code=4%2Fx");
        var malformed = await browser.GetAsync("/api/auth/google/callback?state=%3Cscript%3E&code=4%2Fx");
        var none = await browser.GetAsync("/api/auth/google/callback");

        foreach (var response in new[] { unknown, malformed, none })
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
            Assert.That(GoogleFlow.Fragment(response.Headers.Location!, "google-error"), Is.EqualTo(GoogleSignInErrors.Expired));
        }

        Assert.That(_google.Exchanges, Has.Count.EqualTo(before));
    }

    [Test]
    public async Task Callback_AfterTheRequestExpired_IsExpired()
    {
        var started = await GoogleFlow.StartAsync(_factory.CreateClient());
        _time.Advance(ExternalSignInRequest.Lifetime + TimeSpan.FromSeconds(1));
        _google.Answer(Subject(), Gmail());

        var target = await GoogleFlow.CallbackAsync(_factory, _google, started);

        Assert.That(GoogleFlow.Fragment(target, "google-error"), Is.EqualTo(GoogleSignInErrors.Expired));
    }

    [TestCase("access_denied", GoogleSignInErrors.Cancelled)]
    [TestCase("invalid_client", GoogleSignInErrors.Failed)]
    public async Task Callback_GooglesOwnRefusal_SaysWhy_WithoutAnExchange(string error, string expected)
    {
        var started = await GoogleFlow.StartAsync(_factory.CreateClient());
        var before = _google.Exchanges.Count;

        var target = await GoogleFlow.CallbackAsync(_factory, _google, started, error: error);

        Assert.That(GoogleFlow.Fragment(target, "google-error"), Is.EqualTo(expected));
        Assert.That(_google.Exchanges, Has.Count.EqualTo(before));
    }

    [Test]
    public async Task Callback_TheTokenEndpointRefusesTheCode_IsFailed()
    {
        _google.Status = HttpStatusCode.BadRequest;

        var (error, _) = await RefusedAsync();

        Assert.That(error, Is.EqualTo(GoogleSignInErrors.Failed));
    }

    // Each claim the instance relies on is checked: a token for another client, from another issuer, expired, or of another sign-in (its nonce) signs nobody in.
    [TestCase("aud", "someone-elses-client.apps.googleusercontent.com")]
    [TestCase("azp", "someone-elses-client.apps.googleusercontent.com")]
    [TestCase("iss", "https://evil.example")]
    [TestCase("nonce", "another-sign-in")]
    [TestCase("exp", "expired")]
    public async Task Callback_AnIdTokenThatIsNotForThisSignIn_IsFailed(string claim, string value)
    {
        var email = Gmail();
        _google.Answer(Subject(), email, change: claims =>
            claims[claim] = claim == "exp" ? _time.GetUtcNow().AddMinutes(-10).ToUnixTimeSeconds() : value);

        var (error, _) = await RefusedAsync();

        Assert.That(error, Is.EqualTo(GoogleSignInErrors.Failed));
        Assert.That(await _factory.WithDbAsync(db => db.Users.AnyAsync(u => u.Email == email)), Is.False);
    }

    [Test]
    public async Task Logs_CarryNoCodeTokenStateTicketOrAddress()
    {
        var email = Gmail();
        var started = await GoogleFlow.StartAsync(_factory.CreateClient());
        _google.Answer(Subject(), email);
        var target = await GoogleFlow.CallbackAsync(_factory, _google, started, code: "4/it-only-logged-code");
        var ticket = GoogleFlow.Fragment(target, "ticket")!;
        await GoogleFlow.CompleteAsync(_factory.CreateClient(), ticket, started.Binding);
        _google.Answer(Subject(), email, change: claims => claims["aud"] = "x");
        await RefusedAsync();

        var text = string.Join("\n", _serviceLogs.Logs.Concat(_tokenLogs.Logs).Select(l => l.Message));
        Assert.That(text, Does.Contain("A sign-in with Google ended"), "the logs are captured");
        foreach (var secret in new[] { email, "4/it-only-logged-code", started.State, started.Nonce, started.Binding, ticket, FakeGoogle.ClientSecret, "ya29" })
        {
            Assert.That(text, Does.Not.Contain(secret));
        }
    }

    // --- the linking by a signed-in parent ---------------------------------------------------------------------------------------------

    [Test]
    public async Task Link_ASignedInParent_LinksOnlyWithTheBindingOfHisTab_ThenSignsInWithGoogle()
    {
        var parent = await _factory.RegisterParentAsync();
        var otherParent = await _factory.RegisterParentAsync();
        var subject = Subject();
        var started = await GoogleFlow.StartLinkAsync(parent);
        _google.Answer(subject, $"it-whatever-{Guid.NewGuid():N}@example.com");

        var target = await GoogleFlow.CallbackAsync(_factory, _google, started);
        var ticket = GoogleFlow.Fragment(target, "ticket");
        Assert.That(ticket, Is.Not.Null, target.ToString());
        Assert.That(await LinksAsync(parent.UserId), Is.Empty, "the callback alone links nothing");

        var byAnother = await otherParent.Client.PostAsJsonAsync("/api/account/external-logins/google/complete",
            new GoogleSignInCompleteRequest { Ticket = ticket!, Binding = started.Binding });
        var asASignIn = await GoogleFlow.CompleteAsync(_factory.CreateClient(), ticket, started.Binding);
        var linked = await parent.Client.PostAsJsonAsync("/api/account/external-logins/google/complete",
            new GoogleSignInCompleteRequest { Ticket = ticket!, Binding = started.Binding });

        Assert.Multiple(async () =>
        {
            Assert.That(byAnother.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), "the ticket of a linking belongs to the account that started it");
            Assert.That(asASignIn.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), "nor does it sign anybody in");
            Assert.That(linked.StatusCode, Is.EqualTo(HttpStatusCode.NoContent), await linked.Content.ReadAsStringAsync());
            Assert.That(await LinksAsync(parent.UserId), Is.EqualTo(new[] { subject }));
            Assert.That(await LinksAsync(otherParent.UserId), Is.Empty);
        });

        _google.Answer(subject, $"it-whatever-{Guid.NewGuid():N}@example.com");
        var session = await GoogleFlow.SignInAsync(_factory, _google);
        Assert.That(session.UserId, Is.EqualTo(parent.UserId));
    }

    [Test]
    public async Task Link_AfterAnOlderSignIn_Is403_UntilTheParentSignsInAgain()
    {
        var parent = await _factory.RegisterParentAsync();
        _time.Advance(RecentSignIn.Window + TimeSpan.FromSeconds(1));

        var stale = await parent.Client.PostAsync("/api/account/external-logins/google", null);

        Assert.That(stale.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That(await ErrorOf(stale), Is.EqualTo(GoogleSignInService.ReauthText));
    }

    [Test]
    public async Task Link_AGoogleAccountOfAnotherParent_IsLinkedElsewhere()
    {
        var subject = Subject();
        await SignInAsync(subject, Gmail());
        var parent = await _factory.RegisterParentAsync();
        var started = await GoogleFlow.StartLinkAsync(parent);
        _google.Answer(subject, Gmail());

        var target = await GoogleFlow.CallbackAsync(_factory, _google, started);

        Assert.That(target.GetLeftPart(UriPartial.Path), Is.EqualTo("http://localhost:15081/auth/change-password"));
        Assert.That(GoogleFlow.Fragment(target, "google-error"), Is.EqualTo(GoogleSignInErrors.LinkedElsewhere));
        Assert.That(await LinksAsync(parent.UserId), Is.Empty);
    }

    [Test]
    public async Task Link_ByAnOrganizer_Is403()
    {
        var organizer = await _factory.RegisterOrganizerAsync();

        var response = await organizer.Client.PostAsync("/api/account/external-logins/google", null);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
    }

    [Test]
    public async Task Unlink_AnAccountWithAPassword_Unlinks_AndAnAccountWithoutOne_Cannot()
    {
        var email = Gmail();
        var withPassword = await VerifiedParentAsync(email);
        await SignInAsync(Subject(), email);
        var google = await SignInAsync(Subject(), Gmail());

        var unlinked = await withPassword.Client.DeleteAsync("/api/account/external-logins/google");
        var refused = await GoogleFlow.ClientOf(_factory, google.Token).DeleteAsync("/api/account/external-logins/google");

        Assert.That(unlinked.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        Assert.That(await LinksAsync(withPassword.UserId), Is.Empty);
        Assert.That(refused.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That(await ErrorOf(refused), Is.EqualTo(GoogleSignInService.NoPasswordText));
        Assert.That(await LinksAsync(google.UserId), Has.Count.EqualTo(1));
    }

    // --- an account without a password ------------------------------------------------------------------------------------------------

    [Test]
    public async Task Passwordless_SetPassword_RightAfterTheSignIn_SetsIt_AndEndsTheOtherSessions()
    {
        var email = Gmail();
        var subject = Subject();
        var first = await SignInAsync(subject, email);
        var second = await SignInAsync(subject, email);

        var set = await GoogleFlow.ClientOf(_factory, first.Token).PostAsJsonAsync("/api/account/password", new SetPasswordRequest { NewPassword = Password });

        Assert.That(set.StatusCode, Is.EqualTo(HttpStatusCode.OK), await set.Content.ReadAsStringAsync());
        var refreshOfTheOther = await _factory.CreateClient().PostAsJsonAsync("/api/auth/refresh", new RefreshTokenRequest { RefreshToken = second.RefreshToken });
        Assert.Multiple(async () =>
        {
            Assert.That((await UserAsync(first.UserId)).HasPassword, Is.True);
            Assert.That(await LoginStatusAsync(email, Password), Is.EqualTo(HttpStatusCode.OK));
            Assert.That(refreshOfTheOther.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized), "the other sessions end");
        });

        // The caller's session goes on with the new pair; a password once set is changed with the old one.
        var renewed = (await set.Content.ReadFromJsonAsync<ChangePasswordResponse>())!;
        var again = await GoogleFlow.ClientOf(_factory, renewed.Token).PostAsJsonAsync("/api/account/password", new SetPasswordRequest { NewPassword = "Jine-Heslo-123!" });
        Assert.That(again.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That(await ErrorOf(again), Is.EqualTo(AuthService.HasPasswordMessage));
    }

    [Test]
    public async Task Passwordless_SetPassword_AfterAnOlderSignIn_Is403()
    {
        var session = await SignInAsync(Subject(), Gmail());
        _time.Advance(RecentSignIn.Window + TimeSpan.FromSeconds(1));

        var stale = await GoogleFlow.ClientOf(_factory, session.Token).PostAsJsonAsync("/api/account/password", new SetPasswordRequest { NewPassword = Password });

        Assert.That(stale.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That(await ErrorOf(stale), Is.EqualTo(AuthService.SignInAgainToSetPasswordMessage));
        Assert.That((await UserAsync(session.UserId)).HasPassword, Is.False);
    }

    [Test]
    public async Task PasswordAccount_SetPassword_Is409_AndKeepsTheOldPassword()
    {
        var parent = await VerifiedParentAsync(Sessions.UniqueEmail("parent"));

        var response = await parent.Client.PostAsJsonAsync("/api/account/password", new SetPasswordRequest { NewPassword = "Jine-Heslo-123!" });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That(await LoginStatusAsync(parent.Email, Password), Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task Passwordless_ChangePassword_Is400_WithTheWayToSetOne()
    {
        var session = await SignInAsync(Subject(), Gmail());

        var response = await GoogleFlow.ClientOf(_factory, session.Token).PostAsJsonAsync("/api/auth/change-password",
            new ChangePasswordRequest { CurrentPassword = "Cokoli-123!", NewPassword = Password });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await ErrorOf(response), Is.EqualTo(AuthService.NoPasswordYetMessage));
    }

    [Test]
    public async Task Passwordless_DeleteOwnAccount_RightAfterTheSignIn_DeletesIt_WithTheGoogleLinkAndSignIns()
    {
        var subject = Subject();
        var session = await SignInAsync(subject, Gmail());
        await GoogleFlow.StartAsync(_factory.CreateClient());

        var deleted = await GoogleFlow.ClientOf(_factory, session.Token).SendAsync(DeleteAccount(null));

        Assert.That(deleted.StatusCode, Is.EqualTo(HttpStatusCode.NoContent), await deleted.Content.ReadAsStringAsync());
        Assert.That(await LinksAsync(session.UserId), Is.Empty);
        Assert.That(await _factory.WithDbAsync(db => db.ExternalSignInRequests.AnyAsync(r => r.ResultUserId == session.UserId || r.LinkUserId == session.UserId)),
            Is.False);
        Assert.That(await _factory.WithDbAsync(db => db.ExternalLogins.AnyAsync(l => l.Subject == subject)), Is.False, "the subject of the person goes too");

        // The same Google account later is a new person to the instance.
        var again = await SignInAsync(subject, Gmail());
        Assert.That(again.UserId, Is.Not.EqualTo(session.UserId));
    }

    [Test]
    public async Task Passwordless_DeleteOwnAccount_AfterAnOlderSignIn_Is403_EvenWithAPassword()
    {
        var session = await SignInAsync(Subject(), Gmail());
        _time.Advance(RecentSignIn.Window + TimeSpan.FromSeconds(1));

        var stale = await GoogleFlow.ClientOf(_factory, session.Token).SendAsync(DeleteAccount("Cokoli-123!"));

        Assert.That(stale.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That(await ErrorOf(stale), Is.EqualTo(AccountDeletionService.SignInAgainToDeleteError));
        Assert.That((await UserAsync(session.UserId)).DeletedAt, Is.Null);
    }

    [Test]
    public async Task PasswordAccount_DeleteOwnAccount_WithoutThePassword_Is400()
    {
        var parent = await VerifiedParentAsync(Sessions.UniqueEmail("parent"));

        var response = await parent.Client.SendAsync(DeleteAccount(null));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await ErrorOf(response), Is.EqualTo(AccountDeletionService.PasswordRequiredError));
        Assert.That((await UserAsync(parent.UserId)).DeletedAt, Is.Null);
    }

    // --- the reset of the password ------------------------------------------------------------------------------------------------------

    // Whoever holds the mailbox holds the account: a reset takes every Google link away, also from an account Google made, which then has a password.
    [Test]
    public async Task ResetPassword_TakesTheGoogleLinksAway_AndGivesTheAccountAPassword()
    {
        var email = Gmail();
        var session = await SignInAsync(Subject(), email);
        var client = _factory.CreateClient();
        var token = await PasswordResetTests.RequestResetTokenAsync(_factory, client, email, expectedEmailCount: 1);

        var reset = await client.PostAsJsonAsync("/api/auth/reset-password", new ResetPasswordRequest { Token = token, NewPassword = Password });

        Assert.That(reset.StatusCode, Is.EqualTo(HttpStatusCode.OK), await reset.Content.ReadAsStringAsync());
        Assert.That(await LinksAsync(session.UserId), Is.Empty);
        Assert.That((await UserAsync(session.UserId)).HasPassword, Is.True);
        Assert.That(await LoginStatusAsync(email, Password), Is.EqualTo(HttpStatusCode.OK));
    }

    // --- the account taken back in the middle of a sign-in --------------------------------------------------------------------------------
    // Whoever holds a ticket (a Google account linked to the parent's account) or a linking started with the parent's session must lose it when the parent
    // takes the account back: every step compares the security stamp the request was made for with the account's stamp now.

    [Test]
    public async Task ResetPassword_BetweenTheCallbackAndTheTicket_TheTicketOpensNothing()
    {
        var email = Gmail();
        var subject = Subject();
        await SignInAsync(subject, email);
        var (started, ticket) = await TicketAsync(subject, email);
        var client = _factory.CreateClient();
        var token = await PasswordResetTests.RequestResetTokenAsync(_factory, client, email, expectedEmailCount: 1);
        var reset = await client.PostAsJsonAsync("/api/auth/reset-password", new ResetPasswordRequest { Token = token, NewPassword = Password });
        Assert.That(reset.StatusCode, Is.EqualTo(HttpStatusCode.OK), await reset.Content.ReadAsStringAsync());

        var completed = await GoogleFlow.CompleteAsync(_factory.CreateClient(), ticket, started.Binding);

        Assert.That(completed.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), await completed.Content.ReadAsStringAsync());
    }

    // The change keeps the link: only the stamp tells the ticket is of the account as it was.
    [Test]
    public async Task ChangePassword_BetweenTheCallbackAndTheTicket_TheTicketOpensNothing()
    {
        var email = Gmail();
        var parent = await VerifiedParentAsync(email);
        var subject = Subject();
        await SignInAsync(subject, email);
        var (started, ticket) = await TicketAsync(subject, email);
        var change = await parent.Client.PostAsJsonAsync("/api/auth/change-password",
            new ChangePasswordRequest { CurrentPassword = Password, NewPassword = "Jine-Heslo-Rodice-456!" });
        Assert.That(change.StatusCode, Is.EqualTo(HttpStatusCode.OK), await change.Content.ReadAsStringAsync());
        Assert.That(await LinksAsync(parent.UserId), Is.EqualTo(new[] { subject }));

        var completed = await GoogleFlow.CompleteAsync(_factory.CreateClient(), ticket, started.Binding);

        Assert.That(completed.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), await completed.Content.ReadAsStringAsync());
    }

    // The unlink keeps the stamp: the ticket is redeemed only while the account is still linked to the Google account that got it.
    [Test]
    public async Task Unlink_BetweenTheCallbackAndTheTicket_TheTicketOpensNothing()
    {
        var email = Gmail();
        var parent = await VerifiedParentAsync(email);
        var subject = Subject();
        await SignInAsync(subject, email);
        var (started, ticket) = await TicketAsync(subject, email);
        var unlink = await parent.Client.DeleteAsync("/api/account/external-logins/google");
        Assert.That(unlink.StatusCode, Is.EqualTo(HttpStatusCode.NoContent), await unlink.Content.ReadAsStringAsync());

        var completed = await GoogleFlow.CompleteAsync(_factory.CreateClient(), ticket, started.Binding);

        Assert.That(completed.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), await completed.Content.ReadAsStringAsync());
    }

    [Test]
    public async Task Link_ThePasswordResetBeforeGoogleReturns_LinksNothing()
    {
        var parent = await _factory.RegisterParentAsync();
        var started = await GoogleFlow.StartLinkAsync(parent);
        var client = _factory.CreateClient();
        var token = await PasswordResetTests.RequestResetTokenAsync(_factory, client, parent.Email, expectedEmailCount: 1);
        var reset = await client.PostAsJsonAsync("/api/auth/reset-password", new ResetPasswordRequest { Token = token, NewPassword = Password });
        Assert.That(reset.StatusCode, Is.EqualTo(HttpStatusCode.OK), await reset.Content.ReadAsStringAsync());
        _google.Answer(Subject(), $"it-whatever-{Guid.NewGuid():N}@example.com");

        var target = await GoogleFlow.CallbackAsync(_factory, _google, started);

        Assert.Multiple(async () =>
        {
            Assert.That(GoogleFlow.Fragment(target, "ticket"), Is.Null);
            Assert.That(GoogleFlow.Fragment(target, "google-error"), Is.EqualTo(GoogleSignInErrors.Expired));
            Assert.That(await LinksAsync(parent.UserId), Is.Empty);
        });
    }

    // The reset comes after Google returned: the session that started the linking is gone, and the ticket links nothing even for a new session of the owner.
    [Test]
    public async Task Link_ThePasswordResetBeforeTheTicket_LinksNothing()
    {
        var parent = await _factory.RegisterParentAsync();
        var started = await GoogleFlow.StartLinkAsync(parent);
        _google.Answer(Subject(), $"it-whatever-{Guid.NewGuid():N}@example.com");
        var ticket = GoogleFlow.Fragment(await GoogleFlow.CallbackAsync(_factory, _google, started), "ticket");
        Assert.That(ticket, Is.Not.Null);
        var client = _factory.CreateClient();
        var token = await PasswordResetTests.RequestResetTokenAsync(_factory, client, parent.Email, expectedEmailCount: 1);
        var reset = await client.PostAsJsonAsync("/api/auth/reset-password", new ResetPasswordRequest { Token = token, NewPassword = "Nove-Heslo-Po-Resetu-1!" });
        Assert.That(reset.StatusCode, Is.EqualTo(HttpStatusCode.OK), await reset.Content.ReadAsStringAsync());
        var owner = await _factory.LoginAsync(parent.Email, "Nove-Heslo-Po-Resetu-1!");

        var byTheOldSession = await parent.Client.PostAsJsonAsync("/api/account/external-logins/google/complete",
            new GoogleSignInCompleteRequest { Ticket = ticket!, Binding = started.Binding });
        var byTheNewSession = await owner.Client.PostAsJsonAsync("/api/account/external-logins/google/complete",
            new GoogleSignInCompleteRequest { Ticket = ticket!, Binding = started.Binding });

        Assert.Multiple(async () =>
        {
            Assert.That(byTheOldSession.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized), "the reset ended the session");
            Assert.That(byTheNewSession.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), await byTheNewSession.Content.ReadAsStringAsync());
            Assert.That(await LinksAsync(parent.UserId), Is.Empty);
        });
    }

    /// <summary>A sign-in of the Google account up to the ticket, not redeemed yet.</summary>
    private async Task<(GoogleFlow.Started Started, string Ticket)> TicketAsync(string subject, string email)
    {
        _google.Answer(subject, email);
        var started = await GoogleFlow.StartAsync(_factory.CreateClient());
        var target = await GoogleFlow.CallbackAsync(_factory, _google, started);
        var ticket = GoogleFlow.Fragment(target, "ticket");
        Assert.That(ticket, Is.Not.Null, target.ToString());
        return (started, ticket!);
    }

    // --- retention ------------------------------------------------------------------------------------------------------------------------

    [Test]
    public async Task Retention_RemovesTheSignInsADayAfterTheyExpired()
    {
        var old = await GoogleFlow.StartAsync(_factory.CreateClient());
        var fresh = await GoogleFlow.StartAsync(_factory.CreateClient());
        var expiredLongAgo = _time.GetUtcNow().UtcDateTime - TimeSpan.FromDays(1) - TimeSpan.FromMinutes(1);
        var dayOld = _time.GetUtcNow().UtcDateTime - TimeSpan.FromHours(23);
        await _factory.WithDbAsync(db => db.ExternalSignInRequests.Where(r => r.StateHash == OAuthTokens.Hash(old.State))
            .ExecuteUpdateAsync(set => set.SetProperty(r => r.ExpiresAt, expiredLongAgo)));
        await _factory.WithDbAsync(db => db.ExternalSignInRequests.Where(r => r.StateHash == OAuthTokens.Hash(fresh.State))
            .ExecuteUpdateAsync(set => set.SetProperty(r => r.ExpiresAt, dayOld)));

        using (var scope = _factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IDataRetentionService>().PurgeExpiredAsync();
        }

        Assert.That(await _factory.WithDbAsync(db => db.ExternalSignInRequests.AnyAsync(r => r.StateHash == OAuthTokens.Hash(old.State))), Is.False);
        Assert.That(await _factory.WithDbAsync(db => db.ExternalSignInRequests.AnyAsync(r => r.StateHash == OAuthTokens.Hash(fresh.State))), Is.True,
            "expired less than a day ago: kept");
    }

    // --- the switch -------------------------------------------------------------------------------------------------------------------

    [Test]
    public async Task WithoutTheClient_StartIs409_AndTheMethodsSayGoogleIsNotAvailable()
    {
        var parent = await _factory.RegisterParentAsync();
        var stored = await _factory.WithDbAsync(db => db.InstanceSignInSettings.AsNoTracking().SingleAsync());
        await _factory.WithDbAsync(db => db.InstanceSignInSettings.ExecuteUpdateAsync(set => set.SetProperty(s => s.GoogleClientSecretCipher, (string?)null)));
        try
        {
            var start = await _factory.CreateClient().PostAsJsonAsync("/api/auth/google/start", new GoogleSignInStartRequest());
            var methods = await parent.Client.GetFromJsonAsync<SignInMethodsResponse>("/api/account/sign-in-methods");

            Assert.That(start.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(await ErrorOf(start), Is.EqualTo(GoogleSignInService.DisabledText));
            Assert.That(methods!.GoogleAvailable, Is.False);
        }
        finally
        {
            await _factory.WithDbAsync(db => db.InstanceSignInSettings.ExecuteUpdateAsync(set => set
                .SetProperty(s => s.GoogleClientSecretCipher, stored.GoogleClientSecretCipher)));
        }
    }

    // The client is turned off between the start and the return: the callback exchanges nothing.
    [Test]
    public async Task Callback_AfterTheClientWasTurnedOff_IsDisabled()
    {
        var started = await GoogleFlow.StartAsync(_factory.CreateClient());
        var stored = await _factory.WithDbAsync(db => db.InstanceSignInSettings.AsNoTracking().SingleAsync());
        await _factory.WithDbAsync(db => db.InstanceSignInSettings.ExecuteUpdateAsync(set => set.SetProperty(s => s.GoogleClientId, (string?)null)));
        try
        {
            _google.Answer(Subject(), Gmail());
            var target = await GoogleFlow.CallbackAsync(_factory, _google, started);

            Assert.That(GoogleFlow.Fragment(target, "google-error"), Is.EqualTo(GoogleSignInErrors.Disabled));
        }
        finally
        {
            await _factory.WithDbAsync(db => db.InstanceSignInSettings.ExecuteUpdateAsync(set => set.SetProperty(s => s.GoogleClientId, stored.GoogleClientId)));
        }
    }
}

// Before the first-run setup nobody registers, and Google makes no exception: an instance with one organization and none set up yet refuses a new account.
[NonParallelizable]
public class GoogleSignInBeforeSetupTests
{
    [Test]
    public async Task SignIn_NewEmail_BeforeTheFirstRunSetup_IsNotSetUp()
    {
        await using var database = new IsolatedDatabase("google_before_setup");
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var google = new FakeGoogle(time);
        using var factory = new TabormatApiFactory(
            new Dictionary<string, string?> { [database.Setting.Key] = database.Setting.Value, ["Instance:AllowMultipleOrganizers"] = "false" },
            google.Register,
            time);
        var secrets = new SecretProtector(Options.Create(new MailSecretsSettings { Key = TabormatApiFactory.MailSecretsKey }));
        await factory.WithDbAsync(db => db.InstanceSignInSettings.ExecuteUpdateAsync(set => set
            .SetProperty(s => s.GoogleClientId, FakeGoogle.ClientId)
            .SetProperty(s => s.GoogleClientSecretCipher, secrets.Encrypt(FakeGoogle.ClientSecret))));
        var email = $"it-parent-{Guid.NewGuid():N}@gmail.com";
        google.Answer("1098765432109876543210", email);

        var started = await GoogleFlow.StartAsync(factory.CreateClient());
        var target = await GoogleFlow.CallbackAsync(factory, google, started);

        Assert.That(GoogleFlow.Fragment(target, "google-error"), Is.EqualTo(GoogleSignInErrors.NotSetUp));
        Assert.That(await factory.WithDbAsync(db => db.Users.AnyAsync(u => u.Email == email)), Is.False);
    }
}
