using System.Security.Claims;
using Tabormat.Infrastructure.Services;
using Microsoft.AspNetCore.Http;

namespace Tabormat.Tests.Infrastructure;

/// <summary>Přihlášený uživatel požadavku z claims JWT (NameIdentifier, Email, Role).</summary>
[TestFixture]
public class CurrentUserServiceTests
{
    private static CurrentUserService ServiceFor(HttpContext? context) =>
        new(new HttpContextAccessor { HttpContext = context });

    private static HttpContext ContextWith(params Claim[] claims) =>
        new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, authenticationType: "Bearer")) };

    [TestCase("Organizer")]
    [TestCase("Parent")]
    [TestCase("Admin")]
    public void AuthenticatedUser_ExposesIdEmailAndRoleFromClaims(string role)
    {
        var userId = Guid.NewGuid();
        var service = ServiceFor(ContextWith(
            new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
            new Claim(ClaimTypes.Email, "poradatel@example.com"),
            new Claim(ClaimTypes.Role, role)));

        Assert.That((service.UserId, service.Email, service.Role, service.IsAuthenticated),
            Is.EqualTo(((Guid?)userId, "poradatel@example.com", role, true)));
    }

    // Mimo požadavek (background job) i pro anonymní požadavek není žádný uživatel.
    [Test]
    public void NoHttpContext_HasNoUser()
    {
        var service = ServiceFor(null);

        Assert.That((service.UserId, service.Email, service.Role, service.IsAuthenticated), Is.EqualTo(((Guid?)null, (string?)null, (string?)null, false)));
    }

    [Test]
    public void AnonymousRequest_IsNotAuthenticated()
    {
        var service = ServiceFor(new DefaultHttpContext());

        Assert.That((service.UserId, service.Email, service.Role, service.IsAuthenticated), Is.EqualTo(((Guid?)null, (string?)null, (string?)null, false)));
    }

    [Test]
    public void AuthenticatedWithoutClaims_ReturnsNullValues()
    {
        var service = ServiceFor(ContextWith());

        Assert.That((service.UserId, service.Email, service.Role, service.IsAuthenticated), Is.EqualTo(((Guid?)null, (string?)null, (string?)null, true)));
    }

    // The single admin check of the controllers (audit A6): before it they compared the role claim in three ways, one of
    // them case-sensitive; the claim always carries the enum name, the comparison ignores case like most of them did.
    [TestCase("Admin", true)]
    [TestCase("admin", true)]
    [TestCase("ADMIN", true)]
    [TestCase("Organizer", false)]
    [TestCase("Parent", false)]
    [TestCase("", false)]
    public void IsAdmin_ComesFromTheRoleClaim(string role, bool expected)
    {
        var service = ServiceFor(ContextWith(new Claim(ClaimTypes.Role, role)));

        Assert.That(service.IsAdmin, Is.EqualTo(expected));
    }

    [Test]
    public void IsAdmin_WithoutRoleClaimOrRequest_IsFalse()
    {
        Assert.That((ServiceFor(ContextWith()).IsAdmin, ServiceFor(null).IsAdmin), Is.EqualTo((false, false)));
    }

    // auth_time: when the password was entered (unix seconds, UTC). A claim that is not exactly that is no sign-in at all, never a guess.
    [Test]
    public void AuthenticatedAt_ComesFromTheAuthTimeClaimAsUtc()
    {
        var service = ServiceFor(ContextWith(new Claim(JwtService.AuthTimeClaim, "1796466615")));

        Assert.That(service.AuthenticatedAt, Is.EqualTo(new DateTime(2026, 12, 5, 10, 30, 15, DateTimeKind.Utc)));
        Assert.That(service.AuthenticatedAt!.Value.Kind, Is.EqualTo(DateTimeKind.Utc));
    }

    [TestCase("")]
    [TestCase("not-a-number")]
    [TestCase("-1")]
    [TestCase("+5")]
    [TestCase("1.5")]
    [TestCase("1e9")]
    [TestCase("253402300800")]
    [TestCase("99999999999999999999")]
    public void AuthenticatedAt_ClaimIsNotAWholeNumberOfSecondsInRange_ReturnsNull(string value)
    {
        var service = ServiceFor(ContextWith(new Claim(JwtService.AuthTimeClaim, value)));

        Assert.That(service.AuthenticatedAt, Is.Null);
    }

    [Test]
    public void AuthenticatedAt_WithoutTheClaimOrRequest_ReturnsNull()
    {
        Assert.That((ServiceFor(ContextWith()).AuthenticatedAt, ServiceFor(null).AuthenticatedAt), Is.EqualTo(((DateTime?)null, (DateTime?)null)));
    }

    [TestCase("not-a-guid")]
    [TestCase("")]
    public void UserId_ClaimIsNotAGuid_ReturnsNull(string value)
    {
        var service = ServiceFor(ContextWith(new Claim(ClaimTypes.NameIdentifier, value)));

        Assert.That(service.UserId, Is.Null);
    }
}
