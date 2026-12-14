using Tabormat.Application.Interfaces;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;
using Tabormat.Infrastructure.Services;
using Microsoft.Extensions.Options;
using System.IdentityModel.Tokens.Jwt;

namespace Tabormat.Tests.Infrastructure;

[TestFixture]
public class JwtServiceTests
{
    private IJwtService _jwtService = null!;
    private JwtSettings _jwtSettings = null!;

    [SetUp]
    public void Setup()
    {
        _jwtSettings = new JwtSettings
        {
            SecretKey = "Tabormat-Test-Secret-Key-For-JWT-Must-Be-At-Least-32-Characters",
            Issuer = "TabormatTest",
            Audience = "TabormatTestUsers",
            ExpirationMinutes = 60
        };

        var options = Options.Create(_jwtSettings);
        _jwtService = new JwtService(options);
    }

    [Test]
    public void GenerateToken_NullUser_ThrowsArgumentNullException()
    {
        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => _jwtService.GenerateToken(null!));
    }

    [TestCase(UserRole.Organizer)]
    [TestCase(UserRole.Parent)]
    [TestCase(UserRole.Admin)]
    public void GeneratedToken_ValidatesBackToTheUsersIdEmailAndRole(UserRole role)
    {
        var user = CreateTestUser(role);

        var result = _jwtService.ValidateToken(_jwtService.GenerateToken(user));

        Assert.That(result, Is.EqualTo((true, (Guid?)user.Id, (string?)"test@example.com", (string?)role.ToString())));
    }

    // The access token carries the user's security stamp; OnTokenValidated compares it with the database, so a token
    // issued before a password change or reset stops working at once (audit B2).
    [Test]
    public void GenerateToken_CarriesTheUsersSecurityStamp()
    {
        var user = CreateTestUser(UserRole.Parent);
        user.SecurityStamp = Guid.NewGuid();

        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(_jwtService.GenerateToken(user));

        Assert.That(jwt.Claims.Single(c => c.Type == JwtService.SecurityStampClaim).Value, Is.EqualTo(user.SecurityStamp.ToString()));
    }

    // auth_time (OIDC): when the password was entered. The consent of an AI application asks for it (D-119); a token issued by a refresh carries none.
    [Test]
    public void GenerateToken_WithTheMomentOfTheSignIn_CarriesItAsUnixSecondsInAuthTime()
    {
        var user = CreateTestUser(UserRole.Parent);
        var signedInAt = new DateTime(2026, 12, 5, 10, 30, 15, DateTimeKind.Utc);

        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(_jwtService.GenerateToken(user, authenticatedAt: signedInAt));

        Assert.That(jwt.Claims.Single(c => c.Type == JwtService.AuthTimeClaim).Value, Is.EqualTo(new DateTimeOffset(signedInAt).ToUnixTimeSeconds().ToString()));
    }

    [Test]
    public void GenerateToken_WithoutTheMomentOfTheSignIn_CarriesNoAuthTime()
    {
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(_jwtService.GenerateToken(CreateTestUser(UserRole.Parent)));

        Assert.That(jwt.Claims.Any(c => c.Type == JwtService.AuthTimeClaim), Is.False);
    }

    [Test]
    public void ValidateToken_EmptyToken_ReturnsIsValidFalse()
    {
        // Act
        var result = _jwtService.ValidateToken("");

        // Assert
        Assert.That(result.IsValid, Is.False);
        Assert.That(result.UserId, Is.Null);
        Assert.That(result.Email, Is.Null);
        Assert.That(result.Role, Is.Null);
    }

    [Test]
    public void ValidateToken_NullToken_ReturnsIsValidFalse()
    {
        // Act
        var result = _jwtService.ValidateToken(null!);

        // Assert
        Assert.That(result.IsValid, Is.False);
    }

    [Test]
    public void ValidateToken_MalformedToken_ReturnsIsValidFalse()
    {
        // Act
        var result = _jwtService.ValidateToken("not.a.valid.jwt.token");

        // Assert
        Assert.That(result.IsValid, Is.False);
    }

    [Test]
    public void ValidateToken_InvalidSignature_ReturnsIsValidFalse()
    {
        // Arrange
        var user = CreateTestUser();
        var token = _jwtService.GenerateToken(user);
        var tamperedToken = token.Substring(0, token.Length - 5) + "XXXXX"; // Tamper with signature

        // Act
        var result = _jwtService.ValidateToken(tamperedToken);

        // Assert
        Assert.That(result.IsValid, Is.False);
    }

    [Test]
    public void ValidateToken_WrongSecretKey_ReturnsIsValidFalse()
    {
        // Arrange
        var user = CreateTestUser();
        var token = _jwtService.GenerateToken(user);

        // Create a new JwtService with different secret key
        var differentSettings = new JwtSettings
        {
            SecretKey = "Different-Secret-Key-That-Is-Also-At-Least-32-Characters-Long",
            Issuer = _jwtSettings.Issuer,
            Audience = _jwtSettings.Audience,
            ExpirationMinutes = _jwtSettings.ExpirationMinutes
        };
        var differentService = new JwtService(Options.Create(differentSettings));

        // Act
        var result = differentService.ValidateToken(token);

        // Assert
        Assert.That(result.IsValid, Is.False);
    }

    [Test]
    public void ValidateToken_WrongIssuer_ReturnsIsValidFalse()
    {
        // Arrange
        var user = CreateTestUser();
        var token = _jwtService.GenerateToken(user);

        // Create a new JwtService with different issuer
        var differentSettings = new JwtSettings
        {
            SecretKey = _jwtSettings.SecretKey,
            Issuer = "DifferentIssuer",
            Audience = _jwtSettings.Audience,
            ExpirationMinutes = _jwtSettings.ExpirationMinutes
        };
        var differentService = new JwtService(Options.Create(differentSettings));

        // Act
        var result = differentService.ValidateToken(token);

        // Assert
        Assert.That(result.IsValid, Is.False);
    }

    [Test]
    public void ValidateToken_WrongAudience_ReturnsIsValidFalse()
    {
        // Arrange
        var user = CreateTestUser();
        var token = _jwtService.GenerateToken(user);

        // Create a new JwtService with different audience
        var differentSettings = new JwtSettings
        {
            SecretKey = _jwtSettings.SecretKey,
            Issuer = _jwtSettings.Issuer,
            Audience = "DifferentAudience",
            ExpirationMinutes = _jwtSettings.ExpirationMinutes
        };
        var differentService = new JwtService(Options.Create(differentSettings));

        // Act
        var result = differentService.ValidateToken(token);

        // Assert
        Assert.That(result.IsValid, Is.False);
    }

    [Test]
    public void ValidateToken_ExpiredToken_ReturnsIsValidFalse()
    {
        // Arrange
        var expiredSettings = new JwtSettings
        {
            SecretKey = _jwtSettings.SecretKey,
            Issuer = _jwtSettings.Issuer,
            Audience = _jwtSettings.Audience,
            ExpirationMinutes = -1 // Expired in the past
        };
        var expiredService = new JwtService(Options.Create(expiredSettings));
        var user = CreateTestUser();
        var expiredToken = expiredService.GenerateToken(user);

        // Act
        var result = _jwtService.ValidateToken(expiredToken);

        // Assert
        Assert.That(result.IsValid, Is.False);
    }

    [Test]
    public void GenerateToken_SameUser_ProducesUniqueTokens()
    {
        // Arrange
        var user = CreateTestUser();

        // Act
        var token1 = _jwtService.GenerateToken(user);
        var token2 = _jwtService.GenerateToken(user);

        // Assert - tokens should be different due to unique JTI claim
        Assert.That(token1, Is.Not.EqualTo(token2));
    }

    [TestCase(5)]
    [TestCase(120)]
    public void GenerateToken_ExpiresAfterTheConfiguredMinutes(int minutes)
    {
        var service = new JwtService(Options.Create(new JwtSettings
        {
            SecretKey = _jwtSettings.SecretKey, Issuer = _jwtSettings.Issuer, Audience = _jwtSettings.Audience,
            ExpirationMinutes = minutes
        }));

        var before = DateTime.UtcNow;
        var token = new JwtSecurityTokenHandler().ReadJwtToken(service.GenerateToken(CreateTestUser()));
        var after = DateTime.UtcNow;

        // "exp" má sekundovou přesnost.
        Assert.That(token.ValidTo, Is.InRange(before.AddMinutes(minutes).AddSeconds(-1), after.AddMinutes(minutes)));
    }

    private User CreateTestUser(UserRole role = UserRole.Parent)
    {
        return new User
        {
            Id = Guid.NewGuid(),
            Email = "test@example.com",
            PasswordHash = "hashedpassword",
            Role = role,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
    }
}
