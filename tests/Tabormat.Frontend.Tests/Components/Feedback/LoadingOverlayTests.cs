using Bunit;
using Tabormat.Frontend.Components.Feedback;

namespace Tabormat.Frontend.Tests.Components.Feedback;

[TestFixture]
public class LoadingOverlayTests : BunitContext
{
    [TestCase(null, false)]
    [TestCase("Ukládám…", false)]
    [TestCase("Ukládám…", true)]
    public void NotLoading_RendersNothing(string? message, bool fullScreen)
    {
        var cut = Render<LoadingOverlay>(p => p.Add(x => x.IsLoading, false).Add(x => x.Message, message).Add(x => x.FullScreen, fullScreen));

        Assert.That(cut.Markup.Trim(), Is.Empty);
    }

    [Test]
    public void Loading_IsAnnouncedAsCzechStatus_WithTheMessage()
    {
        var cut = Render<LoadingOverlay>(p => p.Add(x => x.IsLoading, true).Add(x => x.Message, "Generuji faktury…"));

        var status = cut.Find("[role=status]");
        Assert.Multiple(() =>
        {
            Assert.That(status.GetAttribute("aria-label"), Is.EqualTo("Načítání"));
            Assert.That(status.QuerySelector("p")!.TextContent, Is.EqualTo("Generuji faktury…"));
        });
    }

    [TestCase(null)]
    [TestCase("")]
    public void Loading_WithoutMessage_ShowsOnlyTheSpinner(string? message)
    {
        var cut = Render<LoadingOverlay>(p => p.Add(x => x.IsLoading, true).Add(x => x.Message, message));

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[role=status]"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("p"), Is.Empty);
        });
    }

    // Full screen covers the viewport; otherwise the overlay covers only its positioned parent (a card, a table).
    [TestCase(true, "fixed", "absolute")]
    [TestCase(false, "absolute", "fixed")]
    public void FullScreen_CoversTheViewport_OtherwiseTheParent(bool fullScreen, string expected, string notExpected)
    {
        var cut = Render<LoadingOverlay>(p => p.Add(x => x.IsLoading, true).Add(x => x.FullScreen, fullScreen));

        Assert.That(cut.Find("[role=status]").ClassList, Does.Contain(expected).And.Not.Contain(notExpected));
    }

    [Test]
    public void FullScreen_IsOffByDefault()
    {
        var cut = Render<LoadingOverlay>(p => p.Add(x => x.IsLoading, true));

        Assert.That(cut.Find("[role=status]").ClassList, Does.Contain("absolute"));
    }
}
