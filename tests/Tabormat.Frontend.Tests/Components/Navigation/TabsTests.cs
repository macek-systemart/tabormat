using Bunit;
using Microsoft.AspNetCore.Components.Web;
using NUnit.Framework;
using Tabormat.Frontend.Components.Navigation;
using static Tabormat.Frontend.Components.Navigation.Tabs;

namespace Tabormat.Frontend.Tests.Components.Navigation;

[TestFixture]
public class TabsTests : BunitContext
{
    private static List<TabItem> CreateTabs(params (string Label, string Key, string? Icon)[] tabs) =>
        tabs.Select(t => new TabItem(t.Label, t.Key, t.Icon)).ToList();

    private IRenderedComponent<Tabs> RenderTabs(
        IReadOnlyList<TabItem>? items = null,
        string? activeTab = null,
        Action<string>? onTabChanged = null,
        Action<string>? activeTabChanged = null)
    {
        return Render<Tabs>(parameters =>
        {
            parameters.Add(p => p.Items, items);
            if (activeTab is not null)
                parameters.Add(p => p.ActiveTab, activeTab);
            if (onTabChanged is not null)
                parameters.Add(p => p.OnTabChanged, onTabChanged);
            if (activeTabChanged is not null)
                parameters.Add(p => p.ActiveTabChanged, activeTabChanged);
        });
    }

    // === Structure ===

    [Test]
    public void Structure_HasTablistRole()
    {
        var tabs = CreateTabs(("Tab1", "tab1", null));
        var cut = RenderTabs(tabs, "tab1");
        var container = cut.Find("div");
        Assert.That(container.GetAttribute("role"), Is.EqualTo("tablist"));
    }

    [Test]
    public void Structure_HasAriaLabel()
    {
        var tabs = CreateTabs(("Tab1", "tab1", null));
        var cut = RenderTabs(tabs, "tab1");
        var container = cut.Find("div");
        Assert.That(container.GetAttribute("aria-label"), Is.EqualTo("Záložky"));
    }

    [Test]
    public void Structure_RendersCorrectNumberOfButtons()
    {
        var tabs = CreateTabs(("Tab1", "tab1", null), ("Tab2", "tab2", null), ("Tab3", "tab3", null));
        var cut = RenderTabs(tabs, "tab1");
        var buttons = cut.FindAll("button");
        Assert.That(buttons.Count, Is.EqualTo(3));
    }

    [Test]
    public void Structure_EmptyWhenItemsNull()
    {
        var cut = RenderTabs(null, null);
        var buttons = cut.FindAll("button");
        Assert.That(buttons.Count, Is.EqualTo(0));
    }

    [Test]
    public void Structure_EmptyWhenItemsEmpty()
    {
        var cut = RenderTabs(new List<TabItem>(), null);
        var buttons = cut.FindAll("button");
        Assert.That(buttons.Count, Is.EqualTo(0));
    }

    [Test]
    public void Structure_ButtonsHaveTabRole()
    {
        var tabs = CreateTabs(("Tab1", "tab1", null));
        var cut = RenderTabs(tabs, "tab1");
        var button = cut.Find("button");
        Assert.That(button.GetAttribute("role"), Is.EqualTo("tab"));
    }

    [Test]
    public void Structure_ButtonsHaveTypeButton()
    {
        var tabs = CreateTabs(("Tab1", "tab1", null));
        var cut = RenderTabs(tabs, "tab1");
        var button = cut.Find("button");
        Assert.That(button.GetAttribute("type"), Is.EqualTo("button"));
    }

    // === Tab Labels ===

    [Test]
    public void Labels_DisplaysTabLabel()
    {
        var tabs = CreateTabs(("Přehled", "overview", null));
        var cut = RenderTabs(tabs, "overview");
        Assert.That(cut.Find("button").TextContent.Trim(), Does.Contain("Přehled"));
    }

    [Test]
    public void Labels_DisplaysAllLabels()
    {
        var tabs = CreateTabs(("Přehled", "overview", null), ("Tábory", "camps", null));
        var cut = RenderTabs(tabs);
        var buttons = cut.FindAll("button");
        Assert.That(buttons[0].TextContent.Trim(), Does.Contain("Přehled"));
        Assert.That(buttons[1].TextContent.Trim(), Does.Contain("Tábory"));
    }

    [Test]
    public void Labels_SupportsCzechCharacters()
    {
        var tabs = CreateTabs(("Účastníci", "participants", null), ("Šablony", "templates", null));
        var cut = RenderTabs(tabs);
        var buttons = cut.FindAll("button");
        Assert.That(buttons[0].TextContent.Trim(), Does.Contain("Účastníci"));
        Assert.That(buttons[1].TextContent.Trim(), Does.Contain("Šablony"));
    }

    // === Active Tab ===

    // Regression: the active tab was font-bold, so activating a tab widened it and shifted the others (and on a
    // phone re-wrapped the bar). Every tab has the same weight; colour and the underline mark the active one.
    [Test]
    public void ActiveTab_HasTheSameWeightAsInactiveTabs()
    {
        var tabs = CreateTabs(("Tab1", "tab1", null), ("Tab2", "tab2", null));
        var cut = RenderTabs(tabs, "tab1");
        var buttons = cut.FindAll("button");
        Assert.That(buttons.Select(b => b.ClassList.Contains("font-semibold")), Is.All.True);
        Assert.That(buttons.Select(b => b.ClassList.Contains("font-bold")), Is.All.False);
    }

    [Test]
    public void ActiveTab_HasAriaSelectedTrue()
    {
        var tabs = CreateTabs(("Tab1", "tab1", null), ("Tab2", "tab2", null));
        var cut = RenderTabs(tabs, "tab1");
        var activeButton = cut.FindAll("button")[0];
        Assert.That(activeButton.GetAttribute("aria-selected"), Is.EqualTo("true"));
    }

    [Test]
    public void ActiveTab_SecondTabActive()
    {
        var tabs = CreateTabs(("Tab1", "tab1", null), ("Tab2", "tab2", null));
        var cut = RenderTabs(tabs, "tab2");
        Assert.That(cut.FindAll("button").Select(b => b.GetAttribute("aria-selected")), Is.EqualTo(new[] { "false", "true" }));
    }

    // === Inactive Tab ===

    [Test]
    public void InactiveTab_HasAriaSelectedFalse()
    {
        var tabs = CreateTabs(("Tab1", "tab1", null), ("Tab2", "tab2", null));
        var cut = RenderTabs(tabs, "tab1");
        var inactiveButton = cut.FindAll("button")[1];
        Assert.That(inactiveButton.GetAttribute("aria-selected"), Is.EqualTo("false"));
    }

    // === Keyboard (WAI-ARIA tabs, automatic activation) ===

    // Regression: the roving tabindex took inactive tabs out of the Tab order, but no key moved between tabs, so
    // they were unreachable from the keyboard.
    [TestCase("ArrowRight", "tab1", "tab2")]
    [TestCase("ArrowRight", "tab3", "tab1")]
    [TestCase("ArrowLeft", "tab2", "tab1")]
    [TestCase("ArrowLeft", "tab1", "tab3")]
    [TestCase("Home", "tab3", "tab1")]
    [TestCase("End", "tab1", "tab3")]
    public void Keyboard_MovesToAnotherTab_ActivatesAndFocusesIt(string key, string active, string expected)
    {
        string? changed = null;
        var tabs = CreateTabs(("Tab1", "tab1", null), ("Tab2", "tab2", null), ("Tab3", "tab3", null));
        var cut = RenderTabs(tabs, active, onTabChanged: k => changed = k);
        var activeIndex = tabs.FindIndex(t => t.Key == active);
        var focusCallsBefore = FocusCalls();

        cut.FindAll("button")[activeIndex].KeyDown(new KeyboardEventArgs { Key = key });

        Assert.That(changed, Is.EqualTo(expected));
        var buttons = cut.FindAll("button");
        var expectedIndex = tabs.FindIndex(t => t.Key == expected);
        Assert.That(buttons[expectedIndex].GetAttribute("aria-selected"), Is.EqualTo("true"));
        Assert.That(buttons[expectedIndex].GetAttribute("tabindex"), Is.EqualTo("0"));
        Assert.That(buttons.Count(b => b.GetAttribute("tabindex") == "0"), Is.EqualTo(1));
        Assert.That(FocusCalls(), Is.EqualTo(focusCallsBefore + 1), "the newly active tab takes the focus");
    }

    // The fixture shares one BunitContext, so focus calls are counted relative to the test's start.
    private int FocusCalls() => JSInterop.Invocations.Count(i => i.Identifier == "Blazor._internal.domWrapper.focus");

    [Test]
    public void Keyboard_OtherKey_ChangesNothing()
    {
        string? changed = null;
        var tabs = CreateTabs(("Tab1", "tab1", null), ("Tab2", "tab2", null));
        var cut = RenderTabs(tabs, "tab1", onTabChanged: k => changed = k);
        var focusCallsBefore = FocusCalls();

        cut.FindAll("button")[0].KeyDown(new KeyboardEventArgs { Key = "a" });

        Assert.That(changed, Is.Null);
        Assert.That(FocusCalls(), Is.EqualTo(focusCallsBefore));
    }

    // Alt+ArrowLeft is the browser's "back", Ctrl+Home/End scroll the page: the tab script in wwwroot/js/tabormat.js leaves those
    // to the browser, so the tabs do not switch underneath them either.
    [TestCase("ArrowLeft", true, false, false)]
    [TestCase("End", false, true, false)]
    [TestCase("Home", false, false, true)]
    public void Keyboard_WithAltCtrlOrMeta_ChangesNothing(string key, bool alt, bool ctrl, bool meta)
    {
        string? changed = null;
        var tabs = CreateTabs(("Tab1", "tab1", null), ("Tab2", "tab2", null), ("Tab3", "tab3", null));
        var cut = RenderTabs(tabs, "tab2", onTabChanged: k => changed = k);

        cut.FindAll("button")[1].KeyDown(new KeyboardEventArgs { Key = key, AltKey = alt, CtrlKey = ctrl, MetaKey = meta });

        Assert.That(changed, Is.Null);
    }

    // The tab script in wwwroot/js/tabormat.js cancels the browser's scrolling for the tab keys only inside this marker.
    [Test]
    public void Tablist_CarriesTheMarkerOfTheTabScript()
    {
        var cut = RenderTabs(CreateTabs(("Tab1", "tab1", null)), "tab1");

        Assert.That(cut.Find("[role=tablist]").HasAttribute("data-roving-tabs"), Is.True);
    }

    [Test]
    public void TabOrder_WithoutAnActiveTab_TheFirstTabIsReachable()
    {
        var tabs = CreateTabs(("Tab1", "tab1", null), ("Tab2", "tab2", null));
        var cut = RenderTabs(tabs, "unknown");
        var buttons = cut.FindAll("button");
        Assert.That(buttons[0].GetAttribute("tabindex"), Is.EqualTo("0"));
        Assert.That(buttons[1].GetAttribute("tabindex"), Is.EqualTo("-1"));
    }

    // === Mobile: one scrollable row ===

    // Regression: the tabs were inline-flex buttons in a block div and wrapped into 2-4 rows on a phone.
    [Test]
    public void Tablist_IsOneHorizontallyScrollableRow()
    {
        var tabs = CreateTabs(("Účastníci", "a", null), ("E-mailové šablony", "b", null));
        var cut = RenderTabs(tabs, "a");
        var tablist = cut.Find("[role='tablist']");
        Assert.That(tablist.ClassList, Does.Contain("flex"));
        Assert.That(tablist.ClassList, Does.Contain("overflow-x-auto"));
        foreach (var button in cut.FindAll("button"))
        {
            Assert.That(button.ClassList, Does.Contain("whitespace-nowrap"));
            Assert.That(button.ClassList, Does.Contain("shrink-0"));
            Assert.That(button.ClassList, Does.Contain("min-h-11"));
        }
    }

    // === Styling (all buttons) ===

    // === Icons ===

    // UX review W3/W7: the nine tabs of a camp did not fit a laptop and the active one stood past the edge; dense tabs drop the icons and a part of the padding.
    [Test]
    public void Dense_DropsTheIcons_AndTightensThePadding_KeepingTheLabels()
    {
        var tabs = CreateTabs(("Přehled", "overview", "dashboard"), ("Účastníci", "participants", "group"));
        var cut = Render<Tabs>(p => p.Add(x => x.Items, tabs).Add(x => x.ActiveTab, "overview").Add(x => x.Dense, true));

        var buttons = cut.FindAll("[role='tab']");
        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("span.material-symbols-outlined"), Is.Empty);
            Assert.That(buttons.Select(b => b.TextContent.Trim()), Is.EqualTo(new[] { "Přehled", "Účastníci" }));
            Assert.That(buttons.All(b => b.ClassList.Contains("px-3") && !b.ClassList.Contains("px-4")), Is.True);
        });
        Assert.That(RenderTabs(tabs, "overview").FindAll("[role='tab']")[0].ClassList, Does.Contain("px-4"), "other tabs keep their padding");
    }

    // UX review W1: the settings of a camp are a row of tabs inside the tab "Nastavení"; it is named on its own and drawn one level below.
    [Test]
    public void Secondary_IsARowOfPills_WithItsOwnName()
    {
        var tabs = CreateTabs(("Vlastní pole", "custom-fields", null), ("Informace pro rodiče", "parent-info", null));
        var cut = Render<Tabs>(p => p.Add(x => x.Items, tabs).Add(x => x.ActiveTab, "parent-info").Add(x => x.Secondary, true).Add(x => x.Label, "Záložky nastavení"));

        var list = cut.Find("[role='tablist']");
        var buttons = cut.FindAll("[role='tab']");
        Assert.Multiple(() =>
        {
            Assert.That(list.GetAttribute("aria-label"), Is.EqualTo("Záložky nastavení"));
            Assert.That(list.HasAttribute("data-roving-tabs"), Is.True, "the keys and the scroll of the active tab work as in any row");
            Assert.That(list.ClassList, Does.Not.Contain("border-b"));
            Assert.That(buttons.All(b => b.ClassList.Contains("rounded-full") && !b.ClassList.Contains("border-b-2")), Is.True);
            Assert.That(buttons[1].ClassList, Does.Contain("bg-primary/10"), "the active pill is filled");
            Assert.That(buttons[0].ClassList, Does.Not.Contain("bg-primary/10"));
        });
        Assert.That(RenderTabs(tabs, "parent-info").Find("[role='tablist']").GetAttribute("aria-label"), Is.EqualTo("Záložky"), "a row is named Záložky by default");
    }

    [Test]
    public void Icons_RendersIconWhenProvided()
    {
        var tabs = CreateTabs(("Přehled", "overview", "dashboard"));
        var cut = RenderTabs(tabs, "overview");
        var icon = cut.Find("span.material-symbols-outlined");
        Assert.That(icon.TextContent.Trim(), Is.EqualTo("dashboard"));
    }

    [Test]
    public void Icons_NoIconWhenNull()
    {
        var tabs = CreateTabs(("Přehled", "overview", null));
        var cut = RenderTabs(tabs, "overview");
        var icons = cut.FindAll("span.material-symbols-outlined");
        Assert.That(icons.Count, Is.EqualTo(0));
    }

    [Test]
    public void Icons_NoIconWhenEmpty()
    {
        var tabs = CreateTabs(("Přehled", "overview", ""));
        var cut = RenderTabs(tabs, "overview");
        var icons = cut.FindAll("span.material-symbols-outlined");
        Assert.That(icons.Count, Is.EqualTo(0));
    }

    [Test]
    public void Icons_MixedIconsAndNoIcons()
    {
        var tabs = CreateTabs(("Tab1", "tab1", "dashboard"), ("Tab2", "tab2", null), ("Tab3", "tab3", "settings"));
        var cut = RenderTabs(tabs, "tab1");
        var icons = cut.FindAll("span.material-symbols-outlined");
        Assert.That(icons.Count, Is.EqualTo(2));
    }

    [Test]
    public void Icons_IconBeforeLabel()
    {
        var tabs = CreateTabs(("Přehled", "overview", "dashboard"));
        var cut = RenderTabs(tabs, "overview");
        var button = cut.Find("button");
        var icon = button.QuerySelector("span.material-symbols-outlined");
        Assert.That(icon, Is.Not.Null);
        Assert.That(button.TextContent.Trim(), Does.Contain("Přehled"));
    }

    [Test]
    public void Icons_LigatureIsHiddenFromTabName()
    {
        var tabs = CreateTabs(("Přehled", "overview", "dashboard"));
        var cut = RenderTabs(tabs, "overview");
        var button = cut.Find("button[role='tab']");

        // The ligature text "dashboard" must not become part of the tab name ("dashboard Přehled").
        var icon = button.QuerySelector("span.material-symbols-outlined")!;
        Assert.That(icon.GetAttribute("aria-hidden"), Is.EqualTo("true"));
        var announced = string.Concat(button.ChildNodes.Where(n => n != icon).Select(n => n.TextContent)).Trim();
        Assert.That(announced, Is.EqualTo("Přehled"));
    }

    // === Click / OnTabChanged ===

    [Test]
    public void Click_OnTabChangedFires()
    {
        string? changedKey = null;
        var tabs = CreateTabs(("Tab1", "tab1", null), ("Tab2", "tab2", null));
        var cut = RenderTabs(tabs, "tab1", onTabChanged: key => changedKey = key);
        cut.FindAll("button")[1].Click();
        Assert.That(changedKey, Is.EqualTo("tab2"));
    }

    [Test]
    public void Click_ActiveTabChangedFires()
    {
        string? changedKey = null;
        var tabs = CreateTabs(("Tab1", "tab1", null), ("Tab2", "tab2", null));
        var cut = RenderTabs(tabs, "tab1", activeTabChanged: key => changedKey = key);
        cut.FindAll("button")[1].Click();
        Assert.That(changedKey, Is.EqualTo("tab2"));
    }

    [Test]
    public void Click_DoesNotFireWhenClickingActiveTab()
    {
        bool fired = false;
        var tabs = CreateTabs(("Tab1", "tab1", null), ("Tab2", "tab2", null));
        var cut = RenderTabs(tabs, "tab1", onTabChanged: _ => fired = true);
        cut.FindAll("button")[0].Click();
        Assert.That(fired, Is.False);
    }

    [Test]
    public void Click_DoesNotFireActiveTabChangedWhenClickingActiveTab()
    {
        bool fired = false;
        var tabs = CreateTabs(("Tab1", "tab1", null), ("Tab2", "tab2", null));
        var cut = RenderTabs(tabs, "tab1", activeTabChanged: _ => fired = true);
        cut.FindAll("button")[0].Click();
        Assert.That(fired, Is.False);
    }

    [Test]
    public void Click_ActivatesTheClickedTab_AndMovesItIntoTheTabOrder()
    {
        var tabs = CreateTabs(("Tab1", "tab1", null), ("Tab2", "tab2", null));
        var cut = RenderTabs(tabs, "tab1");

        cut.FindAll("button")[1].Click();

        var buttons = cut.FindAll("button");
        Assert.Multiple(() =>
        {
            Assert.That(buttons.Select(b => b.GetAttribute("aria-selected")), Is.EqualTo(new[] { "false", "true" }));
            Assert.That(buttons.Select(b => b.GetAttribute("tabindex")), Is.EqualTo(new[] { "-1", "0" }));
        });
    }

    [Test]
    public void Click_NoCallbackDoesNotThrow()
    {
        var tabs = CreateTabs(("Tab1", "tab1", null), ("Tab2", "tab2", null));
        var cut = RenderTabs(tabs, "tab1");
        Assert.DoesNotThrow(() => cut.FindAll("button")[1].Click());
    }

    [Test]
    public void Click_CorrectKeyPassedToCallback()
    {
        var receivedKeys = new List<string>();
        var tabs = CreateTabs(("Tab1", "first", null), ("Tab2", "second", null), ("Tab3", "third", null));
        var cut = RenderTabs(tabs, "first", onTabChanged: key => receivedKeys.Add(key));
        cut.FindAll("button")[2].Click();
        Assert.That(receivedKeys, Has.Count.EqualTo(1));
        Assert.That(receivedKeys[0], Is.EqualTo("third"));
    }

    // === No Active Tab ===

    [Test]
    public void NoActiveTab_AllInactive()
    {
        var tabs = CreateTabs(("Tab1", "tab1", null), ("Tab2", "tab2", null));
        var cut = RenderTabs(tabs, null);
        Assert.That(cut.FindAll("button").Select(b => b.GetAttribute("aria-selected")), Is.All.EqualTo("false"));
    }

    // === Combined Scenarios ===

    [Test]
    public void Combined_AllIconsRendered()
    {
        var tabs = CreateTabs(
            ("Tab1", "tab1", "dashboard"),
            ("Tab2", "tab2", "camping"),
            ("Tab3", "tab3", "group"));
        var cut = RenderTabs(tabs, "tab1");
        var icons = cut.FindAll("span.material-symbols-outlined");
        Assert.That(icons.Count, Is.EqualTo(3));
        Assert.That(icons[0].TextContent.Trim(), Is.EqualTo("dashboard"));
        Assert.That(icons[1].TextContent.Trim(), Is.EqualTo("camping"));
        Assert.That(icons[2].TextContent.Trim(), Is.EqualTo("group"));
    }
}
