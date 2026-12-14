using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.IntegrationTests;

// Audit P4 (D-048): a document uploaded by mistake in the wizard can be replaced by uploading another one while the
// application is still an unsent draft; after the submission only the organizer's rejection allows a new upload.
public class ApplicationDraftDocumentReplaceTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory(new Dictionary<string, string?>
    {
        ["FileStorage:BasePath"] = Path.Combine(Path.GetTempPath(), "tabormat-it-uploads-p4"),
    });

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private static async Task<Guid> UploadOkAsync(ApiSession parent, Guid applicationId, Guid requiredDocumentId)
    {
        var upload = await parent.UploadDocumentAsync(applicationId, requiredDocumentId);
        Assert.That(upload.StatusCode, Is.EqualTo(HttpStatusCode.Created), await upload.Content.ReadAsStringAsync());
        return (await upload.Content.ReadFromJsonAsync<UploadApplicationDocumentResponse>())!.DocumentId;
    }

    [Test]
    public async Task SecondUploadToADraft_ReplacesTheFirstDocumentAndItsFile()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var requiredDocumentId = await organizer.CreateRequiredDocumentAsync(campId, submissionRequired: false);
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.CreateDraftAsync(campId);

        var first = await UploadOkAsync(parent, applicationId, requiredDocumentId);
        var firstFile = await _factory.WithDbAsync(db => db.ApplicationDocuments.AsNoTracking()
            .Where(d => d.Id == first).Select(d => d.StoragePath).SingleAsync());
        var second = await UploadOkAsync(parent, applicationId, requiredDocumentId);

        Assert.That(second, Is.Not.EqualTo(first));
        var remaining = await _factory.WithDbAsync(db => db.ApplicationDocuments.AsNoTracking()
            .Where(d => d.ApplicationId == applicationId).Select(d => d.Id).ToListAsync());
        Assert.That(remaining, Is.EqualTo(new[] { second }), "the mistaken document is gone, not kept next to the new one");
        var basePath = Path.Combine(Path.GetTempPath(), "tabormat-it-uploads-p4");
        Assert.That(File.Exists(Path.Combine(basePath, firstFile)), Is.False, "the replaced file does not stay on disk");
    }

    [Test]
    public async Task AfterTheSubmission_AnotherUploadIsStillRefused()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var requiredDocumentId = await organizer.CreateRequiredDocumentAsync(campId, submissionRequired: false);
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.SubmitNewApplicationAsync(campId);
        await UploadOkAsync(parent, applicationId, requiredDocumentId);

        var again = await parent.UploadDocumentAsync(applicationId, requiredDocumentId);

        Assert.That(again.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await again.ErrorAsync(), Does.Contain("Opětovné nahrání je možné pouze u zamítnutých dokumentů"));
    }
}
