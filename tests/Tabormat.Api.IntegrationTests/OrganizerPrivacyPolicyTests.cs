using System.Net;
using System.Net.Http.Json;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.IntegrationTests;

// Regrese: GET api/organizers/{id}/privacy-policy vracel novému pořadateli (bez zásad) 404, takže editor zásad
// při každém otevření hlásil v prohlížeči neúspěšný požadavek. Teď 200 s prázdným stavem; 404 jen pro neexistujícího
// pořadatele.
public class OrganizerPrivacyPolicyTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory();

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    [Test]
    public async Task Get_NewOrganizerWithoutPolicy_ReturnsEmptyState()
    {
        var organizer = await _factory.RegisterOrganizerAsync();

        var response = await organizer.Client.GetAsync($"/api/organizers/{organizer.OrganizerId}/privacy-policy");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var policy = (await response.Content.ReadFromJsonAsync<OrganizerPrivacyPolicyResponse>())!;
        Assert.Multiple(() =>
        {
            Assert.That(policy.Content, Is.EqualTo(string.Empty));
            Assert.That(policy.Version, Is.Zero);
            Assert.That(policy.UpdatedAt, Is.Null);
        });
    }

    // Tabormat ships no wording of the policy (decision of 2026-12-14): there is no default template to fetch, for the organizer nor for the assistant.
    [Test]
    public async Task DefaultTemplate_IsGone()
    {
        var organizer = await _factory.RegisterOrganizerAsync();

        var response = await organizer.Client.GetAsync($"/api/organizers/{organizer.OrganizerId}/privacy-policy/default-template");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task Get_AfterSave_ReturnsSavedPolicy()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        await organizer.SetPrivacyPolicyAsync();

        var policy = await organizer.Client.GetFromJsonAsync<OrganizerPrivacyPolicyResponse>(
            $"/api/organizers/{organizer.OrganizerId}/privacy-policy");

        Assert.That(policy!.Version, Is.EqualTo(1));
        Assert.That(policy.Content, Is.EqualTo(new string('Z', 150)));
        Assert.That(policy.UpdatedAt, Is.Not.Null);
    }

    // O6: saving the same text again used to publish version 2, which made the consents of parents (given to version 1)
    // stale and their drafts impossible to submit.
    [Test]
    public async Task Put_SameTextAgain_KeepsTheVersion_AChangedTextPublishesTheNext()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        await organizer.SetPrivacyPolicyAsync();
        var url = $"/api/organizers/{organizer.OrganizerId}/privacy-policy";

        var same = await organizer.Client.PutAsJsonAsync(url, new UpdateOrganizerPrivacyPolicyRequest { Content = new string('Z', 150) });
        var changed = await organizer.Client.PutAsJsonAsync(url, new UpdateOrganizerPrivacyPolicyRequest { Content = new string('Y', 150) });

        Assert.Multiple(async () =>
        {
            Assert.That(same.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That((await same.Content.ReadFromJsonAsync<OrganizerPrivacyPolicyResponse>())!.Version, Is.EqualTo(1));
            Assert.That((await changed.Content.ReadFromJsonAsync<OrganizerPrivacyPolicyResponse>())!.Version, Is.EqualTo(2));
        });
    }

    [Test]
    public async Task Get_NonExistingOrganizer_Returns404()
    {
        var admin = await _factory.LoginAdminAsync();

        var response = await admin.Client.GetAsync($"/api/organizers/{Guid.NewGuid()}/privacy-policy");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That(await response.ErrorAsync(), Is.EqualTo("Pořadatel nenalezen."));
    }

    [Test]
    public async Task Get_AnotherOrganizersPolicy_Returns403()
    {
        var owner = await _factory.RegisterOrganizerAsync();
        var other = await _factory.RegisterOrganizerAsync();

        var response = await other.Client.GetAsync($"/api/organizers/{owner.OrganizerId}/privacy-policy");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
    }

    [Test]
    public async Task Get_Anonymous_Returns401()
    {
        var owner = await _factory.RegisterOrganizerAsync();

        var response = await _factory.CreateClient().GetAsync($"/api/organizers/{owner.OrganizerId}/privacy-policy");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }
}
