using System.Net;
using System.Net.Http.Headers;
using SkiaSharp;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Api.IntegrationTests;

// Audit B7: the camp photo and the organizer logo accepted any bytes with an image extension (a PDF named x.png) and
// served them publicly with an image content type. D-057: the image is decoded and stored again without metadata
// (EXIF with the GPS position of a phone photo); D-072: a larger one is scaled down, only a giant canvas is refused.
public class ImageUploadContentTests
{
    private static readonly byte[] Png = TestImages.Png(2, 2);
    private static readonly byte[] Pdf = "%PDF-1.4 posudek"u8.ToArray();

    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory(new Dictionary<string, string?>
    {
        ["FileStorage:BasePath"] = Path.Combine(Path.GetTempPath(), "tabormat-it-uploads"),
    });

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private static MultipartFormDataContent Form(string fileName, byte[] bytes, string contentType = "image/png")
    {
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        return new MultipartFormDataContent { { file, "file", fileName } };
    }

    [Test]
    public async Task CampPhoto_PdfNamedPng_IsRefused_AndThePreviousPhotoStaysPublic()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateCampAsync();
        var url = $"/api/camps/{campId}/photo";
        await CampFlow.EnsureAsync(await organizer.Client.PostAsync(url, Form("tabor.png", Png)), HttpStatusCode.OK, "upload photo");
        var previous = await _factory.CreateClient().GetByteArrayAsync(url);

        var forged = await organizer.Client.PostAsync(url, Form("padelek.png", Pdf));

        Assert.That(forged.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await forged.Content.ReadAsStringAsync(), Does.Contain("Obsah souboru neodpovídá jeho příponě 'png'."));
        var served = await _factory.CreateClient().GetAsync(url);
        Assert.That(served.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await served.Content.ReadAsByteArrayAsync(), Is.EqualTo(previous));
    }

    [Test]
    public async Task OrganizerLogo_PdfNamedPng_IsRefused_AndThePreviousLogoStaysPublic()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var url = $"/api/organizers/{organizer.OrganizerId}/logo";
        await CampFlow.EnsureAsync(await organizer.Client.PostAsync(url, Form("logo.png", Png)), HttpStatusCode.OK, "upload logo");
        var previous = await _factory.CreateClient().GetByteArrayAsync(url);

        var forged = await organizer.Client.PostAsync(url, Form("padelek.png", Pdf));

        Assert.That(forged.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await forged.Content.ReadAsStringAsync(), Does.Contain("Obsah souboru neodpovídá jeho příponě 'png'."));
        var served = await _factory.CreateClient().GetAsync(url);
        Assert.That(served.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await served.Content.ReadAsByteArrayAsync(), Is.EqualTo(previous));
    }

    // The public photo of a camp must not tell where and with what it was taken.
    [Test]
    public async Task CampPhoto_JpegWithExifAndGps_IsServedWithoutMetadata_AndUpright()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateCampAsync();
        var url = $"/api/camps/{campId}/photo";
        var upload = TestImages.JpegWithExif(40, 20, orientation: 6);
        Assert.That(TestImages.Contains(upload, TestImages.ExifDeviceMarker), Is.True, "control: the upload carries EXIF");

        await CampFlow.EnsureAsync(await organizer.Client.PostAsync(url, Form("tabor.jpg", upload, "image/jpeg")), HttpStatusCode.OK, "upload photo");

        var served = await _factory.CreateClient().GetAsync(url);
        Assert.That(served.Content.Headers.ContentType?.MediaType, Is.EqualTo("image/jpeg"));
        var bytes = await served.Content.ReadAsByteArrayAsync();
        Assert.Multiple(() =>
        {
            Assert.That(TestImages.JpegMarkers(bytes), Has.None.EqualTo((byte)0xE1), "no APP1 (EXIF / XMP) segment");
            Assert.That(TestImages.Contains(bytes, "Exif"), Is.False);
            Assert.That(TestImages.Contains(bytes, TestImages.ExifDeviceMarker), Is.False);
        });
        var decoded = TestImages.Decode(bytes);
        using (decoded.Pixels)
        {
            Assert.That((decoded.Format, decoded.Width, decoded.Height), Is.EqualTo((SKEncodedImageFormat.Jpeg, 20, 40)),
                "the orientation tag is applied to the pixels before it is dropped");
        }
    }

    // D-072: a 12 Mpx phone photo is not refused but stored with its longer edge at 2560 px, still without metadata.
    [Test]
    public async Task CampPhoto_PhonePhoto_IsServedScaledDownWithoutMetadata()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateCampAsync();
        var url = $"/api/camps/{campId}/photo";
        var upload = TestImages.JpegWithExif(4032, 3024);

        await CampFlow.EnsureAsync(await organizer.Client.PostAsync(url, Form("IMG_0001.jpg", upload, "image/jpeg")), HttpStatusCode.OK, "upload photo");

        var bytes = await _factory.CreateClient().GetByteArrayAsync(url);
        Assert.That(TestImages.JpegMarkers(bytes), Has.None.EqualTo((byte)0xE1), "no APP1 (EXIF / XMP) segment");
        var decoded = TestImages.Decode(bytes);
        using (decoded.Pixels)
        {
            Assert.That((decoded.Format, decoded.Width, decoded.Height), Is.EqualTo((SKEncodedImageFormat.Jpeg, 2560, 1920)));
        }
    }

    // D-072: a logo is stored with its longer edge at 1024 px (3000 × 1000 → 1024 × 341), a PNG stays a PNG.
    [Test]
    public async Task OrganizerLogo_WideLogo_IsServedScaledDownTo1024px()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var url = $"/api/organizers/{organizer.OrganizerId}/logo";

        await CampFlow.EnsureAsync(await organizer.Client.PostAsync(url, Form("banner.png", TestImages.Png(3000, 1000))), HttpStatusCode.OK, "upload logo");

        var decoded = TestImages.Decode(await _factory.CreateClient().GetByteArrayAsync(url));
        using (decoded.Pixels)
        {
            Assert.That((decoded.Format, decoded.Width, decoded.Height), Is.EqualTo((SKEncodedImageFormat.Png, 1024, 341)));
        }
    }

    // A canvas that could exhaust the memory when decoded (over 12 000 px on a side or 50 Mpx) is refused from its header.
    [Test]
    public async Task OrganizerLogo_DecompressionBomb_IsRefusedWithTheReason()
    {
        var organizer = await _factory.RegisterOrganizerAsync();

        var response = await organizer.Client.PostAsync($"/api/organizers/{organizer.OrganizerId}/logo",
            Form("banner.png", TestImages.PngClaiming(13_000, 10)));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await response.Content.ReadAsStringAsync(),
            Does.Contain("Obrázek je příliš velký (13000 × 10 px). Nahrajte obrázek nejvýš 12 000 px na delší straně a nejvýš 50 Mpx."));
        Assert.That((await _factory.CreateClient().GetAsync($"/api/organizers/{organizer.OrganizerId}/logo")).StatusCode,
            Is.EqualTo(HttpStatusCode.NotFound), "nothing was stored");
    }

    [Test]
    public async Task CampPhoto_SignatureWithoutImage_IsRefusedAsUndecodable()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateCampAsync();

        var response = await organizer.Client.PostAsync($"/api/camps/{campId}/photo",
            Form("tabor.png", [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x01, 0x02]));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await response.Content.ReadAsStringAsync(),
            Does.Contain("Obrázek se nepodařilo načíst. Nahrajte platný obrázek JPG nebo PNG."));
    }
}
