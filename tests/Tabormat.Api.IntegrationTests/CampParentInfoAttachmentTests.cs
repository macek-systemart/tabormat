using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

public class CampParentInfoAttachmentTests
{
    [Test]
    public async Task PrivateFiles_RequireALiveSiblingAtEveryRead_AndDeletionRemovesTheStoredBytes()
    {
        using var factory = new TabormatApiFactory();
        var organizer = await factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var parent = await factory.RegisterParentAsync();
        var closed = await factory.SeedApprovedApplicationAsync(campId, parent, ApplicationStatus.Cancelled);
        var path = $"/api/camps/{campId}/parent-info";
        var bytes = "%PDF-1.4 program"u8.ToArray();
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("text/html");
        form.Add(file, "file", "program.pdf");
        var upload = await organizer.Client.PostAsync($"{path}/attachments", form);
        Assert.That(upload.StatusCode, Is.EqualTo(HttpStatusCode.Created), await upload.Content.ReadAsStringAsync());
        var id = (await upload.Content.ReadFromJsonAsync<CampParentInfoAttachmentResponse>())!.Id;
        var fileUrl = $"{path}/attachments/{id}";
        var stored = await factory.WithDbAsync(db => db.CampParentInfoAttachments.Where(f => f.Id == id).Select(f => f.StoragePath).SingleAsync());
        var diskPath = Path.Combine(factory.UploadsPath, stored);
        Assert.That(await File.ReadAllBytesAsync(diskPath), Is.EqualTo(bytes));
        Assert.That((await parent.Client.GetAsync(fileUrl)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

        var sibling = await factory.SeedApprovedApplicationAsync(campId, parent, ApplicationStatus.PendingCompletion);
        var detail = await parent.Client.GetFromJsonAsync<ApplicationDetailResponse>($"/api/applications/{closed}");
        Assert.That(detail!.CanReadParentInfo, Is.True);
        var info = await parent.Client.GetFromJsonAsync<CampParentInfoResponse>(path);
        Assert.That(info!.Html, Is.Null);
        Assert.That(info.Attachments.Single().Id, Is.EqualTo(id));
        var download = await parent.Client.GetAsync(fileUrl);
        Assert.That(download.Content.Headers.ContentType!.MediaType, Is.EqualTo("application/pdf"));
        Assert.That(download.Content.Headers.ContentDisposition!.DispositionType, Is.EqualTo("attachment"));
        Assert.That(download.Headers.CacheControl!.NoStore, Is.True);
        Assert.That(await download.Content.ReadAsByteArrayAsync(), Is.EqualTo(bytes));

        var cancellation = await parent.Client.PostAsync($"/api/applications/{sibling}/cancel", null);
        Assert.That(cancellation.StatusCode, Is.EqualTo(HttpStatusCode.OK), await cancellation.Content.ReadAsStringAsync());
        Assert.That((await parent.Client.GetAsync(path)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That((await parent.Client.GetAsync(fileUrl)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That((await organizer.Client.DeleteAsync(fileUrl)).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        Assert.That(File.Exists(diskPath), Is.False);
        Assert.That((await organizer.Client.GetAsync(fileUrl)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }
}
