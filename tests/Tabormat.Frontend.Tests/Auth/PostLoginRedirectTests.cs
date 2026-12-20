using NUnit.Framework;
using Tabormat.Frontend.Auth;

namespace Tabormat.Frontend.Tests.Auth;

[TestFixture]
public class PostLoginRedirectTests
{
    [TestCase("/auth/login")]
    [TestCase("/auth/login/")]
    [TestCase("/AUTH/Login")]
    [TestCase("/auth/login?returnUrl=%2Fparent%2Fcamps")]
    [TestCase("/auth/register#top")]
    [TestCase("/auth/forgot-password")]
    [TestCase("/auth/reset-password?token=abc")]
    [TestCase("/auth/accept-invitation#token=abc")]
    public void ReturnTarget_VisitorPage_IsIgnored(string returnUrl) =>
        Assert.That(PostLoginRedirect.ReturnTarget(returnUrl), Is.Null);

    [TestCase("/organizer/dashboard")]
    [TestCase("/parent/camps/3f2504e0/apply?step=2")]
    [TestCase("/auth/change-password")]
    [TestCase("/auth/login-help")]
    public void ReturnTarget_OtherLocalPage_IsKept(string returnUrl) =>
        Assert.That(PostLoginRedirect.ReturnTarget(returnUrl), Is.EqualTo(returnUrl));

    [TestCase(null)]
    [TestCase("")]
    [TestCase("https://evil.example")]
    [TestCase("//evil.example")]
    public void ReturnTarget_NoneOrUnsafe_IsNull(string? returnUrl) =>
        Assert.That(PostLoginRedirect.ReturnTarget(returnUrl), Is.Null);

    [TestCase("Organizer", "/organizer/dashboard")]
    [TestCase("Parent", "/parent/camps")]
    [TestCase("Admin", "/ai-asistent")]
    public void TargetFor_FallsBackToTheHomePageOfTheRole(string role, string expected) =>
        Assert.That(PostLoginRedirect.TargetFor(role, "/auth/login"), Is.EqualTo(expected));
}
