using Bunit;
using Tabormat.Frontend.Auth;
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

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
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
}
