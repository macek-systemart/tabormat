using System.Net;
using Tabormat.Api.IntegrationTests.Infrastructure;

namespace Tabormat.Api.IntegrationTests;

// Regrese (domain#16): smazání požadovaného dokumentu, ke kterému už rodiče nahráli soubory, skončilo na FK (Restrict)
// výjimkou a API vrátilo 500.
public class RequiredDocumentDeleteTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory(new Dictionary<string, string?>
    {
        ["FileStorage:BasePath"] = Path.Combine(Path.GetTempPath(), "tabormat-it-uploads"),
    });

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    [Test]
    public async Task DeletingRequirementWithUploads_Returns409_WithoutUploads_Returns204()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var usedId = await organizer.CreateRequiredDocumentAsync(campId, submissionRequired: false, "Potvrzení od lékaře");
        var unusedId = await organizer.CreateRequiredDocumentAsync(campId, submissionRequired: false, "Kartička pojišťovny");
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.SubmitNewApplicationAsync(campId);
        var upload = await parent.UploadDocumentAsync(applicationId, usedId);
        Assert.That(upload.StatusCode, Is.EqualTo(HttpStatusCode.Created), await upload.Content.ReadAsStringAsync());

        var deleteUsed = await organizer.Client.DeleteAsync($"/api/camps/{campId}/required-documents/{usedId}");
        var deleteUnused = await organizer.Client.DeleteAsync($"/api/camps/{campId}/required-documents/{unusedId}");

        Assert.That(deleteUsed.StatusCode, Is.EqualTo(HttpStatusCode.Conflict), await deleteUsed.Content.ReadAsStringAsync());
        Assert.That(await deleteUsed.ErrorAsync(), Does.Contain("nelze smazat"));
        Assert.That(deleteUnused.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
    }
}
