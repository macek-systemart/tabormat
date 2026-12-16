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
public class NotAuthorizedViewTests
{
    private BunitContext _ctx = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        // The card of the demo accounts on the denied page (an ordinary instance here).
        _ctx.Services.AddSingleton<IInstanceFeatures>(new FakeInstanceFeatures());
        _ctx.Services.AddSingleton<IState<AuthState>>(new FakeState<AuthState>(new()));
        _ctx.Services.AddSingleton<IDispatcher>(new RecordingDispatcher());
    }

    [TearDown]
    public void TearDown()
    {
        _ctx.Dispose();
    }

    [TestCase("/organizer/camps/3f2504e0-4f89-11d3-9a0c-0305e82c3301", "%2Forganizer%2Fcamps%2F3f2504e0-4f89-11d3-9a0c-0305e82c3301")]
    [TestCase("/parent/applications", "%2Fparent%2Fapplications")]
    [TestCase("/organizer/mail-settings", "%2Forganizer%2Fmail-settings")]
    public void Anonymous_RedirectsToLoginWithReturnUrl(string protectedPath, string encodedReturnUrl)
    {
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo(protectedPath);
        var anonymous = new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity()));

        _ctx.Render<NotAuthorizedView>(p => p.Add(c => c.AuthState, anonymous));

        Assert.That(nav.Uri, Is.EqualTo(nav.BaseUri + "auth/login?returnUrl=" + encodedReturnUrl));
    }

    [Test]
    public void SignedInUserOfAnotherRole_SeesAccessDeniedInsteadOfRedirect()
    {
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("/organizer/mail-settings");
        var parent = new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity(
            new[] { new Claim(ClaimTypes.Role, "Parent") }, "test")));

        var cut = _ctx.Render<NotAuthorizedView>(p => p.Add(c => c.AuthState, parent));

        Assert.That(cut.Find("h1").TextContent, Is.EqualTo("Přístup odepřen"));
        Assert.That(nav.Uri, Does.EndWith("/organizer/mail-settings"));
    }
}
