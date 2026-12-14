using Microsoft.Extensions.Time.Testing;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Repositories;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Infrastructure;

/// <summary>
/// Tokeny pro obnovu hesla. Aktivní token je nepoužitý a neprošlý; repozitář porovnává s vloženými hodinami
/// (<see cref="TimeProvider"/>), výchozí sada používá skutečné hodiny a platnost hodiny od teď (aktivní +12 h,
/// prošlý −1 h).
/// </summary>
[TestFixture]
public class PasswordResetTokenRepositoryTests
{
    private InMemoryDb _db = null!;
    private PasswordResetTokenRepository _repository = null!;
    private User _user = null!;

    [SetUp]
    public async Task SetUp()
    {
        _db = new InMemoryDb();
        _repository = new PasswordResetTokenRepository(_db.Context, TimeProvider.System);
        _user = TestData.User();
        await _db.SeedAsync(_user,
            Token(_user.Id, "active-token"),
            Token(_user.Id, "used-token", used: true),
            Token(_user.Id, "expired-token", expiresInHours: -1));
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    [Test]
    public async Task GetActiveTokensByUserIdAsync_ReturnsOnlyUnusedUnexpiredTokens()
    {
        var result = await _repository.GetActiveTokensByUserIdAsync(_user.Id);

        Assert.That(result.Select(t => t.Token), Is.EqualTo(new[] { "active-token" }));
    }

    [Test]
    public async Task GetActiveTokensByUserIdAsync_ReturnsOnlyTokensOfThatUser()
    {
        var otherUser = TestData.User();
        await _db.SeedAsync(otherUser, Token(otherUser.Id, "other-user-token"));

        var result = await _repository.GetActiveTokensByUserIdAsync(otherUser.Id);

        Assert.That(result.Select(t => t.Token), Is.EqualTo(new[] { "other-user-token" }));
    }

    [TestCase("active-token", true)]
    [TestCase("used-token", false)]
    [TestCase("expired-token", false)]
    [TestCase("unknown-token", false)]
    public async Task GetActiveByTokenHashAsync_FindsOnlyAnActiveToken(string tokenHash, bool expectFound)
    {
        var result = await _repository.GetActiveByTokenHashAsync(tokenHash);

        Assert.That(result?.Token, Is.EqualTo(expectFound ? tokenHash : null));
    }

    [TestCase(-1, false, TestName = "GetActiveByTokenHashAsync_TokenExpiredBeforeTheInjectedNow_IsNotReturned")]
    [TestCase(0, false, TestName = "GetActiveByTokenHashAsync_TokenExpiringExactlyAtTheInjectedNow_IsNotReturned")]
    [TestCase(1, true, TestName = "GetActiveByTokenHashAsync_TokenExpiringAfterTheInjectedNow_IsReturned")]
    public async Task GetActiveByTokenHashAsync_JudgesExpiryByTheInjectedClock(int expiresInSeconds, bool expectFound)
    {
        // The clock is far from the real one, so a real-clock comparison would give the opposite answer for a token
        // that already expired (still in the real future) or one that is still valid (already in the real past).
        var now = new DateTime(2035, 1, 15, 8, 0, 0, DateTimeKind.Utc);
        var repository = new PasswordResetTokenRepository(_db.Context, new FakeTimeProvider(new DateTimeOffset(now)));
        var user = TestData.User();
        await _db.SeedAsync(user, new PasswordResetToken
        {
            Id = Guid.NewGuid(), UserId = user.Id, Token = "clock-token",
            ExpiresAt = now.AddSeconds(expiresInSeconds), CreatedAt = now.AddHours(-1)
        });

        var byHash = await repository.GetActiveByTokenHashAsync("clock-token");
        var byUser = await repository.GetActiveTokensByUserIdAsync(user.Id);

        Assert.That(byHash is not null, Is.EqualTo(expectFound));
        Assert.That(byUser.Select(t => t.Token), Is.EqualTo(expectFound ? new[] { "clock-token" } : Array.Empty<string>()));
    }

    private static PasswordResetToken Token(Guid userId, string token, bool used = false, int expiresInHours = 12) => new()
    {
        Id = Guid.NewGuid(), UserId = userId, Token = token, ExpiresAt = DateTime.UtcNow.AddHours(expiresInHours),
        CreatedAt = DateTime.UtcNow.AddHours(expiresInHours - 24), UsedAt = used ? DateTime.UtcNow : null
    };
}
