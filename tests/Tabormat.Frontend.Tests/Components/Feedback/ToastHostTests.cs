using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Tabormat.Frontend.Components.Feedback;
using Tabormat.Frontend.Services;

namespace Tabormat.Frontend.Tests.Components.Feedback;

[TestFixture]
public class ToastHostTests
{
    private BunitContext _ctx = null!;
    private FakeTimeProvider _time = null!;
    private IToastService _toasts = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _time = new FakeTimeProvider();
        _ctx.Services.AddSingleton<TimeProvider>(_time);
        _ctx.Services.AddScoped<IToastService, ToastService>();
        _toasts = _ctx.Services.GetRequiredService<IToastService>();
    }

    [TearDown]
    public void TearDown()
    {
        _ctx.Dispose();
    }

    private IRenderedComponent<ToastHost> RenderHost() => _ctx.Render<ToastHost>();

    // The host marshals ToastService.OnChange onto the renderer itself, so tests just call the service.
    private void Show(ToastLevel level, string message) => _toasts.Show(level, message);

    // === Live region ===

    [Test]
    public void Empty_RendersPoliteLiveRegionWithoutToasts()
    {
        var cut = RenderHost();

        var host = cut.Find("[data-toast-host]");
        Assert.Multiple(() =>
        {
            Assert.That(host.GetAttribute("role"), Is.EqualTo("status"));
            Assert.That(host.GetAttribute("aria-live"), Is.EqualTo("polite"));
            Assert.That(cut.FindAll("[data-toast]"), Is.Empty);
        });
    }

    [Test]
    public void LiveRegion_DoesNotBlockClicksOutsideToasts()
    {
        var cut = RenderHost();

        Assert.That(cut.Find("[data-toast-host]").ClassList, Does.Contain("pointer-events-none"));
    }

    [Test]
    public void ToastsAppearInsideTheLiveRegion()
    {
        var cut = RenderHost();

        Show(ToastLevel.Info, "Ahoj");

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-toast-host] [data-toast]"), Has.Count.EqualTo(1)));
    }

    // === Layout ===

    [Test]
    public void Layout_IsFullWidthAtTopOnMobileAndTopRightCardOnDesktop()
    {
        var classes = RenderHost().Find("[data-toast-host]").ClassList;

        Assert.Multiple(() =>
        {
            Assert.That(classes, Does.Contain("fixed"));
            Assert.That(classes, Does.Contain("top-0"));
            Assert.That(classes, Does.Contain("inset-x-0"));
            Assert.That(classes, Does.Contain("sm:right-4"));
            Assert.That(classes, Does.Contain("sm:top-4"));
            Assert.That(classes, Does.Contain("sm:w-96"));
        });
    }

    // === Per-level rendering ===

    [TestCase(ToastLevel.Success, "check_circle", "success", null)]
    [TestCase(ToastLevel.Error, "error", "error", "alert")]
    [TestCase(ToastLevel.Warning, "warning", "warning", null)]
    [TestCase(ToastLevel.Info, "info", "info", null)]
    public void Toast_RendersIconLevelAndRole(ToastLevel level, string icon, string levelName, string? role)
    {
        var cut = RenderHost();

        Show(level, "Zpráva");

        cut.WaitForAssertion(() =>
        {
            var toast = cut.Find("[data-toast]");
            Assert.Multiple(() =>
            {
                Assert.That(toast.GetAttribute("data-toast-level"), Is.EqualTo(levelName));
                Assert.That(toast.GetAttribute("role"), Is.EqualTo(role));
                Assert.That(toast.QuerySelector("span.material-symbols-outlined")!.TextContent.Trim(), Is.EqualTo(icon));
            });
        });
    }

    [TestCase(ToastLevel.Success, "bg-status-success-bg", "border-green-500")]
    [TestCase(ToastLevel.Error, "bg-status-error-bg", "border-red-500")]
    [TestCase(ToastLevel.Warning, "bg-status-warning-bg", "border-yellow-500")]
    [TestCase(ToastLevel.Info, "bg-status-info-bg", "border-blue-500")]
    public void Toast_UsesStatusDesignTokens(ToastLevel level, string background, string border)
    {
        var cut = RenderHost();

        Show(level, "Zpráva");

        cut.WaitForAssertion(() =>
        {
            var inner = cut.Find("[data-toast] > div");
            Assert.That(inner.ClassList, Does.Contain(background));
            Assert.That(inner.ClassList, Does.Contain(border));
        });
    }

    [Test]
    public void Toast_HasOpaqueCardBackgroundBeneathTranslucentStatusColor()
    {
        var cut = RenderHost();

        Show(ToastLevel.Error, "Zpráva");

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-toast]").ClassList, Does.Contain("bg-bg-card")));
    }

    [Test]
    public void Toast_RendersMessageText()
    {
        var cut = RenderHost();

        Show(ToastLevel.Success, "Tábor byl vytvořen");

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-toast] p").TextContent, Is.EqualTo("Tábor byl vytvořen")));
    }

    [Test]
    public void Toast_EncodesHtmlInMessage()
    {
        var cut = RenderHost();

        Show(ToastLevel.Error, "<b onclick=\"x()\">Chyba</b>");

        cut.WaitForAssertion(() =>
        {
            Assert.That(cut.Find("[data-toast] p").TextContent, Is.EqualTo("<b onclick=\"x()\">Chyba</b>"));
            Assert.That(cut.FindAll("[data-toast] b"), Is.Empty);
        });
    }

    [Test]
    public void Toast_IconsAreHiddenFromAssistiveTechnology()
    {
        var cut = RenderHost();

        Show(ToastLevel.Info, "Zpráva");

        cut.WaitForAssertion(() =>
        {
            var icons = cut.FindAll("[data-toast] span.material-symbols-outlined");
            Assert.That(icons, Has.Count.EqualTo(2));
            Assert.That(icons.Select(i => i.GetAttribute("aria-hidden")), Has.All.EqualTo("true"));
        });
    }

    [Test]
    public void MultipleToasts_AreRenderedOldestFirst()
    {
        var cut = RenderHost();

        Show(ToastLevel.Success, "první");
        Show(ToastLevel.Error, "druhý");

        cut.WaitForAssertion(() =>
        {
            var texts = cut.FindAll("[data-toast] p").Select(p => p.TextContent);
            Assert.That(texts, Is.EqualTo(new[] { "první", "druhý" }));
        });
    }

    // === Progress bar ===

    [Test]
    public void ProgressBar_AnimatesOverTheToastLifetime()
    {
        var cut = RenderHost();

        Show(ToastLevel.Info, "Zpráva");

        cut.WaitForAssertion(() =>
        {
            var bar = cut.Find("[data-toast-progress]");
            Assert.That(bar.GetAttribute("style"), Does.Contain("animation-duration: 5000ms"));
            Assert.That(bar.ClassList, Does.Contain("animate-toast-progress"));
        });
    }

    [Test]
    public void ProgressBar_IsDecorativeForAssistiveTechnology()
    {
        var cut = RenderHost();

        Show(ToastLevel.Info, "Zpráva");

        cut.WaitForAssertion(() =>
            Assert.That(cut.Find("[data-toast-progress-track]").GetAttribute("aria-hidden"), Is.EqualTo("true")));
    }

    // === Close button ===

    [Test]
    public void CloseButton_HasAccessibleName()
    {
        var cut = RenderHost();

        Show(ToastLevel.Info, "Zpráva");

        cut.WaitForAssertion(() =>
        {
            var button = cut.Find("[data-toast] button");
            Assert.That(button.GetAttribute("aria-label"), Is.EqualTo("Zavřít oznámení"));
            Assert.That(button.GetAttribute("type"), Is.EqualTo("button"));
        });
    }

    [Test]
    public void CloseButton_RemovesToastFromDomAndService()
    {
        var cut = RenderHost();
        Show(ToastLevel.Success, "Zpráva");
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-toast]"), Has.Count.EqualTo(1)));

        cut.Find("[data-toast] button").Click();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-toast]"), Is.Empty));
        Assert.That(_toasts.Toasts, Is.Empty);
    }

    [Test]
    public void CloseButton_RemovesOnlyTheClickedToast()
    {
        var cut = RenderHost();
        Show(ToastLevel.Success, "první");
        Show(ToastLevel.Error, "druhý");
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-toast]"), Has.Count.EqualTo(2)));

        cut.FindAll("[data-toast] button")[0].Click();

        cut.WaitForAssertion(() =>
        {
            var texts = cut.FindAll("[data-toast] p").Select(p => p.TextContent);
            Assert.That(texts, Is.EqualTo(new[] { "druhý" }));
        });
    }

    // === Auto-dismiss ===

    [Test]
    public void Toast_StaysUntilTimeoutElapses()
    {
        var cut = RenderHost();
        Show(ToastLevel.Info, "Zpráva");
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-toast]"), Has.Count.EqualTo(1)));

        _time.Advance(TimeSpan.FromSeconds(4.9));

        Assert.That(cut.FindAll("[data-toast]"), Has.Count.EqualTo(1));
    }

    [Test]
    public void Toast_IsRemovedAfterFiveSeconds()
    {
        var cut = RenderHost();
        Show(ToastLevel.Info, "Zpráva");
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-toast]"), Has.Count.EqualTo(1)));

        _time.Advance(TimeSpan.FromSeconds(5));

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-toast]"), Is.Empty));
    }

    [Test]
    public void Toasts_AreRemovedIndependentlyOnTheirOwnTimeout()
    {
        var cut = RenderHost();
        Show(ToastLevel.Info, "první");
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-toast]"), Has.Count.EqualTo(1)));
        _time.Advance(TimeSpan.FromSeconds(3));
        Show(ToastLevel.Info, "druhý");
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-toast]"), Has.Count.EqualTo(2)));

        _time.Advance(TimeSpan.FromSeconds(2));

        cut.WaitForAssertion(() =>
        {
            var texts = cut.FindAll("[data-toast] p").Select(p => p.TextContent);
            Assert.That(texts, Is.EqualTo(new[] { "druhý" }));
        });
    }

    // === Disposal ===

    [Test]
    public async Task AfterHostDisposed_ShowingToastDoesNotThrow()
    {
        var cut = RenderHost();
        await _ctx.DisposeComponentsAsync();

        Assert.DoesNotThrow(() => _toasts.Show(ToastLevel.Error, "pozdě"));
        Assert.DoesNotThrow(() => _time.Advance(TimeSpan.FromSeconds(10)));
        Assert.That(cut, Is.Not.Null);
    }

    [Test]
    public async Task AfterHostDisposed_DoesNotRerenderOnServiceChanges()
    {
        var cut = RenderHost();
        var renders = cut.RenderCount;
        await _ctx.DisposeComponentsAsync();

        _toasts.Show(ToastLevel.Info, "pozdě");

        Assert.That(cut.RenderCount, Is.EqualTo(renders));
    }
}
