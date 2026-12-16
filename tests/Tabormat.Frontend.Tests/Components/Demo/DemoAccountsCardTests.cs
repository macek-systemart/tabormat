using Bunit;
using Fluxor;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.Components.Demo;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Components.Demo;

/// <summary>
/// The card of the demo accounts by itself: which accounts it offers and what a click does on a page with a sign-in form, on a page without one and for
/// somebody signed in. Where the card stands is asserted with each page.
/// </summary>
[TestFixture]
public class DemoAccountsCardTests
{
    private BunitContext _ctx = null!;
    private FakeInstanceFeatures _features = null!;
    private FakeState<AuthState> _authState = null!;
    private RecordingDispatcher _dispatcher = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _features = new FakeInstanceFeatures { Demo = DemoTestAccounts.Info() };
        _authState = new FakeState<AuthState>(new AuthState { IsStoreInitialized = true });
        _dispatcher = new RecordingDispatcher();
        _ctx.Services.AddSingleton<IInstanceFeatures>(_features);
        _ctx.Services.AddSingleton<IState<AuthState>>(_authState);
        _ctx.Services.AddSingleton<IDispatcher>(_dispatcher);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private NavigationManager Navigation => _ctx.Services.GetRequiredService<NavigationManager>();

    private static IEnumerable<string> Emails(IRenderedComponent<DemoAccountsCard> cut) =>
        cut.FindAll("[data-demo-email]").Select(e => e.TextContent);

    [Test]
    public void WithoutARole_OffersEveryAccount_WithItsSignIn()
    {
        var cut = _ctx.Render<DemoAccountsCard>();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("section").GetAttribute("aria-labelledby"), Is.EqualTo(cut.Find("h2").Id));
            Assert.That(Emails(cut), Is.EqualTo(new[] { DemoTestAccounts.Organizer, DemoTestAccounts.PaidParent, DemoTestAccounts.ParentToComplete }));
            Assert.That(cut.FindAll("[data-demo-password]").Select(p => p.TextContent), Is.All.EqualTo(DemoTestAccounts.Password));
        });
    }

    // In the application wizard only a parent helps, so the card of the parents does not lead away to an organizer of one's own.
    [TestCase(null, 1)]
    [TestCase(UserRole.Organizer, 1)]
    [TestCase(UserRole.Parent, 0)]
    public void TheWayToATrialOrganization_IsOnTheCard_UnlessItIsForParents(UserRole? role, int links)
    {
        var cut = _ctx.Render<DemoAccountsCard>(p => p.Add(c => c.Role, role));

        Assert.That(cut.FindAll("[data-demo-trial-link]"), Has.Count.EqualTo(links));
    }

    [Test]
    public void WithARole_OffersOnlyItsAccounts()
    {
        var parents = _ctx.Render<DemoAccountsCard>(p => p.Add(c => c.Role, UserRole.Parent));
        var organizers = _ctx.Render<DemoAccountsCard>(p => p.Add(c => c.Role, UserRole.Organizer));

        Assert.That(Emails(parents), Is.EqualTo(new[] { DemoTestAccounts.PaidParent, DemoTestAccounts.ParentToComplete }));
        Assert.That(Emails(organizers), Is.EqualTo(new[] { DemoTestAccounts.Organizer }));
    }

    // A demo without an account of the role has nothing to offer: no empty card.
    [Test]
    public void WithARoleOfNoAccount_IsNotThere()
    {
        Assert.That(_ctx.Render<DemoAccountsCard>(p => p.Add(c => c.Role, UserRole.Admin)).Markup.Trim(), Is.Empty);
    }

    [Test]
    public void AnOrdinaryInstance_RendersNothing()
    {
        _features.Demo = null;

        Assert.That(_ctx.Render<DemoAccountsCard>().Markup.Trim(), Is.Empty);
    }

    [Test]
    public void OnAPageWithAForm_TheClickGivesItTheAccount_AndGoesNowhere()
    {
        DemoAccountResponse? filled = null;
        var cut = _ctx.Render<DemoAccountsCard>(p => p.Add(c => c.OnFill, account => filled = account));
        var address = Navigation.Uri;

        cut.FindAll("button[data-demo-fill]")[2].Click();

        Assert.Multiple(() =>
        {
            Assert.That(filled?.Email, Is.EqualTo(DemoTestAccounts.ParentToComplete));
            Assert.That(Navigation.Uri, Is.EqualTo(address));
            Assert.That(_dispatcher.Actions, Is.Empty);
        });
    }

    [Test]
    public void WhileTheSignInRuns_TheFormIsNotFilledAgain()
    {
        var cut = _ctx.Render<DemoAccountsCard>(p => p.Add(c => c.OnFill, _ => { }));

        _authState.SetState(new AuthState { IsLoading = true });

        Assert.That(cut.FindAll("button[data-demo-fill]").Select(b => b.HasAttribute("disabled")), Is.All.True);
    }

    [Test]
    public void OnAPageWithoutAForm_TheAccountIsALinkToTheLogin()
    {
        var cut = _ctx.Render<DemoAccountsCard>(p => p.Add(c => c.ReturnUrl, "/parent/applications"));

        var links = cut.FindAll("a[data-demo-use]");
        Assert.Multiple(() =>
        {
            Assert.That(links[0].GetAttribute("href"), Is.EqualTo("/auth/login?demoAccount=poradatel%40tabormat.test&returnUrl=%2Fparent%2Fapplications"));
            Assert.That(links.Select(a => a.GetAttribute("aria-label")), Has.Some.EqualTo("Použít účet Rodič s přihláškou k doplnění"));
            Assert.That(cut.FindAll("button, [data-demo-switch-note]"), Is.Empty);
        });
    }

    // The login sends a signed-in user to their own pages, so the session ends before the way there.
    [Test]
    public void ForSomebodySignedIn_TheClickSignsOut_ThenOpensTheLoginWithTheAccount()
    {
        _authState.SetStateWithoutNotify(new AuthState { IsAuthenticated = true, Role = "Organizer", IsStoreInitialized = true });
        var addressAtLogout = string.Empty;
        _dispatcher.OnDispatch = _ => addressAtLogout = Navigation.Uri;
        var cut = _ctx.Render<DemoAccountsCard>(p => p.Add(c => c.Role, UserRole.Parent).Add(c => c.ReturnUrl, "/parent/applications"));
        var before = Navigation.Uri;

        Assert.That(cut.Find("[data-demo-switch-note]").TextContent, Does.Contain("odhlásí"));
        cut.FindAll("button[data-demo-switch]")[0].Click();

        Assert.Multiple(() =>
        {
            Assert.That(_dispatcher.Actions, Is.EqualTo(new object[] { new LogoutAction() }));
            Assert.That(addressAtLogout, Is.EqualTo(before), "signed out first");
            Assert.That(Navigation.Uri, Is.EqualTo(Navigation.BaseUri + "auth/login?demoAccount=rodic1%40tabormat.test&returnUrl=%2Fparent%2Fapplications"));
        });
    }

    // After F5 the stored session is known only a moment later: the links then turn into the switch.
    [Test]
    public void ASessionRestoredAfterTheCardOpened_TurnsTheLinksIntoTheSwitch()
    {
        var cut = _ctx.Render<DemoAccountsCard>();
        Assert.That(cut.FindAll("a[data-demo-use]"), Has.Count.EqualTo(3));

        _authState.SetState(new AuthState { IsAuthenticated = true, Role = "Parent" });

        Assert.That(cut.FindAll("button[data-demo-switch]"), Has.Count.EqualTo(3));
        Assert.That(cut.FindAll("a[data-demo-use]"), Is.Empty);
    }
}
