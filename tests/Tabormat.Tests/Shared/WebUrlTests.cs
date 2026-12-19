using Tabormat.Shared;

namespace Tabormat.Tests.Shared;

// The web of an organization becomes a link on the public pages: only an absolute http or https address may. Anything else (a script, a file, a mail,
// a bare host) is no link at all, so a typo or a hostile value in the profile cannot reach a href.
[TestFixture]
public class WebUrlTests
{
    [TestCase("https://tabory.example", "https://tabory.example/")]
    [TestCase("https://tabory.example/akce?rok=2026", "https://tabory.example/akce?rok=2026")]
    [TestCase("http://tabory.example/", "http://tabory.example/")]
    [TestCase("HTTPS://Tabory.Example/", "https://tabory.example/")]
    [TestCase("  https://tabory.example/  ", "https://tabory.example/")]
    public void AnAbsoluteHttpOrHttpsAddress_IsKept(string value, string expected) =>
        Assert.That(WebUrl.Safe(value), Is.EqualTo(expected));

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase("javascript:alert(1)")]
    [TestCase("JaVaScRiPt:alert(1)")]
    [TestCase("data:text/html,<script>alert(1)</script>")]
    [TestCase("ftp://tabory.example/")]
    [TestCase("file:///etc/passwd")]
    [TestCase("mailto:info@tabory.example")]
    [TestCase("tabory.example")]
    [TestCase("www.tabory.example")]
    [TestCase("//tabory.example/")]
    [TestCase("/akce")]
    [TestCase("not a url")]
    public void AnythingElse_IsNoLink(string? value) =>
        Assert.That(WebUrl.Safe(value), Is.Null);
}
