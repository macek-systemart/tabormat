using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

// B-027: opening a registration that the server refused showed one message; the organizer learned the next missing
// condition only after fixing the first. The readiness endpoints list every condition of RegistrationOpeningGuard with its
// state and only read. Who may read: Authz/AuthzMatrix.
public class RegistrationReadinessTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory();

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private static async Task<RegistrationReadinessResponse> ReadinessAsync(ApiSession organizer, string url)
    {
        var response = await organizer.Client.GetAsync(url);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<RegistrationReadinessResponse>())!;
    }

    private static Dictionary<RegistrationCondition, bool> States(RegistrationReadinessResponse readiness) =>
        readiness.Conditions.ToDictionary(c => c.Condition, c => c.IsMet);

    [Test]
    public async Task NewOrganizer_WithoutPolicyAndConsentTexts_ListsBoth_TheOpeningRefuses()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var campId = await organizer.CreateCampAsync();

        var camp = await ReadinessAsync(organizer, $"/api/camps/{campId}/registration-readiness");
        var newCamp = await ReadinessAsync(organizer, $"/api/organizers/{organizer.OrganizerId}/registration-readiness");

        Assert.Multiple(() =>
        {
            foreach (var readiness in new[] { camp, newCamp })
            {
                Assert.That(readiness.CanOpen, Is.False);
                Assert.That(readiness.IsRegistrationOpen, Is.False);
                Assert.That(readiness.Conditions.Select(c => c.Condition), Is.EqualTo(new[] { RegistrationCondition.PrivacyPolicy, RegistrationCondition.ConsentTexts }));
                Assert.That(States(readiness), Is.EqualTo(new Dictionary<RegistrationCondition, bool>
                {
                    [RegistrationCondition.PrivacyPolicy] = false,
                    [RegistrationCondition.ConsentTexts] = false,
                }));
            }
        });
        Assert.That((await organizer.SetRegistrationAsync(campId, true)).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    // Tabormat ships no wording a parent confirms: a policy alone does not open the registration until the organizer writes the consent texts.
    [Test]
    public async Task OrganizerWithAPolicyButNoConsentTexts_CannotOpen_AndTheRefusalSaysWhatIsMissing()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        await organizer.SetPrivacyPolicyAsync();
        var campId = await organizer.CreateCampAsync();

        var readiness = await ReadinessAsync(organizer, $"/api/camps/{campId}/registration-readiness");
        var opening = await organizer.SetRegistrationAsync(campId, true);

        Assert.That(readiness.CanOpen, Is.False);
        Assert.That(States(readiness), Is.EqualTo(new Dictionary<RegistrationCondition, bool>
        {
            [RegistrationCondition.PrivacyPolicy] = true,
            [RegistrationCondition.ConsentTexts] = false,
        }));
        Assert.That(opening.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await opening.ErrorAsync(), Is.EqualTo("Před otevřením registrace musíte vyplnit texty souhlasů. Přejděte do sekce Ochrana osobních údajů."));
    }

    [Test]
    public async Task ReadyOrganizer_CanOpen_AndTheOpeningPasses()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateCampAsync();

        var readiness = await ReadinessAsync(organizer, $"/api/camps/{campId}/registration-readiness");

        Assert.That(readiness.CanOpen, Is.True);
        Assert.That(readiness.Conditions.All(c => c.IsMet), Is.True);
        Assert.That(readiness.Conditions.Select(c => c.Condition), Is.EqualTo(new[] { RegistrationCondition.PrivacyPolicy, RegistrationCondition.ConsentTexts }));
        Assert.That((await organizer.SetRegistrationAsync(campId, true)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await ReadinessAsync(organizer, $"/api/camps/{campId}/registration-readiness")).IsRegistrationOpen, Is.True);
    }

    [Test]
    public async Task UnknownCampOrOrganizer_Is404()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();

        var camp = await organizer.Client.GetAsync($"/api/camps/{Guid.NewGuid()}/registration-readiness");
        var newCamp = await organizer.Client.GetAsync($"/api/organizers/{Guid.NewGuid()}/registration-readiness");

        Assert.That(camp.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That(newCamp.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }
}
