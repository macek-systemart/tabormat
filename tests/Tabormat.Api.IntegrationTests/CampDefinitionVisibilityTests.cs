using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

// A11 (D-120, the round of fixes after the review of M3): the definitions of the custom fields and of the required documents of a camp are no longer public.
// They are read by the organizer of the camp, the admin, anybody while the registration is open (a parent fills them in) and a parent who has an application
// for the camp, a draft included. For anybody else the camp is not there (404), so a camp that is closed or not finished is not even confirmed.
public class CampDefinitionVisibilityTests
{
    private const string FieldsUrl = "/api/camps/{0}/custom-fields";
    private const string FieldUrl = "/api/camps/{0}/custom-fields/{1}";
    private const string DocumentsUrl = "/api/camps/{0}/required-documents";

    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory();

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private sealed record World(ApiSession Owner, Guid CampId, Guid FieldId);

    private async Task<World> ClosedCampWithDefinitionsAsync()
    {
        var owner = await _factory.RegisterReadyOrganizerAsync();
        var campId = await owner.CreateCampAsync();
        var response = await owner.Client.PostAsJsonAsync(string.Format(FieldsUrl, campId), new CreateCustomFieldRequest { FieldType = CustomFieldType.ShortText, Label = "Velikost trička" });
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created), await response.Content.ReadAsStringAsync());
        var fieldId = (await response.Content.ReadFromJsonAsync<CustomFieldResponse>())!.Id;
        await owner.CreateRequiredDocumentAsync(campId, true);
        return new World(owner, campId, fieldId);
    }

    private static async Task<HttpStatusCode[]> StatusesAsync(HttpClient client, World w) =>
    [
        (await client.GetAsync(string.Format(FieldsUrl, w.CampId))).StatusCode,
        (await client.GetAsync(string.Format(FieldUrl, w.CampId, w.FieldId))).StatusCode,
        (await client.GetAsync(string.Format(DocumentsUrl, w.CampId))).StatusCode,
    ];

    [Test]
    public async Task AClosedCamp_IsReadByItsOwnerAndTheAdmin_ButForAnyoneElseItIsNotThere()
    {
        var w = await ClosedCampWithDefinitionsAsync();
        var admin = await _factory.LoginAdminAsync();
        var strangerOrganizer = await _factory.RegisterReadyOrganizerAsync();
        var strangerParent = await _factory.RegisterParentAsync();

        Assert.Multiple(async () =>
        {
            Assert.That(await StatusesAsync(w.Owner.Client, w), Is.All.EqualTo(HttpStatusCode.OK), "the organizer of the camp");
            Assert.That(await StatusesAsync(admin.Client, w), Is.All.EqualTo(HttpStatusCode.OK), "the admin");
            Assert.That(await StatusesAsync(strangerOrganizer.Client, w), Is.All.EqualTo(HttpStatusCode.NotFound), "an organizer of another camp");
            Assert.That(await StatusesAsync(strangerParent.Client, w), Is.All.EqualTo(HttpStatusCode.NotFound), "a parent without an application");
        });
    }

    [Test]
    public async Task ACampThatDoesNotExist_AnswersTheSameAsAClosedOne()
    {
        var stranger = await _factory.RegisterParentAsync();
        var closed = await ClosedCampWithDefinitionsAsync();

        var missing = await stranger.Client.GetAsync(string.Format(FieldsUrl, Guid.NewGuid()));
        var notConfirmed = await stranger.Client.GetAsync(string.Format(FieldsUrl, closed.CampId));

        Assert.That(notConfirmed.StatusCode, Is.EqualTo(missing.StatusCode));
        Assert.That(await notConfirmed.Content.ReadAsStringAsync(), Is.EqualTo(await missing.Content.ReadAsStringAsync()), "the body gives nothing away either");
    }

    [Test]
    public async Task AnOpenCamp_IsReadByAnybodySignedIn()
    {
        var owner = await _factory.RegisterReadyOrganizerAsync();
        var campId = await owner.CreateOpenCampAsync();
        await owner.CreateRequiredDocumentAsync(campId, false);
        var strangerOrganizer = await _factory.RegisterReadyOrganizerAsync();
        var strangerParent = await _factory.RegisterParentAsync();

        var fromParent = await strangerParent.Client.GetAsync(string.Format(DocumentsUrl, campId));
        var fromOrganizer = await strangerOrganizer.Client.GetAsync(string.Format(DocumentsUrl, campId));

        Assert.That((fromParent.StatusCode, fromOrganizer.StatusCode), Is.EqualTo((HttpStatusCode.OK, HttpStatusCode.OK)));
    }

    [Test]
    public async Task AParentWithADraftApplication_ReadsTheDefinitionsAfterTheRegistrationWasClosed()
    {
        var owner = await _factory.RegisterReadyOrganizerAsync();
        var campId = await owner.CreateOpenCampAsync();
        var response = await owner.Client.PostAsJsonAsync(string.Format(FieldsUrl, campId), new CreateCustomFieldRequest { FieldType = CustomFieldType.ShortText, Label = "Alergie" });
        var fieldId = (await response.Content.ReadFromJsonAsync<CustomFieldResponse>())!.Id;
        var parent = await _factory.RegisterParentAsync();
        var other = await _factory.RegisterParentAsync();
        await parent.CreateDraftAsync(campId);
        Assert.That((await owner.SetRegistrationAsync(campId, false)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var world = new World(owner, campId, fieldId);

        Assert.Multiple(async () =>
        {
            Assert.That(await StatusesAsync(parent.Client, world), Is.All.EqualTo(HttpStatusCode.OK), "the parent who began the application must finish it");
            Assert.That(await StatusesAsync(other.Client, world), Is.All.EqualTo(HttpStatusCode.NotFound), "another parent has no business there");
        });
    }

    [Test]
    public async Task ACampThatWasDeleted_IsNotReadByItsParentsEither()
    {
        var w = await ClosedCampWithDefinitionsAsync();
        var parent = await _factory.RegisterParentAsync();
        await _factory.WithDbAsync(async db =>
        {
            var camp = await db.Camps.SingleAsync(c => c.Id == w.CampId);
            camp.IsRegistrationOpen = true;
            camp.DeletedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
        });

        Assert.That(await StatusesAsync(parent.Client, w), Is.All.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task WithoutSigningIn_TheDefinitionsAreRefused()
    {
        var owner = await _factory.RegisterReadyOrganizerAsync();
        var campId = await owner.CreateOpenCampAsync();
        var anonymous = _factory.CreateClient();

        var statuses = new[]
        {
            (await anonymous.GetAsync(string.Format(FieldsUrl, campId))).StatusCode,
            (await anonymous.GetAsync(string.Format(DocumentsUrl, campId))).StatusCode,
        };

        Assert.That(statuses, Is.All.EqualTo(HttpStatusCode.Unauthorized));
    }
}
