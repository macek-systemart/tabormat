using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Time.Testing;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Security;
using Tabormat.Application.Services;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

public class ParentProfileTests
{
    private const string Profile = "/api/account/profile";
    private const string Contact = "/api/account/contact-email";
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory();

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private static async Task<ParentProfileResponse> GetAsync(ApiSession parent) =>
        (await parent.Client.GetFromJsonAsync<ParentProfileResponse>(Profile))!;

    private static async Task<string> IssueAsync(TabormatApiFactory factory, ApiSession parent, string address)
    {
        var response = await parent.Client.PostAsJsonAsync(Contact + "/code", new { email = address });
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NoContent), await response.Content.ReadAsStringAsync());
        var mail = factory.EmailQueue.EmailsTo(address).Last(e => e.TemplateCode == EmailVerificationService.ContactCodeTemplate);
        var code = Regex.Match(mail.Body, "[0-9]{6}").Value;
        Assert.That(code, Has.Length.EqualTo(6));
        return code;
    }

    [Test]
    public async Task Profile_IsOptionalAndPrivate_AndNeverSetsTheContactOrChangesTheAccount()
    {
        var parent = await _factory.RegisterParentAsync();
        var other = await _factory.RegisterParentAsync();
        var first = await GetAsync(parent);
        Assert.That(first.Profile.PrefillGuardian, Is.False);
        Assert.That(first.ContactEmail, Is.Null);
        var response = await parent.Client.PutAsJsonAsync(Profile, new
        {
            userId = other.UserId, firstName = "  Jana ", relationship = Relationship.Guardian, prefillGuardian = true,
            contactEmail = other.Email, copyToAccount = true,
        });
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        var own = await GetAsync(parent);
        Assert.That(own.Profile.FirstName, Is.EqualTo("Jana"));
        Assert.That(own.Profile.Relationship, Is.EqualTo(Relationship.Guardian));
        Assert.That(own.Profile.PrefillGuardian, Is.True);
        Assert.That(own.AccountEmail, Is.EqualTo(parent.Email));
        Assert.That(own.ContactEmail, Is.Null);
        Assert.That(own.CopyToAccount, Is.False);
        Assert.That((await GetAsync(other)).Profile.FirstName, Is.Null);
        Assert.That((await parent.Client.PutAsJsonAsync(Profile, new { phone = "123" })).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That((await GetAsync(parent)).Profile.FirstName, Is.EqualTo("Jana"));
    }

    [Test]
    public async Task OnlyTheOwnerCanVerifyTheExactAddress_ThenOptIntoCopies_AndResetRevokesPendingCodes()
    {
        var parent = await _factory.RegisterParentAsync();
        var other = await _factory.RegisterParentAsync();
        var email = Sessions.UniqueEmail("contact");
        Assert.That((await parent.Client.PostAsJsonAsync(Contact + "/code", new { email = parent.Email.ToUpperInvariant() })).StatusCode,
            Is.EqualTo(HttpStatusCode.BadRequest));
        var code = await IssueAsync(_factory, parent, email);
        Assert.That((await GetAsync(parent)).ContactEmail, Is.Null);
        Assert.That((await other.Client.PutAsJsonAsync(Contact, new { email, code })).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That((await parent.Client.PutAsJsonAsync(Contact, new { email = other.Email, code })).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That((await parent.Client.PutAsJsonAsync(Contact, new { email, code, copyToAccount = true })).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That((await parent.Client.PutAsJsonAsync(Contact, new { email = email.ToUpperInvariant(), code })).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        var verified = await GetAsync(parent);
        Assert.That(verified.ContactEmail, Is.EqualTo(email));
        Assert.That(verified.CopyToAccount, Is.False);
        Assert.That((await parent.Client.PutAsJsonAsync(Contact, new { email, copyToAccount = true })).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        Assert.That((await GetAsync(parent)).CopyToAccount, Is.True);
        var pending = Sessions.UniqueEmail("pending");
        var pendingCode = await IssueAsync(_factory, parent, pending);
        Assert.That((await GetAsync(parent)).ContactEmail, Is.EqualTo(email));
        Assert.That((await parent.Client.DeleteAsync(Contact)).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        Assert.That((await parent.Client.PutAsJsonAsync(Contact, new { email = pending, code = pendingCode })).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        var reset = await GetAsync(parent);
        Assert.That(reset.ContactEmail, Is.Null);
        Assert.That(reset.CopyToAccount, Is.False);
        Assert.That(reset.AccountEmail, Is.EqualTo(parent.Email));
    }

    [Test]
    public async Task ConcurrentVerification_ConsumesTheCodeExactlyOnce()
    {
        var parent = await _factory.RegisterParentAsync();
        var email = Sessions.UniqueEmail("contact");
        var code = await IssueAsync(_factory, parent, email);
        var responses = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => parent.Client.PutAsJsonAsync(Contact, new { email, code })));
        Assert.That(responses.Select(r => r.StatusCode), Is.EquivalentTo(new[] { HttpStatusCode.NoContent, HttpStatusCode.BadRequest }));
        Assert.That((await GetAsync(parent)).ContactEmail, Is.EqualTo(email));
    }

    [Test]
    public async Task StaleSession_CannotRequestOrConsumeACodeOrChangeDelivery()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var factory = new TabormatApiFactory(timeProvider: clock);
        var parent = await factory.RegisterParentAsync();
        var email = Sessions.UniqueEmail("contact");
        var code = await IssueAsync(factory, parent, email);
        clock.Advance(RecentSignIn.Window + TimeSpan.FromSeconds(1));
        Assert.That((await parent.Client.PutAsJsonAsync(Contact, new { email, code })).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That((await parent.Client.PostAsJsonAsync(Contact + "/code", new { email })).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That((await parent.Client.DeleteAsync(Contact)).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That(factory.EmailQueue.EmailsTo(email).Count(), Is.EqualTo(1));
        Assert.That((await GetAsync(parent)).ContactEmail, Is.Null);
    }
}
