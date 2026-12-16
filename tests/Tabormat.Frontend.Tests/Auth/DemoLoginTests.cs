using Tabormat.Frontend.Auth;
using Tabormat.Frontend.Tests.TestDoubles;

namespace Tabormat.Frontend.Tests.Auth;

/// <summary>The address of the login with a demo account: which account, where to return, and never the password.</summary>
[TestFixture]
public class DemoLoginTests
{
    [TestCase("/parent/camps/1/apply?draft=2", "&returnUrl=%2Fparent%2Fcamps%2F1%2Fapply%3Fdraft%3D2")]
    [TestCase(null, "")]
    [TestCase("//evil.example/x", "")]
    [TestCase("https://evil.example/x", "")]
    [TestCase("javascript:alert(1)", "")]
    [TestCase("/auth/register", "")]
    public void NamesTheAccount_AndKeepsOnlyASafeReturnUrl(string? returnUrl, string expectedReturn)
    {
        var account = DemoTestAccounts.Info().Accounts[1];

        var url = DemoLogin.UrlFor(account, returnUrl);

        Assert.That(url, Is.EqualTo("/auth/login?demoAccount=rodic1%40tabormat.test" + expectedReturn));
        Assert.That(url, Does.Not.Contain(account.Password));
    }
}
