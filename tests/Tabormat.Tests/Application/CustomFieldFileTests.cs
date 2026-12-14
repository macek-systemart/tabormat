using Tabormat.Application.Services;
using Tabormat.Shared;

namespace Tabormat.Tests.Application;

[TestFixture]
public class CustomFieldFileTests
{
    [TestCase("Lékařský posudek", "custom-fields/a/b/3f2a.pdf", "Lékařský posudek.pdf")]
    [TestCase("  Posudek  ", "custom-fields/a/b/3f2a.PDF", "Posudek.PDF")]
    [TestCase("Posudek/lékaře: <1>", "custom-fields/a/b/3f2a.jpg", "Posudek_lékaře_ _1_.jpg")]
    [TestCase("..\\..\\hack", "custom-fields/a/b/3f2a.png", "_.._hack.png")]
    [TestCase("", "custom-fields/a/b/3f2a.pdf", "soubor.pdf")]
    [TestCase("...", "custom-fields/a/b/3f2a.pdf", "soubor.pdf")]
    [TestCase("Bez přípony", "custom-fields/a/b/3f2a", "Bez přípony")]
    public void DisplayName_IsTheFieldLabelWithTheStoredExtension_AndNeverContainsPathSeparators(string label, string storedPath, string expected)
    {
        var name = CustomFieldFile.DisplayName(storedPath, label);

        Assert.That(name, Is.EqualTo(expected));
        Assert.That(name, Does.Not.Contain("/").And.Not.Contain("\\"));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("  ")]
    public void DisplayName_WithoutAStoredFile_IsNull(string? storedPath) =>
        Assert.That(CustomFieldFile.DisplayName(storedPath, "Posudek"), Is.Null);

    [TestCase("a/b.pdf", "application/pdf")]
    [TestCase("a/b.JPG", "image/jpeg")]
    [TestCase("a/b.jpeg", "image/jpeg")]
    [TestCase("a/b.png", "image/png")]
    [TestCase("a/b.docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document")]
    [TestCase("a/b.txt", "text/plain")]
    [TestCase("a/b.html", "application/octet-stream")]
    [TestCase("a/b.svg", "application/octet-stream")]
    [TestCase("a/b", "application/octet-stream")]
    public void ContentType_IsKnownOnlyForTheDefaultTypes_OtherwiseOctetStream(string storedPath, string expected) =>
        Assert.That(CustomFieldFile.ContentType(storedPath), Is.EqualTo(expected));

    [Test]
    public void EveryDefaultAllowedType_HasAContentType()
    {
        foreach (var type in CustomFieldFileDefaults.AllowedFileTypes)
        {
            Assert.That(CustomFieldFile.ContentType($"a/b.{type}"), Is.Not.EqualTo("application/octet-stream"), type);
        }
    }
}
