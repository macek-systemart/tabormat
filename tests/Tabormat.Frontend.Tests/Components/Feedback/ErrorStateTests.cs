using Bunit;
using NUnit.Framework;
using Tabormat.Frontend.Components.Feedback;

namespace Tabormat.Frontend.Tests.Components.Feedback;

[TestFixture]
public class ErrorStateTests : BunitContext
{
    [Test]
    public void RetryButton_IsA44pxTouchTarget()
    {
        var cut = Render<ErrorState>(p => p
            .Add(c => c.Message, "Nepodařilo se načíst data.")
            .Add(c => c.OnRetry, () => { }));

        Assert.That(cut.Find("[data-retry-button]").ClassList, Does.Contain("h-11"));
    }

    // ============================================================
    // BASIC RENDERING
    // ============================================================

    [Test]
    public void RendersMessage()
    {
        var cut = Render<ErrorState>(p => p
            .Add(c => c.Message, "Nepodařilo se načíst data."));

        Assert.That(cut.Markup, Does.Contain("Nepodařilo se načíst data."));
    }

    [Test]
    public void HasAlertRole()
    {
        var cut = Render<ErrorState>(p => p
            .Add(c => c.Message, "Chyba"));

        Assert.That(cut.Markup, Does.Contain("role=\"alert\""));
    }

    [Test]
    public void HasDataErrorStateAttribute()
    {
        var cut = Render<ErrorState>(p => p
            .Add(c => c.Message, "Chyba"));

        var element = cut.Find("[data-error-state]");
        Assert.That(element, Is.Not.Null);
    }

    // ============================================================
    // SERVER ERROR (default)
    // ============================================================

    [Test]
    public void ShowsServerErrorTitle_WhenNotNetworkError()
    {
        var cut = Render<ErrorState>(p => p
            .Add(c => c.Message, "Chyba serveru.")
            .Add(c => c.IsNetworkError, false));

        Assert.That(cut.Find("h3").TextContent, Is.EqualTo("Nepodařilo se načíst data"));
    }

    [Test]
    public void ShowsErrorOutlineIcon_WhenNotNetworkError()
    {
        var cut = Render<ErrorState>(p => p
            .Add(c => c.Message, "Chyba")
            .Add(c => c.IsNetworkError, false));

        Assert.That(cut.Markup, Does.Contain("error_outline"));
    }

    [Test]
    public void ShowsRedBackground_WhenNotNetworkError()
    {
        var cut = Render<ErrorState>(p => p
            .Add(c => c.Message, "Chyba")
            .Add(c => c.IsNetworkError, false));

        Assert.That(cut.Markup, Does.Contain("bg-status-error-bg"));
    }

    [Test]
    public void ShowsRedText_WhenNotNetworkError()
    {
        var cut = Render<ErrorState>(p => p
            .Add(c => c.Message, "Chyba")
            .Add(c => c.IsNetworkError, false));

        Assert.That(cut.Markup, Does.Contain("text-status-error-text"));
    }

    // ============================================================
    // NETWORK ERROR
    // ============================================================

    [Test]
    public void ShowsNetworkErrorTitle_WhenNetworkError()
    {
        var cut = Render<ErrorState>(p => p
            .Add(c => c.Message, "Nepodařilo se připojit k serveru.")
            .Add(c => c.IsNetworkError, true));

        Assert.That(cut.Find("h3").TextContent, Is.EqualTo("Chyba připojení"));
    }

    [Test]
    public void ShowsWifiOffIcon_WhenNetworkError()
    {
        var cut = Render<ErrorState>(p => p
            .Add(c => c.Message, "Chyba sítě")
            .Add(c => c.IsNetworkError, true));

        Assert.That(cut.Markup, Does.Contain("wifi_off"));
    }

    [Test]
    public void ShowsWarningBackground_WhenNetworkError()
    {
        var cut = Render<ErrorState>(p => p
            .Add(c => c.Message, "Chyba")
            .Add(c => c.IsNetworkError, true));

        Assert.That(cut.Markup, Does.Contain("bg-status-warning-bg"));
    }

    [Test]
    public void ShowsWarningText_WhenNetworkError()
    {
        var cut = Render<ErrorState>(p => p
            .Add(c => c.Message, "Chyba")
            .Add(c => c.IsNetworkError, true));

        Assert.That(cut.Markup, Does.Contain("text-status-warning-text"));
    }

    // ============================================================
    // CUSTOM TITLE
    // ============================================================

    [Test]
    public void ShowsCustomTitle_WhenProvided()
    {
        var cut = Render<ErrorState>(p => p
            .Add(c => c.Message, "Detail chyby")
            .Add(c => c.Title, "Vlastní nadpis"));

        Assert.That(cut.Markup, Does.Contain("Vlastní nadpis"));
        Assert.That(cut.Markup, Does.Not.Contain("Nepodařilo se načíst data"));
    }

    // ============================================================
    // RETRY BUTTON
    // ============================================================

    [Test]
    public void ShowsRetryButton_WhenOnRetryProvided()
    {
        var cut = Render<ErrorState>(p => p
            .Add(c => c.Message, "Chyba")
            .Add(c => c.OnRetry, () => { }));

        var button = cut.Find("[data-retry-button]");
        Assert.That(button, Is.Not.Null);
        Assert.That(button.TextContent, Does.Contain("Zkusit znovu"));
    }

    [Test]
    public void ShowsRefreshIcon_InRetryButton()
    {
        var cut = Render<ErrorState>(p => p
            .Add(c => c.Message, "Chyba")
            .Add(c => c.OnRetry, () => { }));

        var button = cut.Find("[data-retry-button]");
        Assert.That(button.InnerHtml, Does.Contain("refresh"));
    }

    [Test]
    public void DoesNotShowRetryButton_WhenNoOnRetry()
    {
        var cut = Render<ErrorState>(p => p
            .Add(c => c.Message, "Chyba"));

        var buttons = cut.FindAll("[data-retry-button]");
        Assert.That(buttons.Count, Is.EqualTo(0));
    }

    [Test]
    public void RetryButton_InvokesCallback()
    {
        var retryCount = 0;

        var cut = Render<ErrorState>(p => p
            .Add(c => c.Message, "Chyba")
            .Add(c => c.OnRetry, () => { retryCount++; }));

        cut.Find("[data-retry-button]").Click();

        Assert.That(retryCount, Is.EqualTo(1));
    }

    [Test]
    public void RetryButton_HasDataAttribute()
    {
        var cut = Render<ErrorState>(p => p
            .Add(c => c.Message, "Chyba")
            .Add(c => c.OnRetry, () => { }));

        Assert.That(cut.FindAll("[data-retry-button]").Count, Is.EqualTo(1));
    }

    // ============================================================
    // CZECH TEXT
    // ============================================================
}
