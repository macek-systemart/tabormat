using Bunit;
using Microsoft.AspNetCore.Components;
using NUnit.Framework;
using Tabormat.Frontend.Components.Special;

namespace Tabormat.Frontend.Tests.Components.Special;

/// <summary>
/// B-104: phone browsers draw a PDF frame empty, so below sm the frame gives way to "Otevřít PDF" (a blob: URL in a new
/// tab); wider screens keep the frame.
/// </summary>
[TestFixture]
public class PdfPreviewTests
{
    private BunitContext _ctx = null!;

    private const string Pdf = "data:application/pdf;base64,JVBERg==";

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _ctx.JSInterop.Setup<string?>("Tabormat.createObjectUrl", i => (string?)i.Arguments[0] == Pdf).SetResult("blob:first");
        _ctx.JSInterop.Setup<string?>("Tabormat.createObjectUrl", i => (string?)i.Arguments[0] != Pdf).SetResult("blob:second");
        _ctx.JSInterop.SetupVoid("Tabormat.revokeObjectUrl", _ => true).SetVoidResult();
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<PdfPreview> Render(string dataUrl = Pdf) =>
        _ctx.Render<PdfPreview>(p => p
            .Add(x => x.DataUrl, dataUrl)
            .Add(x => x.Title, "Náhled faktury")
            .AddUnmatched("data-preview-iframe", true)
            .AddUnmatched("style", "height: 60vh;"));

    [Test]
    public void WiderScreens_ShowTheFrame_PhonesTheLinkToOpenThePdf()
    {
        var cut = Render();

        var frame = cut.Find("iframe");
        var link = cut.Find("[data-pdf-open] a[data-pdf-open-link]");
        Assert.Multiple(() =>
        {
            Assert.That(frame.GetAttribute("src"), Is.EqualTo(Pdf));
            Assert.That(frame.GetAttribute("title"), Is.EqualTo("Náhled faktury"));
            Assert.That(frame.ClassList, Does.Contain("hidden").And.Contain("sm:block"));
            Assert.That(frame.HasAttribute("data-preview-iframe") && frame.GetAttribute("style") == "height: 60vh;", Is.True, "the host's hooks are on the frame");
            Assert.That(cut.Find("[data-pdf-open]").ClassList, Does.Contain("sm:hidden"));
            Assert.That(link.TextContent.Trim(), Does.EndWith("Otevřít PDF"));
            Assert.That(link.GetAttribute("href"), Is.EqualTo("blob:first"));
            Assert.That(link.GetAttribute("target"), Is.EqualTo("_blank"));
            Assert.That(link.GetAttribute("rel"), Is.EqualTo("noopener"));
        });
    }

    // Another PDF in the same preview gets its own blob; the previous one is released, and the last one on disposal.
    [Test]
    public async Task AnotherPdf_ReleasesThePreviousBlob_AndDisposalTheLast()
    {
        var cut = Render();
        Assert.That(cut.Find("[data-pdf-open-link]").GetAttribute("href"), Is.EqualTo("blob:first"));

        cut.Render(p => p.Add(x => x.DataUrl, "data:application/pdf;base64,JVBERi0="));

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-pdf-open-link]").GetAttribute("href"), Is.EqualTo("blob:second")));
        Assert.That(_ctx.JSInterop.Invocations.Where(i => i.Identifier == "Tabormat.revokeObjectUrl").Select(i => i.Arguments[0]),
            Is.EqualTo(new object[] { "blob:first" }));

        await _ctx.DisposeComponentsAsync();

        Assert.That(_ctx.JSInterop.Invocations.Where(i => i.Identifier == "Tabormat.revokeObjectUrl").Select(i => i.Arguments[0]),
            Is.EqualTo(new object[] { "blob:first", "blob:second" }));
    }
}
