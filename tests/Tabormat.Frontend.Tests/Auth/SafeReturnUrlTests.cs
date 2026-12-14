using NUnit.Framework;
using Tabormat.Frontend.Auth;

namespace Tabormat.Frontend.Tests.Auth;

[TestFixture]
public class SafeReturnUrlTests
{
    [TestCase("/organizer/dashboard")]
    [TestCase("/parent/camps/3f2504e0-4f89-11d3-9a0c-0305e82c3301/apply")]
    [TestCase("/parent/camps?search=letn%C3%AD%20t%C3%A1bor&page=2")]
    [TestCase("/camps?search=letní tábor")]
    [TestCase("/")]
    public void IsLocal_SameOriginRelativePath_ReturnsTrue(string url)
    {
        Assert.That(SafeReturnUrl.IsLocal(url), Is.True);
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("https://tabormat-login.example/session-expired")]
    [TestCase("http://evil.example")]
    [TestCase("//evil.example/path")]
    [TestCase("/\\evil.example")]
    [TestCase("/\\/evil.example")]
    [TestCase("javascript:fetch('//evil/?t='%2BlocalStorage.getItem('authToken'))")]
    [TestCase("JavaScript:alert(1)")]
    [TestCase("data:text/html,<script>alert(1)</script>")]
    [TestCase("\t/evil.example")]
    [TestCase("/\t/evil.example")]
    [TestCase("/\n/evil.example")]
    [TestCase("/foo\\bar")]
    [TestCase("organizer/dashboard")]
    public void IsLocal_ExternalOrScriptUrl_ReturnsFalse(string? url)
    {
        Assert.That(SafeReturnUrl.IsLocal(url), Is.False);
    }

    [Test]
    public void OrNull_UnsafeUrl_ReturnsNull()
    {
        Assert.That(SafeReturnUrl.OrNull("https://evil.example"), Is.Null);
    }

    [Test]
    public void OrNull_SafeUrl_ReturnsSameUrl()
    {
        Assert.That(SafeReturnUrl.OrNull("/parent/camps"), Is.EqualTo("/parent/camps"));
    }
}
