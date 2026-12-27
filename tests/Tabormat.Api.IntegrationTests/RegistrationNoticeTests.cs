using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

[NonParallelizable]
public class RegistrationNoticeTests
{
    private const string Notice = "Ukázkový text potvrzení při registraci, není právní vzor.";
    private const string Password = "Heslo-Rodice-123!";
    private IsolatedDatabase _database = null!;
    private TabormatApiFactory _factory = null!;
    private ApiSession _owner = null!;
    private FakeGoogle _google = null!;
    private HttpClient _client = null!;

    [SetUp]
    public async Task SetUp()
    {
        _database = new IsolatedDatabase("registration_notice");
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        _google = new FakeGoogle(time);
        _factory = new TabormatApiFactory(new Dictionary<string, string?> { [_database.Setting.Key] = _database.Setting.Value },
            services => _google.Register(services), time);
        _owner = await _factory.RegisterOrganizerAsync();
        _client = _factory.CreateClient();
        await _owner.SetPrivacyPolicyAsync();
    }

    [TearDown]
    public async Task TearDown()
    {
        _client?.Dispose();
        _factory.Dispose();
        _google.Dispose();
        await _database.DisposeAsync();
    }

    private Task<HttpResponseMessage> SetNotice(string? text, int expected) =>
        _owner.Client.PutAsJsonAsync($"/api/organizers/{_owner.OrganizerId}/registration-notice", new { text, expectedVersion = expected });

    private Task<HttpResponseMessage> Register(string email, int? version = null, int policy = 1) =>
        _client.PostAsJsonAsync("/api/auth/register", new
        {
            email, password = Password, role = UserRole.Parent,
            confirmation = version.HasValue ? new { noticeVersion = version, policyVersion = policy } : null
        });

    [Test]
    public async Task OnlyTheCurrentNoticeAndPolicyCanBeConfirmed_AndVerifiedAccountsAreNeverOverwritten()
    {
        const string email = "e2e-registration-notice@tabormat.test";
        Assert.That((await SetNotice(Notice, 0)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await SetNotice(Notice, 1)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await SetNotice(null, 0)).StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That((await _client.GetFromJsonAsync<InstanceFeaturesResponse>("/api/system/features"))!.RegistrationNoticeRequired, Is.True);
        var policy = await _client.GetFromJsonAsync<InstancePrivacyPolicyResponse>("/api/legal/privacy-policy");
        Assert.That(policy!.RegistrationNotice, Is.EqualTo(Notice));
        Assert.That(policy.RegistrationNoticeVersion, Is.EqualTo(1));
        Assert.That((await Register(email)).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That((await Register(email, 1, 2)).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await _factory.WithDbAsync(db => db.Users.AnyAsync(u => u.Email == email)), Is.False);
        Assert.That((await Register(email, 1)).StatusCode, Is.EqualTo(HttpStatusCode.Accepted));
        Assert.That((await SetNotice(Notice + " 2", 1)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await Register(email, 1)).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That((await Register(email, 2)).StatusCode, Is.EqualTo(HttpStatusCode.Accepted));
        await _factory.VerifyEmailAsync(email, Password);
        Assert.That((await SetNotice(null, 2)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await Register(email)).StatusCode, Is.EqualTo(HttpStatusCode.Accepted));
        var user = await _factory.WithDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Email == email));
        Assert.That(user.RegistrationNotice, Is.EqualTo(Notice + " 2"));
        Assert.That(user.RegistrationNoticeVersion, Is.EqualTo(2));
        Assert.That(user.RegistrationPolicyVersion, Is.EqualTo(1));
        Assert.That(user.RegistrationConfirmedAt, Is.Not.Null);
    }

    [TestCase(true, false)]
    [TestCase(false, false)]
    [TestCase(true, true)]
    [TestCase(false, true)]
    public async Task Google_RequiresConfirmationBeforeCreatingOrReplacingAnAccount_OnlyOnce(bool replace, bool enableAfterCallback)
    {
        const string email = "it-notice@tabormat.test";
        const string subject = "101456796812313246501";
        await GoogleFlow.SaveClientAsync(_owner);
        if (replace)
            Assert.That((await Register(email)).StatusCode, Is.EqualTo(HttpStatusCode.Accepted));
        if (!enableAfterCallback)
            Assert.That((await SetNotice(Notice, 0)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        _google.Answer(subject, email);
        var started = await GoogleFlow.StartAsync(_client);
        var ticket = GoogleFlow.Fragment(await GoogleFlow.CallbackAsync(_factory, _google, started), "ticket");
        Assert.That(ticket, Is.Not.Null);
        if (enableAfterCallback)
            Assert.That((await SetNotice(Notice, 0)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var response = await GoogleFlow.CompleteAsync(_client, ticket, started.Binding);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        var prior = await _factory.WithDbAsync(db => db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Email == email));
        Assert.That(prior is not null, Is.EqualTo(replace));
        Assert.That(prior?.EmailVerifiedAt, Is.Null);
        Task<HttpResponseMessage> Confirm(int version) => _client.PostAsJsonAsync("/api/auth/google/complete",
            new { ticket, started.Binding, confirmation = new { noticeVersion = version, policyVersion = 1 } });
        Assert.That((await Confirm(2)).StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That((await Confirm(1)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await Confirm(1)).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        var user = await _factory.WithDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Email == email));
        Assert.That(user.RegistrationNotice, Is.EqualTo(Notice));
        Assert.That(user.EmailVerifiedAt, Is.Not.Null);
        _google.Answer(subject, email);
        Assert.That((await GoogleFlow.SignInAsync(_factory, _google)).UserId, Is.EqualTo(user.Id));
    }
}
