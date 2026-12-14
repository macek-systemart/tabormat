using Tabormat.Api.Demo;

namespace Tabormat.Tests.Demo;

// What the public demo accepts as an uploaded file (phase 6): a PDF, a JPG or a PNG of at most 2 MB whose first bytes are the signature of the type its
// extension names, whatever an endpoint accepts elsewhere.
[TestFixture]
public class DemoUploadSniffTests
{
    private static readonly byte[] Pdf = "%PDF-1.7\n"u8.ToArray();
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46];
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static bool Allowed(string fileName, byte[] header, long? length = null) =>
        DemoUploadSniff.IsAllowed(fileName, length ?? 1000, header);

    [TestCase("potvrzeni.pdf")]
    [TestCase("POTVRZENI.PDF")]
    public void APdf_IsAllowed(string fileName) => Assert.That(Allowed(fileName, Pdf), Is.True);

    [TestCase("foto.jpg")]
    [TestCase("foto.jpeg")]
    [TestCase("FOTO.JPG")]
    public void AJpg_IsAllowed(string fileName) => Assert.That(Allowed(fileName, Jpeg), Is.True);

    [TestCase("logo.png")]
    [TestCase("logo.PNG")]
    public void APng_IsAllowed(string fileName) => Assert.That(Allowed(fileName, Png), Is.True);

    // The content decides together with the name: a PNG named .pdf, a PDF named .png, a JPG named .png.
    [Test]
    public void AFileWhoseContentIsNotTheTypeOfItsName_IsRefused()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Allowed("potvrzeni.pdf", Png), Is.False);
            Assert.That(Allowed("logo.png", Pdf), Is.False);
            Assert.That(Allowed("logo.png", Jpeg), Is.False);
            Assert.That(Allowed("foto.jpg", Png), Is.False);
        });
    }

    // Another type is refused even with the signature of an allowed one (a .docx is a zip; a renamed PDF is still not a .docx).
    [TestCase("smlouva.docx")]
    [TestCase("archiv.zip")]
    [TestCase("obrazek.gif")]
    [TestCase("obrazek.webp")]
    [TestCase("bez-pripony")]
    [TestCase("potvrzeni.pdf.exe")]
    public void AnotherType_IsRefused(string fileName) => Assert.That(Allowed(fileName, Pdf), Is.False);

    [Test]
    public void AnEmptyFile_IsRefused()
    {
        Assert.Multiple(() =>
        {
            Assert.That(DemoUploadSniff.IsAllowed("prazdny.pdf", 0, ReadOnlySpan<byte>.Empty), Is.False);
            Assert.That(DemoUploadSniff.IsAllowed("kratky.png", 4, Png.AsSpan(0, 4)), Is.False, "a header shorter than the signature");
        });
    }

    [Test]
    public void TwoMegabytes_IsTheLimit()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Allowed("velky.pdf", Pdf, 2 * 1024 * 1024), Is.True);
            Assert.That(Allowed("velky.pdf", Pdf, 2 * 1024 * 1024 + 1), Is.False);
        });
    }

    [Test]
    public void ANullName_IsRefused() => Assert.That(DemoUploadSniff.IsAllowed(null, 1000, Pdf), Is.False);
}
