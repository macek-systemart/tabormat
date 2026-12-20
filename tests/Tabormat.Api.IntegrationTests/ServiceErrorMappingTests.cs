using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Interfaces;

namespace Tabormat.Api.IntegrationTests;

// Audit A6 (B-038): the controllers answered every status code of a service they did not list with 400 (a service that
// says 503 or 409 looked like the client's fault), and a 403 as Forbid() without a body. ServiceResults.ServiceError passes
// the code through with { "error" }. The service behind the anonymous GET api/camps/{id}/photo is replaced by a stub
// that refuses with the code of the test case; that action used to know only 404.
public class ServiceErrorMappingTests
{
    private const string Message = "Služba odmítla požadavek.";

    private readonly RefusingCampPhotoService _photos = new();
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory(configureServices: services =>
    {
        services.RemoveAll<ICampPhotoService>();
        services.AddSingleton<ICampPhotoService>(_photos);
    });

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private async Task<HttpResponseMessage> GetPhotoRefusedWithAsync(int statusCode)
    {
        _photos.StatusCode = statusCode;
        return await _factory.CreateClient().GetAsync($"/api/camps/{Guid.NewGuid()}/photo");
    }

    [TestCase(400)]
    [TestCase(403)]
    [TestCase(404)]
    [TestCase(409)]
    [TestCase(418)]
    [TestCase(422)]
    [TestCase(500)]
    [TestCase(503)]
    public async Task ServiceRefusal_KeepsItsStatusCode_WithTheErrorBody(int statusCode)
    {
        var response = await GetPhotoRefusedWithAsync(statusCode);

        Assert.That((int)response.StatusCode, Is.EqualTo(statusCode), await response.Content.ReadAsStringAsync());
        Assert.That(await response.ErrorAsync(), Is.EqualTo(Message));
    }

    // A service that returns no result with a success (or any non-error) code has a bug: a server error, never 400 or 200.
    [TestCase(200)]
    [TestCase(204)]
    [TestCase(302)]
    [TestCase(0)]
    public async Task NoResultWithANonErrorCode_IsAServerError(int statusCode)
    {
        var response = await GetPhotoRefusedWithAsync(statusCode);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.InternalServerError), await response.Content.ReadAsStringAsync());
        Assert.That(await response.ErrorAsync(), Is.EqualTo(Message));
    }

    private sealed class RefusingCampPhotoService : ICampPhotoService
    {
        public int StatusCode { get; set; }

        public Task<(string? PhotoUrl, string? Error, int StatusCode)> UploadPhotoAsync(
            Guid campId, Guid userId, bool isAdmin, string fileName, Stream fileStream, long fileSizeBytes,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<(Tabormat.Shared.DTOs.CampMediaResponse? Media, string? Error, int StatusCode)> ChangeAsync(
            Guid campId, Tabormat.Application.Authorization.Caller caller, CampMediaChange change, Guid? photoId,
            CampMediaUpload? file, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<(byte[]? FileBytes, string? ContentType, string? Error, int StatusCode)> GetPhotoAsync(
            Guid campId, CancellationToken cancellationToken = default, Guid? photoId = null, bool poster = false) =>
            Task.FromResult<(byte[]?, string?, string?, int)>((null, null, Message, StatusCode));
    }
}
