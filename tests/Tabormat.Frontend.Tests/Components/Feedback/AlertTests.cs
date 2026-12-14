using Bunit;
using Tabormat.Frontend.Components.Feedback;
using static Tabormat.Frontend.Components.Feedback.Alert;

namespace Tabormat.Frontend.Tests.Components.Feedback;

[TestFixture]
public class AlertTests : BunitContext
{
    private IRenderedComponent<Alert> RenderAlert(AlertVariant variant = AlertVariant.Info, string? title = null, string? message = null,
        bool closeable = false, Action? onClose = null) =>
        Render<Alert>(p =>
        {
            p.Add(x => x.Variant, variant).Add(x => x.Title, title).Add(x => x.Message, message).Add(x => x.Closeable, closeable);
            if (onClose is not null)
            {
                p.Add(x => x.OnClose, onClose);
            }
        });

    [Test]
    public void TitleAndMessage_RenderInAnAlertRegion_TitleFirst()
    {
        var cut = RenderAlert(title: "Přihláška nebyla odeslána", message: "Doplňte prosím údaje o dítěti.");

        var alert = cut.Find("[role=alert]");
        Assert.Multiple(() =>
        {
            Assert.That(alert.QuerySelector("h4")!.TextContent, Is.EqualTo("Přihláška nebyla odeslána"));
            Assert.That(alert.QuerySelector("p")!.TextContent, Is.EqualTo("Doplňte prosím údaje o dítěti."));
            Assert.That(alert.QuerySelector("h4")!.CompareDocumentPosition(alert.QuerySelector("p")!) & AngleSharp.Dom.DocumentPositions.Following,
                Is.EqualTo(AngleSharp.Dom.DocumentPositions.Following));
        });
    }

    [TestCase(null, null, 0, 0)]
    [TestCase("", "", 0, 0)]
    [TestCase("Titulek", null, 1, 0)]
    [TestCase(null, "Zpráva", 0, 1)]
    public void BlankTitleOrMessage_RendersNoEmptyElement(string? title, string? message, int headings, int paragraphs)
    {
        var cut = RenderAlert(title: title, message: message);

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("h4"), Has.Count.EqualTo(headings));
            Assert.That(cut.FindAll("p"), Has.Count.EqualTo(paragraphs));
            Assert.That(cut.FindAll("[role=alert]"), Has.Count.EqualTo(1));
        });
    }

    // Variant → status token and icon; the icon is decorative (the text carries the meaning).
    [TestCase(AlertVariant.Info, "bg-status-info-bg", "info")]
    [TestCase(AlertVariant.Success, "bg-status-success-bg", "check_circle")]
    [TestCase(AlertVariant.Warning, "bg-status-warning-bg", "warning")]
    [TestCase(AlertVariant.Error, "bg-status-error-bg", "error")]
    public void Variant_UsesItsStatusTokenAndIcon(AlertVariant variant, string background, string icon)
    {
        var cut = RenderAlert(variant, message: "Zpráva");

        var iconElement = cut.Find("[role=alert] span[aria-hidden='true']");
        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[role=alert]").ClassList, Does.Contain(background));
            Assert.That(iconElement.TextContent, Is.EqualTo(icon));
        });
    }

    [Test]
    public void Default_IsAnInfoAlertWithoutCloseButton()
    {
        var cut = Render<Alert>(p => p.Add(x => x.Message, "Zpráva"));

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[role=alert]").ClassList, Does.Contain("bg-status-info-bg"));
            Assert.That(cut.FindAll("button"), Is.Empty);
        });
    }

    [Test]
    public void Closeable_HasANamedCloseButton_ThatHidesTheAlertAndReportsIt()
    {
        var closed = 0;
        var cut = RenderAlert(message: "Zpráva", closeable: true, onClose: () => closed++);

        var button = cut.Find("button[aria-label='Zavřít']");
        Assert.That(button.GetAttribute("type"), Is.EqualTo("button"), "a close button inside a form must not submit it");
        button.Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[role=alert]"), Is.Empty);
            Assert.That(closed, Is.EqualTo(1));
        });
    }

    [Test]
    public void Close_WithoutCallback_StillHides_AndStaysHiddenOnRerender()
    {
        var cut = RenderAlert(message: "Zpráva", closeable: true);

        cut.Find("button").Click();
        cut.Render(p => p.Add(x => x.Message, "Nová zpráva"));

        Assert.That(cut.FindAll("[role=alert]"), Is.Empty);
    }

    // A standing note (placeholder data to replace) is part of the page, not an event: no role=alert, read in order.
    [Test]
    public void Note_HasNoAlertRole_AndTakesTheCallersAttributes()
    {
        var cut = Render<Alert>(p => p
            .Add(x => x.Variant, AlertVariant.Warning)
            .Add(x => x.Note, true)
            .Add(x => x.Message, "Vzorové údaje")
            .AddUnmatched("data-placeholder-supplier", true));

        var note = cut.Find("[data-placeholder-supplier]");
        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[role=alert]"), Is.Empty);
            Assert.That(note.GetAttribute("role"), Is.Null);
            Assert.That(note.ClassList, Does.Contain("bg-status-warning-bg"));
        });
    }

    // The title is h4 by default; a caller sets the level that fits its outline, or 0 for bold text (no heading).
    [TestCase(2, "h2")]
    [TestCase(4, "h4")]
    [TestCase(6, "h6")]
    [TestCase(0, "p")]
    public void TitleLevel_SetsTheTitleElement(int level, string element)
    {
        var cut = Render<Alert>(p => p.Add(x => x.Title, "Titulek").Add(x => x.TitleLevel, level));

        var title = cut.FindAll("h1, h2, h3, h4, h5, h6, p").Single();
        Assert.Multiple(() =>
        {
            Assert.That(title.TagName.ToLowerInvariant(), Is.EqualTo(element));
            Assert.That(title.TextContent, Is.EqualTo("Titulek"));
            Assert.That(title.ClassList, Does.Contain("font-bold"));
        });
    }
}
