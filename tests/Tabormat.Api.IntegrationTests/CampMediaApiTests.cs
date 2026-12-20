using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Api.IntegrationTests;

public class CampMediaApiTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void Start() => _factory = new TabormatApiFactory();

    [OneTimeTearDown]
    public void Stop() => _factory.Dispose();

    private static MultipartFormDataContent Image(int width = 2) =>
        new() { { new ByteArrayContent(TestImages.Png(width, 2)), "file", "foto.png" } };

    private static async Task<CampMediaResponse> MediaAsync(HttpResponseMessage response)
    {
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<CampMediaResponse>())!;
    }

    [Test]
    public async Task ConcurrentAdds_ToNinePhotos_OnlyOneTakesTheLastSlot()
    {
        var org = await _factory.RegisterReadyOrganizerAsync();
        var id = await org.CreateCampAsync();
        var url = $"/api/camps/{id}";
        for (var i = 0; i < 9; i++)
            await MediaAsync(await org.Client.PostAsync($"{url}/photos", Image()));

        var responses = await Task.WhenAll(org.Client.PostAsync($"{url}/photos", Image()), org.Client.PostAsync($"{url}/photos", Image()));
        Assert.That(responses.Select(r => r.StatusCode), Is.EquivalentTo(new[] { HttpStatusCode.OK, HttpStatusCode.BadRequest }));
        var detail = (await _factory.CreateClient().GetFromJsonAsync<CampDetailResponse>(url))!;
        Assert.That(detail.Media.Photos, Has.Count.EqualTo(10));
        Assert.That(detail.Media.Photos.Single(p => p.IsCover), Is.SameAs(detail.Media.Photos[0]));
        Assert.That(Directory.GetFiles(Path.Combine(_factory.UploadsPath, "photos", id.ToString())), Has.Length.EqualTo(10));
    }

    [Test]
    public async Task GalleryAndPoster_ReplaceRemoveAndDeleteCamp_AnonymousDownloadsRespectCurrentReferences()
    {
        var org = await _factory.RegisterReadyOrganizerAsync();
        var id = await org.CreateCampAsync();
        var url = $"/api/camps/{id}";
        using var visitor = _factory.CreateClient();
        var first = (await MediaAsync(await org.Client.PostAsync($"{url}/photos", Image()))).Photos.Single();
        var second = (await MediaAsync(await org.Client.PostAsync($"{url}/photos", Image(3)))).Photos.Last();
        var cover = await MediaAsync(await org.Client.PutAsync($"{url}/photos/{second.Id}/cover", null));
        Assert.That(cover.Photos.Single(p => p.IsCover).Id, Is.EqualTo(second.Id));
        Assert.That(await visitor.GetByteArrayAsync($"{url}/photo"), Is.EqualTo(await visitor.GetByteArrayAsync(second.Url)));
        var replaced = await MediaAsync(await org.Client.PutAsync($"{url}/photos/{second.Id}", Image(4)));
        Assert.That(replaced.Photos.Select(p => p.Id), Is.EqualTo(new[] { first.Id, second.Id }));
        Assert.That(replaced.Photos.Last().Url, Is.Not.EqualTo(second.Url));
        Assert.That(Directory.GetFiles(Path.Combine(_factory.UploadsPath, "photos", id.ToString())), Has.Length.EqualTo(2));
        var remaining = await MediaAsync(await org.Client.DeleteAsync($"{url}/photos/{second.Id}"));
        Assert.That(remaining.Photos.Single().IsCover, Is.True);
        Assert.That((await visitor.GetAsync(second.Url)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

        using var pdf = new MultipartFormDataContent { { new ByteArrayContent("%PDF-1.4 example"u8.ToArray()), "file", "plakat.pdf" } };
        var poster = await MediaAsync(await org.Client.PutAsync($"{url}/custom-poster", pdf));
        using var download = await visitor.GetAsync(poster.CustomPosterUrl);
        Assert.That(download.Content.Headers.ContentDisposition?.DispositionType, Is.EqualTo("attachment"));
        Assert.That(download.Headers.GetValues("X-Content-Type-Options"), Does.Contain("nosniff"));
        Assert.That(download.Headers.CacheControl?.NoStore, Is.True);
        var image = await MediaAsync(await org.Client.PutAsync($"{url}/custom-poster", Image()));
        Assert.That(image.IsPdf, Is.False);
        Assert.That((await visitor.GetAsync(image.CustomPosterUrl)).Content.Headers.ContentType?.MediaType, Is.EqualTo("image/png"));
        Assert.That(Directory.GetFiles(Path.Combine(_factory.UploadsPath, "posters", id.ToString())), Has.Length.EqualTo(1));
        await MediaAsync(await org.Client.DeleteAsync($"{url}/custom-poster"));
        Assert.That((await visitor.GetAsync(image.CustomPosterUrl)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        await MediaAsync(await org.Client.PutAsync($"{url}/custom-poster", Image()));
        Assert.That((await org.Client.DeleteAsync(url)).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        foreach (var path in new[] { first.Url, $"{url}/photo", $"{url}/custom-poster" })
            Assert.That((await visitor.GetAsync(path)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound), path);
    }

    [Test]
    public async Task FailedDatabaseWrite_KeepsTheOriginalFileAndDiscardsTheReplacement()
    {
        var org = await _factory.RegisterReadyOrganizerAsync();
        var id = await org.CreateCampAsync();
        var photo = (await MediaAsync(await org.Client.PostAsync($"/api/camps/{id}/photos", Image()))).Photos.Single();
        var directory = Path.Combine(_factory.UploadsPath, "photos", id.ToString());
        var original = Directory.GetFiles(directory).Single();
        using var visitor = _factory.CreateClient();
        var bytes = await visitor.GetByteArrayAsync(photo.Url);
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TabormatDbContext>();
            // Fail the same SaveChanges with a foreign key violation, without changing the shared database schema.
            db.CampPhotos.Add(new CampPhoto { CampId = Guid.NewGuid(), FilePath = "invalid" });
            var service = scope.ServiceProvider.GetRequiredService<ICampPhotoService>();
            using var stream = new MemoryStream(TestImages.Png(4, 4));
            await Assert.ThrowsAsync<DbUpdateException>(() => service.ChangeAsync(id, new Caller(org.UserId, false),
                CampMediaChange.ReplacePhoto, photo.Id, new CampMediaUpload("new.png", stream, stream.Length), default));
        }
        Assert.That(Directory.GetFiles(directory), Is.EqualTo(new[] { original }));
        Assert.That(await visitor.GetByteArrayAsync(photo.Url), Is.EqualTo(bytes));
    }

    [Test]
    public async Task RemovingLastPhoto_ClearsCoverAndDeletesFile()
    {
        var org = await _factory.RegisterReadyOrganizerAsync();
        var id = await org.CreateCampAsync();
        var url = $"/api/camps/{id}";
        var first = (await MediaAsync(await org.Client.PostAsync($"{url}/photos", Image()))).Photos.Single();
        await MediaAsync(await org.Client.DeleteAsync($"{url}/photos/{first.Id}"));
        await _factory.WithDbAsync(async db =>
        {
            Assert.That((await db.Camps.SingleAsync(c => c.Id == id)).PhotoPath, Is.Null);
            Assert.That(await db.CampPhotos.AnyAsync(p => p.CampId == id), Is.False);
        });
        Assert.That(Directory.GetFiles(Path.Combine(_factory.UploadsPath, "photos", id.ToString())), Is.Empty);
    }
}
