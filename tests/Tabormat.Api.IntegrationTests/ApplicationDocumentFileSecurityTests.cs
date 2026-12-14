using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

// B5: an application document is stored and served as what the server verified it to be. The type comes from the
// extension whitelist and the magic bytes, never from the client's Content-Type, and a download is always an attachment.
public class ApplicationDocumentFileSecurityTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory(new Dictionary<string, string?>
    {
        ["FileStorage:BasePath"] = Path.Combine(Path.GetTempPath(), "tabormat-it-uploads-b5"),
    });

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private static Task<HttpResponseMessage> UploadAsync(
        ApiSession parent, Guid applicationId, Guid requiredDocumentId, string fileName, byte[] content, string clientContentType)
    {
        var form = new MultipartFormDataContent();
        form.Add(new StringContent(requiredDocumentId.ToString()), "requiredDocumentId");
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue(clientContentType);
        form.Add(file, "file", fileName);
        return parent.Client.PostAsync($"/api/applications/{applicationId}/documents", form);
    }

    [Test]
    public async Task Upload_HtmlRenamedToPdf_IsRejected()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var documentId = await organizer.CreateRequiredDocumentAsync(campId, submissionRequired: false);
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.SubmitNewApplicationAsync(campId);

        var upload = await UploadAsync(parent, applicationId, documentId, "potvrzeni.pdf",
            "<html><script>alert(1)</script></html>"u8.ToArray(), "application/pdf");

        Assert.That(upload.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await upload.ErrorAsync(), Does.Contain("neodpovídá"));
    }

    [Test]
    public async Task Download_IsAnAttachmentWithTheServerChosenContentType()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var documentId = await organizer.CreateRequiredDocumentAsync(campId, submissionRequired: false);
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.SubmitNewApplicationAsync(campId);
        // The client claims HTML; the extension and the bytes say PDF.
        var upload = await UploadAsync(parent, applicationId, documentId, "potvrzeni.pdf", "%PDF-1.4 test"u8.ToArray(), "text/html");
        Assert.That(upload.StatusCode, Is.EqualTo(HttpStatusCode.Created), await upload.Content.ReadAsStringAsync());
        var uploaded = (await upload.Content.ReadFromJsonAsync<UploadApplicationDocumentResponse>())!;

        var download = await parent.Client.GetAsync($"/api/applications/{applicationId}/documents/{uploaded.DocumentId}/file?inline=true");

        Assert.That(uploaded.ContentType, Is.EqualTo("application/pdf"));
        Assert.That(download.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(download.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/pdf"));
        Assert.That(download.Content.Headers.ContentDisposition?.DispositionType, Is.EqualTo("attachment"));
        Assert.That(download.Content.Headers.ContentDisposition?.FileName ?? download.Content.Headers.ContentDisposition?.FileNameStar,
            Is.EqualTo("potvrzeni.pdf"));
        Assert.That(download.Headers.GetValues("X-Content-Type-Options"), Is.EqualTo(new[] { "nosniff" }));
    }

    [Test]
    public async Task RequiredDocument_WithATypeOutsideTheWhitelist_IsRejected()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();

        var response = await organizer.Client.PostAsJsonAsync($"/api/camps/{campId}/required-documents", new CreateRequiredDocumentRequest
        {
            Name = "Potvrzení",
            DocumentType = DocumentType.Jine,
            AllowedFileTypes = ["pdf", "html"],
        });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await response.ErrorAsync(), Does.Contain("html"));
    }
}
