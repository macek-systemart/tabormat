using Bunit;
using Bunit.TestDoubles;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.Auth;

namespace Tabormat.Frontend.Tests.Auth;

[TestFixture]
public class RedirectToLoginTests
{
    private BunitContext _ctx = null!;
    private NavigationManager _nav = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _nav = _ctx.Services.GetRequiredService<NavigationManager>();
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private void Render(string? returnUrl) =>
        _ctx.Render<RedirectToLogin>(p => p.Add(c => c.ReturnUrl, returnUrl));

    private string LoginUri(string? encodedReturnUrl = null) =>
        _nav.BaseUri + "auth/login" + (encodedReturnUrl is null ? "" : "?returnUrl=" + encodedReturnUrl);

    [TestCase("/organizer/camps/3f2504e0-4f89-11d3-9a0c-0305e82c3301/applications",
        "%2Forganizer%2Fcamps%2F3f2504e0-4f89-11d3-9a0c-0305e82c3301%2Fapplications")]
    [TestCase("/camps?page=2&size=10", "%2Fcamps%3Fpage%3D2%26size%3D10")]
    [TestCase("/tábory/léto", "%2Ft%C3%A1bory%2Fl%C3%A9to")]
    [TestCase("/hledat?q=letní tábor", "%2Fhledat%3Fq%3Dletn%C3%AD%20t%C3%A1bor")]
    public void ReturnUrlParameter_RedirectsToLoginWithTheEscapedReturnUrl(string returnUrl, string encoded)
    {
        Render(returnUrl);

        Assert.That(_nav.Uri, Is.EqualTo(LoginUri(encoded)));
    }

    [TestCase("/organizer/dashboard", "%2Forganizer%2Fdashboard")]
    [TestCase("/parent/applications/3f2504e0-4f89-11d3-9a0c-0305e82c3301", "%2Fparent%2Fapplications%2F3f2504e0-4f89-11d3-9a0c-0305e82c3301")]
    [TestCase("/organizer/camps/3f2504e0-4f89-11d3-9a0c-0305e82c3301?tab=participants", "%2Forganizer%2Fcamps%2F3f2504e0-4f89-11d3-9a0c-0305e82c3301%3Ftab%3Dparticipants")]
    public void NoReturnUrlParameter_ReturnsToTheCurrentPage(string currentPath, string encoded)
    {
        _nav.NavigateTo(currentPath);

        Render(null);

        Assert.That(_nav.Uri, Is.EqualTo(LoginUri(encoded)));
    }

    [Test]
    public void ReturnUrlParameter_TakesPriorityOverTheCurrentPage()
    {
        _nav.NavigateTo("/organizer/mail-settings");

        Render("/organizer/dashboard");

        Assert.That(_nav.Uri, Is.EqualTo(LoginUri("%2Forganizer%2Fdashboard")));
    }

    // Nothing to return to: the home page, the login page itself, or no usable value.
    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase("/")]
    [TestCase("/auth/login")]
    public void NothingToReturnTo_RedirectsToPlainLogin(string? returnUrl)
    {
        Render(returnUrl);

        Assert.That(_nav.Uri, Is.EqualTo(LoginUri()));
    }

    [Test]
    public void OnTheLoginPageWithoutParameter_RedirectsToPlainLogin()
    {
        _nav.NavigateTo("/auth/login");

        Render(null);

        Assert.That(_nav.Uri, Is.EqualTo(LoginUri()));
    }

    // Open redirect: only local paths may become the returnUrl.
    [TestCase("https://evil.example/phish")]
    [TestCase("//evil.example")]
    [TestCase("/\\evil.example")]
    [TestCase("javascript:alert(1)")]
    public void UnsafeReturnUrlParameter_RedirectsToPlainLogin(string returnUrl)
    {
        Render(returnUrl);

        Assert.That(_nav.Uri, Is.EqualTo(LoginUri()));
    }

    [Test]
    public void Redirect_IsClientSideNavigation()
    {
        Render("/organizer/dashboard");

        var navigation = ((BunitNavigationManager)_nav).History.Single();
        Assert.That(navigation.Options.ForceLoad, Is.False);
    }
}
