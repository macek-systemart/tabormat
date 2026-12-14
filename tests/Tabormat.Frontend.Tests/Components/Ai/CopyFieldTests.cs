using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.Components.Ai;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;

namespace Tabormat.Frontend.Tests.Components.Ai;

// The text of the tab /ai-asistent that is copied into another application (the address, a command, an instruction): shown and put on the clipboard.
[TestFixture]
public class CopyFieldTests
{
    private const string Text = "claude mcp add --transport http tabormat https://api.example.cz/mcp";

    private BunitContext _ctx = null!;
    private FakeNotificationService _notifications = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _notifications = new FakeNotificationService();
        _ctx.Services.AddSingleton<INotificationService>(_notifications);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    [Test]
    public void ShowsTheText_AndAButtonWithAnAccessibleName()
    {
        var cut = _ctx.Render<CopyField>(p => p.Add(x => x.Value, Text).Add(x => x.AriaLabel, "Kopírovat příkaz"));

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-copy-text]").TextContent.Trim(), Is.EqualTo(Text));
            Assert.That(cut.Find("[data-copy-button]").TextContent.Trim(), Does.EndWith("Kopírovat"));
            Assert.That(cut.Find("[data-copy-button]").GetAttribute("aria-label"), Is.EqualTo("Kopírovat příkaz"));
        });
    }

    [Test]
    public void WithoutAnAriaLabel_TheButtonIsNamedByItsLabel()
    {
        var cut = _ctx.Render<CopyField>(p => p.Add(x => x.Value, Text));

        Assert.That(cut.Find("[data-copy-button]").GetAttribute("aria-label"), Is.EqualTo("Kopírovat"));
    }

    [Test]
    public void TheButton_CopiesTheText_AndSaysSo()
    {
        _ctx.JSInterop.SetupVoid("Tabormat.copyToClipboard", Text).SetVoidResult();
        var cut = _ctx.Render<CopyField>(p => p.Add(x => x.Value, Text).Add(x => x.CopiedMessage, "Příkaz zkopírován do schránky"));

        cut.Find("[data-copy-button]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_ctx.JSInterop.Invocations.Count(i => i.Identifier == "Tabormat.copyToClipboard"), Is.EqualTo(1));
            Assert.That(_notifications.LastSuccessMessage, Is.EqualTo("Příkaz zkopírován do schránky"));
            Assert.That(cut.FindAll("[data-copy-error]"), Is.Empty);
        });
    }

    [Test]
    public void AClipboardThatRefuses_LeavesTheTextToCopyByHand()
    {
        _ctx.JSInterop.SetupVoid("Tabormat.copyToClipboard", Text).SetException(new InvalidOperationException("denied"));
        var cut = _ctx.Render<CopyField>(p => p.Add(x => x.Value, Text));

        cut.Find("[data-copy-button]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-copy-error]").TextContent, Does.Contain("zkopírujte ručně"));
            Assert.That(_notifications.LastSuccessMessage, Is.Null);
            Assert.That(cut.Find("[data-copy-text]").TextContent.Trim(), Is.EqualTo(Text), "the text stays on the screen");
        });
    }

    [Test]
    public void ACopyAfterAFailure_ClearsTheError()
    {
        var setup = _ctx.JSInterop.SetupVoid("Tabormat.copyToClipboard", Text);
        setup.SetException(new InvalidOperationException("denied"));
        var cut = _ctx.Render<CopyField>(p => p.Add(x => x.Value, Text));
        cut.Find("[data-copy-button]").Click();
        Assert.That(cut.FindAll("[data-copy-error]"), Has.Count.EqualTo(1));

        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.JSInterop.SetupVoid("Tabormat.copyToClipboard", Text).SetVoidResult();
        cut.Find("[data-copy-button]").Click();

        Assert.That(cut.FindAll("[data-copy-error]"), Is.Empty);
    }

    [Test]
    public void ExtraAttributes_LandOnTheBox()
    {
        var cut = _ctx.Render<CopyField>(p => p.Add(x => x.Value, Text).AddUnmatched("data-mcp-url", "true"));

        Assert.That(cut.Find("[data-mcp-url]").QuerySelector("[data-copy-text]"), Is.Not.Null);
    }

    [Test]
    public void Monospace_BreaksAnywhere_SoALongCommandNeverWidensThePage()
    {
        var cut = _ctx.Render<CopyField>(p => p.Add(x => x.Value, Text).Add(x => x.Monospace, true));

        Assert.That(cut.Find("[data-copy-text]").ClassList, Does.Contain("font-mono").And.Contain("wrap-anywhere"));
    }
}
