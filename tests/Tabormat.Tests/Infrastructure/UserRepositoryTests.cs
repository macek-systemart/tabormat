using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Repositories;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Infrastructure;

/// <summary>Účty: vyhledání podle Id a e-mailu (přihlášení, kontrola obsazeného e-mailu při registraci).</summary>
[TestFixture]
public class UserRepositoryTests
{
    private InMemoryDb _db = null!;
    private UserRepository _repository = null!;
    private User _user = null!;
    private User _otherUser = null!;

    [SetUp]
    public async Task SetUp()
    {
        _db = new InMemoryDb();
        _repository = new UserRepository(_db.Context);
        _user = TestData.User();
        _otherUser = TestData.User();
        await _db.SeedAsync(_user, _otherUser);
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    [Test]
    public async Task GetByIdAsync_ReturnsTheUser_OrNullForAnUnknownId()
    {
        var found = await _repository.GetByIdAsync(_user.Id);
        var missing = await _repository.GetByIdAsync(Guid.NewGuid());

        Assert.That(found?.Email, Is.EqualTo(_user.Email));
        Assert.That(missing, Is.Null);
    }

    [Test]
    public async Task GetByEmailAsync_ReturnsTheUserWithThatEmail_OrNullForAnUnknownEmail()
    {
        var found = await _repository.GetByEmailAsync(_otherUser.Email);
        var missing = await _repository.GetByEmailAsync("neznamy@tabor.cz");

        Assert.That(found?.Id, Is.EqualTo(_otherUser.Id));
        Assert.That(missing, Is.Null);
    }

    // A1 (D-044): the e-mail is the account key without regard to case and surrounding spaces.
    [Test]
    public async Task GetByEmailAsync_AndExists_IgnoreCaseAndSurroundingSpaces()
    {
        foreach (var typed in new[] { _otherUser.Email.ToUpperInvariant(), $"  {_otherUser.Email} " })
        {
            Assert.That((await _repository.GetByEmailAsync(typed))?.Id, Is.EqualTo(_otherUser.Id), typed);
            Assert.That(await _repository.ExistsByEmailAsync(typed), Is.True, typed);
        }
    }

    [Test]
    public async Task GetByEmailAsync_TwoLegacySpellingsOfOneAddress_ReturnTheExactOneFirst()
    {
        var upper = TestData.User();
        upper.Email = "Stejny@Tabor.cz";
        var lower = TestData.User();
        lower.Email = "stejny@tabor.cz";
        await _db.SeedAsync(upper, lower);

        Assert.That((await _repository.GetByEmailAsync("Stejny@Tabor.cz"))!.Id, Is.EqualTo(upper.Id));
        Assert.That((await _repository.GetByEmailAsync("stejny@tabor.cz"))!.Id, Is.EqualTo(lower.Id));
    }

    [Test]
    public async Task ExistsByEmailAsync_IsTrueOnlyForARegisteredEmail()
    {
        Assert.That(await _repository.ExistsByEmailAsync(_user.Email), Is.True);
        Assert.That(await _repository.ExistsByEmailAsync("neznamy@tabor.cz"), Is.False);
    }
}
