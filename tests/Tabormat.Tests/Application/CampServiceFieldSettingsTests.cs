using Microsoft.Extensions.Time.Testing;
using Moq;
using Tabormat.Application.Demo;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Application;

/// <summary>Creating and changing an event with the modes of the built-in fields of the application, and with the questions made together with it.</summary>
[TestFixture]
public class CampServiceFieldSettingsTests
{
    private static readonly DateTime Now = new(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc);
    private readonly Guid _userId = Guid.NewGuid();

    private Organizer _organizer = null!;
    private Mock<ICampRepository> _camps = null!;
    private Mock<ICustomFieldRepository> _customFields = null!;
    private CampService _service = null!;

    /// <summary>What was added and saved, in order.</summary>
    private List<object> _steps = null!;
    private Camp? _camp;

    [SetUp]
    public void SetUp()
    {
        _organizer = new Organizer { Id = Guid.NewGuid(), UserId = _userId, OrganizationName = "Spolek Jiskra", ContactEmail = "spolek@example.com" };
        _steps = [];
        _camp = null;

        _camps = new Mock<ICampRepository>();
        _camps.Setup(r => r.AddAsync(It.IsAny<Camp>(), It.IsAny<CancellationToken>())).ReturnsAsync((Camp c, CancellationToken _) => { _steps.Add(c); return _camp = c; });
        _camps.Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>())).Callback(() => _steps.Add("save"));
        _camps.Setup(r => r.GetByIdWithOrganizerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => _camp);
        _customFields = new Mock<ICustomFieldRepository>();
        _customFields.Setup(r => r.AddAsync(It.IsAny<CustomField>(), It.IsAny<CancellationToken>())).ReturnsAsync((CustomField f, CancellationToken _) => { _steps.Add(f); return f; });

        var organizers = new Mock<IOrganizerRepository>();
        organizers.Setup(r => r.GetByUserIdAsync(_userId, It.IsAny<CancellationToken>())).ReturnsAsync(_organizer);
        _service = new CampService(
            _camps.Object, organizers.Object, Mock.Of<IRegistrationOpeningGuard>(), Mock.Of<IApplicationRepository>(), Mock.Of<IPdfGeneratorService>(), Mock.Of<IFileStorageService>(),
            Mock.Of<IWaitlistService>(), _customFields.Object, new FakeTimeProvider(new DateTimeOffset(Now)), Mock.Of<IDemoMode>());
    }

    private static CreateCampRequest NewEvent() => new()
    {
        Name = "Letní tábor", StartDate = Now.AddMonths(3), EndDate = Now.AddMonths(3).AddDays(7), Capacity = 30, Price = 3000m,
    };

    private static UpdateCampRequest Change(Dictionary<string, ApplicationFieldMode>? settings = null, bool requireBirthNumber = true) => new()
    {
        Name = "Letní tábor", StartDate = Now.AddMonths(3), EndDate = Now.AddMonths(3).AddDays(7), Capacity = 30, Price = 3000m, Currency = "CZK",
        FieldSettings = settings, RequireBirthNumber = requireBirthNumber,
    };

    private Camp StoredEvent(Dictionary<string, string>? settings, bool requireBirthNumber)
    {
        _camp = TestEntities.Camp(_organizer.Id, startDate: Now.AddMonths(3));
        _camp.Organizer = _organizer;
        (_camp.FieldSettings, _camp.RequireBirthNumber) = (settings, requireBirthNumber);
        return _camp;
    }

    private static Dictionary<string, ApplicationFieldMode> Defaults() => ApplicationFieldModes.Resolve(null, requireBirthNumber: true).ToDictionary();

    // ===== Create =====

    [Test]
    public async Task Create_WithoutSettings_StoresNone_AndAnswersWithTheDefaultOfEveryField()
    {
        var (response, error, _) = await _service.CreateCampAsync(_userId, isAdmin: false, NewEvent());

        Assert.That(error, Is.Null);
        Assert.That((_camp!.FieldSettings, _camp.RequireBirthNumber), Is.EqualTo(((Dictionary<string, string>?)null, true)));
        Assert.That(response!.FieldSettings, Is.EquivalentTo(Defaults()));
    }

    [Test]
    public async Task Create_StoresTheModesAsText_AndTheOldSwitchFollowsTheMode()
    {
        var request = NewEvent();
        request.RequireBirthNumber = true;
        request.FieldSettings = new()
        {
            [ApplicationFieldCatalog.ChildDateOfBirth] = ApplicationFieldMode.Hidden,
            [ApplicationFieldCatalog.ChildBirthNumber] = ApplicationFieldMode.Optional,
            [ApplicationFieldCatalog.ChildGender] = ApplicationFieldMode.Required,
        };

        var (response, error, _) = await _service.CreateCampAsync(_userId, isAdmin: false, request);

        Assert.That(error, Is.Null);
        Assert.That(_camp!.FieldSettings, Is.EquivalentTo(new Dictionary<string, string>
        {
            [ApplicationFieldCatalog.ChildDateOfBirth] = "Hidden", [ApplicationFieldCatalog.ChildBirthNumber] = "Optional", [ApplicationFieldCatalog.ChildGender] = "Required",
        }));
        Assert.That(_camp.RequireBirthNumber, Is.False);
        Assert.That(response!.FieldSettings[ApplicationFieldCatalog.ChildBirthNumber], Is.EqualTo(ApplicationFieldMode.Optional));
    }

    [TestCase("child.firstName", ApplicationFieldMode.Hidden)]
    [TestCase("account.email", ApplicationFieldMode.Optional)]
    [TestCase("child.shoeSize", ApplicationFieldMode.Required)]
    [TestCase("child.gender", (ApplicationFieldMode)9)]
    public async Task Create_WithASettingThatCannotBe_IsRefusedAndStoresNothing(string key, ApplicationFieldMode mode)
    {
        var request = NewEvent();
        request.FieldSettings = new() { [key] = mode };

        var (_, error, status) = await _service.CreateCampAsync(_userId, isAdmin: false, request);

        Assert.That(status, Is.EqualTo(400));
        Assert.That(error, Is.Not.Null.And.Not.Empty);
        Assert.That(_steps, Is.Empty);
    }

    // ===== The questions made with the event =====

    [Test]
    public async Task Create_WithQuestions_AddsThemInOrder_AndSavesOnce()
    {
        var request = NewEvent();
        request.CustomFields =
        [
            new() { Label = "Plavec?", FieldType = CustomFieldType.Checkbox },
            new() { Label = "Velikost trička", FieldType = CustomFieldType.Select, Options = [new() { Value = "S" }, new() { Value = "M" }], SortOrder = 5 },
            new() { Label = "Alergie", FieldType = CustomFieldType.ShortText },
        ];

        var (_, error, status) = await _service.CreateCampAsync(_userId, isAdmin: false, request);

        Assert.That((error, status), Is.EqualTo(((string?)null, 201)));
        Assert.That(_steps, Has.Count.EqualTo(5));
        Assert.That((_steps[0], _steps[^1]), Is.EqualTo(((object)_camp!, (object)"save")), "one save after everything was added: the event and its questions are stored together or not at all");
        var fields = _steps.OfType<CustomField>().ToList();
        Assert.That(fields.Select(f => (f.CampId, f.Label, f.SortOrder)), Is.EqualTo(new[] { (_camp!.Id, "Plavec?", 1), (_camp.Id, "Velikost trička", 5), (_camp.Id, "Alergie", 6) }));
        Assert.That(fields[1].Options.Select(o => o.Value), Is.EqualTo(new[] { "S", "M" }));
        _customFields.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task Create_WithAWrongQuestion_NamesIt_AndStoresNothing()
    {
        var request = NewEvent();
        request.CustomFields = [new() { Label = "Alergie", FieldType = CustomFieldType.ShortText }, new() { Label = "Velikost trička", FieldType = CustomFieldType.Select }];

        var (_, error, status) = await _service.CreateCampAsync(_userId, isAdmin: false, request);

        Assert.That((error, status), Is.EqualTo(("Vlastní pole „Velikost trička“: Možnosti jsou povinné pro typy polí Select/MultiSelect.", 400)));
        Assert.That(_steps, Is.Empty);
    }

    [Test]
    public async Task Create_WithAnEmptyItemAmongTheQuestions_IsRefused()
    {
        var request = NewEvent();
        request.CustomFields = [null!];

        Assert.That((await _service.CreateCampAsync(_userId, isAdmin: false, request)).StatusCode, Is.EqualTo(400));
        Assert.That(_steps, Is.Empty);
    }

    // ===== Update =====

    [Test]
    public async Task Update_WithoutSettings_KeepsThem_AndAnOptionalBirthNumberToo()
    {
        // This is what an older client and the proposal of the AI send: everything they know, nothing about the fields, the old switch as they read it.
        var settings = new Dictionary<string, string> { [ApplicationFieldCatalog.ChildGender] = "Hidden", [ApplicationFieldCatalog.ChildBirthNumber] = "Optional" };
        StoredEvent(settings, requireBirthNumber: false);

        var (response, error, _) = await _service.UpdateCampAsync(_camp!.Id, _userId, isAdmin: false, Change(requireBirthNumber: false));

        Assert.That(error, Is.Null);
        Assert.That(_camp.FieldSettings, Is.EquivalentTo(settings));
        Assert.That(_camp.RequireBirthNumber, Is.False);
        Assert.That(response!.FieldSettings[ApplicationFieldCatalog.ChildBirthNumber], Is.EqualTo(ApplicationFieldMode.Optional));
    }

    [Test]
    public async Task Update_ChangesOnlyTheKeysItCarries()
    {
        StoredEvent(new() { [ApplicationFieldCatalog.ChildGender] = "Hidden" }, requireBirthNumber: true);

        var (response, error, _) = await _service.UpdateCampAsync(_camp!.Id, _userId, isAdmin: false, Change(new() { [ApplicationFieldCatalog.PrimaryGuardian] = ApplicationFieldMode.Hidden }));

        Assert.That(error, Is.Null);
        Assert.That(_camp.FieldSettings, Is.EquivalentTo(new Dictionary<string, string> { [ApplicationFieldCatalog.ChildGender] = "Hidden", [ApplicationFieldCatalog.PrimaryGuardian] = "Hidden" }));
        Assert.That(response!.FieldSettings[ApplicationFieldCatalog.PrimaryGuardianPhone], Is.EqualTo(ApplicationFieldMode.Hidden), "a hidden section hides its fields");
        Assert.That(response.FieldSettings[ApplicationFieldCatalog.ChildBirthNumber], Is.EqualTo(ApplicationFieldMode.Required));
    }

    [Test]
    public async Task Update_WithAWrongSetting_ChangesNothing()
    {
        StoredEvent(null, requireBirthNumber: true);

        var (_, error, status) = await _service.UpdateCampAsync(_camp!.Id, _userId, isAdmin: false, Change(new() { ["child.lastName"] = ApplicationFieldMode.Hidden }));

        Assert.That((error, status), Is.EqualTo(("Pole „Příjmení dítěte“ je v přihlášce vždy povinné.", 400)));
        Assert.That(_camp.FieldSettings, Is.Null);
        Assert.That(_steps, Is.Empty);
    }

    // ===== The breakdown of genders =====

    [TestCase(null, true)]
    [TestCase("Required", true)]
    [TestCase("Hidden", false)]
    public async Task Detail_CountsGendersOnlyWhereTheEventAsksForThem(string? mode, bool isCounted)
    {
        StoredEvent(mode is null ? null : new() { [ApplicationFieldCatalog.ChildGender] = mode }, requireBirthNumber: true);
        _camps.Setup(r => r.GetGenderBreakdownByCampIdAsync(_camp!.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new GenderBreakdownResponse { MaleCount = 1 });

        var (response, error, _) = await _service.GetCampDetailAsync(_camp!.Id, _userId, isAdmin: false);

        Assert.That(error, Is.Null);
        Assert.That(response!.GenderBreakdown is not null, Is.EqualTo(isCounted));
    }
}
