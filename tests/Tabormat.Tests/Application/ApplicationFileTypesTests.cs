using Tabormat.Application.Services;
using Tabormat.Shared;

namespace Tabormat.Tests.Application;

/// <summary>The types, the size and the content rules of the "Další soubory" of an application (D-098).</summary>
[TestFixture]
public class ApplicationFileTypesTests
{
    private static readonly byte[] Pdf = "%PDF-1.7\n..."u8.ToArray();
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10];
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0];
    private static readonly byte[] Heic = [0, 0, 0, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'h', (byte)'e', (byte)'i', (byte)'c'];
    private static readonly byte[] Zip = [0x50, 0x4B, 0x03, 0x04, 0x14, 0];
    private static readonly byte[] Ole2 = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, 0, 0];

    [Test]
    public void TheAllowedTypes_AreThoseOfAFileCustomField()
    {
        Assert.That(CustomFieldFileDefaults.AllowedFileTypes, Is.All.Matches<string>(type => ApplicationFileTypes.IsAllowed(type!)));
    }

    [TestCase("exe")]
    [TestCase("html")]
    [TestCase("svg")]
    [TestCase("js")]
    [TestCase("zip")]
    [TestCase("")]
    public void ActiveAndUnknownTypes_AreNotAllowed(string extension) => Assert.That(ApplicationFileTypes.IsAllowed(extension), Is.False);

    [TestCase(".PDF")]
    [TestCase(" Pdf ")]
    public void TheExtensionIsNormalizedLikeForDocuments(string extension) => Assert.That(ApplicationFileTypes.IsAllowed(extension), Is.True);

    [TestCase("pdf", "application/pdf")]
    [TestCase("jpg", "image/jpeg")]
    [TestCase("png", "image/png")]
    [TestCase("heic", "image/heic")]
    [TestCase("docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document")]
    [TestCase("txt", "text/plain")]
    [TestCase("html", "application/octet-stream")]
    public void TheContentType_IsDerivedFromTheExtension(string extension, string expected) =>
        Assert.That(ApplicationFileTypes.ContentTypeOf(extension), Is.EqualTo(expected));

    [TestCase("pdf")]
    [TestCase("jpg")]
    [TestCase("jpeg")]
    [TestCase("png")]
    [TestCase("heic")]
    [TestCase("docx")]
    [TestCase("xlsx")]
    [TestCase("odt")]
    [TestCase("doc")]
    [TestCase("xls")]
    [TestCase("txt")]
    public void EveryAllowedType_HasAContentRuleItsOwnSampleMatches(string extension)
    {
        var sample = extension switch
        {
            "pdf" => Pdf,
            "jpg" or "jpeg" => Jpeg,
            "png" => Png,
            "heic" => Heic,
            "docx" or "xlsx" or "odt" => Zip,
            "doc" or "xls" => Ole2,
            _ => "Dobrý den, text bez nul."u8.ToArray()
        };

        Assert.That(ApplicationFileTypes.HasMatchingContent(extension, sample), Is.True);
    }

    [Test]
    public void EveryAllowedTypeIsCovered()
    {
        // The cases above name every type of the shared list: a type added there must get a rule and a sample here.
        var covered = new[] { "pdf", "jpg", "jpeg", "png", "heic", "docx", "xlsx", "odt", "doc", "xls", "txt" };
        Assert.That(CustomFieldFileDefaults.AllowedFileTypes, Is.EquivalentTo(covered));
    }

    [TestCase("pdf")]
    [TestCase("jpg")]
    [TestCase("png")]
    [TestCase("heic")]
    [TestCase("docx")]
    [TestCase("doc")]
    public void ARenamedWebPageOrScript_IsNotTheTypeItsNameClaims(string extension)
    {
        var html = "<html><body><script>alert(1)</script></body></html>"u8.ToArray();

        Assert.That(ApplicationFileTypes.HasMatchingContent(extension, html), Is.False);
    }

    [Test]
    public void ContentOfAnotherKnownType_IsNotAccepted()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ApplicationFileTypes.HasMatchingContent("pdf", Png), Is.False);
            Assert.That(ApplicationFileTypes.HasMatchingContent("png", Pdf), Is.False);
            Assert.That(ApplicationFileTypes.HasMatchingContent("doc", Zip), Is.False);
            Assert.That(ApplicationFileTypes.HasMatchingContent("docx", Ole2), Is.False);
        });
    }

    [Test]
    public void ATextFileWithZeroBytes_IsBinaryAndNoText()
    {
        Assert.That(ApplicationFileTypes.HasMatchingContent("txt", [(byte)'a', 0, (byte)'b']), Is.False);
    }

    [Test]
    public void ATextFileWithAZeroByteAfterTheProbe_IsStillAccepted()
    {
        var text = new byte[5000];
        Array.Fill(text, (byte)'a');
        text[4500] = 0;

        Assert.That(ApplicationFileTypes.HasMatchingContent("txt", text), Is.True);
    }

    [Test]
    public void ATruncatedHeader_IsNotAMatch()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ApplicationFileTypes.HasMatchingContent("pdf", "%PD"u8), Is.False);
            Assert.That(ApplicationFileTypes.HasMatchingContent("heic", [0, 0, 0, 0x18, (byte)'f']), Is.False);
            Assert.That(ApplicationFileTypes.HasMatchingContent("docx", [0x50, 0x4B]), Is.False);
        });
    }

    [Test]
    public void ATypeWithoutARule_NeverMatches() => Assert.That(ApplicationFileTypes.HasMatchingContent("exe", Pdf), Is.False);

    [Test]
    public void TheLimit_Is20MB() => Assert.That(ApplicationFileTypes.MaxSizeBytes, Is.EqualTo(20L * 1024 * 1024));
}
