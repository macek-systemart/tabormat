using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Repositories;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Infrastructure;

/// <summary>Refresh tokeny: aktivní (neodvolané a neprošlé) tokeny uživatele se při změně hesla odvolávají.</summary>
[TestFixture]
public class RefreshTokenRepositoryTests
{
    private InMemoryDb _db = null!;
    private RefreshTokenRepository _repository = null!;
    private User _user = null!;
    private User _otherUser = null!;

    [SetUp]
    public async Task SetUp()
    {
        _db = new InMemoryDb();
        _repository = new RefreshTokenRepository(_db.Context, TimeProvider.System);
        _user = NewUser("rodic@example.com");
        _otherUser = NewUser("jiny@example.com");
        await _db.SeedAsync(_user, _otherUser);
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    private static User NewUser(string email) => new()
    {
        Id = Guid.NewGuid(), Email = email, PasswordHash = "hash", Role = UserRole.Parent,
        CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
    };

    private static RefreshToken Token(User user, string hash, TimeSpan expiresIn, bool revoked = false) => new()
    {
        Id = Guid.NewGuid(),
        UserId = user.Id,
        TokenHash = hash,
        CreatedAt = DateTime.UtcNow.AddDays(-1),
        ExpiresAt = DateTime.UtcNow + expiresIn,
        RevokedAt = revoked ? DateTime.UtcNow.AddMinutes(-5) : null
    };

    [Test]
    public async Task GetActiveTokensByUserIdAsync_ReturnsOnlyTheUsersUnrevokedUnexpiredTokens()
    {
        await _db.SeedAsync(
            Token(_user, "active", TimeSpan.FromDays(7)),
            Token(_user, "revoked", TimeSpan.FromDays(7), revoked: true),
            Token(_user, "expired", TimeSpan.FromHours(-1)),
            Token(_otherUser, "other-user", TimeSpan.FromDays(7)));

        var active = await _repository.GetActiveTokensByUserIdAsync(_user.Id);

        Assert.That(active.Select(t => t.TokenHash), Is.EqualTo(new[] { "active" }));
    }

    [Test]
    public async Task GetByTokenHashAsync_ReturnsTheTokenWithItsUser_OrNull()
    {
        await _db.SeedAsync(Token(_user, "hash-1", TimeSpan.FromDays(7)), Token(_otherUser, "hash-2", TimeSpan.FromDays(7)));

        var found = await _repository.GetByTokenHashAsync("hash-1");
        var missing = await _repository.GetByTokenHashAsync("unknown");

        Assert.That((found?.UserId, found?.User.Email), Is.EqualTo(((Guid?)_user.Id, "rodic@example.com")));
        Assert.That(missing, Is.Null);
    }
}
