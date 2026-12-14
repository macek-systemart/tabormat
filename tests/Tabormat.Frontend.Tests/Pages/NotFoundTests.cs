using Bunit;
using Tabormat.Frontend.Pages;
using NUnit.Framework;

namespace Tabormat.Frontend.Tests.Pages;

[TestFixture]
public class NotFoundTests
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

    [Test]
    public void Renders404Heading()
    {
        var cut = _ctx.Render<NotFound>();

        Assert.That(cut.Markup, Does.Contain("404"));
    }

    [Test]
    public void RendersNotFoundMessage_InCzech()
    {
        var cut = _ctx.Render<NotFound>();

        Assert.That(cut.Markup, Does.Contain("Stránka nebyla nalezena."));
    }

    // "Zpět na úvodní stránku" leads to the home page: "/" is the public catalog (Index), which sends a signed-in
    // user on to the dashboard of their role. It used to point to /auth/login back when "/" had no page.
    [Test]
    public void BackLink_PointsToHome()
    {
        var cut = _ctx.Render<NotFound>();

        var link = cut.Find("a[href='/']");
        Assert.That(link.TextContent, Does.Contain("Zpět na úvodní stránku"));
        Assert.That(cut.FindAll("a[href='/auth/login']"), Is.Empty);
    }

    // The 404 is in the public frame (logo, theme switch, sign-in, legal footer) instead of a bare page.
    [Test]
    public void UsesThePublicPageLayout()
    {
        var layout = typeof(NotFound).GetCustomAttributes(typeof(Microsoft.AspNetCore.Components.LayoutAttribute), false)
            .Cast<Microsoft.AspNetCore.Components.LayoutAttribute>().Single();
        Assert.That(layout.LayoutType, Is.EqualTo(typeof(Tabormat.Frontend.Components.Layout.PublicPageLayout)));
    }

    [Test]
    public void HomeRoute_IsARealPage()
    {
        var routes = typeof(Tabormat.Frontend.Pages.Index)
            .GetCustomAttributes(typeof(Microsoft.AspNetCore.Components.RouteAttribute), false)
            .Cast<Microsoft.AspNetCore.Components.RouteAttribute>()
            .Select(r => r.Template);
        Assert.That(routes, Does.Contain("/"));
    }
}
