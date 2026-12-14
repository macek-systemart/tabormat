using Tabormat.Application.Authorization;
using Microsoft.Extensions.Time.Testing;
using Tabormat.Shared.DTOs;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;
using Moq;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Application;

[TestFixture]
public class CustomFieldServiceTests
{
    private static readonly DateTime Now = new(2026, 4, 2, 10, 0, 0, DateTimeKind.Utc);
    private const string OptionsRequired = "Možnosti jsou povinné pro typy polí Select/MultiSelect.";

    private Mock<ICustomFieldRepository> _customFieldRepositoryMock = null!;
    private Mock<ICampRepository> _campRepositoryMock = null!;
    private Mock<IApplicationRepository> _applicationRepositoryMock = null!;
    private CustomFieldService _service = null!;
    private CustomField? _added;

    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _campId = Guid.NewGuid();
    private readonly Guid _organizerId = Guid.NewGuid();
    private readonly Guid _fieldId = Guid.NewGuid();

    [SetUp]
    public void Setup()
    {
        _added = null;
        _customFieldRepositoryMock = new Mock<ICustomFieldRepository>();
        _campRepositoryMock = new Mock<ICampRepository>();
        _applicationRepositoryMock = new Mock<IApplicationRepository>();
        _service = new CustomFieldService(_customFieldRepositoryMock.Object, _campRepositoryMock.Object, _applicationRepositoryMock.Object,
            new FakeTimeProvider(new DateTimeOffset(Now)));

        var camp = TestEntities.Camp(_campId, TestEntities.Organizer(_userId, _organizerId), startDate: Now.AddMonths(3));
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        _campRepositoryMock.Setup(x => x.GetByIdAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        _customFieldRepositoryMock.Setup(x => x.AddAsync(It.IsAny<CustomField>(), It.IsAny<CancellationToken>()))
            .Callback<CustomField, CancellationToken>((cf, _) => _added = cf)
            .ReturnsAsync((CustomField cf, CancellationToken _) => cf);
        _customFieldRepositoryMock.Setup(x => x.GetByCampIdAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CustomField>());
    }

    private static CreateCustomFieldRequest CreateValidShortTextRequest() => new()
    {
        FieldType = CustomFieldType.ShortText,
        Label = "Allergies",
        Description = "Any food allergies?",
        IsRequired = true,
        SortOrder = 1,
        ValidationMinLength = 2,
        ValidationMaxLength = 100,
        ValidationRegex = @"^\p{L}+$"
    };

    private static UpdateCustomFieldRequest CreateValidUpdateRequest() => new()
    {
        Label = "Updated Label",
        Description = "Updated description",
        IsRequired = false,
        SortOrder = 5,
        ValidationMinLength = 5,
        ValidationMaxLength = 50,
        ValidationRegex = @"^\d+$"
    };

    private CustomField SetupExistingField(CustomFieldType fieldType = CustomFieldType.ShortText, Guid? campId = null)
    {
        var field = new CustomField
        {
            Id = _fieldId,
            CampId = campId ?? _campId,
            FieldType = fieldType,
            Label = "Existing Field",
            Description = "Existing description",
            IsRequired = true,
            SortOrder = 1,
            ValidationRegex = @"^\w+$",
            CreatedAt = Now.AddDays(-1),
            UpdatedAt = Now.AddDays(-1),
            Options = fieldType is CustomFieldType.Select or CustomFieldType.MultiSelect
                ?
                [
                    new() { Id = Guid.NewGuid(), Value = "S", Label = "Small", SortOrder = 0, IsActive = true, CreatedAt = Now.AddDays(-1) },
                    new() { Id = Guid.NewGuid(), Value = "M", Label = "Medium", SortOrder = 1, IsActive = true, CreatedAt = Now.AddDays(-1) }
                ]
                : []
        };
        _customFieldRepositoryMock.Setup(x => x.GetByIdWithOptionsAsync(_fieldId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(field);
        _customFieldRepositoryMock.Setup(x => x.GetByIdAsync(_fieldId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(field);
        return field;
    }

    // D-050: the admin reads the camp's fields but does not add, change or remove them.
    [Test]
    public async Task AdminWrites_AreRefusedAndChangeNothing()
    {
        var field = SetupExistingField();
        var adminId = Guid.NewGuid();

        var created = await _service.CreateAsync(_campId, adminId, true, CreateValidShortTextRequest());
        var updated = await _service.UpdateAsync(_campId, _fieldId, adminId, true, CreateValidUpdateRequest());
        var deleted = await _service.DeleteAsync(_campId, _fieldId, adminId, true);

        Assert.Multiple(() =>
        {
            Assert.That((created.Error, created.StatusCode), Is.EqualTo(((string?)ResourceAccess.AdminCannotAct, 403)));
            Assert.That((updated.Error, updated.StatusCode), Is.EqualTo(((string?)ResourceAccess.AdminCannotAct, 403)));
            Assert.That(deleted, Is.EqualTo(((string?)ResourceAccess.AdminCannotAct, 403)));
            Assert.That(_added, Is.Null);
            Assert.That(field.Label, Is.Not.EqualTo(CreateValidUpdateRequest().Label));
        });
        _customFieldRepositoryMock.Verify(x => x.Remove(It.IsAny<CustomField>()), Times.Never);
        _customFieldRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // === SENSITIVE (D-108, D-113) ===

    [TestCase(true)]
    [TestCase(false)]
    public async Task CreateAsync_StoresTheSensitiveFlag_AndReturnsIt(bool isSensitive)
    {
        var request = CreateValidShortTextRequest();
        request.IsSensitive = isSensitive;

        var (response, _, statusCode) = await _service.CreateAsync(_campId, _userId, false, request);

        Assert.That(statusCode, Is.EqualTo(201));
        Assert.That(_added!.IsSensitive, Is.EqualTo(isSensitive));
        Assert.That(response!.IsSensitive, Is.EqualTo(isSensitive));
    }

    [Test]
    public async Task CreateAsync_WithoutTheFlag_IsNotSensitive_TheDefaultOfEveryFieldMadeBeforeIt()
    {
        await _service.CreateAsync(_campId, _userId, false, CreateValidShortTextRequest());

        Assert.That(_added!.IsSensitive, Is.False);
    }

    [TestCase(true, false)]
    [TestCase(false, true)]
    public async Task UpdateAsync_SetsTheSensitiveFlag_BothWays(bool before, bool after)
    {
        var field = SetupExistingField();
        field.IsSensitive = before;
        var request = CreateValidUpdateRequest();
        request.IsSensitive = after;

        var (response, _, statusCode) = await _service.UpdateAsync(_campId, _fieldId, _userId, false, request);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(field.IsSensitive, Is.EqualTo(after));
        Assert.That(response!.IsSensitive, Is.EqualTo(after));
    }

    // A5: an AI assistant may switch the flag on and never off, and the flag that counts is the one read under the save: a question that became sensitive after the assistant
    // looked at it (its own read says "not sensitive", its request says "false") stays sensitive.
    [TestCase(true, false, true)]
    [TestCase(true, true, true)]
    [TestCase(false, true, true)]
    [TestCase(false, false, false)]
    public async Task UpdateAsync_ThatOnlyTurnsSensitivityOn_KeepsAFlagThatIsOn_WhateverTheRequestSays(bool stored, bool requested, bool expected)
    {
        var field = SetupExistingField();
        field.IsSensitive = stored;
        var request = CreateValidUpdateRequest();
        request.IsSensitive = requested;

        var (response, _, statusCode) = await _service.UpdateAsync(_campId, _fieldId, _userId, false, request, onlyTurnSensitivityOn: true);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(field.IsSensitive, Is.EqualTo(expected));
        Assert.That(response!.IsSensitive, Is.EqualTo(expected));
    }

    // D-114: a client that does not send the flag (an older SPA, a script) must not turn a sensitive field into an ordinary one.
    [TestCase(true)]
    [TestCase(false)]
    public async Task UpdateAsync_WithoutTheSensitiveFlag_LeavesItAsItWas(bool before)
    {
        var field = SetupExistingField();
        field.IsSensitive = before;
        var request = CreateValidUpdateRequest();
        Assert.That(request.IsSensitive, Is.Null, "the request does not say anything about the flag");

        var (response, _, statusCode) = await _service.UpdateAsync(_campId, _fieldId, _userId, false, request);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(field.IsSensitive, Is.EqualTo(before));
        Assert.That(response!.IsSensitive, Is.EqualTo(before));
    }

    // === CREATE ===

    // The owner adds a field; it is stored with every validation rule at the server instant.
    [Test]
    public async Task CreateAsync_Owner_StoresTheFieldAndReturnsIt()
    {
        var (response, error, statusCode) = await _service.CreateAsync(
            _campId, _userId, false, CreateValidShortTextRequest());

        Assert.That(statusCode, Is.EqualTo(201));
        Assert.That(error, Is.Null);
        Assert.Multiple(() =>
        {
            Assert.That(_added!.CampId, Is.EqualTo(_campId));
            Assert.That(_added.FieldType, Is.EqualTo(CustomFieldType.ShortText));
            Assert.That(_added.Label, Is.EqualTo("Allergies"));
            Assert.That(_added.Description, Is.EqualTo("Any food allergies?"));
            Assert.That(_added.IsRequired, Is.True);
            Assert.That(_added.SortOrder, Is.EqualTo(1));
            Assert.That(_added.ValidationMinLength, Is.EqualTo(2));
            Assert.That(_added.ValidationMaxLength, Is.EqualTo(100));
            Assert.That(_added.ValidationRegex, Is.EqualTo(@"^\p{L}+$"));
            Assert.That(_added.CreatedAt, Is.EqualTo(Now));
            Assert.That(_added.UpdatedAt, Is.EqualTo(Now));

            Assert.That(response!.Id, Is.EqualTo(_added.Id));
            Assert.That(response.CampId, Is.EqualTo(_campId));
            Assert.That(response.FieldType, Is.EqualTo(CustomFieldType.ShortText));
            Assert.That(response.Label, Is.EqualTo("Allergies"));
            Assert.That(response.ValidationRegex, Is.EqualTo(@"^\p{L}+$"));
            Assert.That(response.CreatedAt, Is.EqualTo(Now));
            Assert.That(response.UpdatedAt, Is.EqualTo(Now));
            Assert.That(response.Options, Is.Empty);
        });
        _customFieldRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestCase(CustomFieldType.Select)]
    [TestCase(CustomFieldType.MultiSelect)]
    public async Task CreateAsync_ChoiceField_StoresActiveOptionsInTheirOrder(CustomFieldType fieldType)
    {
        var request = new CreateCustomFieldRequest
        {
            FieldType = fieldType,
            Label = "T-shirt Size",
            SortOrder = 2,
            ValidationMaxSelectCount = 2,
            Options =
            [
                new() { Value = "M", Label = "Medium", SortOrder = 1 },
                new() { Value = "S", Label = "Small", SortOrder = 0 },
                new() { Value = "L", Label = "Large", SortOrder = 2 }
            ]
        };

        var (response, _, statusCode) = await _service.CreateAsync(_campId, _userId, false, request);

        Assert.That(statusCode, Is.EqualTo(201));
        Assert.That(response!.FieldType, Is.EqualTo(fieldType));
        Assert.That(response.ValidationMaxSelectCount, Is.EqualTo(2));
        Assert.That(response.Options!.Select(o => o.Value), Is.EqualTo(new[] { "S", "M", "L" }));
        Assert.That(response.Options!.Select(o => o.Label), Is.EqualTo(new[] { "Small", "Medium", "Large" }));
        Assert.That(_added!.Options.All(o => o.IsActive && o.CustomFieldId == _added.Id && o.CreatedAt == Now), Is.True);
    }

    // O10: a limit above its counterpart saved without a word, and the parent could then not answer a required field
    // with any value ("at least 200" and "at most 50" at once).
    private static IEnumerable<TestCaseData> ImpossibleLimits()
    {
        yield return new TestCaseData(new Action<CreateCustomFieldRequest>(r =>
        {
            r.FieldType = CustomFieldType.Number; r.ValidationMinValue = 200; r.ValidationMaxValue = 50;
        }), "Minimální hodnota nesmí být větší než maximální.").SetArgDisplayNames("number min > max");
        yield return new TestCaseData(new Action<CreateCustomFieldRequest>(r =>
        {
            r.FieldType = CustomFieldType.Date; r.ValidationMinDate = new DateTime(2027, 1, 1); r.ValidationMaxDate = new DateTime(2020, 1, 1);
        }), "Datum „Od“ nesmí být po datu „Do“.").SetArgDisplayNames("date from > to");
        yield return new TestCaseData(new Action<CreateCustomFieldRequest>(r =>
        {
            r.FieldType = CustomFieldType.ShortText; r.ValidationMinLength = 10; r.ValidationMaxLength = 5;
        }), "Minimální délka nesmí být větší než maximální.").SetArgDisplayNames("length min > max");
        // O20: the stored value of an option is its label in lower case: "M" and "m" would be one choice.
        yield return new TestCaseData(new Action<CreateCustomFieldRequest>(r =>
        {
            r.FieldType = CustomFieldType.Select;
            r.Options = [new() { Value = "s", Label = "S" }, new() { Value = "m", Label = "M" }, new() { Value = "m", Label = "m" }];
        }), "Možnost „M“ se opakuje (velká a malá písmena se nerozlišují).").SetArgDisplayNames("options M and m");
        yield return new TestCaseData(new Action<CreateCustomFieldRequest>(r =>
        {
            r.FieldType = CustomFieldType.MultiSelect;
            r.Options = [new() { Value = "a", Label = "A" }, new() { Value = "A", Label = "a " }];
        }), "Možnost „A“ se opakuje (velká a malá písmena se nerozlišují).").SetArgDisplayNames("options differ in case only");
    }

    [TestCaseSource(nameof(ImpossibleLimits))]
    public async Task CreateAsync_ImpossibleLimitsOrRepeatedOptions_Returns400AndStoresNothing(
        Action<CreateCustomFieldRequest> configure, string expectedError)
    {
        var request = new CreateCustomFieldRequest { Label = "Pole" };
        configure(request);

        var (response, error, statusCode) = await _service.CreateAsync(_campId, _userId, false, request);

        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(expectedError));
        Assert.That(response, Is.Null);
        Assert.That(_added, Is.Null);
        _customFieldRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // Equal limits are a legitimate "exactly this value"; a limit on one side only is fine.
    [Test]
    public async Task CreateAsync_EqualOrOneSidedLimits_AreAccepted()
    {
        var (_, error, statusCode) = await _service.CreateAsync(_campId, _userId, false, new CreateCustomFieldRequest
        {
            FieldType = CustomFieldType.Number, Label = "Pole", ValidationMinValue = 5, ValidationMaxValue = 5
        });
        var (_, oneSidedError, oneSidedStatus) = await _service.CreateAsync(_campId, _userId, false, new CreateCustomFieldRequest
        {
            FieldType = CustomFieldType.Date, Label = "Datum", ValidationMinDate = new DateTime(2027, 1, 1)
        });

        Assert.That((statusCode, error, oneSidedStatus, oneSidedError), Is.EqualTo((201, (string?)null, 201, (string?)null)));
    }

    // Options sent with a non-choice type are ignored.
    [TestCase(CustomFieldType.ShortText, CustomFieldType.ShortText)]
    [TestCase(CustomFieldType.LongText, CustomFieldType.LongText)]
    [TestCase(CustomFieldType.Number, CustomFieldType.Number)]
    [TestCase(CustomFieldType.Date, CustomFieldType.Date)]
    [TestCase(CustomFieldType.Checkbox, CustomFieldType.Checkbox)]
    [TestCase(CustomFieldType.File, CustomFieldType.File)]
    public async Task CreateAsync_NonChoiceType_IsStoredWithoutOptions(CustomFieldType requestedType, CustomFieldType expectedType)
    {
        var request = new CreateCustomFieldRequest
        {
            FieldType = requestedType,
            Label = "Test",
            Options = [new() { Value = "v1", Label = "Label1", SortOrder = 0 }]
        };

        var (response, _, statusCode) = await _service.CreateAsync(_campId, _userId, false, request);

        Assert.That(statusCode, Is.EqualTo(201));
        Assert.That(response!.FieldType, Is.EqualTo(expectedType));
        Assert.That(response.Options, Is.Empty);
        Assert.That(_added!.Options, Is.Empty);
    }

    // The UI suggests ".pdf, .jpg": types are stored lower case without the dot, blanks and duplicates dropped, so the
    // parent's upload is compared against "pdf" (an upload of a .pdf used to be refused against ".pdf").
    [TestCase(new[] { " .PDF", "png", "", ".png" }, new[] { "pdf", "png" }, TestName = "CreateAsync_FileTypesWithDotsAndCapitals_AreStoredNormalized")]
    [TestCase(new[] { " ", "." }, null, TestName = "CreateAsync_BlankFileTypes_AreStoredAsNoRestriction")]
    public async Task CreateAsync_FileTypes_AreStoredNormalized(string[] entered, string[]? expected)
    {
        var (response, error, statusCode) = await _service.CreateAsync(_campId, _userId, false, new CreateCustomFieldRequest
        {
            FieldType = CustomFieldType.File, Label = "Očkování", ValidationAllowedFileTypes = entered
        });

        Assert.That(statusCode, Is.EqualTo(201), error);
        Assert.That(response!.ValidationAllowedFileTypes, Is.EqualTo(expected));
        Assert.That(_added!.ValidationAllowedFileTypes, Is.EqualTo(expected));
    }

    // Date limits sent without a kind are stored as UTC on the same calendar day (no shift).
    [Test]
    public async Task CreateAsync_TypeSpecificValidation_IsStoredAndDatesBecomeUtc()
    {
        var number = await _service.CreateAsync(_campId, _userId, false, new CreateCustomFieldRequest
        {
            FieldType = CustomFieldType.Number, Label = "Age", ValidationMinValue = 1, ValidationMaxValue = 100
        });
        var date = await _service.CreateAsync(_campId, _userId, false, new CreateCustomFieldRequest
        {
            FieldType = CustomFieldType.Date, Label = "Event Date",
            ValidationMinDate = new DateTime(2025, 1, 1),
            ValidationMaxDate = new DateTime(2025, 12, 31, 0, 0, 0, DateTimeKind.Utc)
        });
        var file = await _service.CreateAsync(_campId, _userId, false, new CreateCustomFieldRequest
        {
            FieldType = CustomFieldType.File, Label = "Document", ValidationAllowedFileTypes = ["pdf", "jpg"], ValidationMaxFileSizeMB = 5
        });

        Assert.Multiple(() =>
        {
            Assert.That(number.Response!.ValidationMinValue, Is.EqualTo(1));
            Assert.That(number.Response.ValidationMaxValue, Is.EqualTo(100));
            Assert.That(date.Response!.ValidationMinDate, Is.EqualTo(new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc)));
            Assert.That(date.Response.ValidationMinDate!.Value.Kind, Is.EqualTo(DateTimeKind.Utc));
            Assert.That(date.Response.ValidationMaxDate, Is.EqualTo(new DateTime(2025, 12, 31, 0, 0, 0, DateTimeKind.Utc)));
            Assert.That(file.Response!.ValidationAllowedFileTypes, Is.EqualTo(new[] { "pdf", "jpg" }));
            Assert.That(file.Response.ValidationMaxFileSizeMB, Is.EqualTo(5));
        });
    }

    // SortOrder 0 or negative means "append": max existing + 1, or 1 for the first field.
    [TestCase(0, new int[0], 1)]
    [TestCase(-1, new int[0], 1)]
    [TestCase(0, new[] { 3, 1, 5 }, 6)]
    [TestCase(10, new[] { 3, 1, 5 }, 10)]
    public async Task CreateAsync_SortOrder_AppendsWhenNotSet(int requested, int[] existing, int expected)
    {
        _customFieldRepositoryMock.Setup(x => x.GetByCampIdAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(existing.Select(o => new CustomField
            {
                Id = Guid.NewGuid(), CampId = _campId, SortOrder = o, FieldType = CustomFieldType.ShortText, Label = $"F{o}"
            }).ToList());
        var request = CreateValidShortTextRequest();
        request.SortOrder = requested;

        var (response, _, statusCode) = await _service.CreateAsync(_campId, _userId, false, request);

        Assert.That(statusCode, Is.EqualTo(201));
        Assert.That(response!.SortOrder, Is.EqualTo(expected));
        Assert.That(_added!.SortOrder, Is.EqualTo(expected));
    }

    [TestCase("CampNotFound", 404, "Akce nenalezena.")]
    [TestCase("ForeignOrganizer", 403, "Přístup odepřen.")]
    [TestCase("InvalidFieldType", 400, "Neplatný typ pole.")]
    [TestCase("MissingFieldType", 400, "Neplatný typ pole.")]
    [TestCase("SelectWithoutOptions", 400, OptionsRequired)]
    [TestCase("MultiSelectWithEmptyOptions", 400, OptionsRequired)]
    [TestCase("InvalidRegex", 400, "Validační vzor není platný regulární výraz.")]
    [TestCase("UnclosedGroupRegex", 400, "Validační vzor není platný regulární výraz.")]
    [TestCase("TooLongRegex", 400, "Validační vzor může mít nejvýše 500 znaků.")]
    public async Task CreateAsync_Rejected_ReturnsExactErrorAndAddsNothing(string scenario, int expectedStatus, string expectedError)
    {
        var campId = scenario == "CampNotFound" ? Guid.NewGuid() : _campId;
        var userId = scenario == "ForeignOrganizer" ? Guid.NewGuid() : _userId;
        var request = scenario switch
        {
            "InvalidFieldType" => new CreateCustomFieldRequest { FieldType = (CustomFieldType)99, Label = "Test" },
            "MissingFieldType" => new CreateCustomFieldRequest { FieldType = null, Label = "Test" },
            "SelectWithoutOptions" => new CreateCustomFieldRequest { FieldType = CustomFieldType.Select, Label = "Test" },
            "MultiSelectWithEmptyOptions" => new CreateCustomFieldRequest { FieldType = CustomFieldType.MultiSelect, Label = "Test", Options = [] },
            "InvalidRegex" => new CreateCustomFieldRequest { FieldType = CustomFieldType.ShortText, Label = "Kód", ValidationRegex = "([a-z" },
            "UnclosedGroupRegex" => new CreateCustomFieldRequest { FieldType = CustomFieldType.ShortText, Label = "Kód", ValidationRegex = "(?<x" },
            "TooLongRegex" => new CreateCustomFieldRequest { FieldType = CustomFieldType.ShortText, Label = "Kód", ValidationRegex = new string('a', 501) },
            _ => CreateValidShortTextRequest()
        };

        var (response, error, statusCode) = await _service.CreateAsync(campId, userId, false, request);

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(expectedError));
        Assert.That(statusCode, Is.EqualTo(expectedStatus));
        _customFieldRepositoryMock.Verify(x => x.AddAsync(It.IsAny<CustomField>(), It.IsAny<CancellationToken>()), Times.Never);
        _customFieldRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // === GET ===

    [Test]
    public async Task GetByCampIdAsync_WithFields_ReturnsThemInRepositoryOrder()
    {
        _customFieldRepositoryMock.Setup(x => x.GetByCampIdWithOptionsAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CustomField>
            {
                new() { Id = Guid.NewGuid(), CampId = _campId, FieldType = CustomFieldType.ShortText, Label = "Field A", SortOrder = 1 },
                new() { Id = Guid.NewGuid(), CampId = _campId, FieldType = CustomFieldType.Number, Label = "Field B", SortOrder = 2 }
            });

        var (response, error, statusCode) = await _service.GetByCampIdAsync(_campId, _userId, false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(error, Is.Null);
        Assert.That(response!.Select(f => f.Label), Is.EqualTo(new[] { "Field A", "Field B" }));
        Assert.That(response!.Select(f => f.FieldType), Is.EqualTo(new[] { CustomFieldType.ShortText, CustomFieldType.Number }));
    }

    [Test]
    public async Task GetByCampIdAsync_NoFields_ReturnsEmptyList()
    {
        _customFieldRepositoryMock.Setup(x => x.GetByCampIdWithOptionsAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CustomField>());

        var (response, error, statusCode) = await _service.GetByCampIdAsync(_campId, _userId, false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(error, Is.Null);
        Assert.That(response, Is.Empty);
    }

    [Test]
    public async Task GetByCampIdAsync_CampNotFound_Returns404()
    {
        var (response, error, statusCode) = await _service.GetByCampIdAsync(Guid.NewGuid(), _userId, false);

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Akce nenalezena."));
        Assert.That(statusCode, Is.EqualTo(404));
    }

    [Test]
    public async Task GetByIdAsync_SelectField_ReturnsOptionsOrderedBySortOrder()
    {
        var field = SetupExistingField(CustomFieldType.Select);
        field.Options = new List<CustomFieldOption>
        {
            new() { Id = Guid.NewGuid(), Value = "L", Label = "Large", SortOrder = 2, IsActive = true },
            new() { Id = Guid.NewGuid(), Value = "S", Label = "Small", SortOrder = 0, IsActive = true },
            new() { Id = Guid.NewGuid(), Value = "M", Label = "Medium", SortOrder = 1, IsActive = false }
        };

        var (response, error, statusCode) = await _service.GetByIdAsync(_campId, _fieldId, _userId, false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(error, Is.Null);
        Assert.That(response!.Id, Is.EqualTo(_fieldId));
        Assert.That(response.Options!.Select(o => o.Value), Is.EqualTo(new[] { "S", "M", "L" }));
        Assert.That(response.Options!.Select(o => o.IsActive), Is.EqualTo(new[] { true, false, true }));
    }

    [TestCase("CampNotFound", "Akce nenalezena.")]
    [TestCase("FieldNotFound", "Vlastní pole nenalezeno.")]
    [TestCase("FieldOfAnotherCamp", "Vlastní pole nenalezeno.")]
    public async Task GetByIdAsync_UnknownCampOrField_Returns404(string scenario, string expectedError)
    {
        SetupExistingField(campId: scenario == "FieldOfAnotherCamp" ? Guid.NewGuid() : null);
        var campId = scenario == "CampNotFound" ? Guid.NewGuid() : _campId;
        var fieldId = scenario == "FieldNotFound" ? Guid.NewGuid() : _fieldId;

        var (response, error, statusCode) = await _service.GetByIdAsync(campId, fieldId, _userId, false);

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(expectedError));
        Assert.That(statusCode, Is.EqualTo(404));
    }

    // === WHO MAY READ THE DEFINITIONS (A11, D-120) ===

    private void SetupCampOf(Func<Camp, Camp> shape)
    {
        var camp = shape(TestEntities.Camp(_campId, TestEntities.Organizer(Guid.NewGuid(), _organizerId), startDate: Now.AddMonths(3)));
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(camp);
    }

    [TestCase("OpenCamp", false, false, 200)]
    [TestCase("OpenCamp", true, false, 200)]
    [TestCase("ClosedCamp", false, false, 404)]
    [TestCase("ClosedCamp", true, false, 200)]
    [TestCase("ClosedCamp", false, true, 200)]
    public async Task GetByCampIdAsync_ForAnotherUser_NeedsAnOpenCampOrAnApplicationOfHis(string scenario, bool hasApplication, bool isAdmin, int expectedStatus)
    {
        SetupCampOf(camp =>
        {
            camp.IsRegistrationOpen = scenario == "OpenCamp";
            return camp;
        });
        var stranger = Guid.NewGuid();
        _applicationRepositoryMock.Setup(x => x.ExistsForParentAsync(_campId, stranger, It.IsAny<CancellationToken>())).ReturnsAsync(hasApplication);
        _customFieldRepositoryMock.Setup(x => x.GetByCampIdWithOptionsAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(new List<CustomField>());

        var (response, error, statusCode) = await _service.GetByCampIdAsync(_campId, stranger, isAdmin);

        Assert.That(statusCode, Is.EqualTo(expectedStatus));
        Assert.That(response is null, Is.EqualTo(expectedStatus == 404));
        Assert.That(error, expectedStatus == 404 ? Is.EqualTo("Akce nenalezena.") : Is.Null, "a camp that is not open does not exist for anybody who has nothing to do with it");
    }

    [Test]
    public async Task GetByIdAsync_OfAClosedCampOfAnotherOrganizer_Is404_AndTheFieldIsNotLookedUp()
    {
        SetupCampOf(camp =>
        {
            camp.IsRegistrationOpen = false;
            return camp;
        });

        var (response, error, statusCode) = await _service.GetByIdAsync(_campId, _fieldId, Guid.NewGuid(), false);

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Akce nenalezena."));
        Assert.That(statusCode, Is.EqualTo(404));
        _customFieldRepositoryMock.Verify(x => x.GetByIdWithOptionsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // === UPDATE ===

    [Test]
    public async Task UpdateAsync_Owner_OverwritesTheFieldAndSaves()
    {
        var field = SetupExistingField();

        var (response, error, statusCode) = await _service.UpdateAsync(
            _campId, _fieldId, _userId, false, CreateValidUpdateRequest());

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(error, Is.Null);
        Assert.Multiple(() =>
        {
            Assert.That(field.Label, Is.EqualTo("Updated Label"));
            Assert.That(field.Description, Is.EqualTo("Updated description"));
            Assert.That(field.IsRequired, Is.False);
            Assert.That(field.SortOrder, Is.EqualTo(5));
            Assert.That(field.ValidationMinLength, Is.EqualTo(5));
            Assert.That(field.ValidationMaxLength, Is.EqualTo(50));
            Assert.That(field.ValidationRegex, Is.EqualTo(@"^\d+$"));
            Assert.That(field.CreatedAt, Is.EqualTo(Now.AddDays(-1)));
            Assert.That(field.UpdatedAt, Is.EqualTo(Now));
            Assert.That(response!.Label, Is.EqualTo("Updated Label"));
            Assert.That(response.UpdatedAt, Is.EqualTo(Now));
        });
        _customFieldRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task UpdateAsync_SelectFieldWithOptions_ReplacesOptions()
    {
        var field = SetupExistingField(CustomFieldType.Select);
        var request = new UpdateCustomFieldRequest
        {
            Label = "Updated Size",
            SortOrder = 2,
            Options =
            [
                new() { Value = "XS", Label = "Extra Small", SortOrder = 0 },
                new() { Value = "XL", Label = "Extra Large", SortOrder = 1 }
            ]
        };

        var (response, _, statusCode) = await _service.UpdateAsync(_campId, _fieldId, _userId, false, request);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(field.Options.Select(o => o.Value), Is.EqualTo(new[] { "XS", "XL" }));
        Assert.That(field.Options.All(o => o.IsActive && o.CreatedAt == Now), Is.True);
        Assert.That(response!.Options!.Select(o => o.Label), Is.EqualTo(new[] { "Extra Small", "Extra Large" }));
    }

    [TestCase("CampNotFound", 404, "Akce nenalezena.")]
    [TestCase("ForeignOrganizer", 403, "Přístup odepřen.")]
    [TestCase("FieldNotFound", 404, "Vlastní pole nenalezeno.")]
    [TestCase("FieldOfAnotherCamp", 404, "Vlastní pole nenalezeno.")]
    [TestCase("SelectWithoutOptions", 400, OptionsRequired)]
    [TestCase("SelectWithEmptyOptions", 400, OptionsRequired)]
    [TestCase("MultiSelectWithoutOptions", 400, OptionsRequired)]
    [TestCase("InvalidRegex", 400, "Validační vzor není platný regulární výraz.")]
    public async Task UpdateAsync_Rejected_ReturnsExactErrorAndKeepsTheField(string scenario, int expectedStatus, string expectedError)
    {
        var fieldType = scenario switch
        {
            "SelectWithoutOptions" or "SelectWithEmptyOptions" => CustomFieldType.Select,
            "MultiSelectWithoutOptions" => CustomFieldType.MultiSelect,
            _ => CustomFieldType.ShortText
        };
        var field = SetupExistingField(fieldType, scenario == "FieldOfAnotherCamp" ? Guid.NewGuid() : null);
        var campId = scenario == "CampNotFound" ? Guid.NewGuid() : _campId;
        var userId = scenario == "ForeignOrganizer" ? Guid.NewGuid() : _userId;
        var fieldId = scenario == "FieldNotFound" ? Guid.NewGuid() : _fieldId;
        var request = CreateValidUpdateRequest();
        if (scenario == "SelectWithEmptyOptions")
            request.Options = [];
        if (scenario == "InvalidRegex")
            request.ValidationRegex = "([0-9";

        var (response, error, statusCode) = await _service.UpdateAsync(campId, fieldId, userId, false, request);

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(expectedError));
        Assert.That(statusCode, Is.EqualTo(expectedStatus));
        Assert.That(field.Label, Is.EqualTo("Existing Field"));
        Assert.That(field.ValidationRegex, Is.EqualTo(@"^\w+$"));
        Assert.That(field.UpdatedAt, Is.EqualTo(Now.AddDays(-1)));
        _customFieldRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task UpdateAsync_MinAboveMax_Returns400AndKeepsTheField()
    {
        var field = SetupExistingField(CustomFieldType.Number);
        var request = CreateValidUpdateRequest();
        request.ValidationMinLength = null;
        request.ValidationMaxLength = null;
        request.ValidationMinValue = 200;
        request.ValidationMaxValue = 50;

        var (response, error, statusCode) = await _service.UpdateAsync(_campId, _fieldId, _userId, false, request);

        Assert.Multiple(() =>
        {
            Assert.That(statusCode, Is.EqualTo(400));
            Assert.That(error, Is.EqualTo("Minimální hodnota nesmí být větší než maximální."));
            Assert.That(response, Is.Null);
            Assert.That(field.Label, Is.EqualTo("Existing Field"));
        });
        _customFieldRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task UpdateAsync_RepeatedOptions_Returns400AndKeepsTheOptions()
    {
        var field = SetupExistingField(CustomFieldType.Select);
        var request = CreateValidUpdateRequest();
        request.Options = [new() { Value = "m", Label = "M" }, new() { Value = "m", Label = "m" }];

        var (_, error, statusCode) = await _service.UpdateAsync(_campId, _fieldId, _userId, false, request);

        Assert.Multiple(() =>
        {
            Assert.That(statusCode, Is.EqualTo(400));
            Assert.That(error, Is.EqualTo("Možnost „M“ se opakuje (velká a malá písmena se nerozlišují)."));
            Assert.That(field.Options.Select(o => o.Value), Is.EqualTo(new[] { "S", "M" }));
        });
    }

    // === DELETE ===

    [Test]
    public async Task DeleteAsync_Owner_RemovesTheFieldAndSaves()
    {
        var field = SetupExistingField();
        _customFieldRepositoryMock.Setup(x => x.HasValuesAsync(_fieldId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var (error, statusCode) = await _service.DeleteAsync(_campId, _fieldId, _userId, false);

        Assert.That(error, Is.Null);
        Assert.That(statusCode, Is.EqualTo(204));
        _customFieldRepositoryMock.Verify(x => x.Remove(field), Times.Once);
        _customFieldRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestCase("CampNotFound", 404, "Akce nenalezena.")]
    [TestCase("ForeignOrganizer", 403, "Přístup odepřen.")]
    [TestCase("FieldNotFound", 404, "Vlastní pole nenalezeno.")]
    [TestCase("FieldOfAnotherCamp", 404, "Vlastní pole nenalezeno.")]
    [TestCase("FieldHasValues", 409, "Nelze smazat vlastní pole, které má hodnoty v přihláškách.")]
    public async Task DeleteAsync_Rejected_ReturnsExactErrorAndKeepsTheField(string scenario, int expectedStatus, string expectedError)
    {
        SetupExistingField(campId: scenario == "FieldOfAnotherCamp" ? Guid.NewGuid() : null);
        _customFieldRepositoryMock.Setup(x => x.HasValuesAsync(_fieldId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(scenario == "FieldHasValues");
        var campId = scenario == "CampNotFound" ? Guid.NewGuid() : _campId;
        var userId = scenario == "ForeignOrganizer" ? Guid.NewGuid() : _userId;
        var fieldId = scenario == "FieldNotFound" ? Guid.NewGuid() : _fieldId;

        var (error, statusCode) = await _service.DeleteAsync(campId, fieldId, userId, false);

        Assert.That(error, Is.EqualTo(expectedError));
        Assert.That(statusCode, Is.EqualTo(expectedStatus));
        _customFieldRepositoryMock.Verify(x => x.Remove(It.IsAny<CustomField>()), Times.Never);
        _customFieldRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }
}
