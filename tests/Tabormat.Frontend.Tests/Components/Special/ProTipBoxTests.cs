using Bunit;
using Tabormat.Frontend.Components.Special;

namespace Tabormat.Frontend.Tests.Components.Special;

[TestFixture]
public class ProTipBoxTests : BunitContext
{
    private int _dismissals;

    // NUnit reuses the fixture instance for every test.
    [SetUp]
    public void ResetDismissals() => _dismissals = 0;

    [Test]
    public void IsANote_WithALightbulbTitleAndMessage()
    {
        var cut = Render<ProTipBox>(p => p.Add(x => x.Title, "Tip pro pořadatele").Add(x => x.Message, "Šablony e-mailů můžete upravit v detailu tábora."));

        var note = cut.Find("[role=note]");
        Assert.Multiple(() =>
        {
            Assert.That(note.QuerySelector("span[aria-hidden='true']")!.TextContent, Is.EqualTo("lightbulb"));
            Assert.That(note.QuerySelector("h4")!.TextContent, Is.EqualTo("Tip pro pořadatele"));
            Assert.That(note.QuerySelector("p")!.TextContent, Is.EqualTo("Šablony e-mailů můžete upravit v detailu tábora."));
        });
    }

    [Test]
    public void Default_IsTitledTip_WithoutMessageOrDismissButton()
    {
        var cut = Render<ProTipBox>();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("h4").TextContent, Is.EqualTo("Tip"));
            Assert.That(cut.FindAll("p"), Is.Empty);
            Assert.That(cut.FindAll("button"), Is.Empty);
        });
    }

    [TestCase(null)]
    [TestCase("")]
    public void BlankMessage_RendersNoParagraph(string? message)
    {
        Assert.That(Render<ProTipBox>(p => p.Add(x => x.Message, message)).FindAll("p"), Is.Empty);
    }

    [Test]
    public void Dismissible_NamedCloseButton_HidesTheTipAndReportsIt()
    {
        var cut = Render<ProTipBox>(p => p.Add(x => x.Dismissible, true).Add(x => x.OnDismiss, () => _dismissals++));

        cut.Find("button[aria-label='Zavřít']").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[role=note]"), Is.Empty);
            Assert.That(_dismissals, Is.EqualTo(1));
        });
    }

    [Test]
    public void Dismiss_WithoutCallback_StillHides_AndStaysHiddenOnRerender()
    {
        var cut = Render<ProTipBox>(p => p.Add(x => x.Dismissible, true));

        cut.Find("button").Click();
        cut.Render(p => p.Add(x => x.Title, "Nový tip"));

        Assert.That(cut.FindAll("[role=note]"), Is.Empty);
    }
}
