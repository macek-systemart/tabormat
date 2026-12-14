using Bunit;
using NUnit.Framework;
using Fluxor;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.Components.Layout;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.Catalog;
using Tabormat.Frontend.Store.UI;
using Tabormat.Frontend.Tests.TestDoubles;
using AngleSharp.Dom;

namespace Tabormat.Frontend.Tests.Components.Layout;

[TestFixture]
public class HeaderTests : BunitContext
{
    private readonly FakeState<CatalogState> _platformState = new();
    private readonly FakeState<UIState> _uiState = new();
    private readonly RecordingDispatcher _dispatcher = new();
    private readonly FakeThemeService _themeService = new();

    public HeaderTests()
    {
        Services.AddSingleton<IState<CatalogState>>(_platformState);
        // The theme switch is the shared ThemeToggle, which reads the applied theme from the UI store.
        Services.AddSingleton<IState<UIState>>(_uiState);
        Services.AddSingleton<IDispatcher>(_dispatcher);
        Services.AddSingleton<IThemeService>(_themeService);
    }

    [SetUp]
    public void ResetState()
    {
        _platformState.SetStateWithoutNotify(new CatalogState());
        _uiState.SetStateWithoutNotify(new UIState { Theme = ThemeMode.Light });
        _dispatcher.Clear();
        _themeService.Applied.Clear();
    }

    [Test]
    public void RendersBreadcrumbsSlot()
    {
        var cut = Render<Header>(parameters => parameters
            .Add(p => p.Breadcrumbs, builder =>
            {
                builder.OpenElement(0, "span");
                builder.AddContent(1, "Přehled / Tábory");
                builder.CloseElement();
            })
            .Add(p => p.UserName, "Test"));

        var breadcrumb = cut.Find("span");
        Assert.That(breadcrumb.TextContent, Does.Contain("Přehled / Tábory"));
    }

    [Test]
    public void HasNoSearchInput_ThatWouldDoNothing()
    {
        // The header search was never wired to any search – a field that ignores input is worse than none.
        var cut = RenderHeader();

        Assert.That(cut.FindAll("input"), Is.Empty);
        Assert.That(cut.Markup, Does.Not.Contain("Hledat..."));
    }

    [Test]
    public void DarkModeToggle_ShowsDarkModeIcon_WhenLightMode()
    {
        var cut = RenderHeader(isDarkMode: false);

        var toggle = cut.Find("button[aria-label='Přepnout na tmavý režim']");
        var icon = toggle.QuerySelector("span.material-symbols-outlined");
        Assert.That(icon!.TextContent, Is.EqualTo("dark_mode"));
    }

    [Test]
    public void DarkModeToggle_ShowsLightModeIcon_WhenDarkMode()
    {
        var cut = RenderHeader(isDarkMode: true);

        var toggle = cut.Find("button[aria-label='Přepnout na světlý režim']");
        var icon = toggle.QuerySelector("span.material-symbols-outlined");
        Assert.That(icon!.TextContent, Is.EqualTo("light_mode"));
    }

    // B-042: the header uses the same switch as the public pages (data-theme-toggle), which stores and applies the theme.
    [TestCase(false, ThemeMode.Dark, true)]
    [TestCase(true, ThemeMode.Light, false)]
    public void DarkModeToggle_StoresAndAppliesTheOppositeTheme(bool isDarkMode, ThemeMode expectedTheme, bool expectedDark)
    {
        var cut = RenderHeader(isDarkMode: isDarkMode);

        cut.Find("[data-theme-toggle]").Click();

        Assert.That(_dispatcher.OfType<SetThemeAction>().Single().Theme, Is.EqualTo(expectedTheme));
        Assert.That(_themeService.LastAppliedIsDark, Is.EqualTo(expectedDark));
    }

    [Test]
    public void UserAvatar_ShowsInitials()
    {
        var cut = RenderHeader(userName: "Jan Novák");

        var avatar = cut.Find("[data-user-avatar]");
        Assert.That(avatar.TextContent.Trim(), Is.EqualTo("JN"));
    }

    [Test]
    public void UserAvatar_SingleName_ShowsSingleInitial()
    {
        var cut = RenderHeader(userName: "Admin");

        var avatar = cut.Find("[data-user-avatar]");
        Assert.That(avatar.TextContent.Trim(), Is.EqualTo("A"));
    }

    [Test]
    public void UserAvatar_EmptyName_ShowsQuestionMark()
    {
        var cut = RenderHeader(userName: "");

        var avatar = cut.Find("[data-user-avatar]");
        Assert.That(avatar.TextContent.Trim(), Is.EqualTo("?"));
    }

    [Test]
    public void UserName_VisibleOnLg()
    {
        var cut = RenderHeader(userName: "Jan Novák");

        var menuButton = cut.Find("button[aria-label$='uživatelské menu']");
        var nameSpan = menuButton.QuerySelector("[data-user-name]");
        Assert.That(nameSpan, Is.Not.Null);
        Assert.That(nameSpan!.TextContent, Is.EqualTo("Jan Novák"));
    }

    [Test]
    public void UserMenuButton_AccessibleName_ContainsVisibleInitialsAndName()
    {
        var cut = RenderHeader(userName: "Jan Novák");

        var menuButton = cut.Find("button[aria-haspopup]");
        var initials = menuButton.QuerySelector("[data-user-avatar]")!.TextContent.Trim();

        // WCAG 2.5.3: the visible label (avatar initials, and the name on lg screens) is part of the accessible name.
        Assert.That(initials, Is.EqualTo("JN"));
        Assert.That(menuButton.GetAttribute("aria-label"), Is.EqualTo("JN Jan Novák – uživatelské menu"));
    }

    [Test]
    public void UserMenuButton_WithoutUserName_IsNamedUserMenu()
    {
        var cut = RenderHeader(userName: "");

        Assert.That(cut.Find("button[aria-haspopup]").GetAttribute("aria-label"), Is.EqualTo("Uživatelské menu"));
    }

    [Test]
    public void UserMenuButton_HasAriaAttributes()
    {
        var cut = RenderHeader();

        var menuButton = cut.Find("button[aria-label$='uživatelské menu']");
        Assert.That(menuButton.GetAttribute("aria-haspopup"), Is.EqualTo("true"));
        Assert.That(menuButton.GetAttribute("aria-expanded"), Is.EqualTo("false"));
    }

    [Test]
    public void Dropdown_NotVisibleByDefault()
    {
        var cut = RenderHeader();

        var dropdown = cut.FindAll("div[role='menu']");
        Assert.That(dropdown, Has.Count.EqualTo(0));
    }

    [Test]
    public void Dropdown_VisibleAfterClick()
    {
        var cut = RenderHeader();

        var menuButton = cut.Find("button[aria-label$='uživatelské menu']");
        menuButton.Click();

        var dropdown = cut.Find("div[role='menu']");
        Assert.That(dropdown, Is.Not.Null);
    }

    [Test]
    public void Dropdown_HasProfilLink()
    {
        var cut = RenderHeader(profileHref: "/organizer/123/profile");

        var menuButton = cut.Find("button[aria-label$='uživatelské menu']");
        menuButton.Click();

        var profileLink = cut.Find("a[role='menuitem']");
        Assert.That(profileLink.GetAttribute("href"), Is.EqualTo("/organizer/123/profile"));
        Assert.That(profileLink.TextContent, Does.Contain("Profil"));
    }

    [Test]
    public void Dropdown_HasLogoutButton()
    {
        var cut = RenderHeader();

        var menuButton = cut.Find("button[aria-label$='uživatelské menu']");
        menuButton.Click();

        var logoutBtn = cut.Find("button[role='menuitem']");
        Assert.That(logoutBtn.TextContent, Does.Contain("Odhlásit se"));
    }

    [Test]
    public void Dropdown_LogoutTriggersCallback()
    {
        bool loggedOut = false;
        var cut = Render<Header>(parameters => parameters
            .Add(p => p.UserName, "Test")
            .Add(p => p.OnLogout, EventCallback.Factory.Create(this, () => loggedOut = true)));

        var menuButton = cut.Find("button[aria-label$='uživatelské menu']");
        menuButton.Click();

        var logoutBtn = cut.Find("button[role='menuitem']");
        logoutBtn.Click();

        Assert.That(loggedOut, Is.True);
    }

    [Test]
    public void Dropdown_ClosesAfterLogout()
    {
        var cut = RenderHeader();

        var menuButton = cut.Find("button[aria-label$='uživatelské menu']");
        menuButton.Click();

        // Dropdown visible
        Assert.That(cut.FindAll("div[role='menu']"), Has.Count.EqualTo(1));

        var logoutBtn = cut.Find("button[role='menuitem']");
        logoutBtn.Click();

        // Dropdown closed
        Assert.That(cut.FindAll("div[role='menu']"), Has.Count.EqualTo(0));
    }

    [Test]
    public void Dropdown_DoubleClick_ClosesDropdown()
    {
        var cut = RenderHeader();

        var menuButton = cut.Find("button[aria-label$='uživatelské menu']");
        menuButton.Click();
        Assert.That(cut.FindAll("div[role='menu']"), Has.Count.EqualTo(1));

        menuButton.Click();
        Assert.That(cut.FindAll("div[role='menu']"), Has.Count.EqualTo(0));
    }

    [Test]
    public void AriaExpanded_UpdatesOnToggle()
    {
        var cut = RenderHeader();

        var menuButton = cut.Find("button[aria-label$='uživatelské menu']");
        Assert.That(menuButton.GetAttribute("aria-expanded"), Is.EqualTo("false"));

        menuButton.Click();
        Assert.That(menuButton.GetAttribute("aria-expanded"), Is.EqualTo("true"));
    }

    [Test]
    public void Dropdown_HasSeparator()
    {
        var cut = RenderHeader();

        var menuButton = cut.Find("button[aria-label$='uživatelské menu']");
        menuButton.Click();

        var separator = cut.Find("div[role='menu'] div.border-t");
        Assert.That(separator, Is.Not.Null);
    }

    // Every role reaches the password change from the menu; only the organizer has a separate profile page.
    [TestCase("/organizer/profile", new[] { "Profil", "Změna hesla" })]
    [TestCase(null, new[] { "Změna hesla" })]
    [TestCase("/auth/change-password", new[] { "Změna hesla" })]
    public void Dropdown_OffersPasswordChangeToEveryRole_AndProfileOnlyWhenThereIsOne(string? profileHref, string[] expectedLinks)
    {
        var cut = RenderHeader(profileHref: profileHref);
        cut.Find("button[aria-haspopup]").Click();

        var links = cut.FindAll("a[role='menuitem']");
        Assert.That(links.Select(a => a.QuerySelectorAll("span").Last().TextContent.Trim()), Is.EqualTo(expectedLinks));
        Assert.That(cut.Find("[data-change-password-link]").GetAttribute("href"), Is.EqualTo("/auth/change-password"));
    }

    // The parent also deletes the account on the password page, so its item says so.
    [Test]
    public void Dropdown_PasswordItem_UsesTheLabelOfTheRole()
    {
        var cut = Render<Header>(parameters => parameters
            .Add(p => p.UserName, "Test User")
            .Add(p => p.PasswordItemLabel, "Heslo a účet"));
        cut.Find("button[aria-haspopup]").Click();

        Assert.That(cut.Find("[data-change-password-link]").TextContent, Does.Contain("Heslo a účet"));
    }

    [Test]
    public void Dropdown_ClickOutside_ClosesIt()
    {
        var cut = RenderHeader();
        cut.Find("button[aria-haspopup]").Click();

        cut.Find("[data-user-menu-backdrop]").Click();

        Assert.That(cut.FindAll("div[role='menu']"), Is.Empty);
        Assert.That(cut.Find("button[aria-haspopup]").GetAttribute("aria-expanded"), Is.EqualTo("false"));
    }

    [Test]
    public void Dropdown_Escape_ClosesItAndReturnsFocusToTheButton()
    {
        var cut = RenderHeader();
        cut.Find("button[aria-haspopup]").Click();

        cut.Find("div[role='menu']").KeyDown(new KeyboardEventArgs { Key = "Escape" });

        Assert.That(cut.FindAll("div[role='menu']"), Is.Empty);
        Assert.That(JSInterop.Invocations.Count(i => i.Identifier == "Blazor._internal.domWrapper.focus"), Is.EqualTo(1),
            "the focus goes back to the menu button");
    }

    [Test]
    public void Dropdown_Navigation_ClosesIt()
    {
        var cut = RenderHeader();
        cut.Find("button[aria-haspopup]").Click();

        cut.InvokeAsync(() => Services.GetRequiredService<NavigationManager>().NavigateTo("/auth/change-password"));

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("div[role='menu']"), Is.Empty));
    }

    private IRenderedComponent<Header> RenderHeader(
        string userName = "Test User",
        string? profileHref = null,
        bool isDarkMode = false)
    {
        _uiState.SetStateWithoutNotify(new UIState { Theme = isDarkMode ? ThemeMode.Dark : ThemeMode.Light });
        return Render<Header>(parameters => parameters
            .Add(p => p.UserName, userName)
            .Add(p => p.ProfileHref, profileHref));
    }
}
