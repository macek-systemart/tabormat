using Bunit;
using Microsoft.AspNetCore.Components.Web;
using Tabormat.Frontend.Components.Feedback;

namespace Tabormat.Frontend.Tests.Components.Feedback;

[TestFixture]
public class ConfirmDialogTests : BunitContext
{
    private readonly List<string> _events = new();

    // NUnit reuses the fixture instance for every test.
    [SetUp]
    public void ResetEvents() => _events.Clear();

    private IRenderedComponent<ConfirmDialog> RenderDialog(bool isOpen = true, bool danger = false, string? confirmText = null, string? cancelText = null) =>
        Render<ConfirmDialog>(p =>
        {
            p.Add(x => x.IsOpen, isOpen)
                .Add(x => x.Title, "Smazat přihlášku?")
                .Add(x => x.Message, "Přihláška Šárky Novákové bude trvale odstraněna.")
                .Add(x => x.Danger, danger)
                .Add(x => x.IsOpenChanged, open => _events.Add($"IsOpenChanged({open})"))
                .Add(x => x.OnConfirm, () => _events.Add("OnConfirm"))
                .Add(x => x.OnCancel, () => _events.Add("OnCancel"));
            if (confirmText is not null) p.Add(x => x.ConfirmText, confirmText);
            if (cancelText is not null) p.Add(x => x.CancelText, cancelText);
        });

    [Test]
    public void Open_ShowsTitleMessage_AndCancelBeforeConfirm_InASmallDialog()
    {
        var cut = RenderDialog();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[role=dialog] h2").TextContent, Is.EqualTo("Smazat přihlášku?"));
            Assert.That(cut.Find("[data-modal-body] p").TextContent, Is.EqualTo("Přihláška Šárky Novákové bude trvale odstraněna."));
            Assert.That(cut.FindAll("[data-modal-footer] button").Select(b => b.TextContent.Trim()), Is.EqualTo(new[] { "Zrušit", "Potvrdit" }));
            Assert.That(cut.FindAll("[data-modal-footer] button").Select(b => b.GetAttribute("type")), Is.All.EqualTo("button"));
            Assert.That(cut.FindComponent<Modal>().Instance.Size, Is.EqualTo(Modal.ModalSize.Sm));
        });
    }

    [Test]
    public void Closed_RendersNothing()
    {
        Assert.That(RenderDialog(isOpen: false).FindAll("[role=dialog]"), Is.Empty);
    }

    [Test]
    public void ButtonTexts_CanBeChanged()
    {
        var cut = RenderDialog(confirmText: "Smazat", cancelText: "Ponechat");

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-confirm]").TextContent.Trim(), Is.EqualTo("Smazat"));
            Assert.That(cut.Find("[data-cancel]").TextContent.Trim(), Is.EqualTo("Ponechat"));
        });
    }

    // A destructive action is red, anything else the primary green.
    [TestCase(true, "bg-danger", "bg-primary")]
    [TestCase(false, "bg-primary", "bg-danger")]
    public void Danger_MakesTheConfirmButtonRed(bool danger, string expected, string notExpected)
    {
        var confirm = RenderDialog(danger: danger).Find("[data-confirm]");

        Assert.That(confirm.ClassList, Does.Contain(expected).And.Not.Contain(notExpected));
    }

    [Test]
    public void Confirm_ClosesThenConfirms()
    {
        var cut = RenderDialog();

        cut.Find("[data-confirm]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_events, Is.EqualTo(new[] { "IsOpenChanged(False)", "OnConfirm" }));
            Assert.That(cut.FindAll("[role=dialog]"), Is.Empty);
        });
    }

    // A confirmation whose action can be refused (a wrong password): the dialog stays open after the confirmation and its owner closes it once the action
    // succeeds, so the field and what the refusal says stay where the user is.
    [Test]
    public void KeepOpenOnConfirm_ConfirmsWithoutClosing_TheOwnerClosesIt()
    {
        var cut = Render<ConfirmDialog>(p => p
            .Add(x => x.IsOpen, true)
            .Add(x => x.Title, "Zapnout?")
            .Add(x => x.KeepOpenOnConfirm, true)
            .Add(x => x.IsOpenChanged, open => _events.Add($"IsOpenChanged({open})"))
            .Add(x => x.OnConfirm, () => _events.Add("OnConfirm")));

        cut.Find("[data-confirm]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_events, Is.EqualTo(new[] { "OnConfirm" }));
            Assert.That(cut.FindAll("[role=dialog]"), Has.Count.EqualTo(1), "it stays open");
        });

        cut.Render(p => p.Add(x => x.IsOpen, false));

        Assert.That(cut.FindAll("[role=dialog]"), Is.Empty);
    }

    // A field the confirmation needs sits under the message; until it is filled the confirmation is disabled and pressing it does nothing.
    [Test]
    public void AFieldUnderTheMessage_AndADisabledConfirmation_ConfirmNothing()
    {
        var cut = Render<ConfirmDialog>(p => p
            .Add(x => x.IsOpen, true)
            .Add(x => x.Title, "Zapnout?")
            .Add(x => x.Message, "Zpráva")
            .Add(x => x.ConfirmDisabled, true)
            .Add(x => x.OnConfirm, () => _events.Add("OnConfirm"))
            .AddChildContent("<input data-field />"));

        cut.Find("[data-confirm]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-modal-body] p + [data-field]"), Is.Not.Null, "the field follows the message");
            Assert.That(cut.Find("[data-confirm]").HasAttribute("disabled"), Is.True);
            Assert.That(cut.Find("[data-confirm]").ClassList, Does.Contain("disabled:opacity-50"));
            Assert.That(_events, Is.Empty);
            Assert.That(cut.FindAll("[role=dialog]"), Has.Count.EqualTo(1), "it stays open");
        });
    }

    private static IEnumerable<TestCaseData> CancelMethods()
    {
        yield return new TestCaseData((Action<IRenderedComponent<ConfirmDialog>>)(c => c.Find("[data-cancel]").Click())).SetArgDisplayNames("Zrušit");
        yield return new TestCaseData((Action<IRenderedComponent<ConfirmDialog>>)(c => c.Find("button[aria-label='Zavřít']").Click())).SetArgDisplayNames("close button");
        yield return new TestCaseData((Action<IRenderedComponent<ConfirmDialog>>)(c => c.Find("[data-modal-backdrop]").Click())).SetArgDisplayNames("backdrop");
        yield return new TestCaseData((Action<IRenderedComponent<ConfirmDialog>>)(c => c.Find("[data-modal-panel]").KeyDown(new KeyboardEventArgs { Key = "Escape" }))).SetArgDisplayNames("Escape");
    }

    // However the dialog is dismissed, it counts as cancel – never as confirm.
    [TestCaseSource(nameof(CancelMethods))]
    public void EveryWayOut_ClosesThenCancels(Action<IRenderedComponent<ConfirmDialog>> dismiss)
    {
        var cut = RenderDialog();

        dismiss(cut);

        Assert.Multiple(() =>
        {
            Assert.That(_events, Is.EqualTo(new[] { "IsOpenChanged(False)", "OnCancel" }));
            Assert.That(cut.FindAll("[role=dialog]"), Is.Empty);
        });
    }

    [Test]
    public void ConfirmAndCancel_WithoutCallbacks_StillClose()
    {
        var confirmOnly = Render<ConfirmDialog>(p => p.Add(x => x.IsOpen, true).Add(x => x.Title, "A"));
        var cancelOnly = Render<ConfirmDialog>(p => p.Add(x => x.IsOpen, true).Add(x => x.Title, "B"));

        confirmOnly.Find("[data-confirm]").Click();
        cancelOnly.Find("[data-cancel]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(confirmOnly.FindAll("[role=dialog]"), Is.Empty);
            Assert.That(cancelOnly.FindAll("[role=dialog]"), Is.Empty);
        });
    }
}
