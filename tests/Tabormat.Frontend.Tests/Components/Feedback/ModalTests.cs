using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Tabormat.Frontend.Components.Feedback;
using static Tabormat.Frontend.Components.Feedback.Modal;

namespace Tabormat.Frontend.Tests.Components.Feedback;

[TestFixture]
public class ModalTests : BunitContext
{
    private readonly List<bool> _isOpenChanges = new();
    private int _closes;

    // NUnit reuses the fixture instance for every test.
    [SetUp]
    public void ResetCallbacks()
    {
        _isOpenChanges.Clear();
        _closes = 0;
    }

    private static RenderFragment Text(string text) => b => b.AddContent(0, text);

    private IRenderedComponent<Modal> RenderModal(bool isOpen = true, string? title = "Smazat tábor", ModalSize? size = null,
        RenderFragment? header = null, RenderFragment? body = null, RenderFragment? footer = null) =>
        Render<Modal>(p =>
        {
            p.Add(x => x.IsOpen, isOpen)
                .Add(x => x.Title, title)
                .Add(x => x.Header, header)
                .Add(x => x.ChildContent, body ?? Text("Opravdu chcete tábor smazat?"))
                .Add(x => x.Footer, footer)
                .Add(x => x.IsOpenChanged, open => _isOpenChanges.Add(open))
                .Add(x => x.OnClose, () => _closes++);
            if (size is { } s)
            {
                p.Add(x => x.Size, s);
            }
        });

    [Test]
    public void Open_IsAModalDialogNamedByItsTitle()
    {
        var cut = RenderModal();

        var dialog = cut.Find("[role=dialog]");
        Assert.Multiple(() =>
        {
            Assert.That(dialog.GetAttribute("aria-modal"), Is.EqualTo("true"));
            Assert.That(cut.Find("#" + dialog.GetAttribute("aria-labelledby")).TextContent, Is.EqualTo("Smazat tábor"));
        });
    }

    [Test]
    public void Closed_RendersNothing()
    {
        Assert.That(RenderModal(isOpen: false).Markup.Trim(), Is.Empty);
    }

    [TestCase(null)]
    [TestCase("")]
    public void NoTitle_KeepsTheEmptyHeading(string? title)
    {
        Assert.That(RenderModal(title: title).Find("h2").TextContent, Is.Empty);
    }

    [Test]
    public void CustomHeader_ReplacesTheTitle()
    {
        var cut = RenderModal(title: "Ignorováno", header: b => { b.OpenElement(0, "strong"); b.AddContent(1, "Vlastní hlavička"); b.CloseElement(); });

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("h2"), Is.Empty);
            Assert.That(cut.Find("strong").TextContent, Is.EqualTo("Vlastní hlavička"));
        });
    }

    [Test]
    public void BodyAndFooter_RenderInTheirSections_FooterOnlyWhenGiven()
    {
        var withFooter = RenderModal(footer: Text("Tlačítka"));
        var withoutFooter = RenderModal();

        Assert.Multiple(() =>
        {
            Assert.That(withFooter.Find("[data-modal-body]").TextContent.Trim(), Is.EqualTo("Opravdu chcete tábor smazat?"));
            Assert.That(withFooter.Find("[data-modal-footer]").TextContent.Trim(), Is.EqualTo("Tlačítka"));
            Assert.That(withoutFooter.FindAll("[data-modal-footer]"), Is.Empty);
        });
    }

    // Pages pass footer buttons of 36–40 px (h-10, py-2); the footer lifts every one of them to a 44 px touch target.
    [Test]
    public void FooterButtons_AreAtLeastATouchTargetTall()
    {
        var cut = RenderModal(footer: Text("Tlačítka"));

        Assert.That(cut.Find("[data-modal-footer]").ClassList, Does.Contain("[&_button]:min-h-11"));
    }

    [TestCase(ModalSize.Sm, "max-w-sm")]
    [TestCase(ModalSize.Md, "max-w-lg")]
    [TestCase(ModalSize.Lg, "max-w-2xl")]
    [TestCase(ModalSize.Xl, "max-w-4xl")]
    [TestCase(null, "max-w-lg")]
    public void Size_SetsThePanelWidth(ModalSize? size, string expectedClass)
    {
        Assert.That(RenderModal(size: size).Find("[data-modal-panel]").ClassList, Does.Contain(expectedClass));
    }

    // Regression guard: a long body scrolls inside the dialog instead of pushing the footer off screen.
    [Test]
    public void LongContent_ScrollsInTheBody_WithinAViewportHighPanel()
    {
        var cut = RenderModal(footer: Text("Tlačítka"));

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-modal-panel]").ClassList, Does.Contain("max-h-[90vh]"));
            Assert.That(cut.Find("[data-modal-body]").ClassList, Does.Contain("overflow-y-auto").And.Contain("min-h-0"));
        });
    }

    // The dialog script (wwwroot/js/tabormat.js) clicks the dismiss control on Escape when the focus was lost to the page
    // and leaves Escape with the focus inside to this component.
    [Test]
    public void Dialog_DeclaresItsDismissControl_AndHandlesEscapeItself()
    {
        var cut = RenderModal();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[role='dialog']").GetAttribute("data-dialog-escape"), Is.EqualTo("component"));
            Assert.That(cut.FindAll("[data-dialog-dismiss]").Single().GetAttribute("aria-label"), Is.EqualTo("Zavřít"));
        });
    }

    [Test]
    public void CloseButton_IsA44pxNonSubmittingButton()
    {
        var close = RenderModal().Find("button[aria-label='Zavřít']");

        Assert.Multiple(() =>
        {
            Assert.That(close.GetAttribute("type"), Is.EqualTo("button"));
            Assert.That(close.ClassList, Does.Contain("h-11").And.Contain("w-11"));
        });
    }

    private static IEnumerable<TestCaseData> CloseMethods()
    {
        yield return new TestCaseData((Action<IRenderedComponent<Modal>>)(c => c.Find("button[aria-label='Zavřít']").Click())).SetArgDisplayNames("close button");
        yield return new TestCaseData((Action<IRenderedComponent<Modal>>)(c => c.Find("[data-modal-backdrop]").Click())).SetArgDisplayNames("backdrop");
        yield return new TestCaseData((Action<IRenderedComponent<Modal>>)(c => c.Find("[data-modal-panel]").KeyDown(new KeyboardEventArgs { Key = "Escape" }))).SetArgDisplayNames("Escape");
    }

    [TestCaseSource(nameof(CloseMethods))]
    public void EveryCloseMethod_ClosesAndRaisesBothCallbacksOnce(Action<IRenderedComponent<Modal>> close)
    {
        var cut = RenderModal();

        close(cut);

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[role=dialog]"), Is.Empty);
            Assert.That(_isOpenChanges, Is.EqualTo(new[] { false }));
            Assert.That(_closes, Is.EqualTo(1));
        });
    }

    [Test]
    public void OtherKey_KeepsTheDialogOpen()
    {
        var cut = RenderModal();

        cut.Find("[data-modal-panel]").KeyDown(new KeyboardEventArgs { Key = "Enter" });

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[role=dialog]"), Has.Count.EqualTo(1));
            Assert.That(_isOpenChanges, Is.Empty);
        });
    }

    [Test]
    public void Close_WithoutCallbacks_StillCloses()
    {
        var cut = Render<Modal>(p => p.Add(x => x.IsOpen, true).Add(x => x.Title, "Titulek"));

        cut.Find("button[aria-label='Zavřít']").Click();

        Assert.That(cut.FindAll("[role=dialog]"), Is.Empty);
    }
}
