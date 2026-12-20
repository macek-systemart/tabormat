using System.Buffers.Text;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Security;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Passkeys;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.IntegrationTests;

// Passkeys of parents on the real pipeline, with an authenticator in software (SoftwareAuthenticator): the options the browser gets, the registration by a
// parent signed in a moment ago, the sign-in without an account named, and every answer the instance must refuse (a spent or expired ceremony, another origin
// or RP ID, another key, another account's handle, a counter that went back, a key of another kind, a credential of another account). Then where passkeys
// end: deletion, a reset of the password, the erasure of the account and the retention of ceremonies.
[NonParallelizable]
public class PasskeyTests
{
    private IsolatedDatabase _database = null!;
    private TabormatApiFactory _factory = null!;
    private FakeTimeProvider _time = null!;
    private CapturingLogger<PasskeyService> _logs = null!;

    [OneTimeSetUp]
    public void SetUp()
    {
        _database = new IsolatedDatabase("passkeys");
        _time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        _logs = new CapturingLogger<PasskeyService>();
        _factory = new TabormatApiFactory(
            new Dictionary<string, string?> { [_database.Setting.Key] = _database.Setting.Value },
            services => services.Replace(ServiceDescriptor.Singleton<ILogger<PasskeyService>>(_logs)),
            _time);
    }

    [OneTimeTearDown]
    public async Task TearDown()
    {
        _factory.Dispose();
        await _database.DisposeAsync();
    }

    // --- helpers -----------------------------------------------------------------------------------------------------------------

    private static async Task<PasskeyOptionsResponse> StartRegistrationAsync(HttpClient client)
    {
        var response = await client.PostAsync("/api/account/passkeys/options", null);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<PasskeyOptionsResponse>())!;
    }

    private static Task<HttpResponseMessage> FinishRegistrationAsync(HttpClient client, PasskeyOptionsResponse started, string attestationJson, string? name = null) =>
        client.PostAsJsonAsync("/api/account/passkeys", new PasskeyRegisterRequest { RequestId = started.RequestId, AttestationJson = attestationJson, Name = name });

    /// <summary>A parent with a passkey on the authenticator (registered through the API).</summary>
    private async Task<(ApiSession Parent, SoftwareAuthenticator Authenticator, PasskeyResponse Passkey)> ParentWithPasskeyAsync(bool counts = false, bool rsa = false)
    {
        var parent = await _factory.RegisterParentAsync();
        var authenticator = new SoftwareAuthenticator { Counts = counts, RsaKey = rsa ? RSA.Create(2048) : null };
        var started = await StartRegistrationAsync(parent.Client);
        var registered = await FinishRegistrationAsync(parent.Client, started, authenticator.Register(started.OptionsJson));
        Assert.That(registered.StatusCode, Is.EqualTo(HttpStatusCode.OK), await registered.Content.ReadAsStringAsync());
        return (parent, authenticator, (await registered.Content.ReadFromJsonAsync<PasskeyResponse>())!);
    }

    private async Task<PasskeyOptionsResponse> StartSignInAsync()
    {
        var response = await _factory.CreateClient().PostAsync("/api/auth/passkey/options", null);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<PasskeyOptionsResponse>())!;
    }

    private Task<HttpResponseMessage> CompleteSignInAsync(PasskeyOptionsResponse started, string assertionJson) =>
        _factory.CreateClient().PostAsJsonAsync("/api/auth/passkey/complete", new PasskeySignInRequest { RequestId = started.RequestId, AssertionJson = assertionJson });

    private async Task<HttpResponseMessage> SignInAsync(SoftwareAuthenticator authenticator)
    {
        var started = await StartSignInAsync();
        return await CompleteSignInAsync(started, authenticator.Assert(started.OptionsJson));
    }

    private static async Task<SignInMethodsResponse> MethodsAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<SignInMethodsResponse>("/api/account/sign-in-methods"))!;

    private Task<int> PasskeyCountAsync(Guid userId) => _factory.WithDbAsync(db => db.PasskeyCredentials.CountAsync(c => c.UserId == userId));

    private static async Task<string?> ErrorOf(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonObject>())?["error"]?.GetValue<string>();

    private static async Task AssertSignInRefused(HttpResponseMessage response)
    {
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), await response.Content.ReadAsStringAsync());
        Assert.That(await ErrorOf(response), Is.EqualTo(PasskeyService.SignInFailedText), "every refused sign-in says the same");
    }

    private static HttpClient Bearer(TabormatApiFactory factory, string token)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    // --- the options -------------------------------------------------------------------------------------------------------------

    [Test]
    public async Task RegistrationOptions_AskForADiscoverableES256OrRS256Key_OfTheFrontend_ForTheHandleOfTheAccount()
    {
        var (parent, _, _) = await ParentWithPasskeyAsync();

        var options = JsonNode.Parse((await StartRegistrationAsync(parent.Client)).OptionsJson)!;

        var brand = await _factory.Services.CreateAsyncScope().ServiceProvider.GetRequiredService<IBrandingService>().GetAsync();
        Assert.Multiple(() =>
        {
            Assert.That(options["pubKeyCredParams"]!.AsArray().Select(p => p!["alg"]!.GetValue<int>()), Is.EqualTo(new[] { -7, -257 }));
            Assert.That(options["authenticatorSelection"]!["residentKey"]!.GetValue<string>(), Is.EqualTo("required"));
            Assert.That(options["authenticatorSelection"]!["requireResidentKey"]!.GetValue<bool>(), Is.True);
            Assert.That(options["authenticatorSelection"]!["userVerification"]!.GetValue<string>(), Is.EqualTo("preferred"));
            Assert.That(options["attestation"]!.GetValue<string>(), Is.EqualTo("none"));
            Assert.That(options["rp"]!["id"]!.GetValue<string>(), Is.EqualTo(SoftwareAuthenticator.RpId));
            Assert.That(options["rp"]!["name"]!.GetValue<string>(), Is.EqualTo(brand.ShortName ?? brand.Name ?? PasskeyService.NeutralName));
            Assert.That(options["rp"]!["name"]!.GetValue<string>(), Does.Not.Contain("Tabormat"), "the relying party is the instance, not the software");
            Assert.That(options["user"]!["id"]!.GetValue<string>(), Is.EqualTo(Base64Url.EncodeToString(parent.UserId.ToByteArray())));
            Assert.That(options["user"]!["name"]!.GetValue<string>(), Is.EqualTo(parent.Email));
            Assert.That(options["excludeCredentials"]!.AsArray(), Has.Count.EqualTo(1), "the passkey the parent has already");
            Assert.That(options["timeout"]!.GetValue<int>(), Is.EqualTo(300_000));
        });
    }

    [Test]
    public async Task SignInOptions_NameNoAccount()
    {
        var options = JsonNode.Parse((await StartSignInAsync()).OptionsJson)!;

        Assert.Multiple(() =>
        {
            Assert.That(options["allowCredentials"]?.AsArray() ?? [], Is.Empty);
            Assert.That(options["rpId"]!.GetValue<string>(), Is.EqualTo(SoftwareAuthenticator.RpId));
            Assert.That(options["userVerification"]!.GetValue<string>(), Is.EqualTo("preferred"));
        });
    }

    // --- registration ------------------------------------------------------------------------------------------------------------

    [Test]
    public async Task Register_ThenSignIn_OpensASessionOfTheParent_SignedInJustNow()
    {
        var (parent, authenticator, passkey) = await ParentWithPasskeyAsync();
        var methods = await MethodsAsync(parent.Client);
        Assert.Multiple(() =>
        {
            Assert.That(passkey.Name, Is.EqualTo("Přístupový klíč 1"), "a passkey without a name is numbered");
            Assert.That(methods.PasskeysAvailable, Is.True);
            Assert.That(methods.Passkeys.Select(p => p.Id), Is.EqualTo(new[] { passkey.Id }));
            Assert.That(methods.Passkeys[0].LastUsedAt, Is.Null);
        });

        _time.Advance(RecentSignIn.Window + TimeSpan.FromMinutes(1));
        var signIn = await SignInAsync(authenticator);

        Assert.That(signIn.StatusCode, Is.EqualTo(HttpStatusCode.OK), await signIn.Content.ReadAsStringAsync());
        var session = (await signIn.Content.ReadFromJsonAsync<LoginResponse>())!;
        var signedIn = await MethodsAsync(Bearer(_factory, session.Token));
        var stored = await _factory.WithDbAsync(db => db.PasskeyCredentials.SingleAsync(c => c.Id == passkey.Id));
        var refreshed = await _factory.CreateClient().PostAsJsonAsync("/api/auth/refresh", new RefreshTokenRequest { RefreshToken = session.RefreshToken });
        Assert.Multiple(() =>
        {
            Assert.That(session.UserId, Is.EqualTo(parent.UserId));
            Assert.That(refreshed.StatusCode, Is.EqualTo(HttpStatusCode.OK), "the session of the passkey was saved");
            Assert.That(signedIn.RecentSignIn, Is.True, "a sign-in with a passkey is a sign-in (auth_time)");
            Assert.That(signedIn.Passkeys.Single().LastUsedAt, Is.EqualTo(_time.GetUtcNow().UtcDateTime).Within(TimeSpan.FromSeconds(1)));
            Assert.That(stored.CredentialId, Is.EqualTo(authenticator.CredentialId));
            Assert.That(stored.Transports, Is.EqualTo(new[] { "internal", "hybrid" }));
            Assert.That(stored.IsBackupEligible, Is.True);
        });
    }

    // RS256 is the key of Windows Hello: an RSA key registers and signs in like an ES256 one, and loads no libsodium either.
    [Test]
    public async Task Register_ThenSignIn_WithAnRs256Key()
    {
        var (parent, authenticator, _) = await ParentWithPasskeyAsync(rsa: true);

        var signIn = await SignInAsync(authenticator);

        Assert.That(signIn.StatusCode, Is.EqualTo(HttpStatusCode.OK), await signIn.Content.ReadAsStringAsync());
        Assert.That((await signIn.Content.ReadFromJsonAsync<LoginResponse>())!.UserId, Is.EqualTo(parent.UserId));
        Assert.That(NativeModules(), Has.None.Contains("sodium"));
    }

    [Test]
    public async Task Register_WithAName_KeepsItTrimmed()
    {
        var parent = await _factory.RegisterParentAsync();
        using var authenticator = new SoftwareAuthenticator();
        var started = await StartRegistrationAsync(parent.Client);

        var registered = await FinishRegistrationAsync(parent.Client, started, authenticator.Register(started.OptionsJson), name: "  Telefon  ");

        Assert.That((await registered.Content.ReadFromJsonAsync<PasskeyResponse>())!.Name, Is.EqualTo("Telefon"));
    }

    [Test]
    public async Task Register_ByAnOrganizer_Is403()
    {
        var organizer = await _factory.RegisterOrganizerAsync();

        var response = await organizer.Client.PostAsync("/api/account/passkeys/options", null);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That(await ErrorOf(response), Is.EqualTo(PasskeyService.OnlyParentText));
        Assert.That((await MethodsAsync(organizer.Client)).PasskeysAvailable, Is.False);
    }

    [Test]
    public async Task Register_AfterAnOlderSignIn_Is403_UntilTheParentSignsInAgain()
    {
        var parent = await _factory.RegisterParentAsync();
        _time.Advance(RecentSignIn.Window + TimeSpan.FromSeconds(1));

        var stale = await parent.Client.PostAsync("/api/account/passkeys/options", null);

        Assert.That(stale.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That(await ErrorOf(stale), Is.EqualTo(PasskeyService.ReauthText));
        var again = await _factory.LoginAsync(parent.Email, Sessions.Password);
        Assert.That((await again.Client.PostAsync("/api/account/passkeys/options", null)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task Register_TheSameAnswerTwice_AddsOnePasskey()
    {
        var parent = await _factory.RegisterParentAsync();
        using var authenticator = new SoftwareAuthenticator();
        var started = await StartRegistrationAsync(parent.Client);
        var answer = authenticator.Register(started.OptionsJson);

        var first = await FinishRegistrationAsync(parent.Client, started, answer);
        var replay = await FinishRegistrationAsync(parent.Client, started, answer);

        Assert.That(first.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(replay.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await ErrorOf(replay), Is.EqualTo(PasskeyService.RegistrationGoneText));
        Assert.That(await PasskeyCountAsync(parent.UserId), Is.EqualTo(1));
    }

    [Test]
    public async Task Register_AfterTheCeremonyExpired_Is400()
    {
        var parent = await _factory.RegisterParentAsync();
        using var authenticator = new SoftwareAuthenticator();
        var started = await StartRegistrationAsync(parent.Client);
        _time.Advance(PasskeyChallenge.Lifetime + TimeSpan.FromSeconds(1));

        var late = await FinishRegistrationAsync(parent.Client, started, authenticator.Register(started.OptionsJson));

        Assert.That(late.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await ErrorOf(late), Is.EqualTo(PasskeyService.RegistrationGoneText));
        Assert.That(await PasskeyCountAsync(parent.UserId), Is.Zero);
    }

    [Test]
    public async Task Register_TheCeremonyOfAnotherParent_Is400()
    {
        var parent = await _factory.RegisterParentAsync();
        var other = await _factory.RegisterParentAsync();
        using var authenticator = new SoftwareAuthenticator();
        var started = await StartRegistrationAsync(parent.Client);

        var stolen = await FinishRegistrationAsync(other.Client, started, authenticator.Register(started.OptionsJson));
        var own = await FinishRegistrationAsync(parent.Client, started, authenticator.Register(started.OptionsJson));

        Assert.That(stolen.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(own.StatusCode, Is.EqualTo(HttpStatusCode.OK), "the refusal did not spend the ceremony of its parent");
        Assert.That(await PasskeyCountAsync(other.UserId), Is.Zero);
    }

    [TestCase("http://evil.test", SoftwareAuthenticator.RpId, "webauthn.create")]
    [TestCase("http://localhost:15082", SoftwareAuthenticator.RpId, "webauthn.create")]
    [TestCase(SoftwareAuthenticator.Origin, "evil.test", "webauthn.create")]
    [TestCase(SoftwareAuthenticator.Origin, SoftwareAuthenticator.RpId, "webauthn.get")]
    public async Task Register_AnAnswerForAnotherOriginRpIdOrCeremony_Is400(string origin, string rpId, string type)
    {
        var parent = await _factory.RegisterParentAsync();
        using var authenticator = new SoftwareAuthenticator();
        var started = await StartRegistrationAsync(parent.Client);

        var response = await FinishRegistrationAsync(parent.Client, started, authenticator.Register(started.OptionsJson, origin, rpId, type));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), await response.Content.ReadAsStringAsync());
        Assert.That(await ErrorOf(response), Is.EqualTo(PasskeyService.RegistrationFailedText));
        Assert.That(await PasskeyCountAsync(parent.UserId), Is.Zero);
    }

    [TestCase("{")]
    [TestCase("{}")]
    [TestCase("""{"id":"AA","rawId":"AA","type":"public-key","response":{"clientDataJSON":"e30","attestationObject":"oA","transports":["teleport"]}}""")]
    [TestCase("""{"id":"AA","rawId":"AA","type":"public-key","response":{"clientDataJSON":"e30","attestationObject":"oA"}}""")]
    public async Task Register_AMalformedAnswer_Is400_Not500(string attestationJson)
    {
        var parent = await _factory.RegisterParentAsync();
        var started = await StartRegistrationAsync(parent.Client);

        var response = await FinishRegistrationAsync(parent.Client, started, attestationJson);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), await response.Content.ReadAsStringAsync());
    }

    // An Ed25519 key would make the library load NSec and libsodium, native code the instance does not want to run for a key it does not need. The check
    // before the library refuses it (the log says so) and no libsodium is in the process.
    [Test]
    public async Task Register_AnEdDsaKey_IsRefusedBeforeTheLibrary_AndLibsodiumIsNeverLoaded()
    {
        var parent = await _factory.RegisterParentAsync();
        using var authenticator = new SoftwareAuthenticator();
        var started = await StartRegistrationAsync(parent.Client);

        var response = await FinishRegistrationAsync(parent.Client, started, authenticator.Register(started.OptionsJson, coseKey: SoftwareAuthenticator.CoseEd25519()));

        Assert.Multiple(async () =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await ErrorOf(response), Is.EqualTo(PasskeyService.RegistrationFailedText));
            Assert.That(_logs.Logs.Select(l => l.Message), Has.Some.Contains($"user {parent.UserId} was refused before its verification: key type 1, algorithm -8"));
            Assert.That(await PasskeyCountAsync(parent.UserId), Is.Zero);
            Assert.That(NativeModules(), Has.None.Contains("sodium"));
        });
    }

    [TestCase("packed", true)]
    [TestCase("tpm", false)]
    [TestCase("android-key", false)]
    [TestCase("fido-u2f", false)]
    public async Task Register_AnAttestationWithCertificates_IsRefusedBeforeTheLibrary(string format, bool withCertificate)
    {
        var parent = await _factory.RegisterParentAsync();
        using var authenticator = new SoftwareAuthenticator();
        var started = await StartRegistrationAsync(parent.Client);

        var response = await FinishRegistrationAsync(parent.Client, started, authenticator.Register(started.OptionsJson, format: format, withCertificate: withCertificate));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(_logs.Logs.Select(l => l.Message), Has.Some.Contains($"user {parent.UserId} was refused before its verification"));
        Assert.That(NativeModules(), Has.None.Contains("sodium"));
    }

    [Test]
    public async Task Register_ACredentialOfAnotherAccount_Is409()
    {
        var (_, authenticator, _) = await ParentWithPasskeyAsync();
        var other = await _factory.RegisterParentAsync();
        var started = await StartRegistrationAsync(other.Client);

        var response = await FinishRegistrationAsync(other.Client, started, authenticator.Register(started.OptionsJson));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That(await ErrorOf(response), Is.EqualTo(PasskeyService.AlreadyAddedText));
        Assert.That(await PasskeyCountAsync(other.UserId), Is.Zero);
    }

    // A registration is of the account as it was when it started: a change of the password (a new session of the owner) or a reset ends it, so a stolen
    // session cannot finish what it started once the owner took the account back.
    [Test]
    public async Task Register_StartedBeforeAChangeOfThePassword_Is400()
    {
        var parent = await _factory.RegisterParentAsync();
        using var authenticator = new SoftwareAuthenticator();
        var started = await StartRegistrationAsync(parent.Client);
        var change = await parent.Client.PostAsJsonAsync("/api/auth/change-password",
            new ChangePasswordRequest { CurrentPassword = Sessions.Password, NewPassword = "Zmenene-Heslo-123!" });
        Assert.That(change.StatusCode, Is.EqualTo(HttpStatusCode.OK), await change.Content.ReadAsStringAsync());
        var owner = Bearer(_factory, (await change.Content.ReadFromJsonAsync<LoginResponse>())!.Token);

        var response = await FinishRegistrationAsync(owner, started, authenticator.Register(started.OptionsJson));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await ErrorOf(response), Is.EqualTo(PasskeyService.RegistrationGoneText));
        Assert.That(await PasskeyCountAsync(parent.UserId), Is.Zero);
    }

    [Test]
    public async Task Register_StartedBeforeAReset_Is400()
    {
        var parent = await _factory.RegisterParentAsync();
        using var authenticator = new SoftwareAuthenticator();
        var started = await StartRegistrationAsync(parent.Client);
        var client = _factory.CreateClient();
        var token = await PasswordResetTests.RequestResetTokenAsync(_factory, client, parent.Email, expectedEmailCount: 1);
        var reset = await client.PostAsJsonAsync("/api/auth/reset-password", new ResetPasswordRequest { Token = token, NewPassword = "Nove-Heslo-Po-Resetu-1!" });
        Assert.That(reset.StatusCode, Is.EqualTo(HttpStatusCode.OK), await reset.Content.ReadAsStringAsync());
        var owner = await _factory.LoginAsync(parent.Email, "Nove-Heslo-Po-Resetu-1!");

        var byTheOldSession = await FinishRegistrationAsync(parent.Client, started, authenticator.Register(started.OptionsJson));
        var byTheNewSession = await FinishRegistrationAsync(owner.Client, started, authenticator.Register(started.OptionsJson));

        Assert.That(byTheOldSession.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized), "the reset ended the session");
        Assert.That(byTheNewSession.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await PasskeyCountAsync(parent.UserId), Is.Zero);
    }

    // --- sign-in -----------------------------------------------------------------------------------------------------------------

    [Test]
    public async Task SignIn_TheSameAnswerTwice_OpensOneSession()
    {
        var (_, authenticator, _) = await ParentWithPasskeyAsync();
        var started = await StartSignInAsync();
        var answer = authenticator.Assert(started.OptionsJson);

        var first = await CompleteSignInAsync(started, answer);
        var replay = await CompleteSignInAsync(started, answer);

        Assert.That(first.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        await AssertSignInRefused(replay);
    }

    [Test]
    public async Task SignIn_AfterTheCeremonyExpired_Is400()
    {
        var (_, authenticator, _) = await ParentWithPasskeyAsync();
        var started = await StartSignInAsync();
        _time.Advance(PasskeyChallenge.Lifetime + TimeSpan.FromSeconds(1));

        await AssertSignInRefused(await CompleteSignInAsync(started, authenticator.Assert(started.OptionsJson)));
    }

    [Test]
    public async Task SignIn_WithTheCeremonyOfARegistration_Is400()
    {
        var (parent, authenticator, _) = await ParentWithPasskeyAsync();
        var registration = await StartRegistrationAsync(parent.Client);

        await AssertSignInRefused(await CompleteSignInAsync(registration, authenticator.Assert(registration.OptionsJson)));
    }

    [TestCase("http://evil.test", SoftwareAuthenticator.RpId)]
    [TestCase(SoftwareAuthenticator.Origin, "evil.test")]
    public async Task SignIn_AnAnswerForAnotherOriginOrRpId_Is400(string origin, string rpId)
    {
        var (_, authenticator, _) = await ParentWithPasskeyAsync();
        var started = await StartSignInAsync();

        await AssertSignInRefused(await CompleteSignInAsync(started, authenticator.Assert(started.OptionsJson, origin, rpId)));
    }

    [Test]
    public async Task SignIn_SignedWithAnotherKey_Is400()
    {
        var (_, authenticator, _) = await ParentWithPasskeyAsync();
        using var thief = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var started = await StartSignInAsync();

        await AssertSignInRefused(await CompleteSignInAsync(started, authenticator.Assert(started.OptionsJson, signer: thief)));
    }

    [Test]
    public async Task SignIn_WithTheHandleOfAnotherAccount_OrWithoutOne_Is400()
    {
        var (_, authenticator, _) = await ParentWithPasskeyAsync();
        var other = await _factory.RegisterParentAsync();
        var started = await StartSignInAsync();
        var withoutHandle = await StartSignInAsync();

        await AssertSignInRefused(await CompleteSignInAsync(started, authenticator.Assert(started.OptionsJson, userHandle: other.UserId.ToByteArray())));
        await AssertSignInRefused(await CompleteSignInAsync(withoutHandle, authenticator.Assert(withoutHandle.OptionsJson, withoutUserHandle: true)));
    }

    [Test]
    public async Task SignIn_WithAnUnknownCredential_Is400()
    {
        var parent = await _factory.RegisterParentAsync();
        using var unknown = new SoftwareAuthenticator();
        var started = await StartSignInAsync();

        await AssertSignInRefused(await CompleteSignInAsync(started, unknown.Assert(started.OptionsJson, userHandle: parent.UserId.ToByteArray())));
    }

    // A counting authenticator: the counter only goes up. An answer with the counter of the last sign-in (a clone, or a replayed signature) is refused, and so
    // is 0 once the passkey counted.
    [Test]
    public async Task SignIn_WithACounterThatDidNotGoUp_Is400()
    {
        var (_, authenticator, passkey) = await ParentWithPasskeyAsync(counts: true);
        Assert.That((await SignInAsync(authenticator)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await SignInAsync(authenticator)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var counted = authenticator.Counter;

        var same = await StartSignInAsync();
        await AssertSignInRefused(await CompleteSignInAsync(same, authenticator.Assert(same.OptionsJson, counter: counted)));
        var zero = await StartSignInAsync();
        await AssertSignInRefused(await CompleteSignInAsync(zero, authenticator.Assert(zero.OptionsJson, counter: 0)));

        Assert.That(await _factory.WithDbAsync(db => db.PasskeyCredentials.Where(c => c.Id == passkey.Id).Select(c => c.SignCount).SingleAsync()),
            Is.EqualTo(counted));
    }

    [Test]
    public async Task SignIn_WithAnAuthenticatorThatDoesNotCount_SignsInEveryTime()
    {
        var (_, authenticator, _) = await ParentWithPasskeyAsync();

        Assert.That((await SignInAsync(authenticator)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await SignInAsync(authenticator)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    // An assertion carries no key; one that says it does (the AT flag) would make the library read a key from it, so it is refused before.
    [Test]
    public async Task SignIn_WithAttestedCredentialData_IsRefusedBeforeTheLibrary()
    {
        var (_, authenticator, _) = await ParentWithPasskeyAsync();
        var started = await StartSignInAsync();

        await AssertSignInRefused(await CompleteSignInAsync(started, authenticator.Assert(started.OptionsJson, withAttestedData: true)));
        Assert.That(_logs.Logs.Select(l => l.Message), Has.Some.Contains("sign-in with a passkey was refused before its verification: attested credential data in an assertion"));
        Assert.That(NativeModules(), Has.None.Contains("sodium"));
    }

    [TestCase("{")]
    [TestCase("{}")]
    [TestCase("""{"id":"AA","rawId":"AA","type":"public-key","response":{"clientDataJSON":"e30","authenticatorData":"AA","signature":"AA"}}""")]
    public async Task SignIn_AMalformedAnswer_Is400_Not500(string assertionJson)
    {
        var started = await StartSignInAsync();

        await AssertSignInRefused(await CompleteSignInAsync(started, assertionJson));
    }

    // --- where passkeys end ------------------------------------------------------------------------------------------------------

    [Test]
    public async Task Delete_OwnPasskey_EndsItsSignIns_AnotherParentsPasskey_Is404()
    {
        var (parent, authenticator, passkey) = await ParentWithPasskeyAsync();
        var other = await _factory.RegisterParentAsync();

        var byOther = await other.Client.DeleteAsync($"/api/account/passkeys/{passkey.Id}");
        Assert.That(byOther.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That(await PasskeyCountAsync(parent.UserId), Is.EqualTo(1));

        var byOwner = await parent.Client.DeleteAsync($"/api/account/passkeys/{passkey.Id}");
        Assert.That(byOwner.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        Assert.That((await MethodsAsync(parent.Client)).Passkeys, Is.Empty);
        await AssertSignInRefused(await SignInAsync(authenticator));
        Assert.That((await parent.Client.DeleteAsync($"/api/account/passkeys/{passkey.Id}")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task ChangeOfThePassword_KeepsThePasskeys()
    {
        var (parent, authenticator, _) = await ParentWithPasskeyAsync();

        var change = await parent.Client.PostAsJsonAsync("/api/auth/change-password",
            new ChangePasswordRequest { CurrentPassword = Sessions.Password, NewPassword = "Zmenene-Heslo-123!" });

        Assert.That(change.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await SignInAsync(authenticator)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task ResetOfThePassword_DeletesThePasskeys()
    {
        var (parent, authenticator, _) = await ParentWithPasskeyAsync();
        var client = _factory.CreateClient();
        var token = await PasswordResetTests.RequestResetTokenAsync(_factory, client, parent.Email, expectedEmailCount: 1);

        var reset = await client.PostAsJsonAsync("/api/auth/reset-password", new ResetPasswordRequest { Token = token, NewPassword = "Nove-Heslo-Po-Resetu-1!" });

        Assert.That(reset.StatusCode, Is.EqualTo(HttpStatusCode.OK), await reset.Content.ReadAsStringAsync());
        Assert.That(await PasskeyCountAsync(parent.UserId), Is.Zero);
        await AssertSignInRefused(await SignInAsync(authenticator));
    }

    [Test]
    public async Task ErasureOfTheAccount_DeletesItsPasskeysAndCeremonies()
    {
        var (parent, authenticator, _) = await ParentWithPasskeyAsync();
        await StartRegistrationAsync(parent.Client);

        var deletion = await parent.Client.SendAsync(new HttpRequestMessage(HttpMethod.Delete, "/api/account")
        {
            Content = JsonContent.Create(new DeleteAccountRequest { Password = Sessions.Password }),
        });

        Assert.That(deletion.StatusCode, Is.EqualTo(HttpStatusCode.NoContent), await deletion.Content.ReadAsStringAsync());
        Assert.That(await PasskeyCountAsync(parent.UserId), Is.Zero);
        Assert.That(await _factory.WithDbAsync(db => db.PasskeyChallenges.CountAsync(c => c.UserId == parent.UserId)), Is.Zero);
        await AssertSignInRefused(await SignInAsync(authenticator));
    }

    [Test]
    public async Task Retention_PurgesExpiredCeremonies_AndKeepsTheLiveOnes()
    {
        var expired = await StartSignInAsync();
        _time.Advance(PasskeyChallenge.Lifetime + TimeSpan.FromSeconds(1));
        var live = await StartSignInAsync();

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IDataRetentionService>().PurgeExpiredAsync();
        }

        var hashes = await _factory.WithDbAsync(db => db.PasskeyChallenges.Select(c => c.IdHash).ToListAsync());
        Assert.That(hashes, Does.Not.Contain(OAuthTokens.Hash(expired.RequestId)));
        Assert.That(hashes, Does.Contain(OAuthTokens.Hash(live.RequestId)));
    }

    private static List<string> NativeModules() =>
        [.. Process.GetCurrentProcess().Modules.Cast<ProcessModule>().Select(m => m.ModuleName.ToLowerInvariant())];
}
