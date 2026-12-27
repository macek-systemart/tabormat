using Bunit;
using NUnit.Framework;
using Tabormat.Frontend.Components.Layout;
using Tabormat.Frontend.Store.Auth;
using Fluxor;
using Microsoft.Extensions.DependencyInjection;
using AngleSharp.Dom;
using static Tabormat.Frontend.Components.Layout.Sidebar;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Components.Layout;

[TestFixture]
public class SidebarTests
{
    private BunitContext _ctx = null!;
    private FakeState<AuthState> _fakeAuthState = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _fakeAuthState = new FakeState<AuthState>();
        _ctx.Services.AddSingleton<IState<AuthState>>(_fakeAuthState);
    }

    [TearDown]
    public void TearDown()
    {
        _ctx.Dispose();
    }

    // B-074: the logo is a link to the role's first page, not an h2 before the page's h1.
    [TestCase(SidebarRole.Organizer, "/organizer/dashboard")]
    [TestCase(SidebarRole.Parent, "/parent/camps")]
    [TestCase(SidebarRole.Admin, "/ai-asistent")]
    public void RendersLogo_AsALinkToTheRoleHome(SidebarRole role, string home)
    {
        var cut = RenderSidebar(role);

        var logo = cut.Find("a[data-sidebar-logo]");
        // The link's name: the icon (a ligature) is hidden from assistive technology.
        Assert.That(logo.QuerySelector(":scope > span:last-child")!.TextContent, Is.EqualTo("Tabormat"), "without a brand, the name of the software");
        Assert.That(logo.QuerySelector(".material-symbols-outlined")!.GetAttribute("aria-hidden"), Is.EqualTo("true"));
        Assert.That(logo.GetAttribute("href"), Is.EqualTo(home));
        Assert.That(cut.FindAll("h1, h2, h3"), Is.Empty, "the sidebar adds no heading to the page outline");
    }

    // The brand of the instance (the root cascading value of its facts): the logo and the name of the organization instead of the tent and Tabormat.
    [Test]
    public void WithTheBrandOfTheInstance_TheLogoShowsTheOrganization()
    {
        _ctx.Services.AddCascadingValue<InstanceInfoResponse?>(_ =>
            FakeInstanceApiClient.Instance("Orlíci Brno z.s.", "Orlíci") with { LogoUrl = "/api/organizers/1/logo?v=1" });

        var logo = RenderSidebar().Find("a[data-sidebar-logo]");

        Assert.Multiple(() =>
        {
            Assert.That(logo.QuerySelector(":scope > span:last-child")!.TextContent, Is.EqualTo("Orlíci Brno z.s."));
            Assert.That(logo.QuerySelector("img[data-brand-logo]")!.GetAttribute("src"), Is.EqualTo("/api/organizers/1/logo?v=1"));
        });
    }

    // The avatar of the user is on the brand colour with its text colour, never a green of the palette (a brand of another colour).
    [Test]
    public void TheAvatar_IsOnTheBrandColour()
    {
        var avatar = RenderSidebar().Find("[data-user-avatar]");

        Assert.That(avatar.ClassList, Does.Contain("bg-primary").And.Contain("text-on-primary"));
    }

    [Test]
    public void RendersNav_WithAriaLabel()
    {
        var cut = RenderSidebar();

        var nav = cut.Find("nav");
        Assert.That(nav, Is.Not.Null);
        Assert.That(nav.GetAttribute("aria-label"), Is.EqualTo("Hlavní navigace"));
    }

    [Test]
    public void OrganizerRole_RendersTwelveNavItems()
    {
        var cut = RenderSidebar(role: SidebarRole.Organizer);

        var links = cut.FindAll("nav a");
        Assert.That(links, Has.Count.EqualTo(12));
    }

    [Test]
    public void OrganizerRole_RendersCorrectLabels()
    {
        var cut = RenderSidebar(role: SidebarRole.Organizer);

        var links = cut.FindAll("nav a");
        var labels = links.Select(l => l.QuerySelector("span:last-child")!.TextContent).ToList();

        Assert.That(labels, Does.Contain("Přehled"));
        Assert.That(labels, Does.Contain("Tábory"));
        Assert.That(labels, Does.Contain("Přihlášky"));
        Assert.That(labels, Does.Contain("Profil"));
        Assert.That(labels, Does.Contain("Tým"));
        Assert.That(labels, Does.Contain("Zprávy"));
        Assert.That(labels, Does.Contain("Pošta"));
        Assert.That(labels, Does.Contain("Zálohy"), "the owner of the instance downloads its backup");
        Assert.That(labels, Does.Contain("REST API"));
        Assert.That(labels, Does.Contain("Přihlášení rodičů"), "the owner sets up how parents sign in");
        Assert.That(labels, Does.Not.Contain("Nastavení pošty"), "the mail settings are linked from the mailbox and the profile (D-101)");
        Assert.That(labels, Does.Not.Contain("Předplatné"));
        Assert.That(labels, Does.Not.Contain("Fakturace"));
    }

    [Test]
    public void OrganizerRole_LinksHaveCorrectUrls()
    {
        var cut = RenderSidebar(role: SidebarRole.Organizer);

        var links = cut.FindAll("nav a");
        var hrefs = links.Select(l => l.GetAttribute("href")).ToList();

        Assert.That(hrefs, Does.Contain("/organizer/dashboard"));
        Assert.That(hrefs, Does.Contain("/organizer/camps"));
        Assert.That(hrefs, Does.Contain("/organizer/applications"));
        Assert.That(hrefs, Does.Contain("/organizer/profile"));
        Assert.That(hrefs, Does.Contain("/organizer/team"));
        Assert.That(hrefs, Does.Contain("/organizer/messages"));
        Assert.That(hrefs, Does.Contain("/organizer/inbox"));
        Assert.That(hrefs, Does.Contain("/organizer/backups"));
        Assert.That(hrefs, Does.Contain("/organizer/api"));
        Assert.That(hrefs, Does.Contain("/organizer/sign-in"));
        Assert.That(hrefs, Does.Not.Contain("/organizer/mail-settings"));
    }

    [Test]
    public void ParentRole_RendersFourNavItems()
    {
        var cut = RenderSidebar(role: SidebarRole.Parent);

        var links = cut.FindAll("nav a");
        Assert.That(links, Has.Count.EqualTo(4));
    }

    [Test]
    public void ParentRole_RendersCorrectLabels()
    {
        var cut = RenderSidebar(role: SidebarRole.Parent);

        var links = cut.FindAll("nav a");
        var labels = links.Select(l => l.QuerySelector("span:last-child")!.TextContent).ToList();

        Assert.That(labels, Does.Contain("Tábory"));
        Assert.That(labels, Does.Contain("Moje přihlášky"));
    }

    // /parent/children is a real page again (children from the parent's applications), so the menu links it.
    [Test]
    public void ParentRole_LinksMyChildrenPage()
    {
        var cut = RenderSidebar(role: SidebarRole.Parent);

        var link = cut.FindAll("nav a").Single(l => l.GetAttribute("href") == "/parent/children");

        Assert.That(link.QuerySelector("span:last-child")!.TextContent, Is.EqualTo("Moje děti"));
    }

    // The administration pages are switched off (no administrator is created): only the AI assistant is left in its menu.
    [Test]
    public void AdminRole_OffersOnlyTheAiAssistantTab()
    {
        var cut = RenderSidebar(role: SidebarRole.Admin);

        var hrefs = cut.FindAll("nav a").Select(l => l.GetAttribute("href")).ToList();

        Assert.That(hrefs, Is.EqualTo(new[] { "/ai-asistent" }));
    }

    // D-108: the tab of the AI assistant is in the menu of every role, under the same name and address.
    [TestCase(SidebarRole.Organizer)]
    [TestCase(SidebarRole.Parent)]
    [TestCase(SidebarRole.Admin)]
    public void EveryRole_LinksTheAiAssistantTab(SidebarRole role)
    {
        var cut = RenderSidebar(role: role);

        var link = cut.FindAll("nav a").Single(l => l.GetAttribute("href") == "/ai-asistent");

        Assert.That(link.QuerySelector("span:last-child")!.TextContent, Is.EqualTo("AI asistent"));
    }

    // With the AI assistant off on the instance a parent has nothing to do on its page; the organizer keeps the item to turn it on again.
    [Test]
    public void AParent_DoesNotSeeTheAiAssistant_WhileItIsOff()
    {
        var cut = RenderSidebar(role: SidebarRole.Parent, mcpAvailable: false);

        var hrefs = cut.FindAll("nav a").Select(l => l.GetAttribute("href")).ToList();

        Assert.That(hrefs, Is.EqualTo(new[] { "/parent/camps", "/parent/applications", "/parent/children" }));
    }

    [Test]
    public void AnOrganizer_KeepsTheAiAssistant_WhileItIsOff_ToTurnItOn()
    {
        var cut = RenderSidebar(role: SidebarRole.Organizer, mcpAvailable: false);

        Assert.That(cut.FindAll("nav a").Select(l => l.GetAttribute("href")), Does.Contain("/ai-asistent"));
    }

    // On the public demo every menu ends with the mail the demo kept instead of sending it; anywhere else the item is not there.
    [TestCase(SidebarRole.Organizer)]
    [TestCase(SidebarRole.Parent)]
    [TestCase(SidebarRole.Admin)]
    public void OnTheDemo_EveryMenuEndsWithTheKeptMail(SidebarRole role)
    {
        var cut = RenderSidebar(role: role, demo: true);

        var last = cut.FindAll("nav a").Last();

        Assert.Multiple(() =>
        {
            Assert.That(last.GetAttribute("href"), Is.EqualTo("/ukazka/posta"));
            Assert.That(last.QuerySelector("span:last-child")!.TextContent, Is.EqualTo("Odeslaná pošta (ukázka)"));
        });
    }

    [TestCase(SidebarRole.Organizer)]
    [TestCase(SidebarRole.Parent)]
    [TestCase(SidebarRole.Admin)]
    public void OutsideADemo_NoMenuHasTheKeptMail(SidebarRole role)
    {
        var cut = RenderSidebar(role: role);

        Assert.That(cut.FindAll("nav a[href='/ukazka/posta']"), Is.Empty);
    }

    [Test]
    public void NavItems_HaveIcons()
    {
        var cut = RenderSidebar(role: SidebarRole.Parent);

        var links = cut.FindAll("nav a");
        foreach (var link in links)
        {
            var icon = link.QuerySelector("span.material-symbols-outlined");
            Assert.That(icon, Is.Not.Null);
        }
    }

    [Test]
    public void RendersUserProfile_AtBottom()
    {
        var cut = RenderSidebar(userName: "Jan Novák");

        // User profile section has border-t
        var profileSection = cut.Find("[data-user-profile]");
        Assert.That(profileSection, Is.Not.Null);
        Assert.That(profileSection.ClassList, Does.Contain("border-border"));
    }

    [Test]
    public void UserProfile_DisplaysUserName()
    {
        var cut = RenderSidebar(userName: "Jan Novák");

        var profileSection = cut.Find("[data-user-profile]");
        var name = profileSection.QuerySelector("[data-user-name]");
        Assert.That(name, Is.Not.Null);
        Assert.That(name!.TextContent, Is.EqualTo("Jan Novák"));
    }

    [Test]
    public void UserProfile_DisplaysRoleLabel_Organizer()
    {
        var cut = RenderSidebar(role: SidebarRole.Organizer, userName: "Test");

        var profileSection = cut.Find("[data-user-profile]");
        var roleText = profileSection.QuerySelectorAll("p").Last();
        Assert.That(roleText.TextContent, Is.EqualTo("Pořadatel"));
    }

    [Test]
    public void UserProfile_DisplaysRoleLabel_Parent()
    {
        var cut = RenderSidebar(role: SidebarRole.Parent, userName: "Test");

        var profileSection = cut.Find("[data-user-profile]");
        var roleText = profileSection.QuerySelectorAll("p").Last();
        Assert.That(roleText.TextContent, Is.EqualTo("Rodič"));
    }

    [Test]
    public void UserProfile_DisplaysRoleLabel_Admin()
    {
        var cut = RenderSidebar(role: SidebarRole.Admin, userName: "Test");

        var profileSection = cut.Find("[data-user-profile]");
        var roleText = profileSection.QuerySelectorAll("p").Last();
        Assert.That(roleText.TextContent, Is.EqualTo("Administrátor"));
    }

    [Test]
    public void UserProfile_ShowsInitials()
    {
        var cut = RenderSidebar(userName: "Jan Novák");

        var avatar = cut.Find("[data-user-profile] [data-user-avatar]");
        Assert.That(avatar, Is.Not.Null);
        Assert.That(avatar.TextContent.Trim(), Is.EqualTo("JN"));
    }

    [Test]
    public void UserProfile_SingleNameInitial()
    {
        var cut = RenderSidebar(userName: "Admin");

        var avatar = cut.Find("[data-user-profile] [data-user-avatar]");
        Assert.That(avatar.TextContent.Trim(), Is.EqualTo("A"));
    }

    [Test]
    public void UserProfile_EmptyName_ShowsQuestionMark()
    {
        var cut = RenderSidebar(userName: "");

        var avatar = cut.Find("[data-user-profile] [data-user-avatar]");
        Assert.That(avatar.TextContent.Trim(), Is.EqualTo("?"));
    }

    [Test]
    public void LocationChanged_UpdatesActiveItem()
    {
        // Start at organizer dashboard URL
        var navManager = _ctx.Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>();
        navManager.NavigateTo("/organizer/dashboard");

        var cut = RenderSidebar(role: SidebarRole.Organizer);

        // Dashboard should be active
        var dashboardLink = cut.FindAll("nav a").First(l => l.GetAttribute("href") == "/organizer/dashboard");
        Assert.That(dashboardLink.ClassList, Does.Contain("bg-primary-10"));

        // Navigate to camps
        navManager.NavigateTo("/organizer/camps");

        // Now camps should be active, dashboard should not
        var campsLink = cut.FindAll("nav a").First(l => l.GetAttribute("href") == "/organizer/camps");
        Assert.That(campsLink.ClassList, Does.Contain("bg-primary-10"));

        dashboardLink = cut.FindAll("nav a").First(l => l.GetAttribute("href") == "/organizer/dashboard");
        Assert.That(dashboardLink.ClassList, Does.Not.Contain("bg-primary-10"));
    }

    [Test]
    public void LocationChanged_AriaCurrentUpdates()
    {
        var navManager = _ctx.Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>();
        navManager.NavigateTo("/organizer/dashboard");

        var cut = RenderSidebar(role: SidebarRole.Organizer);

        var dashboardLink = cut.FindAll("nav a").First(l => l.GetAttribute("href") == "/organizer/dashboard");
        Assert.That(dashboardLink.GetAttribute("aria-current"), Is.EqualTo("page"));

        navManager.NavigateTo("/organizer/camps");

        dashboardLink = cut.FindAll("nav a").First(l => l.GetAttribute("href") == "/organizer/dashboard");
        Assert.That(dashboardLink.GetAttribute("aria-current"), Is.Null);

        var campsLink = cut.FindAll("nav a").First(l => l.GetAttribute("href") == "/organizer/camps");
        Assert.That(campsLink.GetAttribute("aria-current"), Is.EqualTo("page"));
    }

    // A query or fragment keeps its page's item active.
    [TestCase(SidebarRole.Organizer, "/organizer/dashboard#top", "/organizer/dashboard")]
    [TestCase(SidebarRole.Organizer, "/organizer/applications?status=New", "/organizer/applications")]
    // The mailbox and one of its e-mails (D-101): the filters of the list are in the query.
    [TestCase(SidebarRole.Organizer, "/organizer/inbox?unread=true", "/organizer/inbox")]
    [TestCase(SidebarRole.Organizer, "/organizer/inbox/8b0d6c1e-3f4a-4c2b-9d7e-1a2b3c4d5e6f", "/organizer/inbox")]
    // B-200: completing an application in the wizard belongs to "Moje přihlášky"; applying for a camp to "Tábory".
    [TestCase(SidebarRole.Parent, "/parent/camps/3f2504e0-4f89-11d3-9a0c-0305e82c3301/apply?completion=8b0d6c1e-3f4a-4c2b-9d7e-1a2b3c4d5e6f", "/parent/applications")]
    [TestCase(SidebarRole.Parent, "/parent/camps/3f2504e0-4f89-11d3-9a0c-0305e82c3301/apply?draft=8b0d6c1e-3f4a-4c2b-9d7e-1a2b3c4d5e6f", "/parent/camps")]
    // The tab of the AI assistant (D-108) is the same address for every role.
    [TestCase(SidebarRole.Parent, "/ai-asistent", "/ai-asistent")]
    [TestCase(SidebarRole.Organizer, "/ai-asistent", "/ai-asistent")]
    [TestCase(SidebarRole.Admin, "/ai-asistent", "/ai-asistent")]
    public void QueryOrFragment_KeepsTheItemActive(SidebarRole role, string uri, string activeHref)
    {
        var navManager = _ctx.Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>();
        navManager.NavigateTo(uri);

        var cut = RenderSidebar(role: role);

        var active = cut.FindAll("nav a[aria-current='page']").Select(a => a.GetAttribute("href")).ToArray();
        Assert.That(active, Is.EqualTo(new[] { activeHref }));
    }

    // D-092: the item of the events is named after the types in the context of the role (AppShell decides, the Sidebar
    // only draws): camps only → "Tábory", one other type → its plural, different types or unknown → "Akce".
    [TestCase(SidebarRole.Organizer, EventType.Camp, "Tábory")]
    [TestCase(SidebarRole.Organizer, EventType.Training, "Soustředění")]
    [TestCase(SidebarRole.Organizer, EventTypeLabelService.Neutral, "Akce")]
    [TestCase(SidebarRole.Parent, EventType.Camp, "Tábory")]
    [TestCase(SidebarRole.Parent, EventType.Training, "Soustředění")]
    [TestCase(SidebarRole.Parent, EventTypeLabelService.Neutral, "Akce")]
    public void EventsItem_IsNamedAfterTheTypesInContext(SidebarRole role, EventType context, string expected)
    {
        var cut = RenderSidebar(role: role, eventContext: context);

        var href = role switch
        {
            SidebarRole.Parent => "/parent/camps",
            _ => "/organizer/camps"
        };
        var item = cut.FindAll("nav a").Single(a => a.GetAttribute("href") == href);
        Assert.That(item.QuerySelector("span:last-child")!.TextContent, Is.EqualTo(expected));
    }

    // Without a context the sidebar says "Akce", right for any events (the default of the parameter).
    [Test]
    public void EventsItem_WithoutAContext_IsAkce()
    {
        var cut = _ctx.Render<Sidebar>(parameters => parameters.Add(p => p.Role, SidebarRole.Organizer));

        var labels = cut.FindAll("nav a").Select(l => l.QuerySelector("span:last-child")!.TextContent).ToList();

        Assert.That(labels, Does.Contain("Akce"));
        Assert.That(labels, Does.Not.Contain("Tábory"));
    }

    // Right after a reload the types are not known yet: the item shows a placeholder, never a word that would change.
    [TestCase(SidebarRole.Organizer, "/organizer/camps")]
    [TestCase(SidebarRole.Parent, "/parent/camps")]
    public void EventsItem_WhileTheContextIsPending_ShowsAPlaceholderInsteadOfAWord(SidebarRole role, string href)
    {
        var cut = RenderSidebar(role: role, eventContextPending: true);

        var item = cut.FindAll("nav a").Single(a => a.GetAttribute("href") == href);
        Assert.Multiple(() =>
        {
            Assert.That(item.QuerySelector("[data-nav-pending]"), Is.Not.Null);
            Assert.That(item.TextContent, Does.Not.Contain("Tábory").And.Not.Contain("Akce").And.Not.Contain("Soustředění"));
            Assert.That(item.TextContent, Does.Contain("Načítání"), "assistive technology hears that it loads");
        });
        // The other items are named right away.
        Assert.That(cut.FindAll("nav a [data-nav-pending]"), Has.Count.EqualTo(1));
    }

    // D-101: the number of unread e-mails is the badge of "Pošta" (AppShell reads the store and passes it down).
    [Test]
    public void Mailbox_WithUnreadMail_ShowsTheNumberAndSaysItToAScreenReader()
    {
        var cut = RenderSidebar(inboxUnreadCount: 3);

        var link = cut.FindAll("nav a").Single(a => a.GetAttribute("href") == "/organizer/inbox");
        Assert.Multiple(() =>
        {
            Assert.That(link.QuerySelector("span[data-nav-badge]")!.TextContent, Is.EqualTo("3"));
            Assert.That(link.QuerySelector("span[data-nav-badge]")!.GetAttribute("aria-hidden"), Is.EqualTo("true"), "the short number is not read, the sentence is");
            Assert.That(link.QuerySelector("span.sr-only")!.TextContent, Is.EqualTo("3 nepřečtené zprávy"));
            Assert.That(link.TextContent.Replace("mail", string.Empty).Trim(), Does.StartWith("Pošta"));
        });
        Assert.That(cut.FindAll("[data-nav-badge]"), Has.Count.EqualTo(1), "only the mailbox has a badge");
    }

    [TestCase(0)]
    [TestCase(null)]
    public void Mailbox_WithoutUnreadMailOrBeforeTheAnswer_HasNoBadge(int? unread)
    {
        var cut = RenderSidebar(inboxUnreadCount: unread);

        Assert.That(cut.FindAll("[data-nav-badge]"), Is.Empty);
        var link = cut.FindAll("nav a").Single(a => a.GetAttribute("href") == "/organizer/inbox");
        Assert.That(link.QuerySelector("span:last-child")!.TextContent, Is.EqualTo("Pošta"));
    }

    [TestCase(1, "1", "1 nepřečtená zpráva")]
    [TestCase(5, "5", "5 nepřečtených zpráv")]
    [TestCase(99, "99", "99 nepřečtených zpráv")]
    [TestCase(100, "99+", "100 nepřečtených zpráv")]
    public void Mailbox_Badge_KeepsItsWidthForBigNumbers(int unread, string shown, string spoken)
    {
        var cut = RenderSidebar(inboxUnreadCount: unread);

        var link = cut.FindAll("nav a").Single(a => a.GetAttribute("href") == "/organizer/inbox");
        Assert.Multiple(() =>
        {
            Assert.That(link.QuerySelector("[data-nav-badge]")!.TextContent, Is.EqualTo(shown));
            Assert.That(link.QuerySelector("span.sr-only")!.TextContent, Is.EqualTo(spoken));
        });
    }

    // The count is the organizer's; the other roles have no mailbox and no such item.
    [TestCase(SidebarRole.Parent)]
    [TestCase(SidebarRole.Admin)]
    public void OtherRoles_HaveNoMailboxItemEvenWithACount(SidebarRole role)
    {
        var cut = RenderSidebar(role: role, inboxUnreadCount: 4);

        Assert.That(cut.FindAll("nav a[href='/organizer/inbox']"), Is.Empty);
        Assert.That(cut.FindAll("[data-nav-badge]"), Is.Empty);
    }

    // R16: the facts of the software stand under the card of the user, for every role.
    [TestCase(SidebarRole.Organizer)]
    [TestCase(SidebarRole.Parent)]
    [TestCase(SidebarRole.Admin)]
    public void TheFactsOfTheSoftware_StandUnderTheCardOfTheUser(SidebarRole role)
    {
        var cut = RenderSidebar(role);

        var footer = cut.Find("[data-app-info-footer]");
        var profile = cut.Find("[data-user-profile]");
        Assert.Multiple(() =>
        {
            var blocks = profile.ParentElement!.Children.ToList();
            var footerAt = blocks.FindIndex(e => e.HasAttribute("data-app-info-footer"));
            Assert.That(footerAt, Is.Not.Negative, "a block of its own next to the card, not inside it");
            Assert.That(footerAt, Is.GreaterThan(blocks.FindIndex(e => e.HasAttribute("data-user-profile"))), "under the card");
            Assert.That(profile.QuerySelector("[data-app-info-footer]"), Is.Null);
            Assert.That(footer.QuerySelectorAll("a").Select(a => a.GetAttribute("href")), Is.EqualTo(new[] { "/o-aplikaci", "/o-aplikaci#licence" }));
        });
    }

    private IRenderedComponent<Sidebar> RenderSidebar(
        SidebarRole role = SidebarRole.Organizer,
        string userName = "Test User",
        EventType eventContext = EventType.Camp,
        bool eventContextPending = false,
        int? inboxUnreadCount = null,
        bool mcpAvailable = true,
        bool demo = false)
    {
        return _ctx.Render<Sidebar>(parameters => parameters
            .Add(p => p.Role, role)
            .Add(p => p.UserName, userName)
            .Add(p => p.EventContext, eventContext)
            .Add(p => p.EventContextPending, eventContextPending)
            .Add(p => p.InboxUnreadCount, inboxUnreadCount)
            .Add(p => p.McpAvailable, mcpAvailable)
            .Add(p => p.Demo, demo));
    }
}
