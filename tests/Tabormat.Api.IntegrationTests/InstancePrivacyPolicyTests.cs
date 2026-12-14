using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.IntegrationTests;

// GET api/legal/privacy-policy, the public privacy policy of the instance (/zasady-ochrany-osobnich-udaju): the policy of the organization that runs
// the instance, the controller of the personal data. Every test has a database of its own, so "no organization yet" and "the oldest organization"
// are real states there and not what the shared database happens to hold.
public class InstancePrivacyPolicyTests
{
    private const string Url = "/api/legal/privacy-policy";

    private static async Task<T> WithOwnInstanceAsync<T>(Func<TabormatApiFactory, Task<T>> test)
    {
        var database = $"instance_policy_{Guid.NewGuid():N}";
        var factory = new TabormatApiFactory(new Dictionary<string, string?>
        {
            ["ConnectionStrings:tabormatdb"] = new NpgsqlConnectionStringBuilder(PostgresContainer.ConnectionString) { Database = database }.ConnectionString,
        });
        try
        {
            return await test(factory);
        }
        finally
        {
            factory.Dispose();
            NpgsqlConnection.ClearAllPools();
            await using var admin = new NpgsqlConnection(PostgresContainer.ConnectionString);
            await admin.OpenAsync();
            await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{database}\" WITH (FORCE)", admin);
            await drop.ExecuteNonQueryAsync();
        }
    }

    private static Task RenameAsync(TabormatApiFactory factory, Guid organizerId, string name) =>
        factory.WithDbAsync(db => db.Organizers.Where(o => o.Id == organizerId).ExecuteUpdateAsync(s => s.SetProperty(o => o.OrganizationName, name)));

    private static async Task<InstancePrivacyPolicyResponse> PolicyAsync(TabormatApiFactory factory)
    {
        var response = await factory.CreateClient().GetAsync(Url);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<InstancePrivacyPolicyResponse>())!;
    }

    private static async Task<string> NotFoundErrorAsync(TabormatApiFactory factory)
    {
        var response = await factory.CreateClient().GetAsync(Url);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), await response.Content.ReadAsStringAsync());
        return (await response.ErrorAsync())!;
    }

    // Before the first-run setup there is no organization, so nobody is the controller yet: the page says that the instance is not set up.
    [Test]
    public Task AnInstanceWithoutAnOrganization_AnswersThatItIsNotSetUp() => WithOwnInstanceAsync(async factory =>
    {
        Assert.That(await NotFoundErrorAsync(factory), Is.EqualTo(InstancePrivacyPolicy.NotSetUpError));
        return true;
    });

    // An organization that has not saved a policy has published none: the answer is 404, never its default template, which is filled with the
    // address, IČO and e-mail of the organization (a draft for the organizer, like the policy of a camp, GET api/camps/{id}/privacy-policy).
    [Test]
    public Task AnOrganizationWithoutASavedPolicy_HasPublishedNone_AndItsDetailsStayPrivate() => WithOwnInstanceAsync(async factory =>
    {
        var organizer = await factory.RegisterOrganizerAsync();
        await RenameAsync(factory, organizer.OrganizerId!.Value, "Tábory Orlice z.s.");
        await factory.WithDbAsync(db => db.OrganizerBillingInfos.Where(b => b.OrganizerId == organizer.OrganizerId)
            .ExecuteUpdateAsync(s => s.SetProperty(b => b.ICO, "87654321")));
        var contactEmail = await factory.WithDbAsync(db => db.Organizers.Where(o => o.Id == organizer.OrganizerId).Select(o => o.ContactEmail).SingleAsync());

        var response = await factory.CreateClient().GetAsync(Url);
        var body = await response.Content.ReadAsStringAsync();
        var error = await response.ErrorAsync();

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), body);
            Assert.That(error, Is.EqualTo(InstancePrivacyPolicy.NotPublishedError));
            Assert.That(body, Does.Not.Contain("Testovací").And.Not.Contain("110 00"), "the address from the billing details");
            Assert.That(body, Does.Not.Contain("87654321"), "the IČO");
            Assert.That(body, Does.Not.Contain(contactEmail), "the contact e-mail");
            Assert.That(body, Does.Not.Contain("Tábory Orlice"), "nothing of the organization at all");
        });
        return true;
    });

    // Once the organization saves its policy, the page shows that text, its version and when it changed; the text names no author of the software.
    [Test]
    public Task TheSavedPolicy_IsShownWithItsVersion() => WithOwnInstanceAsync(async factory =>
    {
        var organizer = await factory.RegisterOrganizerAsync();
        await RenameAsync(factory, organizer.OrganizerId!.Value, "Tábory Orlice z.s.");
        await organizer.SetPrivacyPolicyAsync();

        var policy = await PolicyAsync(factory);

        Assert.Multiple(() =>
        {
            Assert.That(policy.OrganizationName, Is.EqualTo("Tábory Orlice z.s."));
            Assert.That(policy.Content, Is.EqualTo(new string('Z', 150)));
            Assert.That(policy.Version, Is.EqualTo(1));
            Assert.That(policy.UpdatedAt, Is.Not.EqualTo(default(DateTime)));
        });
        return true;
    });

    // Where several organizers are allowed (development, tests) the organization of the instance is the first one created. The policy of another
    // organizer is never shown in its place, not even while the first has saved none.
    [Test]
    public Task TheOrganizationOfTheInstance_IsTheOldestOne_AndThePolicyOfAnotherOrganizerIsNeverShown() => WithOwnInstanceAsync(async factory =>
    {
        var first = await factory.RegisterOrganizerAsync();
        await RenameAsync(factory, first.OrganizerId!.Value, "První z.s.");
        var second = await factory.RegisterOrganizerAsync();
        await RenameAsync(factory, second.OrganizerId!.Value, "Druhý z.s.");
        await second.SetPrivacyPolicyAsync();

        Assert.That(await NotFoundErrorAsync(factory), Is.EqualTo(InstancePrivacyPolicy.NotPublishedError), "the policy of another organizer is never shown");

        await first.SetPrivacyPolicyAsync();

        var policy = await PolicyAsync(factory);
        Assert.That(policy.OrganizationName, Is.EqualTo("První z.s."));
        Assert.That(policy.Version, Is.EqualTo(1));
        return true;
    });
}
