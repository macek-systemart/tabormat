using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Repositories;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Tests.Infrastructure;

/// <summary>
/// Odpovědi na vlastní pole. Seed jde přes <see cref="InMemoryDb.SeedAsync"/> (vlastní kontext), repozitář čte svým
/// kontextem, takže pole a jeho možnosti musí načíst jeho Include. Tisk přihlášky z nich skládá popisky možností
/// (uložená hodnota "vegetariánská" se tiskne jako "Vegetariánská").
/// </summary>
[TestFixture]
public class CustomFieldValueRepositoryTests
{
    private InMemoryDb _db = null!;
    private CustomFieldValueRepository _repository = null!;
    private CampApplication _application = null!;

    [SetUp]
    public async Task SetUp()
    {
        _db = new InMemoryDb();
        _repository = new CustomFieldValueRepository(_db.Context);
        var organizer = TestData.OrganizerWithCamp();
        var parent = TestData.User();
        _application = TestData.Application(organizer.Camp.Id, parent.Id, submittedAt: DateTime.UtcNow);
        var diet = new CustomField
        {
            Id = Guid.NewGuid(), CampId = organizer.Camp.Id, FieldType = CustomFieldType.Select, Label = "Strava",
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        };
        var option = new CustomFieldOption
        {
            Id = Guid.NewGuid(), CustomFieldId = diet.Id, Value = "vegetariánská", Label = "Vegetariánská", IsActive = true,
            CreatedAt = DateTime.UtcNow
        };
        var answer = new CustomFieldValue
        {
            Id = Guid.NewGuid(), ApplicationId = _application.Id, CustomFieldId = diet.Id, StringValue = "vegetariánská",
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        };
        await _db.SeedAsync([.. organizer.Entities, parent, _application, diet, option, answer]);
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    [Test]
    public async Task GetByApplicationIdWithFieldAsync_LoadsTheFieldWithItsOptions()
    {
        var result = await _repository.GetByApplicationIdWithFieldAsync(_application.Id);

        Assert.That(result.Single().CustomField.Options.Select(o => o.Label), Is.EqualTo(new[] { "Vegetariánská" }));
    }

    [Test]
    public async Task GetByApplicationIdsWithFieldAsync_LoadsTheFieldWithItsOptions()
    {
        var result = await _repository.GetByApplicationIdsWithFieldAsync([_application.Id]);

        Assert.That(result.Single().CustomField.Options.Select(o => o.Label), Is.EqualTo(new[] { "Vegetariánská" }));
    }
}
