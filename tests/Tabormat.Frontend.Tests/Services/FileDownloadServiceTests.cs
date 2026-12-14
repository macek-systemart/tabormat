using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;

namespace Tabormat.Frontend.Tests.Services;

[TestFixture]
public class FileDownloadServiceTests
{
    private static readonly byte[] Pdf = [0x25, 0x50, 0x44, 0x46];

    private BunitContext _ctx = null!;
    private StubHttpMessageHandler _api = null!;
    private HttpClient _http = null!;
    private FileDownloadService _sut = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _ctx.JSInterop.SetupVoid("Tabormat.downloadFileFromBytes", _ => true).SetVoidResult();
        _api = new StubHttpMessageHandler();
        _http = new HttpClient(_api) { BaseAddress = new Uri("http://localhost/") };
        _sut = new FileDownloadService(_http, _ctx.Services.GetRequiredService<IJSRuntime>());
    }

    [TearDown]
    public void TearDown()
    {
        _http.Dispose();
        _api.Dispose();
        _ctx.Dispose();
    }

    private void RespondWithFile(string? contentDisposition, string? contentType = "application/pdf") =>
        _api.Responder = _ =>
        {
            var content = new ByteArrayContent(Pdf);
            if (contentType is not null)
            {
                content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
            }

            if (contentDisposition is not null)
            {
                content.Headers.ContentDisposition = ContentDispositionHeaderValue.Parse(contentDisposition);
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        };

    private (string FileName, string ContentType, byte[] Bytes) SavedFile()
    {
        var arguments = _ctx.JSInterop.VerifyInvoke("Tabormat.downloadFileFromBytes", calledTimes: 1).Single().Arguments;
        return ((string)arguments[0]!, (string)arguments[1]!, (byte[])arguments[2]!);
    }

    // Czech invoice names come in filename* (RFC 5987); it wins over the ASCII filename.
    [TestCase("attachment; filename=\"Faktura_c.pdf\"; filename*=UTF-8''Faktura_%C4%8D.pdf", "Faktura_č.pdf")]
    [TestCase("attachment; filename=\"prihlaska.pdf\"", "prihlaska.pdf")]
    [TestCase(null, "zaloha.pdf")]
    public async Task DownloadFileAsync_SavesTheBytesUnderTheServerOrFallbackName(string? contentDisposition, string expectedName)
    {
        RespondWithFile(contentDisposition);

        var result = await _sut.DownloadFileAsync("api/invoices/1/pdf", "zaloha.pdf");

        var saved = SavedFile();
        Assert.Multiple(() =>
        {
            Assert.That(result, Is.True);
            Assert.That(_api.Requests.Single().Method, Is.EqualTo(HttpMethod.Get));
            Assert.That(_api.Requests.Single().Uri!.AbsolutePath, Is.EqualTo("/api/invoices/1/pdf"));
            Assert.That(saved, Is.EqualTo((expectedName, "application/pdf", Pdf)));
        });
    }

    [Test]
    public async Task DownloadFileAsync_NoContentType_SavesAsOctetStream()
    {
        RespondWithFile("attachment; filename=\"export.bin\"", contentType: null);

        await _sut.DownloadFileAsync("api/export", "export.bin");

        Assert.That(SavedFile().ContentType, Is.EqualTo("application/octet-stream"));
    }

    [Test]
    public async Task DownloadFilePostAsync_PostsTheBodyAsJson_AndSavesTheFile()
    {
        RespondWithFile("attachment; filename=\"faktury.zip\"", "application/zip");

        await _sut.DownloadFilePostAsync("api/invoices/batch", new { ApplicationIds = new[] { 1, 2 } }, "faktury.zip");

        var request = _api.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(request.Method, Is.EqualTo(HttpMethod.Post));
            Assert.That(request.ContentType, Is.EqualTo("application/json"));
            Assert.That(JsonDocument.Parse(request.Body!).RootElement.GetProperty("applicationIds").GetArrayLength(), Is.EqualTo(2));
            Assert.That(SavedFile(), Is.EqualTo(("faktury.zip", "application/zip", Pdf)));
        });
    }

    // The caller shows the server's Czech message (ApiErrorHandler reads it from ResponseBody); nothing is saved.
    [Test]
    public async Task Download_ErrorStatus_ThrowsWithStatusAndBody_AndSavesNothing()
    {
        _api.Respond(HttpStatusCode.Forbidden, "{\"error\":\"K faktuře nemáte přístup.\"}");

        var exception = await Assert.ThrowsAsync<FileDownloadException>(() => _sut.DownloadFileAsync("api/invoices/1/pdf", "faktura.pdf"));

        Assert.Multiple(() =>
        {
            Assert.That(exception!.StatusCode, Is.EqualTo(403));
            Assert.That(exception.ResponseBody, Is.EqualTo("{\"error\":\"K faktuře nemáte přístup.\"}"));
            Assert.That(_ctx.JSInterop.Invocations, Is.Empty);
        });
    }
}
