using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Repositories;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Infrastructure;

/// <summary>
/// Pořadatelé. Seed jde přes <see cref="InMemoryDb.SeedAsync"/> (vlastní kontext), repozitář čte svým kontextem, takže
/// účet a zásady ochrany údajů musí načíst jeho Include, ne change tracker seedu.
/// </summary>
[TestFixture]
public class OrganizerRepositoryTests
{
    private InMemoryDb _db = null!;
    private OrganizerRepository _repository = null!;
    private OrganizerWithCamp _jestrab = null!;
    private OrganizerWithCamp _bobri = null!;

    [SetUp]
    public async Task SetUp()
    {
        _db = new InMemoryDb();
        _repository = new OrganizerRepository(_db.Context);
        _jestrab = TestData.OrganizerWithCamp();
        _jestrab.Organizer.OrganizationName = "Oddíl Jestřáb";
        _bobri = TestData.OrganizerWithCamp();
        _bobri.Organizer.OrganizationName = "Bobří stopa";
        await _db.SeedAsync([.. _jestrab.Entities, .. _bobri.Entities]);
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    [Test]
    public async Task GetByIdAsync_ReturnsTheOrganizer_OrNullForAnUnknownId()
    {
        var found = await _repository.GetByIdAsync(_jestrab.Organizer.Id);
        var missing = await _repository.GetByIdAsync(Guid.NewGuid());

        Assert.That(found?.OrganizationName, Is.EqualTo("Oddíl Jestřáb"));
        Assert.That(missing, Is.Null);
    }

    [Test]
    public async Task GetByUserIdAsync_ReturnsTheOrganizerOfTheAccount_OrNullForAnAccountWithoutOne()
    {
        var parent = TestData.User();
        await _db.SeedAsync(parent);

        var found = await _repository.GetByUserIdAsync(_bobri.User.Id);
        var missing = await _repository.GetByUserIdAsync(parent.Id);

        Assert.That(found?.Id, Is.EqualTo(_bobri.Organizer.Id));
        Assert.That(missing, Is.Null);
    }

    [Test]
    public async Task ExistsByUserIdAsync_IsTrueOnlyForAnAccountWithAnOrganizer()
    {
        var parent = TestData.User();
        await _db.SeedAsync(parent);

        Assert.That(await _repository.ExistsByUserIdAsync(_jestrab.User.Id), Is.True);
        Assert.That(await _repository.ExistsByUserIdAsync(parent.Id), Is.False);
    }

    [Test]
    public async Task CountAllAsync_CountsEveryOrganizer()
    {
        Assert.That(await _repository.CountAllAsync(), Is.EqualTo(2));
    }

    [Test]
    public async Task GetByIdWithUserAsync_LoadsTheOrganizersAccount()
    {
        var result = await _repository.GetByIdWithUserAsync(_jestrab.Organizer.Id);

        Assert.That(result?.User.Email, Is.EqualTo(_jestrab.User.Email));
        Assert.That(await _repository.GetByIdWithUserAsync(Guid.NewGuid()), Is.Null);
    }

    [Test]
    public async Task GetByIdWithLegalTextsAsync_LoadsThePolicyAndTheConsentTexts_OrLeavesThemNullWhenThereAreNone()
    {
        await _db.SeedAsync(new OrganizerPrivacyPolicy
        {
            Id = Guid.NewGuid(), OrganizerId = _jestrab.Organizer.Id, Content = "Zásady oddílu Jestřáb", Version = 3,
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        });
        await _db.SeedAsync(new OrganizerConsentTexts
        {
            Id = Guid.NewGuid(), OrganizerId = _jestrab.Organizer.Id, DataProcessingText = "Ukázkový text A (test).", DataProcessingVersion = 2,
            PrivacyPolicyConsentText = "Ukázkový text B (test).", SelfDepartureText = "Ukázkový text C (test).", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        });

        var withTexts = await _repository.GetByIdWithLegalTextsAsync(_jestrab.Organizer.Id);
        var withoutTexts = await _repository.GetByIdWithLegalTextsAsync(_bobri.Organizer.Id);

        Assert.That((withTexts?.PrivacyPolicy?.Content, withTexts?.PrivacyPolicy?.Version), Is.EqualTo(("Zásady oddílu Jestřáb", (int?)3)));
        Assert.That(withTexts?.ConsentTexts?.DataProcessingVersion, Is.EqualTo(2));
        Assert.That(withoutTexts, Is.Not.Null);
        Assert.That((withoutTexts!.PrivacyPolicy, withoutTexts.ConsentTexts), Is.EqualTo(((OrganizerPrivacyPolicy?)null, (OrganizerConsentTexts?)null)));
    }
}
