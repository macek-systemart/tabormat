using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

// B-020: the public camp detail says who runs the camp and how to reach them, and with ShowCapacity the free places the
// catalog shows; a signed-in parent finds own applications for the camp (with the child's name) in GET parents/me/applications.
public class CampDetailForParentsTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory();

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    [Test]
    public async Task AnonymousDetail_NamesTheOrganizerAndItsContactEmailAndWeb_NotThePhoneOrBilling()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        await _factory.WithDbAsync(async db =>
        {
            var profile = await db.Organizers.SingleAsync(o => o.Id == organizer.OrganizerId);
            profile.ContactEmail = "info@tabory-u-vody.test";
            profile.ContactPhone = "+420 777 111 222";
            profile.Website = "https://tabory-u-vody.test";
            await db.SaveChangesAsync();
        });
        var campId = await organizer.CreateOpenCampAsync();

        var response = await _factory.CreateClient().GetAsync($"/api/camps/{campId}");

        var text = await response.Content.ReadAsStringAsync();
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), text);
        var detail = (await response.Content.ReadFromJsonAsync<CampDetailResponse>())!;
        Assert.Multiple(() =>
        {
            Assert.That(detail.OrganizerName, Is.EqualTo("IT Tábory z.s."));
            Assert.That(detail.OrganizerContactEmail, Is.EqualTo("info@tabory-u-vody.test"));
            Assert.That(detail.OrganizerWebsite, Is.EqualTo("https://tabory-u-vody.test"));
            // The contact e-mail is the login e-mail unless the organizer set another (registration); set here, the
            // login e-mail does not leak next to it.
            Assert.That(text, Does.Not.Contain(organizer.Email), "only the contact e-mail the organizer set");
            Assert.That(text, Does.Not.Contain("777 111 222"), "the phone goes only to parents with an application");
            Assert.That(text, Does.Not.Contain("Testovací 1"), "billing details stay private");
        });
    }

    // B-081: a visitor's wizard shows every step before signing in, so the anonymous detail says whether the camp has
    // custom fields and required documents (the lists themselves stay for signed-in users).
    [Test]
    public async Task AnonymousDetail_SaysWhetherTheCampHasCustomFieldsAndRequiredDocuments()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var plainCampId = await organizer.CreateOpenCampAsync();
        var fullCampId = await organizer.CreateOpenCampAsync();
        await organizer.CreateRequiredDocumentAsync(fullCampId, submissionRequired: false);
        var field = await organizer.Client.PostAsJsonAsync($"/api/camps/{fullCampId}/custom-fields",
            new CreateCustomFieldRequest { FieldType = CustomFieldType.ShortText, Label = "Přezdívka" });
        await CampFlow.EnsureAsync(field, HttpStatusCode.Created, "custom field");
        var anonymous = _factory.CreateClient();

        var plain = await anonymous.GetFromJsonAsync<CampDetailResponse>($"/api/camps/{plainCampId}");
        var full = await anonymous.GetFromJsonAsync<CampDetailResponse>($"/api/camps/{fullCampId}");

        Assert.Multiple(() =>
        {
            Assert.That((plain!.HasCustomFields, plain.HasRequiredDocuments), Is.EqualTo((false, false)));
            Assert.That((full!.HasCustomFields, full.HasRequiredDocuments), Is.EqualTo((true, true)));
        });
    }

    [TestCase(true, 2)]
    [TestCase(false, null)]
    public async Task FreePlaces_CountTheSubmittedApplications_OnlyWithShowCapacity(bool showCapacity, int? expectedFree)
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync(c =>
        {
            c.Capacity = 3;
            c.ShowCapacity = showCapacity;
        });
        var parent = await _factory.RegisterParentAsync();
        await parent.SubmitNewApplicationAsync(campId);
        await parent.CreateDraftAsync(campId); // a draft holds no place (D-019)

        var detail = await _factory.CreateClient().GetFromJsonAsync<CampDetailResponse>($"/api/camps/{campId}");

        Assert.That(detail!.FreePlaces, Is.EqualTo(expectedFree));
    }

    [Test]
    public async Task ParentApplications_FilteredByCamp_NameTheChild_NewestFirst()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var otherCampId = await organizer.CreateOpenCampAsync();
        var parent = await _factory.RegisterParentAsync();
        var submitted = await parent.SubmitNewApplicationAsync(campId, "Ondřej");
        var draft = await parent.CreateDraftAsync(campId);
        await parent.SubmitNewApplicationAsync(otherCampId, "Jiný");

        var page = await parent.Client.GetFromJsonAsync<PaginatedResponse<ParentApplicationListItemResponse>>(
            $"/api/parents/me/applications?campId={campId}&sortBy=createdAt&pageSize=100");

        Assert.That(page!.Items.Select(i => i.ApplicationId), Is.EqualTo(new[] { draft, submitted }), "only this camp, newest first");
        var item = page.Items.Single(i => i.ApplicationId == submitted);
        Assert.That(item.ChildFirstName, Is.EqualTo("Ondřej"));
        Assert.That(item.ChildLastName, Is.Not.Empty);
        Assert.That(item.Status, Is.EqualTo(ApplicationStatus.New));
        Assert.That(item.SubmittedAt, Is.Not.Null);
        Assert.That(page.Items.Single(i => i.ApplicationId == draft).ChildFirstName, Is.Null, "the draft has no child yet");
    }
}
