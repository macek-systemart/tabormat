using System.Buffers;
using SkiaSharp;
using Tabormat.Application.Settings;
using Tabormat.Infrastructure.Services;
using Tabormat.Tests.TestDoubles;
using Microsoft.Extensions.Options;

namespace Tabormat.Tests.Infrastructure;

/// <summary>
/// Soubory na disku pod dočasnou složkou úložiště (limit 5 MB). Fotka tábora a logo se ukládají dekódované a znovu
/// zakódované bez metadat (D-057), proto jejich testy nahrávají skutečné obrázky (<see cref="TestImages"/>); <c>Content</c>
/// a <c>PngContent</c> jsou jen signatury, dobré pro dokumenty a pro odmítnutí podle obsahu.
/// </summary>
[TestFixture]
public class LocalFileStorageServiceTests
{
    private const long FiveMegabytes = 5L * 1024 * 1024;
    private static readonly byte[] Content = [0xFF, 0xD8, 0xFF, 0x01];
    private static readonly byte[] PngContent = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x01];
    private static readonly byte[] PdfContent = "%PDF-1.4 not an image"u8.ToArray();
    private static readonly byte[] JpegImage = TestImages.Jpeg(8, 4);
    private static readonly byte[] PngImage = TestImages.Png(4, 4);
    private string _testRoot = null!;
    private string _testBasePath = null!;
    private LocalFileStorageService _service = null!;

    [SetUp]
    public void SetUp()
    {
        // Úložiště je podsložka unikátního kořene, takže i soubory „mimo úložiště“ v testech path traversal leží
        // v kořeni tohoto testu a souběžné běhy (víc worktree) si je navzájem nepřepíšou ani nesmažou.
        _testRoot = Path.Combine(Path.GetTempPath(), "tabormat_test_" + Guid.NewGuid());
        _testBasePath = Path.Combine(_testRoot, "storage");
        Directory.CreateDirectory(_testBasePath);
        _service = new LocalFileStorageService(Options.Create(new FileStorageSettings { BasePath = _testBasePath, MaxFileSizeMB = 5 }));
    }

    [Test]
    public async Task ConversationAttachments_ArePrivateAndPartialWritesAreRemoved()
    {
        var id = Guid.NewGuid();
        using var content = new MemoryStream(PdfContent);
        var path = await _service.SaveConversationAttachmentAsync(id, content);
        Assert.That(path, Does.StartWith($"conversation-files/{id}/"));
        Assert.That(Guid.TryParse(Path.GetFileName(path), out _), Is.True);
        Assert.That((await _service.GetFileAsync(path)).FileBytes, Is.EqualTo(PdfContent));
        using var broken = new MemoryStream(PdfContent);
        broken.Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => _service.SaveConversationAttachmentAsync(id, broken));
        Assert.That(Directory.GetFiles(_testBasePath, "*", SearchOption.AllDirectories), Has.Length.EqualTo(1));
        _service.DeleteApplicationFolders(id);
        Assert.That((await _service.GetFileAsync(path)).StatusCode, Is.EqualTo(404));
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_testRoot))
        {
            Directory.Delete(_testRoot, recursive: true);
        }
    }

    [Test]
    public async Task ParentInfoAttachments_HaveUniquePrivatePathsAndCanBeReadAndRemovedIndividually()
    {
        var campId = Guid.NewGuid();
        var path = await _service.SaveParentInfoAttachmentAsync(campId, new MemoryStream(PngImage));
        var second = await _service.SaveParentInfoAttachmentAsync(campId, new MemoryStream(PngImage));
        Assert.That(path, Does.StartWith($"parent-info/{campId}/"));
        Assert.That(second, Is.Not.EqualTo(path));
        Assert.That(await _service.DeleteFileAsync(path), Is.True);
        Assert.That((await _service.GetFileAsync(path)).StatusCode, Is.EqualTo(404));
        Assert.That((await _service.GetFileAsync(second)).FileBytes, Is.EqualTo(PngImage));
    }

    public delegate Task<(string? FilePath, string? Error, int StatusCode)> ImageUpload(
        LocalFileStorageService service, Guid ownerId, string fileName, Stream? stream, long size);

    private static readonly (string Label, ImageUpload Upload, string Folder, string StoredName)[] ImageUploadKinds =
    [
        ("logo pořadatele", (s, id, name, stream, size) => s.UploadLogoAsync(id, name, stream!, size), "logos", "logo"),
        ("fotka tábora", (s, id, name, stream, size) => s.UploadCampPhotoAsync(id, name, stream!, size), "photos", "photo"),
    ];

    private static IEnumerable<TestCaseData> ImageUploads() =>
        ImageUploadKinds.Select(k => new TestCaseData(k.Upload, k.Folder, k.StoredName).SetArgDisplayNames(k.Label));

    private static IEnumerable<TestCaseData> ImageUploadsWith(params (string FileName, string? Extension)[] files) =>
        from kind in ImageUploadKinds
        from file in files
        select new TestCaseData(kind.Upload, kind.Folder, kind.StoredName, file.FileName, file.Extension)
            .SetArgDisplayNames($"{kind.Label}: {file.FileName}");

    private static IEnumerable<TestCaseData> AllowedImages() =>
        ImageUploadsWith(("obrazek.jpg", ".jpg"), ("OBRAZEK.JPEG", ".jpeg"), ("obrazek.png", ".png"));

    // The image is stored encoded again in the format of its extension (D-057): a JPEG stays a JPEG, a PNG a PNG.
    [TestCaseSource(nameof(AllowedImages))]
    public async Task ImageUpload_AllowedType_IsStoredUnderTheOwnerWithAServerName(
        ImageUpload upload, string folder, string storedName, string fileName, string extension)
    {
        var ownerId = Guid.NewGuid();
        var isPng = extension == ".png";
        using var stream = new MemoryStream(isPng ? PngImage : JpegImage);

        var (filePath, error, statusCode) = await upload(_service, ownerId, fileName, stream, stream.Length);

        Assert.That((error, statusCode), Is.EqualTo(((string?)null, 200)));
        if (folder == "photos")
            Assert.That(filePath, Does.Match($"^photos/{ownerId}/[0-9a-f]{{32}}\\{extension}$"));
        else
            Assert.That(filePath, Is.EqualTo($"{folder}/{ownerId}/{storedName}{extension}"));
        var stored = TestImages.Decode(await File.ReadAllBytesAsync(Path.Combine(_testBasePath, filePath!)));
        using (stored.Pixels)
        {
            Assert.That((stored.Format, stored.Width, stored.Height),
                Is.EqualTo(isPng ? (SKEncodedImageFormat.Png, 4, 4) : (SKEncodedImageFormat.Jpeg, 8, 4)));
        }
    }

    // Audit B7: any bytes with an image extension were stored and served publicly (a PDF named x.png). The content has to
    // carry the signature of the extension.
    private static IEnumerable<TestCaseData> ContentOfAnotherType() =>
        from kind in ImageUploadKinds
        from file in new (string Name, byte[] Bytes)[]
        {
            ("obrazek.png", PdfContent),
            ("obrazek.jpg", PdfContent),
            ("obrazek.jpeg", PdfContent),
            ("obrazek.png", Content),
            ("obrazek.jpg", PngContent),
            ("obrazek.png", "<svg onload=alert(1)>"u8.ToArray()),
        }
        select new TestCaseData(kind.Upload, kind.Folder, kind.StoredName, file.Name, file.Bytes)
            .SetArgDisplayNames($"{kind.Label}: {file.Name} with the content of another type");

    [TestCaseSource(nameof(ContentOfAnotherType))]
    public async Task ImageUpload_ContentOfAnotherType_IsRejectedAndNothingIsStored(
        ImageUpload upload, string folder, string storedName, string fileName, byte[] bytes)
    {
        var ownerId = Guid.NewGuid();
        using var stream = new MemoryStream(bytes);

        var result = await upload(_service, ownerId, fileName, stream, stream.Length);

        var extension = Path.GetExtension(fileName).TrimStart('.');
        Assert.That(result, Is.EqualTo(((string?)null, (string?)$"Obsah souboru neodpovídá jeho příponě '{extension}'.", 400)));
        Assert.That(Directory.Exists(Path.Combine(_testBasePath, folder, ownerId.ToString())), Is.False);
    }

    // A refused upload must not cost the owner the image they already have.
    [TestCaseSource(nameof(ImageUploads))]
    public async Task ImageUpload_ContentOfAnotherType_KeepsThePreviousImage(ImageUpload upload, string folder, string storedName)
    {
        var ownerId = Guid.NewGuid();
        using var first = new MemoryStream(PngImage);
        using var forged = new MemoryStream(PdfContent);
        var (previousPath, _, _) = await upload(_service, ownerId, "puvodni.png", first, first.Length);
        var previous = await File.ReadAllBytesAsync(Path.Combine(_testBasePath, previousPath!));

        var rejected = await upload(_service, ownerId, "padelek.png", forged, forged.Length);

        Assert.That(rejected.StatusCode, Is.EqualTo(400));
        Assert.That(await File.ReadAllBytesAsync(Path.Combine(_testBasePath, previousPath!)), Is.EqualTo(previous));
    }

    [TestCaseSource(nameof(ImageUploads))]
    public async Task ImageUpload_ValidImage_IsStoredWholeAfterTheSignatureCheck(ImageUpload upload, string folder, string storedName)
    {
        var ownerId = Guid.NewGuid();
        using var stream = new MemoryStream(PngImage);

        var (filePath, _, _) = await upload(_service, ownerId, "obrazek.png", stream, stream.Length);

        // The check reads the header and rewinds the stream: the whole image is decoded, not one cut after the header.
        var stored = TestImages.Decode(await File.ReadAllBytesAsync(Path.Combine(_testBasePath, filePath!)));
        using (stored.Pixels)
        {
            Assert.That((stored.Width, stored.Height), Is.EqualTo((4, 4)));
            Assert.That(stored.Pixels.GetPixel(3, 3), Is.EqualTo(SKColors.Green));
        }
    }

    private static IEnumerable<TestCaseData> RejectedImages() =>
        ImageUploadsWith(("obrazek.gif", null), ("obrazek.bmp", null), ("obrazek", null));

    [TestCaseSource(nameof(RejectedImages))]
    public async Task ImageUpload_OtherType_IsRejected(ImageUpload upload, string folder, string storedName, string fileName, string? _)
    {
        using var stream = new MemoryStream(Content);

        var result = await upload(_service, Guid.NewGuid(), fileName, stream, stream.Length);

        Assert.That(result, Is.EqualTo(((string?)null, (string?)"Typ souboru není povolen. Povolené typy: .jpg, .jpeg, .png", 400)));
    }

    [TestCaseSource(nameof(ImageUploads))]
    public async Task ImageUpload_SizeLimit_AllowsExactly5MbAndRejectsMore(ImageUpload upload, string folder, string storedName)
    {
        using var atLimit = new MemoryStream(JpegImage);
        using var overLimit = new MemoryStream(JpegImage);

        var accepted = await upload(_service, Guid.NewGuid(), "obrazek.jpg", atLimit, FiveMegabytes);
        var rejected = await upload(_service, Guid.NewGuid(), "obrazek.jpg", overLimit, FiveMegabytes + 1);

        Assert.That(accepted.StatusCode, Is.EqualTo(200));
        Assert.That(rejected, Is.EqualTo(((string?)null, (string?)"Soubor překračuje maximální povolenou velikost 5 MB.", 400)));
    }

    [TestCaseSource(nameof(ImageUploads))]
    public async Task ImageUpload_MissingNameOrContent_IsRejected(ImageUpload upload, string folder, string storedName)
    {
        using var stream = new MemoryStream(Content);

        var withoutName = await upload(_service, Guid.NewGuid(), " ", stream, stream.Length);
        var withoutStream = await upload(_service, Guid.NewGuid(), "obrazek.jpg", null, 0);

        Assert.That(withoutName, Is.EqualTo(((string?)null, (string?)"Název souboru je povinný.", 400)));
        Assert.That(withoutStream, Is.EqualTo(((string?)null, (string?)"Soubor je prázdný.", 400)));
    }

    // Nový obrázek nahradí předchozí i s jinou příponou (na disku zůstane jen jeden).
    [TestCaseSource(nameof(ImageUploads))]
    public async Task ImageUpload_ReplacesOnlyLogos_AndKeepsGalleryPhotosUntilCommit(ImageUpload upload, string folder, string storedName)
    {
        var ownerId = Guid.NewGuid();
        using var first = new MemoryStream(JpegImage);
        using var second = new MemoryStream(PngImage);
        await upload(_service, ownerId, "prvni.jpg", first, first.Length);

        await upload(_service, ownerId, "druhy.png", second, second.Length);

        var files = Directory.GetFiles(Path.Combine(_testBasePath, folder, ownerId.ToString())).Select(Path.GetFileName);
        if (folder == "photos")
            Assert.That(files.Select(Path.GetExtension), Is.EquivalentTo(new[] { ".jpg", ".png" }));
        else
            Assert.That(files, Is.EqualTo(new[] { $"{storedName}.png" }));
    }

    // ---- D-057: the public image is decoded and stored again without metadata ---------------------------------------

    private static async Task<byte[]> UploadAndReadAsync(
        LocalFileStorageService service, string basePath, ImageUpload upload, string fileName, byte[] content)
    {
        using var stream = new MemoryStream(content);
        var (filePath, error, statusCode) = await upload(service, Guid.NewGuid(), fileName, stream, stream.Length);
        Assert.That((error, statusCode), Is.EqualTo(((string?)null, 200)));
        return await File.ReadAllBytesAsync(Path.Combine(basePath, filePath!));
    }

    [TestCaseSource(nameof(ImageUploads))]
    public async Task ImageUpload_JpegWithExifAndGps_IsStoredWithoutAnyMetadata(ImageUpload upload, string folder, string storedName)
    {
        var withExif = TestImages.JpegWithExif(8, 4);
        // Control: the upload carries the EXIF block with the device and the GPS position.
        Assert.That(TestImages.JpegMarkers(withExif), Does.Contain((byte)0xE1));
        Assert.That(TestImages.Contains(withExif, "Exif") && TestImages.Contains(withExif, TestImages.ExifDeviceMarker), Is.True);

        var stored = await UploadAndReadAsync(_service, _testBasePath, upload, "dovolena.jpg", withExif);

        Assert.Multiple(() =>
        {
            // No APP1 (EXIF, XMP), APP2 (ICC), APP13 (IPTC) nor a comment (COM) survives.
            Assert.That(TestImages.JpegMarkers(stored), Has.None.AnyOf((byte)0xE1, (byte)0xE2, (byte)0xED, (byte)0xFE));
            Assert.That(TestImages.Contains(stored, "Exif"), Is.False);
            Assert.That(TestImages.Contains(stored, TestImages.ExifDeviceMarker), Is.False);
        });
        var decoded = TestImages.Decode(stored);
        using (decoded.Pixels)
        {
            Assert.That((decoded.Format, decoded.Width, decoded.Height), Is.EqualTo((SKEncodedImageFormat.Jpeg, 8, 4)));
        }
    }

    [TestCaseSource(nameof(ImageUploads))]
    public async Task ImageUpload_PngWithTextChunk_IsStoredWithoutIt(ImageUpload upload, string folder, string storedName)
    {
        var withText = TestImages.PngWithTextChunk(4, 4);
        Assert.That(TestImages.PngChunks(withText), Does.Contain("tEXt"), "control: the upload carries a text chunk");

        var stored = await UploadAndReadAsync(_service, _testBasePath, upload, "logo.png", withText);

        Assert.That(TestImages.PngChunks(stored), Has.None.AnyOf("tEXt", "iTXt", "zTXt", "eXIf", "iCCP", "tIME"));
        Assert.That(TestImages.Contains(stored, TestImages.ExifDeviceMarker), Is.False);
    }

    // A logo on a transparent background stays transparent: PNG is stored as PNG with its alpha channel.
    [TestCaseSource(nameof(ImageUploads))]
    public async Task ImageUpload_PngTransparency_IsKept(ImageUpload upload, string folder, string storedName)
    {
        var stored = await UploadAndReadAsync(_service, _testBasePath, upload, "logo.png", TestImages.PngWithTransparency());

        var decoded = TestImages.Decode(stored);
        using (decoded.Pixels)
        {
            var transparent = decoded.Pixels.GetPixel(0, 0);
            var halfRed = decoded.Pixels.GetPixel(1, 0);
            var green = decoded.Pixels.GetPixel(2, 0);
            Assert.Multiple(() =>
            {
                Assert.That(decoded.Format, Is.EqualTo(SKEncodedImageFormat.Png));
                Assert.That(transparent.Alpha, Is.EqualTo(0));
                Assert.That(halfRed.Alpha, Is.EqualTo(128));
                Assert.That(halfRed.Red, Is.InRange(253, 255), "the colour of a half transparent pixel survives (premultiplied rounding at most)");
                Assert.That((halfRed.Green, halfRed.Blue), Is.EqualTo(((byte)0, (byte)0)));
                Assert.That(green, Is.EqualTo(new SKColor(0, 255, 0, 255)));
            });
        }
    }

    // The EXIF orientation goes away with the metadata, so it is applied to the pixels: a 40×20 photo (left half red,
    // right half blue) tagged "turn by 90° clockwise" is stored 20×40 with the red half on top.
    [TestCase((ushort)1, 40, 20, "red left", TestName = "ImageUpload_ExifOrientation_1_StaysAsItIs")]
    [TestCase((ushort)3, 40, 20, "red right", TestName = "ImageUpload_ExifOrientation_3_IsTurnedBy180")]
    [TestCase((ushort)6, 20, 40, "red top", TestName = "ImageUpload_ExifOrientation_6_IsTurnedClockwise")]
    [TestCase((ushort)8, 20, 40, "red bottom", TestName = "ImageUpload_ExifOrientation_8_IsTurnedCounterClockwise")]
    public async Task ImageUpload_ExifOrientation_IsAppliedToThePixels(ushort orientation, int width, int height, string redAt)
    {
        var stored = await UploadAndReadAsync(_service, _testBasePath, ImageUploadKinds[1].Upload, "foto.jpg",
            TestImages.JpegWithExif(40, 20, orientation));

        var decoded = TestImages.Decode(stored);
        using (decoded.Pixels)
        {
            var (redX, redY, blueX, blueY) = redAt switch
            {
                "red left" => (10, 10, 30, 10),
                "red right" => (30, 10, 10, 10),
                "red top" => (10, 10, 10, 30),
                _ => (10, 30, 10, 10),
            };
            var red = decoded.Pixels.GetPixel(redX, redY);
            var blue = decoded.Pixels.GetPixel(blueX, blueY);
            Assert.Multiple(() =>
            {
                Assert.That((decoded.Width, decoded.Height), Is.EqualTo((width, height)));
                Assert.That(red.Red > 200 && red.Blue < 60, Is.True, $"red expected at {redX},{redY}, got {red}");
                Assert.That(blue.Blue > 200 && blue.Red < 60, Is.True, $"blue expected at {blueX},{blueY}, got {blue}");
            });
        }
    }

    // ---- D-072: a larger image is scaled down to the longer edge of its use, a smaller one keeps its size ----------

    private static ImageUpload Logo => ImageUploadKinds[0].Upload;
    private static ImageUpload Photo => ImageUploadKinds[1].Upload;

    // A 12 Mpx phone photo (left half red, right half blue) with EXIF, built once.
    private static readonly Lazy<byte[]> PhonePhoto = new(() => TestImages.JpegWithExif(4032, 3024));
    // The same photo taken upright: stored 4032×3024 with the orientation "turn by 90° clockwise", as phones save it.
    private static readonly Lazy<byte[]> PhonePhotoUpright = new(() => TestImages.JpegWithExif(4032, 3024, orientation: 6));

    private static TestCaseData Image(string label, ImageUpload upload, string fileName, Func<byte[]> bytes, int width, int height) =>
        new TestCaseData(upload, fileName, bytes, width, height).SetArgDisplayNames(label);

    // Photo 2560 px and logo 1024 px on the longer edge, the shorter edge in proportion (rounded half away from zero, at
    // least 1 px); an image that fits is not enlarged. 12 000 px on a side is the most a canvas may have (D-072).
    private static IEnumerable<TestCaseData> FittedImages() =>
    [
        Image("fotka tábora: JPEG 4032×3024 → 2560×1920", Photo, "IMG_0001.jpg", () => PhonePhoto.Value, 2560, 1920),
        Image("logo pořadatele: JPEG 4032×3024 → 1024×768", Logo, "IMG_0001.jpg", () => PhonePhoto.Value, 1024, 768),
        Image("fotka tábora: JPEG 3024×4032 → 1920×2560", Photo, "na-vysku.jpg", () => TestImages.Jpeg(3024, 4032), 1920, 2560),
        Image("logo pořadatele: PNG 3000×1000 → 1024×341", Logo, "logo.png", () => TestImages.Png(3000, 1000), 1024, 341),
        Image("fotka tábora: PNG 3000×1000 → 2560×853", Photo, "pruh.png", () => TestImages.Png(3000, 1000), 2560, 853),
        Image("fotka tábora: PNG 4000×1 → 2560×1", Photo, "pruh.png", () => TestImages.Png(4000, 1), 2560, 1),
        Image("logo pořadatele: PNG 4000×1 → 1024×1", Logo, "pruh.png", () => TestImages.Png(4000, 1), 1024, 1),
        Image("fotka tábora: PNG 12000×1 → 2560×1", Photo, "pruh.png", () => TestImages.Png(12_000, 1), 2560, 1),
        Image("logo pořadatele: PNG 1×12000 → 1×1024", Logo, "pruh.png", () => TestImages.Png(1, 12_000), 1, 1024),
        Image("fotka tábora: JPEG 2560×1920 zůstane", Photo, "foto.jpg", () => TestImages.Jpeg(2560, 1920), 2560, 1920),
        Image("fotka tábora: PNG 1024×2000 zůstane", Photo, "foto.png", () => TestImages.Png(1024, 2000), 1024, 2000),
        Image("logo pořadatele: PNG 1024×1024 zůstane", Logo, "logo.png", () => TestImages.Png(1024, 1024), 1024, 1024),
        Image("logo pořadatele: JPEG 800×600 zůstane", Logo, "logo.jpg", () => TestImages.Jpeg(800, 600), 800, 600),
    ];

    [TestCaseSource(nameof(FittedImages))]
    public async Task ImageUpload_IsStoredWithinTheLongerEdgeOfItsUse_AndNeverEnlarged(
        ImageUpload upload, string fileName, Func<byte[]> bytes, int width, int height)
    {
        var stored = await UploadAndReadAsync(_service, _testBasePath, upload, fileName, bytes());

        var decoded = TestImages.Decode(stored);
        using (decoded.Pixels)
        {
            var format = fileName.EndsWith(".png", StringComparison.Ordinal) ? SKEncodedImageFormat.Png : SKEncodedImageFormat.Jpeg;
            Assert.That((decoded.Format, decoded.Width, decoded.Height), Is.EqualTo((format, width, height)));
        }
    }

    private static IEnumerable<TestCaseData> PhonePhotos() =>
    [
        Image("fotka tábora: 4032×3024", Photo, "IMG_0001.jpg", () => PhonePhoto.Value, 2560, 1920),
        Image("logo pořadatele: 4032×3024", Logo, "IMG_0001.jpg", () => PhonePhoto.Value, 1024, 768),
        Image("fotka tábora: 4032×3024 s orientací 6", Photo, "IMG_0002.jpg", () => PhonePhotoUpright.Value, 1920, 2560),
        Image("logo pořadatele: 4032×3024 s orientací 6", Logo, "IMG_0002.jpg", () => PhonePhotoUpright.Value, 768, 1024),
    ];

    // The photo a phone takes: scaled down, without the EXIF block, the picture itself intact (red half left, or on top
    // once the orientation is applied).
    [TestCaseSource(nameof(PhonePhotos))]
    public async Task ImageUpload_PhonePhoto_IsStoredScaledDownUprightAndWithoutExif(
        ImageUpload upload, string fileName, Func<byte[]> bytes, int width, int height)
    {
        var photo = bytes();
        Assert.That(TestImages.Contains(photo, TestImages.ExifDeviceMarker), Is.True, "control: the upload carries EXIF");

        var stored = await UploadAndReadAsync(_service, _testBasePath, upload, fileName, photo);

        Assert.That(TestImages.JpegMarkers(stored), Has.None.AnyOf((byte)0xE1, (byte)0xE2, (byte)0xED, (byte)0xFE));
        Assert.That(TestImages.Contains(stored, TestImages.ExifDeviceMarker), Is.False);
        var decoded = TestImages.Decode(stored);
        using (decoded.Pixels)
        {
            var landscape = width > height;
            var red = landscape ? decoded.Pixels.GetPixel(width / 4, height / 2) : decoded.Pixels.GetPixel(width / 2, height / 4);
            var blue = landscape ? decoded.Pixels.GetPixel(width * 3 / 4, height / 2) : decoded.Pixels.GetPixel(width / 2, height * 3 / 4);
            Assert.Multiple(() =>
            {
                Assert.That((decoded.Format, decoded.Width, decoded.Height), Is.EqualTo((SKEncodedImageFormat.Jpeg, width, height)));
                Assert.That(red.Red > 200 && red.Blue < 60, Is.True, $"red expected {(landscape ? "left" : "on top")}, got {red}");
                Assert.That(blue.Blue > 200 && blue.Red < 60, Is.True, $"blue expected {(landscape ? "right" : "at the bottom")}, got {blue}");
            });
        }
    }

    // A logo on a transparent background stays transparent when it is scaled down.
    [TestCase(0, 1024, 512, TestName = "ImageUpload_ScaledDownPng_KeepsItsTransparency(logo pořadatele: 4096×2048 → 1024×512)")]
    [TestCase(1, 2560, 1280, TestName = "ImageUpload_ScaledDownPng_KeepsItsTransparency(fotka tábora: 4096×2048 → 2560×1280)")]
    public async Task ImageUpload_ScaledDownPng_KeepsItsTransparency(int kind, int width, int height)
    {
        var stored = await UploadAndReadAsync(_service, _testBasePath, ImageUploadKinds[kind].Upload, "logo.png",
            TestImages.PngTransparentHalves(4096, 2048));

        var decoded = TestImages.Decode(stored);
        using (decoded.Pixels)
        {
            var transparent = decoded.Pixels.GetPixel(width / 4, height / 2);
            var halfRed = decoded.Pixels.GetPixel(width * 3 / 4, height / 2);
            Assert.Multiple(() =>
            {
                Assert.That((decoded.Format, decoded.Width, decoded.Height), Is.EqualTo((SKEncodedImageFormat.Png, width, height)));
                Assert.That(transparent.Alpha, Is.EqualTo(0));
                Assert.That(halfRed.Alpha, Is.InRange(126, 130));
                Assert.That(halfRed.Red, Is.InRange(250, 255));
                Assert.That((halfRed.Green, halfRed.Blue), Is.EqualTo(((byte)0, (byte)0)));
            });
        }
    }

    // A large reduction averages the pixels instead of picking some of them: 1 px columns, two white and one black,
    // turn grey (about 170) in a logo scaled down three times, not white or black.
    [Test]
    public async Task ImageUpload_LargeReduction_AveragesThePixels()
    {
        var stored = await UploadAndReadAsync(_service, _testBasePath, Logo, "logo.png", TestImages.PngColumns(3072, 6));

        var decoded = TestImages.Decode(stored);
        using (decoded.Pixels)
        {
            var greys = Enumerable.Range(0, decoded.Width).Select(x => (int)decoded.Pixels.GetPixel(x, 1).Red).ToList();
            Assert.That((decoded.Width, decoded.Height), Is.EqualTo((1024, 2)));
            Assert.That(greys, Has.All.InRange(60, 240), "no pixel stays white or black");
            Assert.That(greys.Average(), Is.EqualTo(170).Within(15));
        }
    }

    // Refused undecoded are only canvases that could exhaust the memory: over 12 000 px on a side or over 50 Mpx. The size
    // is read from the header, so these files claim the canvas with a few bytes of data and nothing is allocated.
    private static IEnumerable<TestCaseData> OversizedImages() =>
        from kind in ImageUploadKinds
        from image in new (string Label, Func<byte[]> Bytes, string Size)[]
        {
            ("13000×1", () => TestImages.PngClaiming(13_000, 1), "13000 × 1"),
            ("1×13000", () => TestImages.PngClaiming(1, 13_000), "1 × 13000"),
            ("8000×7000 = 56 Mpx", () => TestImages.PngClaiming(8000, 7000), "8000 × 7000"),
            ("7072×7071 = 50 006 112 px", () => TestImages.PngClaiming(7072, 7071), "7072 × 7071"),
            ("100000×100000", () => TestImages.PngClaiming(100_000, 100_000), "100000 × 100000"),
        }
        select new TestCaseData(kind.Upload, image.Bytes, image.Size).SetArgDisplayNames($"{kind.Label}: {image.Label}");

    [TestCaseSource(nameof(OversizedImages))]
    public async Task ImageUpload_DecompressionBomb_IsRejectedAndKeepsThePreviousImage(ImageUpload upload, Func<byte[]> bytes, string size)
    {
        var ownerId = Guid.NewGuid();
        using var first = new MemoryStream(PngImage);
        var (previousPath, _, _) = await upload(_service, ownerId, "puvodni.png", first, first.Length);
        var previous = await File.ReadAllBytesAsync(Path.Combine(_testBasePath, previousPath!));
        using var oversized = new MemoryStream(bytes());

        var result = await upload(_service, ownerId, "obri.png", oversized, oversized.Length);

        Assert.That(result, Is.EqualTo(((string?)null,
            (string?)$"Obrázek je příliš velký ({size} px). Nahrajte obrázek nejvýš 12 000 px na delší straně a nejvýš 50 Mpx.", 400)));
        Assert.That(await File.ReadAllBytesAsync(Path.Combine(_testBasePath, previousPath!)), Is.EqualTo(previous));
    }

    // Security review of D-072: a PNG decodes at full size (a JPEG at n/8), so its canvas is limited to 20 Mpx; the header
    // decides, no pixel is allocated.
    private static IEnumerable<TestCaseData> OversizedPngs() =>
        from kind in ImageUploadKinds
        from image in new (string Label, int Width, int Height)[] { ("6000×4000 = 24 Mpx", 6000, 4000), ("4473×4472 = 20 003 256 px", 4473, 4472) }
        select new TestCaseData(kind.Upload, image.Width, image.Height).SetArgDisplayNames($"{kind.Label}: {image.Label}");

    [TestCaseSource(nameof(OversizedPngs))]
    public async Task ImageUpload_PngOverTheFullDecodeLimit_IsRejectedAndKeepsThePreviousImage(ImageUpload upload, int width, int height)
    {
        var ownerId = Guid.NewGuid();
        using var first = new MemoryStream(PngImage);
        var (previousPath, _, _) = await upload(_service, ownerId, "puvodni.png", first, first.Length);
        var previous = await File.ReadAllBytesAsync(Path.Combine(_testBasePath, previousPath!));
        using var oversized = new MemoryStream(TestImages.PngClaiming(width, height));

        var result = await upload(_service, ownerId, "velky.png", oversized, oversized.Length);

        Assert.That(result, Is.EqualTo(((string?)null,
            (string?)$"Obrázek je příliš velký ({width} × {height} px). Obrázek PNG nahrajte nejvýš 20 Mpx (například 5000 × 4000 px), fotku JPG nejvýš 50 Mpx.", 400)));
        Assert.That(await File.ReadAllBytesAsync(Path.Combine(_testBasePath, previousPath!)), Is.EqualTo(previous));
    }

    // At most two images are decoded at once; every path (stored, refused, undecodable) gives its slot back, also when
    // several uploads run in parallel.
    [Test]
    public async Task ImageUpload_ParallelUploads_GiveEveryDecodingSlotBack()
    {
        var uploads = Enumerable.Range(0, 6).Select(async i =>
        {
            byte[] bytes = (i % 3) switch
            {
                0 => PngImage,
                1 => TestImages.PngClaiming(13_000, 1),
                _ => [.. PngContent, .. "nejde o obrazek"u8.ToArray()],
            };
            using var stream = new MemoryStream(bytes);
            return await _service.UploadCampPhotoAsync(Guid.NewGuid(), $"foto-{i}.png", stream, stream.Length);
        });

        var results = await Task.WhenAll(uploads);

        Assert.That(results.Count(r => r.StatusCode == 200), Is.EqualTo(2));
        Assert.That(results.Count(r => r.StatusCode == 400), Is.EqualTo(4));
        Assert.That(UploadedImage.FreeSlots, Is.EqualTo(UploadedImage.MaxConcurrentReencodes));
    }

    // Right signature, but no image behind it (or only a part of one): refused, nothing stored.
    private static IEnumerable<TestCaseData> UndecodableImages() =>
        from kind in ImageUploadKinds
        from image in new (string Name, Func<byte[]> Bytes)[]
        {
            ("smeti.png", () => [.. PngContent, .. "nejde o obrazek"u8.ToArray()]),
            ("smeti.jpg", () => [.. Content, .. "nejde o obrazek"u8.ToArray()]),
            ("useknuta.jpg", () => JpegImage[..(JpegImage.Length / 2)]),
            ("useknuta-z-telefonu.jpg", () => PhonePhoto.Value[..(PhonePhoto.Value.Length / 2)]),
        }
        select new TestCaseData(kind.Upload, kind.Folder, image.Name, image.Bytes).SetArgDisplayNames($"{kind.Label}: {image.Name}");

    [TestCaseSource(nameof(UndecodableImages))]
    public async Task ImageUpload_Undecodable_IsRejectedAndNothingIsStored(ImageUpload upload, string folder, string fileName, Func<byte[]> bytes)
    {
        var ownerId = Guid.NewGuid();
        using var stream = new MemoryStream(bytes());

        var result = await upload(_service, ownerId, fileName, stream, stream.Length);

        Assert.That(result, Is.EqualTo(((string?)null, (string?)"Obrázek se nepodařilo načíst. Nahrajte platný obrázek JPG nebo PNG.", 400)));
        Assert.That(Directory.Exists(Path.Combine(_testBasePath, folder, ownerId.ToString())), Is.False);
    }

    public delegate Task<(string? FilePath, string? Error, int StatusCode)> DocumentUpload(
        LocalFileStorageService service, Guid applicationId, Guid itemId, string fileName, Stream? stream, long size);

    private static IEnumerable<TestCaseData> DocumentUploads()
    {
        yield return new TestCaseData((DocumentUpload)((s, app, item, name, stream, size) => s.UploadApplicationDocumentAsync(app, item, name, stream!, size)),
            "documents/{app}/{item}/").SetArgDisplayNames("dokument přihlášky");
        yield return new TestCaseData((DocumentUpload)((s, app, _, name, stream, size) => s.UploadInvoiceAsync(app, name, stream!, size)),
            "invoices/{app}/").SetArgDisplayNames("faktura");
        yield return new TestCaseData((DocumentUpload)((s, app, item, name, stream, size) => s.UploadCustomFieldFileAsync(app, item, name, stream!, size)),
            "custom-fields/{app}/{item}/").SetArgDisplayNames("soubor vlastního pole");
    }

    // Uložený název je nový Guid (dva soubory stejného jména se nepřepíší, název od rodiče se do cesty nedostane).
    [TestCaseSource(nameof(DocumentUploads))]
    public async Task DocumentUpload_IsStoredUnderAFreshNameInTheApplicationsFolder(DocumentUpload upload, string folderPattern)
    {
        var applicationId = Guid.NewGuid();
        var itemId = Guid.NewGuid();
        using var first = new MemoryStream(Content);
        using var second = new MemoryStream(Content);
        var folder = folderPattern.Replace("{app}", applicationId.ToString()).Replace("{item}", itemId.ToString());

        var (path1, error, statusCode) = await upload(_service, applicationId, itemId, "Posudek.PDF", first, first.Length);
        var (path2, _, _) = await upload(_service, applicationId, itemId, "Posudek.PDF", second, second.Length);

        Assert.That((error, statusCode), Is.EqualTo(((string?)null, 200)));
        Assert.That(path1, Does.Match($"^{folder}[0-9a-f-]{{36}}\\.pdf$"));
        Assert.That(path2, Is.Not.EqualTo(path1));
        Assert.That(await File.ReadAllBytesAsync(Path.Combine(_testBasePath, path1!)), Is.EqualTo(Content));
    }

    [TestCaseSource(nameof(DocumentUploads))]
    public async Task DocumentUpload_MissingNameOrContent_IsRejected(DocumentUpload upload, string folderPattern)
    {
        using var stream = new MemoryStream(Content);

        var withoutName = await upload(_service, Guid.NewGuid(), Guid.NewGuid(), "", stream, stream.Length);
        var empty = await upload(_service, Guid.NewGuid(), Guid.NewGuid(), "posudek.pdf", stream, 0);

        Assert.That(withoutName, Is.EqualTo(((string?)null, (string?)"Název souboru je povinný.", 400)));
        Assert.That(empty, Is.EqualTo(((string?)null, (string?)"Soubor je prázdný.", 400)));
    }

    [Test]
    public async Task GetFileAsync_StoredFile_ReturnsItsBytes_MissingOrEmptyPathIsAnError()
    {
        using var stream = new MemoryStream(Content);
        var (path, _, _) = await _service.UploadInvoiceAsync(Guid.NewGuid(), "faktura.pdf", stream, stream.Length);

        Assert.That(await _service.GetFileAsync(path!), Is.EqualTo(((byte[]?)Content, (string?)null, 200)));
        Assert.That(await _service.GetFileAsync("invoices/neexistuje.pdf"), Is.EqualTo(((byte[]?)null, (string?)"Soubor nebyl nalezen.", 404)));
        Assert.That(await _service.GetFileAsync(" "), Is.EqualTo(((byte[]?)null, (string?)"Cesta k souboru je povinná.", 400)));
    }

    [Test]
    public async Task OpenFileAsync_StoredFile_IsASeekableStreamOfItsBytes_AndCanBeDeletedWhileOpen()
    {
        using var upload = new MemoryStream(Content);
        var (path, _, _) = await _service.UploadInvoiceAsync(Guid.NewGuid(), "faktura.pdf", upload, upload.Length);

        var (stream, error, statusCode) = await _service.OpenFileAsync(path!);

        await using (stream)
        {
            Assert.That((error, statusCode), Is.EqualTo(((string?)null, 200)));
            Assert.That(stream!.CanSeek, Is.True);
            using var copy = new MemoryStream();
            await stream.CopyToAsync(copy);
            Assert.That(copy.ToArray(), Is.EqualTo(Content));

            // The retention or the erasure of the mailbox may remove the file while a download of it is running.
            Assert.That(await _service.DeleteFileAsync(path!), Is.True);
            Assert.That(File.Exists(Path.Combine(_testBasePath, path!)), Is.False);
        }
    }

    [Test]
    public async Task OpenFileAsync_MissingEmptyOrEscapingPath_IsAnError_LikeGetFileAsync()
    {
        var outside = Path.Combine(_testRoot, "outside.txt");
        await File.WriteAllTextAsync(outside, "mimo úložiště");

        Assert.That(await _service.OpenFileAsync("invoices/neexistuje.pdf"), Is.EqualTo(((Stream?)null, (string?)"Soubor nebyl nalezen.", 404)));
        Assert.That(await _service.OpenFileAsync(" "), Is.EqualTo(((Stream?)null, (string?)"Cesta k souboru je povinná.", 400)));
        Assert.That(await _service.OpenFileAsync("../outside.txt"), Is.EqualTo(((Stream?)null, (string?)"Soubor nebyl nalezen.", 404)));
        Assert.That(await _service.OpenFileAsync(outside), Is.EqualTo(((Stream?)null, (string?)"Soubor nebyl nalezen.", 404)));
    }

    [Test]
    public async Task DeleteFileAsync_DeletesAStoredFile_OtherwiseReturnsFalse()
    {
        using var stream = new MemoryStream(Content);
        var (path, _, _) = await _service.UploadInvoiceAsync(Guid.NewGuid(), "faktura.pdf", stream, stream.Length);

        Assert.That(await _service.DeleteFileAsync(path!), Is.True);
        Assert.That(File.Exists(Path.Combine(_testBasePath, path!)), Is.False);
        Assert.That(await _service.DeleteFileAsync(path!), Is.False);
        Assert.That(await _service.DeleteFileAsync(""), Is.False);
    }

    // Obrana do hloubky: cesty dnes generuje server, ale čtení ani mazání nesmí nikdy sáhnout mimo úložiště.
    [TestCase("../outside.txt")]
    [TestCase("logos/../../outside.txt")]
    public async Task GetFileAndDelete_PathEscapingTheStorageRoot_NeitherReadsNorDeletes(string relativePath)
    {
        var outside = Path.GetFullPath(Path.Combine(_testBasePath, relativePath));
        Assert.That(outside, Is.EqualTo(Path.Combine(_testRoot, "outside.txt")));
        await File.WriteAllTextAsync(outside, "mimo úložiště");

        var (bytes, error, statusCode) = await _service.GetFileAsync(relativePath);
        var deleted = await _service.DeleteFileAsync(relativePath);

        Assert.That((bytes, error, statusCode), Is.EqualTo(((byte[]?)null, "Soubor nebyl nalezen.", 404)));
        Assert.That(deleted, Is.False);
        Assert.That(File.Exists(outside), Is.True);
    }

    [Test]
    public async Task GetFileAndDelete_AbsolutePath_IsRejected()
    {
        var outside = Path.Combine(_testRoot, "outside.txt");
        await File.WriteAllTextAsync(outside, "mimo úložiště");

        var (bytes, _, statusCode) = await _service.GetFileAsync(outside);
        var deleted = await _service.DeleteFileAsync(outside);

        Assert.That((bytes, statusCode), Is.EqualTo(((byte[]?)null, 404)));
        Assert.That(deleted, Is.False);
        Assert.That(File.Exists(outside), Is.True);
    }

    [Test]
    public void MaxFileSizeBytes_ConvertsTheConfiguredMegabytes()
    {
        Assert.That(_service.MaxFileSizeBytes, Is.EqualTo(FiveMegabytes));
    }

    // ==================== Raw inbound mail (D-093) ====================

    // A ReadOnlySequence of several segments, as the SMTP server hands over a message it read in several buffers.
    private static ReadOnlySequence<byte> Segments(params byte[][] parts)
    {
        TestSegment? first = null, last = null;
        foreach (var part in parts)
        {
            last = last is null ? first = new TestSegment(part, 0) : last.Append(part);
        }

        return new ReadOnlySequence<byte>(first!, 0, last!, last!.Memory.Length);
    }

    private sealed class TestSegment : ReadOnlySequenceSegment<byte>
    {
        public TestSegment(ReadOnlyMemory<byte> memory, long runningIndex)
        {
            Memory = memory;
            RunningIndex = runningIndex;
        }

        public TestSegment Append(ReadOnlyMemory<byte> memory)
        {
            var next = new TestSegment(memory, RunningIndex + Memory.Length);
            Next = next;
            return next;
        }
    }

    [Test]
    public async Task SaveRawInboundMail_WritesAllSegmentsInOrder_UnderMailRawYearAndMonth()
    {
        var content = Segments("Subject: a\r\n"u8.ToArray(), "\r\nfirst"u8.ToArray(), " second"u8.ToArray());

        var path = await _service.SaveRawInboundMailAsync(new DateTime(2026, 12, 2, 10, 0, 0, DateTimeKind.Utc), content);

        Assert.That(path, Does.Match(@"^mail/raw/2026/12/[0-9a-f]{32}\.eml$"));
        Assert.That(await File.ReadAllBytesAsync(Path.Combine(_testBasePath, path)), Is.EqualTo("Subject: a\r\n\r\nfirst second"u8.ToArray()));
        var (bytes, _, statusCode) = await _service.GetFileAsync(path);
        Assert.That((bytes!.Length, statusCode), Is.EqualTo((content.Length, 200)), "the returned path is one the storage reads back");
    }

    [Test]
    public async Task SaveRawInboundMail_NeverReusesAName()
    {
        var content = Segments("x"u8.ToArray());
        var receivedAt = new DateTime(2026, 12, 2, 10, 0, 0, DateTimeKind.Utc);

        var first = await _service.SaveRawInboundMailAsync(receivedAt, content);
        var second = await _service.SaveRawInboundMailAsync(receivedAt, content);

        Assert.That(second, Is.Not.EqualTo(first));
        Assert.That(Directory.GetFiles(Path.Combine(_testBasePath, "mail"), "*.eml", SearchOption.AllDirectories), Has.Length.EqualTo(2));
    }

    [Test]
    public void SaveRawInboundMail_WhenTheWriteFails_LeavesNoFileBehind()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        Assert.That(
            async () => await _service.SaveRawInboundMailAsync(
                new DateTime(2026, 12, 2, 10, 0, 0, DateTimeKind.Utc), Segments("not stored"u8.ToArray()), cancelled.Token),
            Throws.InstanceOf<OperationCanceledException>());

        Assert.That(Directory.GetFiles(Path.Combine(_testBasePath, "mail"), "*", SearchOption.AllDirectories), Is.Empty);
    }

    [Test]
    public void SaveRawInboundMail_WhenTheFolderCannotBeMade_Throws()
    {
        // "mail" is a file, so mail/raw/… cannot be a folder.
        File.WriteAllText(Path.Combine(_testBasePath, "mail"), "in the way");

        Assert.That(
            async () => await _service.SaveRawInboundMailAsync(DateTime.UtcNow, Segments("x"u8.ToArray())),
            Throws.InstanceOf<IOException>());
    }

    [Test]
    public async Task CustomPoster_AllowsOnlyMatchingSignatures_UsesFreshPaths_AndStripsExif()
    {
        var id = Guid.NewGuid();
        using var pdf = new MemoryStream(PdfContent);
        var first = await _service.UploadCustomPosterAsync(id, "plakat.PDF", pdf, pdf.Length);
        Assert.That(first.FilePath, Does.StartWith($"posters/{id}/").And.EndWith(".pdf"));
        Assert.That((await _service.GetFileAsync(first.FilePath!)).FileBytes, Is.EqualTo(PdfContent));
        using var jpeg = new MemoryStream(TestImages.JpegWithExif(40, 20));
        var second = await _service.UploadCustomPosterAsync(id, "plakat.jpg", jpeg, jpeg.Length);
        var image = await _service.GetFileAsync(second.FilePath!);
        Assert.That(TestImages.Contains(image.FileBytes!, TestImages.ExifDeviceMarker), Is.False);
        using var fake = new MemoryStream("<html>not a PDF"u8.ToArray());
        Assert.That((await _service.UploadCustomPosterAsync(id, "fake.pdf", fake, fake.Length)).StatusCode, Is.EqualTo(400));
        Assert.That((await _service.UploadCustomPosterAsync(id, "fake.svg", fake, fake.Length)).StatusCode, Is.EqualTo(400));
        Assert.That((await _service.UploadCustomPosterAsync(id, "large.pdf", pdf, FiveMegabytes + 1)).StatusCode, Is.EqualTo(400));
        Assert.That(Directory.GetFiles(Path.Combine(_testBasePath, "posters", id.ToString())), Has.Length.EqualTo(2));
    }
}
