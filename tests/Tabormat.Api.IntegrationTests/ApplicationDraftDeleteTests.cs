using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

// B-023: "Začít znovu" in the wizard deletes the parent's unsent draft — every row it holds (cascade on PostgreSQL) and
// its files — so it neither comes back nor counts towards the limit of open drafts. Who may call it: Authz/AuthzMatrix.
public class ApplicationDraftDeleteTests
{
    private static readonly string BasePath = Path.Combine(Path.GetTempPath(), "tabormat-it-uploads-b023");
    private static readonly byte[] Pdf = "%PDF-1.4 koncept"u8.ToArray();
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory(new Dictionary<string, string?>
    {
        ["FileStorage:BasePath"] = BasePath,
    });

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private static ByteArrayContent PdfPart()
    {
        var part = new ByteArrayContent(Pdf);
        part.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        return part;
    }

    private static async Task<Guid> CreateFileFieldAsync(ApiSession organizer, Guid campId)
    {
        var response = await organizer.Client.PostAsJsonAsync($"/api/camps/{campId}/custom-fields",
            new CreateCustomFieldRequest { FieldType = CustomFieldType.File, Label = "Průkaz" });
        await CampFlow.EnsureAsync(response, HttpStatusCode.Created, "file custom field");
        return (await response.Content.ReadFromJsonAsync<CustomFieldResponse>())!.Id;
    }

    [Test]
    public async Task OwnerDeletesTheDraft_EveryRowAndFileOfItIsGone()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var requiredDocumentId = await organizer.CreateRequiredDocumentAsync(campId, submissionRequired: false);
        var fileFieldId = await CreateFileFieldAsync(organizer, campId);
        var parent = await _factory.RegisterParentAsync();
        // A draft after a failed submission: the child, the guardian, the consents, a document and a field file.
        var draftId = await parent.CreateFilledDraftAsync(campId);
        await CampFlow.EnsureAsync(await parent.UploadDocumentAsync(draftId, requiredDocumentId), HttpStatusCode.Created, "document");
        using (var form = new MultipartFormDataContent { { PdfPart(), "file", "prukaz.pdf" } })
        {
            await CampFlow.EnsureAsync(await parent.Client.PostAsync($"/api/applications/{draftId}/custom-fields/{fileFieldId}/file", form),
                HttpStatusCode.OK, "custom field file");
        }
        var files = await _factory.WithDbAsync(async db =>
            (await db.ApplicationDocuments.AsNoTracking().Where(d => d.ApplicationId == draftId).Select(d => d.StoragePath).ToListAsync())
            .Concat(await db.CustomFieldValues.AsNoTracking().Where(v => v.ApplicationId == draftId && v.FileValue != null)
                .Select(v => v.FileValue!).ToListAsync())
            .Select(path => Path.Combine(BasePath, path))
            .ToList());
        Assert.That(files, Has.Count.EqualTo(2));
        Assert.That(files.All(File.Exists), Is.True, "precondition: both files are on disk");

        var response = await parent.Client.DeleteAsync($"/api/applications/{draftId}");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NoContent), await response.Content.ReadAsStringAsync());
        var leftovers = await _factory.WithDbAsync(async db => new[]
        {
            await db.Applications.CountAsync(a => a.Id == draftId),
            await db.ChildInfos.CountAsync(c => c.ApplicationId == draftId),
            await db.PrimaryGuardians.CountAsync(g => g.ApplicationId == draftId),
            await db.ApplicationConsents.CountAsync(c => c.ApplicationId == draftId),
            await db.ApplicationDocuments.CountAsync(d => d.ApplicationId == draftId),
            await db.CustomFieldValues.CountAsync(v => v.ApplicationId == draftId),
        });
        Assert.That(leftovers, Is.All.EqualTo(0), "application, child, guardian, consents, documents, answers");
        Assert.That(files.Any(File.Exists), Is.False, "the draft's files (possibly health data) do not stay on disk");
    }

    [Test]
    public async Task ADeletedDraft_FreesItsPlaceInTheLimitOfOpenDrafts()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var parent = await _factory.RegisterParentAsync();
        var drafts = new List<Guid>();
        for (var i = 0; i < 10; i++)
        {
            drafts.Add(await parent.CreateDraftAsync(campId));
        }
        Assert.That((await parent.CreateDraftResponseAsync(campId)).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest),
            "precondition: the limit of 10 open drafts is reached");

        var deleted = await parent.Client.DeleteAsync($"/api/applications/{drafts[0]}");

        Assert.That(deleted.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        Assert.That((await parent.CreateDraftResponseAsync(campId)).StatusCode, Is.EqualTo(HttpStatusCode.Created));
    }

    [Test]
    public async Task ASubmittedApplication_CannotBeDeleted()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.SubmitNewApplicationAsync(campId);

        var response = await parent.Client.DeleteAsync($"/api/applications/{applicationId}");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That(await response.ErrorAsync(), Is.EqualTo("Odeslanou přihlášku nelze smazat, můžete ji jen zrušit."));
        Assert.That(await _factory.WithDbAsync(db => db.Applications.AnyAsync(a => a.Id == applicationId)), Is.True);
    }

    [Test]
    public async Task AnotherParent_CannotDeleteTheDraft()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var parent = await _factory.RegisterParentAsync();
        var draftId = await parent.CreateDraftAsync(campId);
        var stranger = await _factory.RegisterParentAsync();

        var response = await stranger.Client.DeleteAsync($"/api/applications/{draftId}");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That(await _factory.WithDbAsync(db => db.Applications.AnyAsync(a => a.Id == draftId)), Is.True);
    }
}
