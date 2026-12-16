using Bunit;
using Tabormat.Frontend.Auth;
using Fluxor;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Tests.TestDoubles;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using System.Security.Claims;

namespace Tabormat.Frontend.Tests.Auth;

[TestFixture]
public class AccessDeniedTests
{
    private BunitContext _ctx = null!;
    private FakeInstanceFeatures _features = null!;
    private FakeState<AuthState> _authState = null!;
    private RecordingDispatcher _dispatcher = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _features = new FakeInstanceFeatures();
        _authState = new FakeState<AuthState>(new AuthState { IsAuthenticated = true, IsStoreInitialized = true });
        _dispatcher = new RecordingDispatcher();
        _ctx.Services.AddSingleton<IInstanceFeatures>(_features);
        _ctx.Services.AddSingleton<IState<AuthState>>(_authState);
        _ctx.Services.AddSingleton<IDispatcher>(_dispatcher);
    }

    [TearDown]
    public void TearDown()
    {
        _ctx.Dispose();
    }

    private static AuthenticationState CreateAuthState(string? role)
    {
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()) };
        if (role != null)
        {
            claims.Add(new Claim(ClaimTypes.Role, role));
        }

        return new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity(claims, "test")));
    }

    [TestCase("Organizer", "/organizer/dashboard")]
    [TestCase("Parent", "/parent/camps")]
    [TestCase("Admin", "/ai-asistent")]
    public void KnownRole_ShowsCzechAccessDeniedWithLinkToOwnHome(string role, string homeUrl)
    {
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("/some/foreign/page");

        var cut = _ctx.Render<AccessDenied>(p => p.Add(c => c.AuthState, CreateAuthState(role)));

        Assert.That(cut.Find("h1").TextContent, Is.EqualTo("Přístup odepřen"));
        var link = cut.Find("[data-access-denied] a");
        Assert.That(link.GetAttribute("href"), Is.EqualTo(homeUrl));
        Assert.That(link.TextContent.Trim(), Is.EqualTo("Přejít na můj přehled"));
        Assert.That(cut.FindAll("[data-demo-accounts], [data-demo-banner]"), Is.Empty, "an ordinary instance offers no accounts");
        // The user stays on the requested URL – no silent redirect.
        Assert.That(nav.Uri, Does.EndWith("/some/foreign/page"));
    }

    [Test]
    public void UnknownRole_RedirectsToLogin()
    {
        var cut = _ctx.Render<AccessDenied>(p => p.Add(c => c.AuthState, CreateAuthState(null)));

        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        Assert.That(nav.Uri, Does.EndWith("/auth/login"));
        Assert.That(cut.FindAll("[data-access-denied]"), Is.Empty);
    }

    // On the demo the visitor switches to an account that may open the page: signed out first, then the login with the account filled in, which returns here.
    [TestCase("Organizer", "/parent/applications", new[] { DemoTestAccounts.PaidParent, DemoTestAccounts.ParentToComplete })]
    [TestCase("Parent", "/organizer/camps?page=2", new[] { DemoTestAccounts.Organizer })]
    public void OnTheDemo_OffersTheAccountsOfTheOtherRole_AndSwitchingSignsOutFirst(string role, string page, string[] offered)
    {
        _features.Demo = DemoTestAccounts.Info();
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo(page);

        var cut = _ctx.Render<AccessDenied>(p => p.Add(c => c.AuthState, CreateAuthState(role)));
        Assert.That(cut.FindAll("[data-demo-banner]"), Has.Count.EqualTo(1), "the layout of this page has no strip of the demo");
        Assert.That(cut.FindAll("[data-demo-email]").Select(e => e.TextContent), Is.EqualTo(offered));

        cut.FindAll("button[data-demo-switch]")[0].Click();

        Assert.That(_dispatcher.Actions, Is.EqualTo(new object[] { new LogoutAction() }));
        Assert.That(nav.Uri, Is.EqualTo(
            $"{nav.BaseUri}auth/login?demoAccount={Uri.EscapeDataString(offered[0])}&returnUrl={Uri.EscapeDataString(page)}"));
    }
}
