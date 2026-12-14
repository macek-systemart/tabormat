using System.Net;
using System.Net.Http.Headers;
using Tabormat.Api.IntegrationTests.Infrastructure;

namespace Tabormat.Api.IntegrationTests;

// gdpr-email#11: API povolovalo přílohy hromadného e-mailu do 30 MB, reverzní proxy s limitem těla 10 MB (např. nginx
// s client_max_body_size 10m) ale požadavek odmítne (413 s HTML, UI ukázalo obecnou chybu). Limit je 8 MB a API ho vrací
// česky dřív, než sáhne na tábor.
public class BulkEmailAttachmentLimitTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory();

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private static MultipartFormDataContent BulkEmail(int attachmentBytes, int attachmentCount = 1)
    {
        var content = new MultipartFormDataContent
        {
            { new StringContent(Guid.NewGuid().ToString()), "ApplicationIds" },
            { new StringContent("Pokyny k táboru"), "Subject" },
            { new StringContent("V příloze posíláme pokyny."), "Body" }
        };
        for (var i = 0; i < attachmentCount; i++)
        {
            var file = new ByteArrayContent(new byte[attachmentBytes]);
            file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
            content.Add(file, "attachments", "pokyny.pdf");
        }
        return content;
    }

    [Test]
    public async Task BulkEmail_ElevenAttachments_Returns400WithCzechMessage()
    {
        var organizer = await _factory.RegisterOrganizerAsync();

        var response = await organizer.Client.PostAsync(
            $"/api/camps/{Guid.NewGuid()}/participants/bulk-email", BulkEmail(1024, attachmentCount: 11));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await response.Content.ReadAsStringAsync(), Does.Contain("Maximální počet příloh je 10."));
    }

    [Test]
    public async Task BulkEmail_AttachmentsOverEightMegabytes_Returns400WithCzechMessage()
    {
        var organizer = await _factory.RegisterOrganizerAsync();

        var response = await organizer.Client.PostAsync(
            $"/api/camps/{Guid.NewGuid()}/participants/bulk-email", BulkEmail(8 * 1024 * 1024 + 1));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await response.Content.ReadAsStringAsync(), Does.Contain("Celková velikost příloh nesmí překročit 8 MB."));
    }

    [Test]
    public async Task BulkEmail_AttachmentsWithinLimit_PassSizeValidation()
    {
        var organizer = await _factory.RegisterOrganizerAsync();

        var response = await organizer.Client.PostAsync(
            $"/api/camps/{Guid.NewGuid()}/participants/bulk-email", BulkEmail(7 * 1024 * 1024));

        // Size is fine; the unknown camp is what fails.
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }
}
