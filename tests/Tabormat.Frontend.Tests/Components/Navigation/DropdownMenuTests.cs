using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Tabormat.Frontend.Components.Navigation;
using static Tabormat.Frontend.Components.Navigation.DropdownMenu;

namespace Tabormat.Frontend.Tests.Components.Navigation;

[TestFixture]
public class DropdownMenuTests
{
    private BunitContext _ctx = null!;
    private List<string> _selected = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _selected = [];
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private BunitJSInterop JSInterop => _ctx.JSInterop;

    private IRenderedComponent<DropdownMenu> RenderMenu() =>
        _ctx.Render<DropdownMenu>(p => p
            .Add(x => x.TriggerContent, (RenderFragment)(b => b.AddContent(0, "Export")))
            .Add(x => x.Items, new List<MenuItem>
            {
                new("Export CSV", "description", EventCallback.Factory.Create(this, () => Select("csv")), new Dictionary<string, object> { ["data-csv"] = true }),
                new("Export Excel", "table_chart", EventCallback.Factory.Create(this, () => Select("excel"))),
                new("Export PDF", null, EventCallback.Factory.Create(this, () => Select("pdf"))),
            }));

    private Task Select(string item)
    {
        _selected.Add(item);
        return Task.CompletedTask;
    }

    private static IElement Trigger(IRenderedComponent<DropdownMenu> cut) => cut.Find("button[aria-haspopup='menu']");

    // bUnit prints the ElementReference id only in the render that created the element, so ids are read right then.
    private static string RefId(IElement element)
    {
        var id = element.GetAttribute("blazor:elementReference");
        Assert.That(id, Is.Not.Null.And.Not.Empty, "element reference id is printed in the render that created the element");
        return id!;
    }

    private static string[] ItemRefIds(IRenderedComponent<DropdownMenu> cut) =>
        cut.FindAll("[role='menuitem']").Select(RefId).ToArray();

    private int FocusCallsOn(string refId) => JSInterop.Invocations
        .Count(i => i.Identifier == "Blazor._internal.domWrapper.focus" && i.Arguments[0] is ElementReference r && r.Id == refId);

    private string LastFocusedRefId() => JSInterop.VerifyFocusAsyncInvoke(calledTimes: JSInterop.Invocations.Count(i => i.Identifier.EndsWith("focus", StringComparison.Ordinal)))
        .Last().Arguments[0] is ElementReference r ? r.Id : string.Empty;

    [Test]
    public void Initially_MenuIsClosedAndTriggerAdvertisesIt()
    {
        var cut = RenderMenu();

        var trigger = Trigger(cut);
        Assert.That(trigger.GetAttribute("aria-expanded"), Is.EqualTo("false"));
        Assert.That(trigger.GetAttribute("aria-controls"), Is.Null);
        Assert.That(cut.FindAll("[role='menu']"), Is.Empty);
    }

    [Test]
    public void MouseClick_OpensMenuLabelledByTrigger_WithoutMovingFocus()
    {
        var cut = RenderMenu();

        Trigger(cut).Click(new MouseEventArgs { Detail = 1 });

        var trigger = Trigger(cut);
        var menu = cut.Find("[role='menu']");
        Assert.That(trigger.GetAttribute("aria-expanded"), Is.EqualTo("true"));
        Assert.That(trigger.GetAttribute("aria-controls"), Is.EqualTo(menu.Id));
        Assert.That(menu.GetAttribute("aria-labelledby"), Is.EqualTo(trigger.Id));
        Assert.That(menu.QuerySelectorAll("[role='menuitem']").Select(i => i.TextContent.Trim()),
            Is.EqualTo(new[] { "descriptionExport CSV", "table_chartExport Excel", "Export PDF" }));
        JSInterop.VerifyNotInvoke("Blazor._internal.domWrapper.focus");
    }

    [Test]
    public void KeyboardActivation_OpensMenuAndFocusesFirstItem()
    {
        var cut = RenderMenu();

        // Enter/Space on a button produce a click with detail 0.
        Trigger(cut).Click(new MouseEventArgs { Detail = 0 });

        Assert.That(LastFocusedRefId(), Is.EqualTo(ItemRefIds(cut)[0]));
    }

    [Test]
    public void ArrowUpOnTrigger_OpensMenuOnLastItem()
    {
        var cut = RenderMenu();

        Trigger(cut).KeyDown(new KeyboardEventArgs { Key = "ArrowUp" });

        Assert.That(LastFocusedRefId(), Is.EqualTo(ItemRefIds(cut)[2]));
    }

    [TestCase("ArrowDown", 1)]
    [TestCase("ArrowUp", 2)]
    [TestCase("End", 2)]
    [TestCase("Home", 0)]
    public void ArrowKeysInMenu_MoveFocusBetweenItems(string key, int expectedIndex)
    {
        var cut = RenderMenu();
        Trigger(cut).KeyDown(new KeyboardEventArgs { Key = "ArrowDown" });
        var items = ItemRefIds(cut);
        cut.FindAll("[role='menuitem']")[0].Focus();

        cut.Find("[role='menu']").KeyDown(new KeyboardEventArgs { Key = key });

        Assert.That(LastFocusedRefId(), Is.EqualTo(items[expectedIndex]));
    }

    [Test]
    public void EnterInMenu_RunsFocusedItemOnce_ClosesMenuAndReturnsFocusToTrigger()
    {
        var cut = RenderMenu();
        var trigger = RefId(Trigger(cut));
        Trigger(cut).KeyDown(new KeyboardEventArgs { Key = "ArrowDown" });
        cut.FindAll("[role='menuitem']")[1].Focus();

        cut.Find("[role='menu']").KeyDown(new KeyboardEventArgs { Key = "Enter" });

        Assert.That(_selected, Is.EqualTo(new[] { "excel" }));
        Assert.That(cut.FindAll("[role='menu']"), Is.Empty);
        Assert.That(LastFocusedRefId(), Is.EqualTo(trigger));
    }

    [Test]
    public void EscapeInMenu_ClosesWithoutActionAndReturnsFocusToTrigger()
    {
        var cut = RenderMenu();
        var trigger = RefId(Trigger(cut));
        Trigger(cut).KeyDown(new KeyboardEventArgs { Key = "ArrowDown" });

        cut.Find("[role='menu']").KeyDown(new KeyboardEventArgs { Key = "Escape" });

        Assert.That(cut.FindAll("[role='menu']"), Is.Empty);
        Assert.That(_selected, Is.Empty);
        Assert.That(Trigger(cut).GetAttribute("aria-expanded"), Is.EqualTo("false"));
        Assert.That(LastFocusedRefId(), Is.EqualTo(trigger));
    }

    [Test]
    public void ClickOnItem_RunsItOnce_ClosesMenuAndReturnsFocusToTrigger()
    {
        var cut = RenderMenu();
        var trigger = RefId(Trigger(cut));
        Trigger(cut).Click(new MouseEventArgs { Detail = 1 });

        cut.Find("[data-csv]").Click(new MouseEventArgs { Detail = 1 });

        Assert.That(_selected, Is.EqualTo(new[] { "csv" }));
        Assert.That(cut.FindAll("[role='menu']"), Is.Empty);
        Assert.That(LastFocusedRefId(), Is.EqualTo(trigger));
    }

    [Test]
    public void ClickOutside_ClosesMenuWithoutAction()
    {
        var cut = RenderMenu();
        Trigger(cut).Click(new MouseEventArgs { Detail = 1 });

        cut.Find("[data-dropdown-backdrop]").Click();

        Assert.That(cut.FindAll("[role='menu']"), Is.Empty);
        Assert.That(_selected, Is.Empty);
    }

    [Test]
    public void TabFromOpenTrigger_ClosesMenu()
    {
        var cut = RenderMenu();
        Trigger(cut).Click(new MouseEventArgs { Detail = 1 });

        Trigger(cut).KeyDown(new KeyboardEventArgs { Key = "Tab" });

        Assert.That(cut.FindAll("[role='menu']"), Is.Empty);
        JSInterop.VerifyNotInvoke("Blazor._internal.domWrapper.focus");
    }

    [Test]
    public void SecondClickOnTrigger_ClosesMenu()
    {
        var cut = RenderMenu();
        Trigger(cut).Click(new MouseEventArgs { Detail = 1 });

        Trigger(cut).Click(new MouseEventArgs { Detail = 1 });

        Assert.That(cut.FindAll("[role='menu']"), Is.Empty);
    }

    [Test]
    public async Task EnterOnItemThatDisablesTrigger_ReturnsFocusToTriggerOnceItIsEnabledAgain()
    {
        var action = new TaskCompletionSource();
        var cut = _ctx.Render<BusyMenuHost>(p => p.Add(x => x.Action, action.Task));
        IElement HostTrigger() => cut.Find("button[aria-haspopup='menu']");
        var trigger = RefId(HostTrigger());
        HostTrigger().KeyDown(new KeyboardEventArgs { Key = "ArrowDown" });

        var select = cut.Find("[role='menu']").KeyDownAsync(new KeyboardEventArgs { Key = "Enter" });

        // The action disables the trigger in the same render as the menu closes; a disabled button cannot take focus
        // (the browser would leave it on <body>), so the focus must wait.
        Assert.That(HostTrigger().HasAttribute("disabled"), Is.True);
        Assert.That(FocusCallsOn(trigger), Is.Zero);

        action.SetResult();
        await select;

        Assert.That(HostTrigger().HasAttribute("disabled"), Is.False);
        Assert.That(FocusCallsOn(trigger), Is.EqualTo(1));
        Assert.That(LastFocusedRefId(), Is.EqualTo(trigger));
    }

    // B-103: a menu in a scrolling table (the invoice row) would be clipped as an absolute panel; a floating menu is
    // fixed to the viewport and placed next to its trigger by script once per opening.
    [Test]
    public void FloatingMenu_IsPlacedNextToTheTrigger_OncePerOpening()
    {
        JSInterop.SetupVoid("Tabormat.placeMenu", _ => true).SetVoidResult();
        var cut = _ctx.Render<DropdownMenu>(p => p
            .Add(x => x.TriggerContent, (RenderFragment)(b => b.AddContent(0, "Další")))
            .Add(x => x.Floating, true)
            .Add(x => x.Items, new List<MenuItem> { new("Náhled", null, EventCallback.Factory.Create(this, () => Select("preview"))) }));
        var trigger = RefId(Trigger(cut));
        Assert.That(JSInterop.Invocations.Count(i => i.Identifier == "Tabormat.placeMenu"), Is.Zero, "closed: nothing to place");

        Trigger(cut).Click(new MouseEventArgs { Detail = 1 });
        var menu = RefId(cut.Find("[role='menu']"));
        cut.Render(); // another render while open does not move it again

        var calls = JSInterop.Invocations.Where(i => i.Identifier == "Tabormat.placeMenu").ToList();
        Assert.That(calls, Has.Count.EqualTo(1));
        Assert.That(((ElementReference)calls[0].Arguments[0]!).Id, Is.EqualTo(trigger));
        Assert.That(((ElementReference)calls[0].Arguments[1]!).Id, Is.EqualTo(menu));

        Trigger(cut).Click(new MouseEventArgs { Detail = 1 });
        Trigger(cut).Click(new MouseEventArgs { Detail = 1 });
        Assert.That(JSInterop.Invocations.Count(i => i.Identifier == "Tabormat.placeMenu"), Is.EqualTo(2), "each opening places it");
    }

    [Test]
    public void DefaultMenu_IsNotPlacedByScript()
    {
        var cut = RenderMenu();

        Trigger(cut).Click(new MouseEventArgs { Detail = 1 });

        Assert.That(JSInterop.Invocations.Any(i => i.Identifier == "Tabormat.placeMenu"), Is.False);
    }

    /// <summary>Owns the menu like a page does: its action disables the trigger until it finishes (e.g. an export).</summary>
    private sealed class BusyMenuHost : ComponentBase
    {
        private IReadOnlyList<MenuItem>? _items;
        private bool _busy;

        [Parameter]
        public Task Action { get; set; } = Task.CompletedTask;

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            _items ??= [new MenuItem("Export CSV", null, EventCallback.Factory.Create(this, RunAsync))];
            builder.OpenComponent<DropdownMenu>(0);
            builder.AddComponentParameter(1, nameof(DropdownMenu.TriggerContent), (RenderFragment)(b => b.AddContent(0, "Export")));
            builder.AddComponentParameter(2, nameof(DropdownMenu.Items), _items);
            builder.AddComponentParameter(3, nameof(DropdownMenu.Disabled), _busy);
            builder.CloseComponent();
        }

        private async Task RunAsync()
        {
            _busy = true;
            try
            {
                await Action;
            }
            finally
            {
                _busy = false;
            }
        }
    }
}
