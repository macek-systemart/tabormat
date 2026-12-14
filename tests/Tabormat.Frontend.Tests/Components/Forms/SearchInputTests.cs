using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Tabormat.Frontend.Components.Forms;

namespace Tabormat.Frontend.Tests.Components.Forms;

[TestFixture]
public class SearchInputTests : BunitContext
{
    [Test]
    public void RendersSearchIcon()
    {
        var cut = Render<SearchInput>();

        var icon = cut.Find("span.material-symbols-outlined");
        Assert.That(icon.TextContent.Trim(), Is.EqualTo("search"));
    }

    [Test]
    public void RendersInput_WithDefaultPlaceholder()
    {
        var cut = Render<SearchInput>();

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("placeholder"), Is.EqualTo("Hledat..."));
    }

    [Test]
    public void RendersInput_WithCustomPlaceholder()
    {
        var cut = Render<SearchInput>(parameters => parameters
            .Add(p => p.Placeholder, "Hledat tábory..."));

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("placeholder"), Is.EqualTo("Hledat tábory..."));
    }

    [Test]
    public void Input_HasTypeText()
    {
        var cut = Render<SearchInput>();

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("type"), Is.EqualTo("text"));
    }

    [Test]
    public void Value_IsRenderedInInput()
    {
        var cut = Render<SearchInput>(parameters => parameters
            .Add(p => p.Value, "tábor"));

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("value"), Is.EqualTo("tábor"));
    }

    [Test]
    public void TwoWayBinding_ValueChanged()
    {
        string? newValue = null;
        var cut = Render<SearchInput>(parameters => parameters
            .Add(p => p.Value, "")
            .Add(p => p.ValueChanged, (string? v) => newValue = v));

        var input = cut.Find("input");
        input.Input("hledaný text");

        Assert.That(newValue, Is.EqualTo("hledaný text"));
    }

    [Test]
    public void ClearButton_NotVisibleWhenEmpty()
    {
        var cut = Render<SearchInput>(parameters => parameters
            .Add(p => p.Value, ""));

        var buttons = cut.FindAll("button");
        Assert.That(buttons, Has.Count.EqualTo(0));
    }

    [Test]
    public void ClearButton_NotVisibleWhenNull()
    {
        var cut = Render<SearchInput>();

        var buttons = cut.FindAll("button");
        Assert.That(buttons, Has.Count.EqualTo(0));
    }

    [Test]
    public void ClearButton_VisibleWhenTextPresent()
    {
        var cut = Render<SearchInput>(parameters => parameters
            .Add(p => p.Value, "text"));

        var button = cut.Find("button");
        Assert.That(button, Is.Not.Null);
        Assert.That(button.GetAttribute("aria-label"), Is.EqualTo("Vymazat hledání"));
    }

    [Test]
    public void ClearButton_HasCloseIcon()
    {
        var cut = Render<SearchInput>(parameters => parameters
            .Add(p => p.Value, "text"));

        var button = cut.Find("button");
        var icon = button.QuerySelector("span.material-symbols-outlined");
        Assert.That(icon, Is.Not.Null);
        Assert.That(icon!.TextContent.Trim(), Is.EqualTo("close"));
    }

    [Test]
    public void ClearButton_ClearsValue()
    {
        string? clearedValue = null;
        var cut = Render<SearchInput>(parameters => parameters
            .Add(p => p.Value, "something")
            .Add(p => p.ValueChanged, (string? v) => clearedValue = v));

        var button = cut.Find("button");
        button.Click();

        Assert.That(clearedValue, Is.EqualTo(string.Empty));
    }

    [Test]
    public void ClearButton_CallsOnClear()
    {
        bool clearCalled = false;
        var cut = Render<SearchInput>(parameters => parameters
            .Add(p => p.Value, "something")
            .Add(p => p.OnClear, () => clearCalled = true));

        var button = cut.Find("button");
        button.Click();

        Assert.That(clearCalled, Is.True);
    }

    [Test]
    public void Input_HasAriaLabel()
    {
        var cut = Render<SearchInput>(parameters => parameters
            .Add(p => p.Placeholder, "Hledat tábory..."));

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("aria-label"), Is.EqualTo("Hledat tábory..."));
    }

    [Test]
    public void Input_HasDefaultAriaLabel_WhenNoPlaceholder()
    {
        var cut = Render<SearchInput>(parameters => parameters
            .Add(p => p.Placeholder, (string?)null));

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("aria-label"), Is.EqualTo("Hledat"));
    }

    [Test]
    public void ValueChanged_CalledImmediately_NotDebounced()
    {
        string? newValue = null;
        var cut = Render<SearchInput>(parameters => parameters
            .Add(p => p.Value, "")
            .Add(p => p.ValueChanged, (string? v) => newValue = v));

        var input = cut.Find("input");
        input.Input("instant");

        // ValueChanged should fire immediately (not debounced)
        Assert.That(newValue, Is.EqualTo("instant"));
    }
}

/// <summary>The search runs once, 300 ms after the last keystroke, on a FakeTimeProvider (no real waiting).</summary>
[TestFixture]
public class SearchInputDebounceTests
{
    private BunitContext _ctx = null!;
    private FakeTimeProvider _time = null!;
    private List<string?> _searches = null!;
    private int _clears;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _time = new FakeTimeProvider(new DateTimeOffset(2026, 6, 15, 10, 0, 0, TimeSpan.Zero));
        _ctx.Services.AddSingleton<TimeProvider>(_time);
        _searches = new List<string?>();
        _clears = 0;
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<SearchInput> RenderSearch() =>
        _ctx.Render<SearchInput>(p => p
            .Add(x => x.Value, "")
            .Add(x => x.OnSearch, (string? v) => _searches.Add(v))
            .Add(x => x.OnClear, () => _clears++));

    [Test]
    public void FastTyping_SearchesOnce_WithTheLastValue_300msAfterTheLastKeystroke()
    {
        var cut = RenderSearch();

        cut.Find("input").Input("t");
        _time.Advance(TimeSpan.FromMilliseconds(200));
        cut.Find("input").Input("tá");
        _time.Advance(TimeSpan.FromMilliseconds(200));
        cut.Find("input").Input("tábor");
        _time.Advance(TimeSpan.FromMilliseconds(299));
        Assert.That(_searches, Is.Empty, "still inside the delay after the last keystroke");

        _time.Advance(TimeSpan.FromMilliseconds(1));

        cut.WaitForAssertion(() => Assert.That(_searches, Is.EqualTo(new[] { "tábor" })));
    }

    [Test]
    public void SeparateSearches_EachRunAfterItsOwnDelay()
    {
        var cut = RenderSearch();

        cut.Find("input").Input("Sázava");
        _time.Advance(SearchInput.DebounceDelay);
        cut.WaitForAssertion(() => Assert.That(_searches, Has.Count.EqualTo(1)));
        cut.Find("input").Input("Jihlava");
        _time.Advance(SearchInput.DebounceDelay);

        cut.WaitForAssertion(() => Assert.That(_searches, Is.EqualTo(new[] { "Sázava", "Jihlava" })));
    }

    [Test]
    public void Clear_CancelsThePendingSearch_AndReportsTheClear()
    {
        var cut = RenderSearch();

        cut.Find("input").Input("tábor");
        cut.Find("button[aria-label='Vymazat hledání']").Click();
        _time.Advance(TimeSpan.FromSeconds(1));

        Assert.Multiple(() =>
        {
            Assert.That(_searches, Is.Empty);
            Assert.That(_clears, Is.EqualTo(1));
            Assert.That(cut.Find("input").GetAttribute("value"), Is.Empty);
        });
    }

    // Regression: SearchInput had a Dispose method but did not implement IDisposable, so Blazor never called it and a
    // search typed just before leaving the page still ran on the page that was gone.
    [Test]
    public async Task LeavingThePage_CancelsThePendingSearch()
    {
        var cut = RenderSearch();
        cut.Find("input").Input("tábor");

        await _ctx.DisposeComponentsAsync();
        _time.Advance(TimeSpan.FromSeconds(1));

        Assert.That(_searches, Is.Empty);
    }
}
