using System.Text;
using SkiaSharp;
using Tabormat.Application.Interfaces;
using Tabormat.Infrastructure.Services;
using Tabormat.Tests.TestDoubles;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace Tabormat.Tests.Infrastructure;

/// <summary>
/// What an AI assistant gets of a file (<c>get_file_content</c>): the kind is judged by the bytes, an image is scaled down and loses its metadata, a PDF gives its text, and a broken, encrypted or
/// hostile file (one that claims a huge canvas) gives nothing instead of an exception or a full memory; hostile PDFs are the matter of <see cref="PdfTextReaderTests"/>.
/// </summary>
[TestFixture]
public class FileContentExtractorTests
{
    private readonly FileContentExtractor _extractor = new();

    private static byte[] Pdf(params string[] pages)
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        foreach (var text in pages)
        {
            var page = builder.AddPage(PageSize.A4);
            var y = 800d;
            foreach (var line in text.Split('\n'))
            {
                page.AddText(line, 10, new PdfPoint(40, y), font);
                y -= 14;
            }
        }

        return builder.Build();
    }

    [Test]
    public async Task APdf_GivesItsTextInReadingOrder_AndTheNumberOfPages()
    {
        var result = await _extractor.ExtractAsync(Pdf("Posudek o zpusobilosti\nDite je zpusobile", "Druha strana"));

        Assert.Multiple(() =>
        {
            Assert.That((result.Kind, result.PageCount, result.TextTruncated, result.Image), Is.EqualTo((FileContentKind.Pdf, (int?)2, false, (ExtractedImage?)null)));
            Assert.That(result.Text, Does.Match(@"Posudek o zpusobilosti\s+Dite je zpusobile\s+Druha strana"));
        });
    }

    [Test]
    public async Task APdfWithoutAText_LikeAScan_HasAnEmptyText_NotAMissingOne()
    {
        var result = await _extractor.ExtractAsync(Pdf(""));

        Assert.That((result.Kind, result.Text, result.PageCount), Is.EqualTo((FileContentKind.Pdf, (string?)string.Empty, (int?)1)));
    }

    [Test]
    public async Task AnotherPdfThanTheLimitAllows_IsCut_AndSaysSo()
    {
        var page = string.Join('\n', Enumerable.Repeat(new string('a', 90), 50));
        var long_ = await _extractor.ExtractAsync(Pdf([.. Enumerable.Repeat(page, 20)]));
        var many = await _extractor.ExtractAsync(Pdf([.. Enumerable.Range(1, PdfTextCommand.MaxPages + 1).Select(i => $"strana{i}.")]));

        Assert.Multiple(() =>
        {
            Assert.That((long_.Text!.Length, long_.TextTruncated), Is.EqualTo((FileContentExtractor.MaxTextLength, true)));
            Assert.That(many.TextTruncated, Is.True);
            Assert.That(many.PageCount, Is.EqualTo(PdfTextCommand.MaxPages + 1));
            Assert.That(many.Text, Does.Contain($"strana{PdfTextCommand.MaxPages}.").And.Not.Contain($"strana{PdfTextCommand.MaxPages + 1}."));
        });
    }

    [Test]
    public async Task ABrokenOrEncryptedPdf_IsAPdfWithoutAText()
    {
        var broken = await _extractor.ExtractAsync("%PDF-1.4 nic dalsiho"u8.ToArray());
        var encrypted = await _extractor.ExtractAsync(RawPdf.Encrypted());

        Assert.That((broken.Kind, broken.Text), Is.EqualTo((FileContentKind.Pdf, (string?)null)));
        Assert.That((encrypted.Kind, encrypted.Text), Is.EqualTo((FileContentKind.Pdf, (string?)null)));
    }

    [Test]
    public async Task AnImage_IsScaledDown_AndLosesItsMetadata()
    {
        var photo = TestImages.JpegWithExif(2000, 1000);
        var jpeg = await _extractor.ExtractAsync(photo);
        var png = await _extractor.ExtractAsync(TestImages.PngWithTextChunk(40, 20));

        var (format, width, height, pixels) = TestImages.Decode(jpeg.Image!.Content);
        pixels.Dispose();
        Assert.Multiple(() =>
        {
            Assert.That(jpeg.Kind, Is.EqualTo(FileContentKind.Image));
            Assert.That(jpeg.Image.ContentType, Is.EqualTo("image/jpeg"));
            Assert.That((format, width, height), Is.EqualTo((SKEncodedImageFormat.Jpeg, FileContentExtractor.ImageMaxEdge, FileContentExtractor.ImageMaxEdge / 2)));
            Assert.That(TestImages.Contains(photo, TestImages.ExifDeviceMarker), Is.True, "the photo has the metadata");
            Assert.That(TestImages.Contains(jpeg.Image.Content, TestImages.ExifDeviceMarker), Is.False, "and what the assistant gets does not (a place, a device)");
            Assert.That(png.Image!.ContentType, Is.EqualTo("image/png"));
            Assert.That(TestImages.Contains(png.Image.Content, TestImages.ExifDeviceMarker), Is.False);
        });
    }

    [Test]
    public async Task AnImageThatClaimsAHugeCanvas_IsAnImageThatCannotBeRead()
    {
        var result = await _extractor.ExtractAsync(TestImages.PngClaiming(30_000, 30_000));

        Assert.That((result.Kind, result.Image), Is.EqualTo((FileContentKind.Image, (ExtractedImage?)null)));
    }

    [Test]
    public async Task ATextFile_IsItsText_WithoutTheByteOrderMark_AndALongOneIsCut()
    {
        var text = await _extractor.ExtractAsync([0xEF, 0xBB, 0xBF, .. "Jméno;Léky\nEliška;žádné"u8]);
        var cut = await _extractor.ExtractAsync(Encoding.UTF8.GetBytes(new string('a', FileContentExtractor.MaxTextLength + 1)));

        Assert.Multiple(() =>
        {
            Assert.That((text.Kind, text.Text, text.TextTruncated), Is.EqualTo((FileContentKind.Text, (string?)"Jméno;Léky\nEliška;žádné", false)));
            Assert.That((cut.Text!.Length, cut.TextTruncated), Is.EqualTo((FileContentExtractor.MaxTextLength, true)));
        });
    }

    private static IEnumerable<TestCaseData> OtherFiles()
    {
        yield return new TestCaseData(Array.Empty<byte>()).SetArgDisplayNames("empty");
        yield return new TestCaseData((byte[])[0x50, 0x4B, 0x03, 0x04, 0x00, 0x00]).SetArgDisplayNames("archive (docx)");
        yield return new TestCaseData((byte[])[0xC8, 0x69, 0x72, 0xFF]).SetArgDisplayNames("text in another encoding");
        yield return new TestCaseData((byte[])[0xFF, 0xD8, 0xFF, 0x01]).SetArgDisplayNames("the first bytes of a JPEG");
    }

    [TestCaseSource(nameof(OtherFiles))]
    public async Task AnythingElse_IsAnotherFile_WithNothingReadFromIt(byte[] content)
    {
        Assert.That(await _extractor.ExtractAsync(content), Is.EqualTo(new ExtractedFileContent(FileContentKind.Other)));
    }
}
