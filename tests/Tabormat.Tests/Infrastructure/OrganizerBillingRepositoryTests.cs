using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Repositories;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Infrastructure;

/// <summary>Fakturační údaje pořadatele (dodavatel na fakturách a doklady za předplatné).</summary>
[TestFixture]
public class OrganizerBillingRepositoryTests
{
    private InMemoryDb _db = null!;
    private OrganizerBillingRepository _repository = null!;

    [SetUp]
    public void SetUp()
    {
        _db = new InMemoryDb();
        _repository = new OrganizerBillingRepository(_db.Context);
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    [Test]
    public async Task GetByOrganizerIdAsync_ReturnsTheOrganizersBillingInfo_OrNullWhenItHasNone()
    {
        var withBilling = TestData.OrganizerWithCamp();
        var withoutBilling = TestData.OrganizerWithCamp();
        await _db.SeedAsync([.. withBilling.Entities, .. withoutBilling.Entities, new OrganizerBillingInfo
        {
            Id = Guid.NewGuid(), OrganizerId = withBilling.Organizer.Id, BillingName = "Oddíl Jestřáb, z. s.",
            ICO = "12345678", Street = "Táborová 1", City = "Praha", PostalCode = "11000", Country = "CZ"
        }]);

        var found = await _repository.GetByOrganizerIdAsync(withBilling.Organizer.Id);
        var missing = await _repository.GetByOrganizerIdAsync(withoutBilling.Organizer.Id);

        Assert.That((found?.BillingName, found?.ICO), Is.EqualTo(("Oddíl Jestřáb, z. s.", "12345678")));
        Assert.That(missing, Is.Null);
    }
}
