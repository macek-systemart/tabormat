using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Security;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.GoogleSignIn;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.IntegrationTests;

// The settings of the sign-in of parents with Google (GET, PUT and DELETE api/instance/sign-in) on a database of their own, since they are the instance's single
// row: what is stored (the secret encrypted with the key of the instance) and what is never returned, the checks of the values, the audit, and the switch of
// the instance features the login page reads. Who may call it is in the authorization matrix, the demo refusal in DemoGuardTests.
[NonParallelizable]
public class SignInSettingsTests
{
    private const string ClientId = "123456789012-abcdefghijklmnop.apps.googleusercontent.com";
    private const string Secret = "it-only-fake-client-secret-1";

    private IsolatedDatabase _database = null!;
    private TabormatApiFactory _factory = null!;
    private TabormatApiFactory _noKey = null!;
    private CapturingLogger<SignInSettingsService> _logs = null!;
    private SecretProtector _secrets = null!;
    private ApiSession _organizer = null!;

    [OneTimeSetUp]
    public async Task SetUp()
    {
        _database = new IsolatedDatabase("sign_in_settings");
        _logs = new CapturingLogger<SignInSettingsService>();
        _secrets = new SecretProtector(Options.Create(new MailSecretsSettings { Key = TabormatApiFactory.MailSecretsKey }));
        _factory = new TabormatApiFactory(new Dictionary<string, string?> { [_database.Setting.Key] = _database.Setting.Value },
            services => services.Replace(ServiceDescriptor.Singleton<ILogger<SignInSettingsService>>(_logs)));
        _noKey = new TabormatApiFactory(new Dictionary<string, string?> { [_database.Setting.Key] = _database.Setting.Value, ["MailSecrets:Key"] = "" });
        _organizer = await _factory.RegisterOrganizerAsync();
    }

    [OneTimeTearDown]
    public async Task TearDown()
    {
        _factory.Dispose();
        _noKey.Dispose();
        await _database.DisposeAsync();
    }

    [SetUp]
    public Task Clear() =>
        _factory.WithDbAsync(db => db.InstanceSignInSettings.ExecuteUpdateAsync(set => set
            .SetProperty(s => s.GoogleClientId, (string?)null)
            .SetProperty(s => s.GoogleClientSecretCipher, (string?)null)));

    private const string Url = "/api/instance/sign-in";

    private Task<HttpResponseMessage> PutAsync(string? clientId, string? secret) =>
        _organizer.Client.PutAsJsonAsync(Url, new UpdateSignInSettingsRequest { GoogleClientId = clientId, GoogleClientSecret = secret });

    private static async Task<SignInSettingsResponse> BodyAsync(HttpResponseMessage response)
    {
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<SignInSettingsResponse>())!;
    }

    private async Task<bool> FeatureAsync() =>
        (await _factory.CreateClient().GetFromJsonAsync<InstanceFeaturesResponse>("/api/system/features"))!.GoogleSignIn;

    private Task<InstanceSignInSettings> StoredAsync() =>
        _factory.WithDbAsync(db => db.InstanceSignInSettings.AsNoTracking().SingleAsync());

    // The entries of the organizer about the sign-in, oldest first; a test takes the ones that came after a mark (the ids it saw before).
    private Task<List<(Guid Id, string Action, string? Detail)>> AuditAsync() =>
        _factory.WithDbAsync(async db => (await db.InstanceAuditEntries.AsNoTracking()
                .Where(e => e.UserId == _organizer.UserId && e.Action.StartsWith("sign-in."))
                .OrderBy(e => e.CreatedAt).Select(e => new { e.Id, e.Action, e.Detail }).ToListAsync())
            .Select(e => (e.Id, e.Action, e.Detail)).ToList());

    private async Task<HashSet<Guid>> AuditMarkAsync() => (await AuditAsync()).Select(e => e.Id).ToHashSet();

    private async Task<List<(string Action, string? Detail)>> AuditAfterAsync(HashSet<Guid> mark) =>
        (await AuditAsync()).Where(e => !mark.Contains(e.Id)).Select(e => (e.Action, e.Detail)).ToList();

    [Test]
    public async Task ANewInstance_HasTheSignInOff_AndShowsTheAddressForGoogle()
    {
        var settings = await BodyAsync(await _organizer.Client.GetAsync(Url));

        Assert.Multiple(async () =>
        {
            Assert.That(settings.GoogleClientId, Is.Null);
            Assert.That(settings.HasGoogleClientSecret, Is.False);
            Assert.That(settings.GoogleEnabled, Is.False);
            Assert.That(settings.SecretsConfigured, Is.True);
            Assert.That(settings.GoogleRedirectUri, Is.EqualTo("http://localhost:15269/api/auth/google/callback"));
            Assert.That(await FeatureAsync(), Is.False);
        });
    }

    [Test]
    public async Task TheClient_IsSaved_TheSecretEncrypted_AndNeverReturned()
    {
        var mark = await AuditMarkAsync();

        var response = await PutAsync($"  {ClientId} ", $" {Secret} ");
        var text = await response.Content.ReadAsStringAsync();
        var saved = await BodyAsync(response);
        var read = await _organizer.Client.GetStringAsync(Url);
        var stored = await StoredAsync();

        Assert.Multiple(async () =>
        {
            Assert.That((saved.GoogleClientId, saved.HasGoogleClientSecret, saved.GoogleEnabled), Is.EqualTo(((string?)ClientId, true, true)));
            Assert.That(text, Does.Not.Contain(Secret));
            Assert.That(read, Does.Not.Contain(Secret));
            Assert.That(stored.GoogleClientSecretCipher, Does.Not.Contain(Secret));
            Assert.That(_secrets.Decrypt(stored.GoogleClientSecretCipher!), Is.EqualTo(Secret), "trimmed and readable with the key of the instance");
            Assert.That(await FeatureAsync(), Is.True, "the login page offers the button");
            Assert.That(await AuditAfterAsync(mark), Is.EqualTo(new[] { (InstanceAuditActions.GoogleSignInSaved, (string?)"zapnuto, nový Client secret") }));
            Assert.That(_logs.Logs.Select(l => l.Message), Has.None.Contains(Secret).And.None.Contains(ClientId));
        });
    }

    [Test]
    public async Task ASaveWithoutASecret_KeepsTheStoredOne_AndANewOneReplacesIt()
    {
        await BodyAsync(await PutAsync(ClientId, Secret));
        var first = (await StoredAsync()).GoogleClientSecretCipher;
        var mark = await AuditMarkAsync();

        var kept = await BodyAsync(await PutAsync("987654321098-zyxwvutsrqponmlk.apps.googleusercontent.com", null));
        var afterKept = (await StoredAsync()).GoogleClientSecretCipher;
        await BodyAsync(await PutAsync(ClientId, "it-only-fake-client-secret-2"));
        var replaced = (await StoredAsync()).GoogleClientSecretCipher;

        Assert.Multiple(async () =>
        {
            Assert.That((kept.HasGoogleClientSecret, kept.GoogleEnabled), Is.EqualTo((true, true)));
            Assert.That(afterKept, Is.EqualTo(first));
            Assert.That(_secrets.Decrypt(replaced!), Is.EqualTo("it-only-fake-client-secret-2"));
            Assert.That((await AuditAfterAsync(mark)).Select(e => e.Detail), Is.EqualTo(new[] { "nové Client ID", "nové Client ID, nový Client secret" }));
        });
    }

    [TestCase(null, Secret, SignInSettingsService.ClientIdRequiredText)]
    [TestCase("   ", Secret, SignInSettingsService.ClientIdRequiredText)]
    [TestCase("the-secret-in-the-wrong-field", Secret, SignInSettingsService.ClientIdShapeText)]
    [TestCase(".apps.googleusercontent.com", Secret, SignInSettingsService.ClientIdShapeText)]
    [TestCase("123 456.apps.googleusercontent.com", Secret, SignInSettingsService.ClientIdShapeText)]
    [TestCase(ClientId, null, SignInSettingsService.ClientSecretRequiredText)]
    [TestCase(ClientId, "  ", SignInSettingsService.ClientSecretRequiredText)]
    public async Task AValueThatIsNotAGoogleClient_IsRefused_AndNothingIsStored(string? clientId, string? secret, string message)
    {
        var response = await PutAsync(clientId, secret);
        var stored = await StoredAsync();

        Assert.Multiple(async () =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await response.ErrorAsync(), Is.EqualTo(message));
            Assert.That((stored.GoogleClientId, stored.GoogleClientSecretCipher), Is.EqualTo(((string?)null, (string?)null)));
        });
    }

    [Test]
    public async Task ALongClientIdOrSecret_IsRefused()
    {
        var longId = await PutAsync(new string('1', 180) + ".apps.googleusercontent.com", Secret);
        var longSecret = await PutAsync(ClientId, new string('s', SignInSettingsService.ClientSecretMaxLength + 1));

        Assert.Multiple(async () =>
        {
            Assert.That(await longId.ErrorAsync(), Is.EqualTo(SignInSettingsService.ClientIdShapeText));
            Assert.That(await longSecret.ErrorAsync(), Is.EqualTo(SignInSettingsService.ClientSecretTooLongText));
        });
    }

    [Test]
    public async Task TurningItOff_ClearsBothValues_HidesTheButton_AndIsAudited()
    {
        await BodyAsync(await PutAsync(ClientId, Secret));
        var mark = await AuditMarkAsync();

        var off = await BodyAsync(await _organizer.Client.DeleteAsync(Url));
        var again = await BodyAsync(await _organizer.Client.DeleteAsync(Url));
        var stored = await StoredAsync();

        Assert.Multiple(async () =>
        {
            Assert.That((off.GoogleClientId, off.HasGoogleClientSecret, off.GoogleEnabled), Is.EqualTo(((string?)null, false, false)));
            Assert.That(again.GoogleEnabled, Is.False);
            Assert.That((stored.GoogleClientId, stored.GoogleClientSecretCipher), Is.EqualTo(((string?)null, (string?)null)));
            Assert.That(await FeatureAsync(), Is.False);
            Assert.That(await AuditAfterAsync(mark), Is.EqualTo(new[] { (InstanceAuditActions.GoogleSignInOff, (string?)null) }), "turning off what is off records nothing");
        });
    }

    // A secret the key of the instance cannot read (the key was replaced without listing the old one among the previous keys) cannot sign anybody in, so every
    // place that says whether Google is on says no: the settings, the features of the login page and the methods of a parent. Saving the client again without
    // a new secret would only keep the unreadable one and answer "saved" while the sign-in stays off, so it asks for the secret.
    [Test]
    public async Task ASecretOfAKeyThatIsGone_TurnsTheSignInOffEverywhere_AndOnlyANewSecretTurnsItOn()
    {
        await BodyAsync(await PutAsync(ClientId, Secret));
        var foreign = new SecretProtector(Options.Create(new MailSecretsSettings { Key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)) }));
        var foreignCipher = foreign.Encrypt(Secret);
        await _factory.WithDbAsync(db => db.InstanceSignInSettings.ExecuteUpdateAsync(set => set.SetProperty(s => s.GoogleClientSecretCipher, foreignCipher)));
        var parent = await _factory.RegisterParentAsync();

        var settings = await BodyAsync(await _organizer.Client.GetAsync(Url));
        var methods = await parent.Client.GetFromJsonAsync<SignInMethodsResponse>("/api/account/sign-in-methods");
        var start = await _factory.CreateClient().PostAsJsonAsync("/api/auth/google/start", new GoogleSignInStartRequest());
        var withoutASecret = await PutAsync(ClientId, null);

        Assert.Multiple(async () =>
        {
            Assert.That((settings.GoogleClientId, settings.HasGoogleClientSecret, settings.GoogleEnabled), Is.EqualTo(((string?)ClientId, true, false)), "stored, but not on");
            Assert.That(settings.GoogleSecretUnreadable, Is.True, "the page can ask for the secret again");
            Assert.That(await FeatureAsync(), Is.False, "the login page offers no button");
            Assert.That(methods!.GoogleAvailable, Is.False, "nor does the account of a parent offer the linking");
            Assert.That(start.StatusCode, Is.EqualTo(HttpStatusCode.Conflict), "the start agrees with them");
            Assert.That(withoutASecret.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await withoutASecret.ErrorAsync(), Is.EqualTo(SignInSettingsService.ClientSecretUnreadableText));
            Assert.That((await StoredAsync()).GoogleClientSecretCipher, Is.EqualTo(foreignCipher), "nothing was written");
        });

        var renewed = await BodyAsync(await PutAsync(ClientId, Secret));

        Assert.Multiple(async () =>
        {
            Assert.That((renewed.HasGoogleClientSecret, renewed.GoogleEnabled, renewed.GoogleSecretUnreadable), Is.EqualTo((true, true, false)));
            Assert.That(await FeatureAsync(), Is.True);
            Assert.That((await parent.Client.GetFromJsonAsync<SignInMethodsResponse>("/api/account/sign-in-methods"))!.GoogleAvailable, Is.True);
        });
    }

    // Without the key of the instance a secret could not be stored: the page says so and the save is refused before anything is written.
    [Test]
    public async Task WithoutTheKeyOfTheInstance_NothingIsSaved_AndTheSignInIsOff()
    {
        await BodyAsync(await PutAsync(ClientId, Secret));
        var organizer = await _noKey.LoginAsync(_organizer.Email, Sessions.Password);

        var read = await BodyAsync(await organizer.Client.GetAsync(Url));
        var save = await organizer.Client.PutAsJsonAsync(Url, new UpdateSignInSettingsRequest { GoogleClientId = ClientId, GoogleClientSecret = Secret });
        var feature = (await _noKey.CreateClient().GetFromJsonAsync<InstanceFeaturesResponse>("/api/system/features"))!.GoogleSignIn;

        Assert.Multiple(async () =>
        {
            Assert.That((read.SecretsConfigured, read.GoogleEnabled), Is.EqualTo((false, false)));
            Assert.That(save.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(await save.ErrorAsync(), Is.EqualTo(SignInSettingsService.SecretsMissingText));
            Assert.That(feature, Is.False, "a secret the instance cannot read signs nobody in");
        });
    }
}
