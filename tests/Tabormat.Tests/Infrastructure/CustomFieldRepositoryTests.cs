using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Repositories;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Infrastructure;

/// <summary>
/// Vlastní pole přihláškového formuláře. Seed jde přes <see cref="InMemoryDb.SeedAsync"/> (vlastní kontext), repozitář
/// čte svým kontextem, takže možnosti pole musí načíst jeho Include, ne change tracker seedu.
/// </summary>
[TestFixture]
public class CustomFieldRepositoryTests
{
    private InMemoryDb _db = null!;
    private CustomFieldRepository _repository = null!;
    private OrganizerWithCamp _organizer = null!;
    private OrganizerWithCamp _otherOrganizer = null!;

    [SetUp]
    public async Task SetUp()
    {
        _db = new InMemoryDb();
        _repository = new CustomFieldRepository(_db.Context);
        _organizer = TestData.OrganizerWithCamp();
        _otherOrganizer = TestData.OrganizerWithCamp("Cizí tábor");
        await _db.SeedAsync([.. _organizer.Entities, .. _otherOrganizer.Entities]);
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    private Guid CampId => _organizer.Camp.Id;

    [Test]
    public async Task GetByIdAsync_ExistingField_ReturnsIt()
    {
        var field = Field(CampId, "Plavec");
        await _db.SeedAsync(field);

        var result = await _repository.GetByIdAsync(field.Id);

        Assert.That(result?.Label, Is.EqualTo("Plavec"));
    }

    [Test]
    public async Task GetByIdAsync_UnknownField_ReturnsNull()
    {
        Assert.That(await _repository.GetByIdAsync(Guid.NewGuid()), Is.Null);
    }

    [Test]
    public async Task GetByIdWithOptionsAsync_LoadsTheOptionsInSortOrder()
    {
        var field = Field(CampId, "Velikost trička", CustomFieldType.Select);
        await _db.SeedAsync(field, Option(field.Id, "L", sortOrder: 2), Option(field.Id, "S", sortOrder: 0), Option(field.Id, "M", sortOrder: 1));

        var result = await _repository.GetByIdWithOptionsAsync(field.Id);

        Assert.That(result?.Options.Select(o => o.Value), Is.EqualTo(new[] { "S", "M", "L" }));
    }

    [Test]
    public async Task GetByIdWithOptionsAsync_UnknownField_ReturnsNull()
    {
        Assert.That(await _repository.GetByIdWithOptionsAsync(Guid.NewGuid()), Is.Null);
    }

    [Test]
    public async Task GetByCampIdAsync_ReturnsOnlyTheCampsFields_InSortOrder()
    {
        await _db.SeedAsync(
            Field(CampId, "Třetí", sortOrder: 2),
            Field(CampId, "První", sortOrder: 0),
            Field(_otherOrganizer.Camp.Id, "Cizí", sortOrder: 1),
            Field(CampId, "Druhé", sortOrder: 1));

        var result = await _repository.GetByCampIdAsync(CampId);

        Assert.That(result.Select(f => f.Label), Is.EqualTo(new[] { "První", "Druhé", "Třetí" }));
    }

    [Test]
    public async Task GetByCampIdAsync_CampWithoutFields_ReturnsEmptyList()
    {
        await _db.SeedAsync(Field(_otherOrganizer.Camp.Id, "Cizí"));

        Assert.That(await _repository.GetByCampIdAsync(CampId), Is.Empty);
    }

    [Test]
    public async Task GetByCampIdWithOptionsAsync_ReturnsTheCampsFieldsInSortOrder_EachWithItsOptionsInSortOrder()
    {
        var size = Field(CampId, "Velikost trička", CustomFieldType.Select, sortOrder: 1);
        var diet = Field(CampId, "Strava", CustomFieldType.Select, sortOrder: 0);
        var foreign = Field(_otherOrganizer.Camp.Id, "Cizí", CustomFieldType.Select);
        await _db.SeedAsync(size, diet, foreign,
            Option(size.Id, "M", sortOrder: 1), Option(size.Id, "S", sortOrder: 0),
            Option(diet.Id, "bezlepková", sortOrder: 1), Option(diet.Id, "běžná", sortOrder: 0),
            Option(foreign.Id, "X", sortOrder: 0));

        var result = await _repository.GetByCampIdWithOptionsAsync(CampId);

        Assert.That(result.Select(f => (f.Label, string.Join(",", f.Options.Select(o => o.Value)))), Is.EqualTo(new[]
        {
            ("Strava", "běžná,bezlepková"),
            ("Velikost trička", "S,M"),
        }));
    }

    // Služba odmítne smazat pole, na které už rodiče odpověděli (409); ptá se na odpovědi právě tohoto pole.
    [Test]
    public async Task HasValuesAsync_IsTrueOnlyForTheFieldWithAnAnswer()
    {
        var answered = Field(CampId, "Plavec");
        var unanswered = Field(CampId, "Alergie");
        var parent = TestData.User();
        var application = TestData.Application(CampId, parent.Id);
        await _db.SeedAsync(answered, unanswered, parent, application, new CustomFieldValue
        {
            Id = Guid.NewGuid(), ApplicationId = application.Id, CustomFieldId = answered.Id, StringValue = "ano",
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        });

        Assert.That(await _repository.HasValuesAsync(answered.Id), Is.True);
        Assert.That(await _repository.HasValuesAsync(unanswered.Id), Is.False);
    }

    private static CustomField Field(Guid campId, string label, CustomFieldType fieldType = CustomFieldType.ShortText, int sortOrder = 0) => new()
    {
        Id = Guid.NewGuid(), CampId = campId, FieldType = fieldType, Label = label, IsRequired = true, SortOrder = sortOrder,
        CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
    };

    private static CustomFieldOption Option(Guid fieldId, string value, int sortOrder) => new()
    {
        Id = Guid.NewGuid(), CustomFieldId = fieldId, Value = value, Label = value, SortOrder = sortOrder, IsActive = true,
        CreatedAt = DateTime.UtcNow
    };
}
