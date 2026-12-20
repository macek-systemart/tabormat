using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

public class ChildProfileTests
{
    private const string Children = "/api/parents/me/children";
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory(new Dictionary<string, string?>
    {
        ["FileStorage:BasePath"] = Path.Combine(Path.GetTempPath(), "tabormat-it-uploads-profiles"),
    });

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private static async Task<T> PostAsync<T>(ApiSession parent, string path, object request)
    {
        var response = await parent.Client.PostAsJsonAsync(Children + path, request);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private static Task<ChildProfileDto> SaveFromAsync(ApiSession parent, Guid id, Guid? profileId = null) =>
        PostAsync<ChildProfileDto>(parent, $"/from-application/{id}", new LinkChildApplicationRequest { ChildProfileId = profileId });

    private static Task<ChildPrefillResponse> PreviewAsync(ApiSession parent, Guid id, Guid camp, Guid? sensitiveFrom = null) =>
        PostAsync<ChildPrefillResponse>(parent, $"/{id}/prefill", new ChildPrefillRequest { CampId = camp, IncludeSensitiveFromApplicationId = sensitiveFrom });

    private static async Task<long> DraftVersionAsync(ApiSession parent, Guid draft)
    {
        var list = await parent.Client.GetFromJsonAsync<PaginatedResponse<ParentApplicationListItemResponse>>("/api/parents/me/applications");
        return list!.Items.Single(a => a.ApplicationId == draft).DraftVersion!.Value;
    }

    private static Task<HttpResponseMessage> PutAsync(ApiSession parent, Guid draft, Guid profile, Guid? source = null, bool filesConfirmed = false, long? version = null) =>
        parent.Client.PutAsJsonAsync($"/api/applications/{draft}/child", new UpsertChildInfoRequest
        {
            FirstName = "Upravené", LastName = "Testovací", Nationality = "CZ", Gender = Gender.Male,
            BirthNumber = CampFlow.ValidBirthNumber, HealthInsuranceCompanyOther = "Union",
            Profile = new ChildProfileSelection
            {
                ChildProfileId = profile, SourceApplicationId = source, DocumentsConfirmed = filesConfirmed, ConfirmedDraftVersion = version
            }
        });

    [Test]
    public async Task NamesDoNotLink_OnlyOwnSubmittedApplicationsOfTheTargetOrganizerAreOffered()
    {
        var parent = await _factory.RegisterParentAsync();
        var other = await _factory.RegisterParentAsync();
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var camp = await organizer.CreateOpenCampAsync();
        var next = await organizer.CreateOpenCampAsync();
        var foreignCamp = await (await _factory.RegisterReadyOrganizerAsync()).CreateOpenCampAsync();
        var first = await parent.SubmitNewApplicationAsync(camp);
        var second = await parent.SubmitNewApplicationAsync(camp);
        var draft = await parent.CreateFilledDraftAsync(camp);
        var profile = await SaveFromAsync(parent, first);
        var sameName = await PostAsync<ChildProfileDto>(parent, "", new ChildProfileDto { FirstName = profile.FirstName, LastName = profile.LastName });
        Assert.That(sameName.Id, Is.Not.EqualTo(profile.Id));
        Assert.That((await PreviewAsync(parent, sameName.Id, next)).SourceApplicationId, Is.Null);
        Assert.That((await PreviewAsync(parent, profile.Id, next)).SourceApplicationId, Is.EqualTo(first));
        Assert.That((await PreviewAsync(parent, profile.Id, foreignCamp)).SourceApplicationId, Is.Null);
        Assert.That((await other.Client.GetFromJsonAsync<MyChildrenResponse>(Children))!.Profiles, Is.Empty);
        Assert.That((await parent.Client.PostAsJsonAsync($"{Children}/from-application/{draft}", new LinkChildApplicationRequest())).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That((await other.Client.PostAsJsonAsync($"{Children}/from-application/{second}", new LinkChildApplicationRequest())).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That((await parent.Client.PostAsJsonAsync($"{Children}/{profile.Id}/prefill", new ChildPrefillRequest { CampId = next, IncludeSensitiveFromApplicationId = second })).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        await SaveFromAsync(parent, second, profile.Id);
        var preview = await PreviewAsync(parent, profile.Id, next);
        Assert.That(preview.SourceApplicationId, Is.EqualTo(second));
        Assert.That(preview.Sensitive, Is.Null);
        Assert.That(preview.AvailableSensitiveFields, Does.Contain(ApplicationFieldCatalog.ChildInsurance));
        var accepted = await PreviewAsync(parent, profile.Id, next, second);
        Assert.That(accepted.Sensitive!.HealthInsuranceCompanyOther, Is.EqualTo("VZP"));
        var hidden = await organizer.CreateOpenCampAsync(c =>
        {
            c.RequireBirthNumber = false;
            c.FieldSettings = new() { [ApplicationFieldCatalog.ChildInsurance] = ApplicationFieldMode.Hidden };
        });
        var filtered = await PreviewAsync(parent, profile.Id, hidden, second);
        Assert.That(filtered.AvailableSensitiveFields, Is.Empty);
        Assert.That(filtered.Sensitive!.HealthInsuranceCompanyOther, Is.Null);
        Assert.That(filtered.Sensitive.BirthNumber, Is.Null);
    }

    [Test]
    public async Task OnlyOneProfilePerDraft_DocumentsNeedConfirmation_SubmissionNeedsConfirmation_ApplicationsRemainCopies()
    {
        var parent = await _factory.RegisterParentAsync();
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var camp = await organizer.CreateOpenCampAsync();
        var document = await organizer.CreateRequiredDocumentAsync(camp, submissionRequired: false);
        var source = await parent.SubmitNewApplicationAsync(camp);
        var first = await SaveFromAsync(parent, source);
        var second = await PostAsync<ChildProfileDto>(parent, "", new ChildProfileDto { FirstName = "Jana", LastName = "Testovací" });
        var draft = await parent.CreateDraftAsync(camp);
        Assert.That((await parent.UploadDocumentAsync(draft, document)).StatusCode, Is.EqualTo(HttpStatusCode.Created));
        Assert.That((await PutAsync(parent, draft, second.Id, source)).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That((await PutAsync(parent, draft, first.Id, source)).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That((await PutAsync(parent, draft, first.Id, source, true)).StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        var version = await DraftVersionAsync(parent, draft);
        Assert.That((await PutAsync(parent, draft, first.Id, source, true, version)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await PutAsync(parent, draft, second.Id, filesConfirmed: true)).StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        var list = (await parent.Client.GetFromJsonAsync<MyChildrenResponse>(Children))!;
        Assert.That(list.Applications.Single(a => a.ApplicationId == draft).ChildProfileId, Is.EqualTo(first.Id));
        await parent.PutGuardianAsync(draft);
        await parent.PutConsentsAsync(draft);
        Assert.That((await parent.SubmitResponseAsync(draft)).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That((await parent.Client.PostAsync($"/api/applications/{draft}/submit?confirmedChildProfileId={second.Id}", null)).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That((await parent.Client.PostAsync($"/api/applications/{draft}/submit?confirmedChildProfileId={first.Id}", null)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var original = first.FirstName;
        first.FirstName = "Změna";
        Assert.That((await parent.Client.PutAsJsonAsync($"{Children}/{first.Id}", first)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await parent.Client.DeleteAsync($"{Children}/{first.Id}")).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        var after = (await parent.Client.GetFromJsonAsync<MyChildrenResponse>(Children))!;
        Assert.That(after.Profiles.Single().Id, Is.EqualTo(second.Id));
        Assert.That(after.Applications.Single(a => a.ApplicationId == draft).FirstName, Is.EqualTo("Upravené"));
        Assert.That(after.Applications.Single(a => a.ApplicationId == source).FirstName, Is.EqualTo(original));
        Assert.That(after.Applications.All(a => a.ChildProfileId is null), Is.True);
    }

    [Test]
    public async Task StaleManualDraftCannotAddADocumentAfterAnotherTabSubmitsTheChild()
    {
        var parent = await _factory.RegisterParentAsync();
        var owner = await _factory.RegisterReadyOrganizerAsync();
        var camp = await owner.CreateOpenCampAsync();
        var document = await owner.CreateRequiredDocumentAsync(camp, submissionRequired: false);
        var draft = await parent.CreateDraftAsync(camp);
        var profile = await PostAsync<ChildProfileDto>(parent, "", new ChildProfileDto { FirstName = "Jana", LastName = "Testovací" });
        Assert.That((await PutAsync(parent, draft, profile.Id)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        await parent.PutGuardianAsync(draft);
        await parent.PutConsentsAsync(draft);
        Assert.That((await parent.Client.PostAsync($"/api/applications/{draft}/submit?confirmedChildProfileId={profile.Id}", null)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await parent.UploadDocumentAsync(draft, document, draftOnly: true)).StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That((await parent.UploadDocumentAsync(draft, document)).StatusCode, Is.EqualTo(HttpStatusCode.Created));
    }

    [Test]
    public async Task ReplacingAFileInvalidatesConfirmationAndLinkedDraftWritesChangeVersion()
    {
        var parent = await _factory.RegisterParentAsync();
        var owner = await _factory.RegisterReadyOrganizerAsync();
        var camp = await owner.CreateOpenCampAsync();
        var document = await owner.CreateRequiredDocumentAsync(camp, submissionRequired: false);
        var draft = await parent.CreateDraftAsync(camp);
        var profile = await PostAsync<ChildProfileDto>(parent, "", new ChildProfileDto { FirstName = "Jana", LastName = "Testovací" });
        Assert.That((await parent.UploadDocumentAsync(draft, document)).StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var confirmed = await DraftVersionAsync(parent, draft);
        Assert.That((await parent.UploadDocumentAsync(draft, document)).StatusCode, Is.EqualTo(HttpStatusCode.Created));
        Assert.That((await PutAsync(parent, draft, profile.Id, filesConfirmed: true, version: confirmed)).StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        var current = await DraftVersionAsync(parent, draft);
        Assert.That(current, Is.Not.EqualTo(confirmed));
        Assert.That((await PutAsync(parent, draft, profile.Id, filesConfirmed: true, version: current)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var linked = await DraftVersionAsync(parent, draft);
        Assert.That((await PutAsync(parent, draft, profile.Id)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var edited = await DraftVersionAsync(parent, draft);
        Assert.That(edited, Is.Not.EqualTo(linked));
        var uploaded = await parent.UploadDocumentAsync(draft, document, draftProfileId: profile.Id);
        Assert.That(uploaded.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var replaced = await DraftVersionAsync(parent, draft);
        Assert.That(replaced, Is.Not.EqualTo(edited));
        var documentId = (await uploaded.Content.ReadFromJsonAsync<UploadApplicationDocumentResponse>())!.DocumentId;
        Assert.That((await parent.Client.DeleteAsync($"/api/applications/{draft}/documents/{documentId}")).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        Assert.That(await DraftVersionAsync(parent, draft), Is.Not.EqualTo(replaced));
    }

    [Test]
    public async Task SavedHandoverCannotBeAssignedToAnotherChild()
    {
        var parent = await _factory.RegisterParentAsync();
        var camp = await (await _factory.RegisterReadyOrganizerAsync()).CreateOpenCampAsync();
        var draft = await parent.CreateDraftAsync(camp);
        var profile = await PostAsync<ChildProfileDto>(parent, "", new ChildProfileDto { FirstName = "Jana", LastName = "Testovací" });
        var handover = await parent.Client.PutAsJsonAsync($"/api/applications/{draft}/logistics", new UpdateApplicationLogisticsRequest { Note = "Přijedeme sami." });
        Assert.That(handover.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await PutAsync(parent, draft, profile.Id, filesConfirmed: true)).StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
    }

    [Test]
    public async Task StaleManualTabCannotOverwriteLinkedChildOrAddFilesOrHandover()
    {
        var parent = await _factory.RegisterParentAsync();
        var owner = await _factory.RegisterReadyOrganizerAsync();
        var camp = await owner.CreateOpenCampAsync();
        var document = await owner.CreateRequiredDocumentAsync(camp, submissionRequired: false);
        var draft = await parent.CreateDraftAsync(camp);
        var profile = await PostAsync<ChildProfileDto>(parent, "", new ChildProfileDto { FirstName = "Jana", LastName = "Testovací" });
        Assert.That((await PutAsync(parent, draft, profile.Id)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var manual = await parent.Client.PutAsJsonAsync($"/api/applications/{draft}/child", new UpsertChildInfoRequest
        {
            FirstName = "Jiné", LastName = "Testovací", Nationality = "CZ", Gender = Gender.Male,
            BirthNumber = CampFlow.ValidBirthNumber, HealthInsuranceCompanyOther = "Union"
        });
        var file = await parent.UploadDocumentAsync(draft, document);
        var handover = await parent.Client.PutAsJsonAsync($"/api/applications/{draft}/logistics", new UpdateApplicationLogisticsRequest { Note = "Přijedeme sami." });
        Assert.Multiple(() =>
        {
            Assert.That(manual.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(file.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(handover.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        });
        Assert.That((await parent.UploadDocumentAsync(draft, document, draftProfileId: profile.Id)).StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var list = (await parent.Client.GetFromJsonAsync<MyChildrenResponse>(Children))!;
        Assert.That(list.Applications.Single().FirstName, Is.EqualTo("Upravené"));
    }

    [Test]
    public async Task DeletingProfileDoesNotBypassReviewOfCopiedDraft()
    {
        var parent = await _factory.RegisterParentAsync();
        var camp = await (await _factory.RegisterReadyOrganizerAsync()).CreateOpenCampAsync();
        var draft = await parent.CreateDraftAsync(camp);
        var profile = await PostAsync<ChildProfileDto>(parent, "", new ChildProfileDto { FirstName = "Jana", LastName = "Testovací" });
        Assert.That((await PutAsync(parent, draft, profile.Id)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        await parent.PutGuardianAsync(draft);
        await parent.PutConsentsAsync(draft);
        Assert.That((await parent.Client.DeleteAsync($"{Children}/{profile.Id}")).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        Assert.That((await parent.SubmitResponseAsync(draft)).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That((await PutAsync(parent, draft, profile.Id)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await parent.Client.PostAsync($"/api/applications/{draft}/submit?confirmedChildProfileId={profile.Id}", null)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var list = (await parent.Client.GetFromJsonAsync<MyChildrenResponse>(Children))!;
        Assert.That(list.Profiles, Is.Empty);
        Assert.That(list.Applications.Single().ChildProfileId, Is.Null);
    }

    [Test]
    public async Task ConcurrentLinksCreateExactlyOneProfile()
    {
        var parent = await _factory.RegisterParentAsync();
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var camp = await organizer.CreateOpenCampAsync();
        var source = await parent.SubmitNewApplicationAsync(camp);
        Task<HttpResponseMessage> Link() => parent.Client.PostAsJsonAsync($"{Children}/from-application/{source}", new LinkChildApplicationRequest());
        var responses = await Task.WhenAll(Link(), Link());
        Assert.That(responses.Select(r => r.StatusCode), Is.EquivalentTo(new[] { HttpStatusCode.OK, HttpStatusCode.Conflict }));
        var list = (await parent.Client.GetFromJsonAsync<MyChildrenResponse>(Children))!;
        Assert.That(list.Applications.Single().ChildProfileId, Is.EqualTo(list.Profiles.Single().Id));
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task ErasureRemovesProfilesAndLinksButKeepsSubmittedApplications(bool byOrganizer)
    {
        var parent = await _factory.RegisterParentAsync();
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var camp = await organizer.CreateOpenCampAsync();
        var source = await _factory.SeedApprovedApplicationAsync(camp, parent, ApplicationStatus.Rejected);
        var profile = await SaveFromAsync(parent, source);
        var response = byOrganizer
            ? await organizer.Client.PostAsJsonAsync($"/api/organizers/{organizer.OrganizerId}/parent-erasure", new EraseParentAccountRequest { ParentEmail = parent.Email })
            : await parent.Client.SendAsync(new HttpRequestMessage(HttpMethod.Delete, "/api/account") { Content = JsonContent.Create(new DeleteAccountRequest { Password = Sessions.Password }) });
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        await _factory.WithDbAsync(async db =>
        {
            Assert.That(await db.ChildProfiles.AnyAsync(p => p.Id == profile.Id), Is.False);
            Assert.That(await db.ChildProfileLinks.AnyAsync(l => l.ApplicationId == source), Is.False);
            Assert.That(await db.ChildInfos.AnyAsync(c => c.ApplicationId == source), Is.True);
        });
    }
}
