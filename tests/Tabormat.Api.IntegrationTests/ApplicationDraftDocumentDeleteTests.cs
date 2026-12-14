using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.IntegrationTests;

// B-066: a document of an unsent draft can be removed (row and file), so an optional document uploaded by mistake does
// not have to go to the organizer; a submitted application keeps its documents. Who may call it: Authz/AuthzMatrix.
public class ApplicationDraftDocumentDeleteTests
{
    private static readonly string BasePath = Path.Combine(Path.GetTempPath(), "tabormat-it-uploads-b066");
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory(new Dictionary<string, string?>
    {
        ["FileStorage:BasePath"] = BasePath,
    });

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private static async Task<Guid> UploadOkAsync(ApiSession parent, Guid applicationId, Guid requiredDocumentId)
    {
        var upload = await parent.UploadDocumentAsync(applicationId, requiredDocumentId);
        Assert.That(upload.StatusCode, Is.EqualTo(HttpStatusCode.Created), await upload.Content.ReadAsStringAsync());
        return (await upload.Content.ReadFromJsonAsync<UploadApplicationDocumentResponse>())!.DocumentId;
    }

    private Task<string> StoragePathAsync(Guid documentId) =>
        _factory.WithDbAsync(db => db.ApplicationDocuments.AsNoTracking()
            .Where(d => d.Id == documentId).Select(d => d.StoragePath).SingleAsync());

    private Task<bool> DocumentExistsAsync(Guid documentId) =>
        _factory.WithDbAsync(db => db.ApplicationDocuments.AsNoTracking().AnyAsync(d => d.Id == documentId));

    [Test]
    public async Task OwnerRemovesADocumentOfTheDraft_TheRowAndTheFileAreGone()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var requiredDocumentId = await organizer.CreateRequiredDocumentAsync(campId, submissionRequired: false);
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.CreateDraftAsync(campId);
        var documentId = await UploadOkAsync(parent, applicationId, requiredDocumentId);
        var file = Path.Combine(BasePath, await StoragePathAsync(documentId));
        Assert.That(File.Exists(file), Is.True, "precondition: the upload is on disk");

        var response = await parent.Client.DeleteAsync($"/api/applications/{applicationId}/documents/{documentId}");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NoContent), await response.Content.ReadAsStringAsync());
        Assert.That(await DocumentExistsAsync(documentId), Is.False);
        Assert.That(File.Exists(file), Is.False, "the removed file (possibly health data) does not stay on disk");
        var documents = await parent.Client.GetFromJsonAsync<List<ApplicationDocumentListItemResponse>>(
            $"/api/applications/{applicationId}/documents");
        Assert.That(documents, Is.Empty, "the requirement is missing again");

        // The parent can upload the right file afterwards.
        await UploadOkAsync(parent, applicationId, requiredDocumentId);
    }

    [Test]
    public async Task AfterTheSubmission_TheDocumentCannotBeRemoved()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var requiredDocumentId = await organizer.CreateRequiredDocumentAsync(campId, submissionRequired: false);
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.SubmitNewApplicationAsync(campId);
        var documentId = await UploadOkAsync(parent, applicationId, requiredDocumentId);

        var response = await parent.Client.DeleteAsync($"/api/applications/{applicationId}/documents/{documentId}");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That(await response.ErrorAsync(), Is.EqualTo("Dokument odeslané přihlášky nelze odebrat."));
        Assert.That(await DocumentExistsAsync(documentId), Is.True);
        Assert.That(File.Exists(Path.Combine(BasePath, await StoragePathAsync(documentId))), Is.True);
    }

    [Test]
    public async Task AnotherParent_CannotRemoveTheDocument()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var requiredDocumentId = await organizer.CreateRequiredDocumentAsync(campId, submissionRequired: false);
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.CreateDraftAsync(campId);
        var documentId = await UploadOkAsync(parent, applicationId, requiredDocumentId);
        var stranger = await _factory.RegisterParentAsync();

        var response = await stranger.Client.DeleteAsync($"/api/applications/{applicationId}/documents/{documentId}");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That(await response.ErrorAsync(), Is.EqualTo("Nemáte oprávnění odebírat dokumenty této přihlášky."));
        Assert.That(await DocumentExistsAsync(documentId), Is.True);
    }
}
