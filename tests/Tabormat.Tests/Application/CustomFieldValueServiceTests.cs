using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using Tabormat.Shared.DTOs;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;
using Moq;

using CampApplication = Tabormat.Domain.Entities.Application;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Application;

[TestFixture]
// One test asserts a wall-clock limit on a catastrophic regex timing out (Stopwatch): parallel CPU load would make it fail for a wrong reason, so the fixture runs alone.
[NonParallelizable]
public class CustomFieldValueServiceTests
{
    private static readonly DateTime Now = new(2026, 5, 10, 7, 15, 0, DateTimeKind.Utc);

    private Mock<IApplicationRepository> _applicationRepositoryMock = null!;
    private Mock<ICustomFieldRepository> _customFieldRepositoryMock = null!;
    private Mock<ICustomFieldValueRepository> _customFieldValueRepositoryMock = null!;
    private Mock<IFileStorageService> _fileStorageServiceMock = null!;
    private CustomFieldValueService _service = null!;
    private RecordingChangeLog _changeLog = null!;
    private List<CustomFieldValue> _added = null!;

    private readonly Guid _parentUserId = Guid.NewGuid();
    private readonly Guid _organizerUserId = Guid.NewGuid();
    private readonly Guid _applicationId = Guid.NewGuid();
    private readonly Guid _campId = Guid.NewGuid();

    private CampApplication _validApplication = null!;
    private Dictionary<string, CustomField> _fields = null!;

    [SetUp]
    public void Setup()
    {
        _applicationRepositoryMock = new Mock<IApplicationRepository>();
        _customFieldRepositoryMock = new Mock<ICustomFieldRepository>();
        _customFieldValueRepositoryMock = new Mock<ICustomFieldValueRepository>();
        _fileStorageServiceMock = new Mock<IFileStorageService>();
        _changeLog = new RecordingChangeLog();

        _service = new CustomFieldValueService(
            _applicationRepositoryMock.Object,
            _customFieldRepositoryMock.Object,
            _customFieldValueRepositoryMock.Object,
            _fileStorageServiceMock.Object,
            _changeLog,
            new FakeTimeProvider(new DateTimeOffset(Now)));

        _validApplication = TestEntities.Application(_applicationId,
            TestEntities.Camp(_campId, TestEntities.Organizer(_organizerUserId), startDate: Now.AddMonths(3)),
            _parentUserId, ApplicationStatus.New);

        _fields = new Dictionary<string, CustomField>
        {
            ["ShortText"] = Field(CustomFieldType.ShortText, "Nickname", f => { f.ValidationMinLength = 2; f.ValidationMaxLength = 50; }),
            ["LongText"] = Field(CustomFieldType.LongText, "Notes", f => f.ValidationMaxLength = 2000),
            ["Number"] = Field(CustomFieldType.Number, "T-shirt size", f => { f.ValidationMinValue = 1; f.ValidationMaxValue = 200; }),
            ["Date"] = Field(CustomFieldType.Date, "Arrival date", f =>
            {
                f.ValidationMinDate = new DateTime(2026, 1, 1);
                f.ValidationMaxDate = new DateTime(2026, 12, 31);
            }),
            ["Select"] = Field(CustomFieldType.Select, "Diet", f => f.Options = Options(("normal", true), ("vegetarian", true), ("vegan", true), ("inactive_option", false))),
            ["MultiSelect"] = Field(CustomFieldType.MultiSelect, "Activities", f =>
            {
                f.ValidationMaxSelectCount = 3;
                f.Options = Options(("swimming", true), ("hiking", true), ("climbing", true), ("archery", true));
            }),
            ["Checkbox"] = Field(CustomFieldType.Checkbox, "Swimming certificate"),
            ["File"] = Field(CustomFieldType.File, "Medical certificate")
        };

        _added = new List<CustomFieldValue>();
        _applicationRepositoryMock.Setup(r => r.GetByIdWithCampAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(_validApplication);
        _applicationRepositoryMock.Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(_validApplication);
        _customFieldRepositoryMock.Setup(r => r.GetByCampIdWithOptionsAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(_fields.Values.ToList());
        _customFieldValueRepositoryMock.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CustomFieldValue>());
        _customFieldValueRepositoryMock.Setup(r => r.AddAsync(It.IsAny<CustomFieldValue>(), It.IsAny<CancellationToken>()))
            .Callback<CustomFieldValue, CancellationToken>((v, _) => _added.Add(v))
            .ReturnsAsync((CustomFieldValue v, CancellationToken _) => v);
    }

    private CustomField Field(CustomFieldType type, string label, Action<CustomField>? configure = null)
    {
        var field = new CustomField
        {
            Id = Guid.NewGuid(),
            CampId = _campId,
            FieldType = type,
            Label = label,
            IsRequired = false,
            CreatedAt = Now.AddDays(-30),
            UpdatedAt = Now.AddDays(-30)
        };
        configure?.Invoke(field);
        return field;
    }

    private static List<CustomFieldOption> Options(params (string Value, bool Active)[] options) =>
        options.Select((o, i) => new CustomFieldOption
        {
            Id = Guid.NewGuid(), Value = o.Value, Label = o.Value, IsActive = o.Active, SortOrder = i
        }).ToList();

    private static UpdateCustomFieldValuesRequest CreateRequest(params (Guid FieldId, string? Json)[] items) => new()
    {
        Values = items.Select(i => new CustomFieldValueItemRequest
        {
            CustomFieldId = i.FieldId,
            Value = i.Json is null ? null : JsonSerializer.Deserialize<JsonElement>(i.Json)
        }).ToList()
    };

    private static object? StoredValue(CustomFieldValue value, CustomFieldType type) => type switch
    {
        CustomFieldType.ShortText or CustomFieldType.LongText or CustomFieldType.Select => value.StringValue,
        CustomFieldType.Number => value.NumberValue,
        CustomFieldType.Date => value.DateValue,
        CustomFieldType.Checkbox => value.BoolValue,
        CustomFieldType.MultiSelect => value.MultiSelectValues,
        _ => value.FileValue
    };

    private void AssertNoValuesSaved()
    {
        _customFieldValueRepositoryMock.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // ===== UpdateValuesAsync =====

    private static IEnumerable<TestCaseData> AcceptedValues()
    {
        TestCaseData Case(string field, string? json, object? expected, string name) =>
            new TestCaseData(field, json, expected).SetName($"UpdateValuesAsync_Accepts_{name}");

        yield return Case("ShortText", "\"Hello\"", "Hello", "ShortText");
        yield return Case("ShortText", "\"AB\"", "AB", "ShortTextAtMinLength");
        yield return Case("ShortText", $"\"{new string('a', 50)}\"", new string('a', 50), "ShortTextAtMaxLength");
        yield return Case("ShortText", null, null, "NullClearsTheAnswer");
        yield return Case("LongText", "\"This is a long text note.\"", "This is a long text note.", "LongText");
        yield return Case("Number", "42", 42m, "Number");
        yield return Case("Number", "42.5", 42.5m, "DecimalNumber");
        yield return Case("Number", "1", 1m, "NumberAtMin");
        yield return Case("Number", "200", 200m, "NumberAtMax");
        yield return Case("Date", "\"2026-06-15\"", new DateTime(2026, 6, 15), "Date");
        yield return Case("Date", "\"2026-01-01\"", new DateTime(2026, 1, 1), "DateAtMin");
        yield return Case("Date", "\"2026-12-31\"", new DateTime(2026, 12, 31), "DateAtMax");
        yield return Case("Select", "\"vegetarian\"", "vegetarian", "ActiveSelectOption");
        yield return Case("MultiSelect", "[\"swimming\",\"hiking\"]", new[] { "swimming", "hiking" }, "MultiSelectOptions");
        yield return Case("MultiSelect", "[\"swimming\",\"hiking\",\"climbing\"]", new[] { "swimming", "hiking", "climbing" }, "MultiSelectAtMaxCount");
        yield return Case("Checkbox", "true", true, "CheckboxTrue");
        yield return Case("Checkbox", "false", false, "CheckboxFalse");
    }

    // A new answer is added for the application at the server instant and saved; the response echoes the stored value.
    [TestCaseSource(nameof(AcceptedValues))]
    public async Task UpdateValuesAsync_AcceptedValue_IsStoredAndReturned(string fieldKey, string? json, object? expected)
    {
        var field = _fields[fieldKey];

        var (response, error, statusCode) = await _service.UpdateValuesAsync(
            _applicationId, _parentUserId, CreateRequest((field.Id, json)));

        Assert.That(statusCode, Is.EqualTo(200), error);
        var stored = _added.Single();
        Assert.Multiple(() =>
        {
            Assert.That(stored.ApplicationId, Is.EqualTo(_applicationId));
            Assert.That(stored.CustomFieldId, Is.EqualTo(field.Id));
            Assert.That(StoredValue(stored, field.FieldType), Is.EqualTo(expected));
            Assert.That(stored.CreatedAt, Is.EqualTo(Now));
            Assert.That(stored.UpdatedAt, Is.EqualTo(Now));

            var returned = response!.Values.Single();
            Assert.That(response.ApplicationId, Is.EqualTo(_applicationId));
            Assert.That(response.UpdatedAt, Is.EqualTo(Now));
            Assert.That(returned.Id, Is.EqualTo(stored.Id));
            Assert.That(returned.CustomFieldId, Is.EqualTo(field.Id));
        });
        _customFieldValueRepositoryMock.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    private static IEnumerable<TestCaseData> RejectedValues()
    {
        TestCaseData Case(string field, string json, string error, string name) =>
            new TestCaseData(field, json, error).SetName($"UpdateValuesAsync_Rejects_{name}");

        // Regression: the field prefix was the English "Field 'Nickname': ..." in a message the parent sees.
        yield return Case("ShortText", "\"A\"", "Pole 'Nickname': Hodnota musí mít alespoň 2 znaky.", "ShortTextBelowMinLength");
        yield return Case("ShortText", $"\"{new string('a', 51)}\"", "Pole 'Nickname': Hodnota smí mít nejvýše 50 znaků.", "ShortTextAboveMaxLength");
        yield return Case("LongText", $"\"{new string('a', 2001)}\"", "Pole 'Notes': Hodnota smí mít nejvýše 2000 znaků.", "LongTextAboveMaxLength");
        yield return Case("Number", "0", "Pole 'T-shirt size': Hodnota musí být alespoň 1.", "NumberBelowMin");
        yield return Case("Number", "201", "Pole 'T-shirt size': Hodnota smí být nejvýše 200.", "NumberAboveMax");
        yield return Case("Number", "\"not a number\"", "Pole 'T-shirt size': Hodnota musí být číslo.", "NumberAsText");
        yield return Case("Date", "\"2025-12-31\"", "Pole 'Arrival date': Datum musí být 2026-01-01 nebo později.", "DateBeforeMin");
        yield return Case("Date", "\"2027-01-01\"", "Pole 'Arrival date': Datum musí být 2026-12-31 nebo dříve.", "DateAfterMax");
        yield return Case("Date", "\"not-a-date\"", "Pole 'Arrival date': Hodnota musí být platné datum.", "InvalidDate");
        yield return Case("Select", "\"gluten_free\"", "Pole 'Diet': Hodnota 'gluten_free' není platná možnost.", "UnknownSelectOption");
        yield return Case("Select", "\"inactive_option\"", "Pole 'Diet': Hodnota 'inactive_option' není platná možnost.", "InactiveSelectOption");
        yield return Case("MultiSelect", "[\"swimming\",\"football\"]", "Pole 'Activities': Hodnota 'football' není platná možnost.", "UnknownMultiSelectOption");
        yield return Case("MultiSelect", "[\"swimming\",\"hiking\",\"climbing\",\"archery\"]", "Pole 'Activities': Nelze vybrat více než 3 možnosti.", "MultiSelectAboveMaxCount");
        yield return Case("MultiSelect", "\"swimming\"", "Pole 'Activities': Hodnota musí být pole řetězců.", "MultiSelectNotAnArray");
        yield return Case("Checkbox", "\"yes\"", "Pole 'Swimming certificate': Hodnota musí být boolean.", "CheckboxAsText");
        yield return Case("File", "\"some_file.pdf\"", "Pole 'Medical certificate': Hodnoty souborů nelze nastavit přes tento endpoint. Použijte endpoint pro nahrávání souborů.", "FileFieldValue");
    }

    [TestCaseSource(nameof(RejectedValues))]
    public async Task UpdateValuesAsync_RejectedValue_ReturnsExactErrorAndSavesNothing(string fieldKey, string json, string expectedError)
    {
        var (response, error, statusCode) = await _service.UpdateValuesAsync(
            _applicationId, _parentUserId, CreateRequest((_fields[fieldKey].Id, json)));

        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(expectedError));
        AssertNoValuesSaved();
    }

    [TestCase("Hello", null)]
    [TestCase("Hello123", "Pole 'Nickname': Hodnota neodpovídá požadovanému vzoru.")]
    public async Task UpdateValuesAsync_ShortTextWithPattern_AcceptsOnlyMatchingValues(string value, string? expectedError)
    {
        var field = _fields["ShortText"];
        field.ValidationRegex = @"^[A-Za-z]+$";

        var (_, error, statusCode) = await _service.UpdateValuesAsync(
            _applicationId, _parentUserId, CreateRequest((field.Id, $"\"{value}\"")));

        Assert.That(error, Is.EqualTo(expectedError));
        Assert.That(statusCode, Is.EqualTo(expectedError is null ? 200 : 400));
    }

    [Test]
    public async Task UpdateValuesAsync_CatastrophicRegex_TimesOutQuicklyWithValidationError()
    {
        // Regression (domain#14, security#8): an organizer-supplied pattern with catastrophic backtracking used to run
        // without a timeout and block an API thread for minutes
        var field = _fields["ShortText"];
        field.ValidationRegex = @"^(a|aa)+$";
        field.ValidationMaxLength = null;
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();

        var (_, error, statusCode) = await _service.UpdateValuesAsync(
            _applicationId, _parentUserId, CreateRequest((field.Id, $"\"{new string('a', 60)}!\"")));

        stopwatch.Stop();
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo("Pole 'Nickname': Hodnotu se nepodařilo ověřit validačním vzorem pole. Kontaktujte pořadatele."));
        Assert.That(stopwatch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(5)));
    }

    // The parent answers in a draft and in a completion the organizer asked for as a whole; a sent application (waiting or approved) is open only to the questions the organizer marked
    // "měnit po odeslání", until the deadline (D-143). A rejected or cancelled application is the organizer's record.
    [TestCase(ApplicationStatus.New, false, true, Description = "unsubmitted draft")]
    [TestCase(ApplicationStatus.PendingCompletion, true, true)]
    [TestCase(ApplicationStatus.Rejected, true, false)]
    [TestCase(ApplicationStatus.Cancelled, true, false)]
    public async Task UpdateValuesAsync_EditableOnlyInADraftOrACompletion(ApplicationStatus status, bool submitted, bool editable)
    {
        _validApplication.Status = status;
        _validApplication.SubmittedAt = submitted ? Now.AddDays(-1) : null;

        var (response, error, statusCode) = await _service.UpdateValuesAsync(
            _applicationId, _parentUserId, CreateRequest((_fields["ShortText"].Id, "\"Hello\"")));

        if (editable)
        {
            Assert.That(statusCode, Is.EqualTo(200), error);
            Assert.That(response!.Values.Single().StringValue, Is.EqualTo("Hello"));
            _customFieldValueRepositoryMock.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            Assert.That(statusCode, Is.EqualTo(400));
            Assert.That(response, Is.Null);
            Assert.That(error, Is.EqualTo(ParentEditWindow.ClosedStatusError));
            AssertNoValuesSaved();
        }
    }

    [TestCase(ApplicationStatus.New)]
    [TestCase(ApplicationStatus.Approved)]
    public async Task UpdateValuesAsync_SentApplication_ChangesOnlyTheQuestionsMarkedEditableAfterSubmit(ApplicationStatus status)
    {
        _validApplication.Status = status;
        _validApplication.SubmittedAt = Now.AddDays(-1);
        _fields["Checkbox"].EditableAfterSubmit = true;

        var (refusedResponse, refusedError, refusedStatus) = await _service.UpdateValuesAsync(
            _applicationId, _parentUserId, CreateRequest((_fields["ShortText"].Id, "\"Hello\"")));

        Assert.That(refusedStatus, Is.EqualTo(400));
        Assert.That(refusedResponse, Is.Null);
        Assert.That(refusedError, Does.Contain("po odeslání").And.Contain("Nickname"));
        AssertNoValuesSaved();

        var (response, error, statusCode) = await _service.UpdateValuesAsync(
            _applicationId, _parentUserId, CreateRequest((_fields["Checkbox"].Id, "true")));

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(response!.Values.Single().BoolValue, Is.True);
        Assert.That(_changeLog.Reported, Is.EqualTo(new[] { $"customField:{_fields["Checkbox"].Id}" }));
    }

    [Test]
    public async Task UpdateValuesAsync_SentApplicationAfterTheDeadline_IsRefused()
    {
        _validApplication.Status = ApplicationStatus.Approved;
        _validApplication.SubmittedAt = Now.AddDays(-30);
        _validApplication.Camp.StartDate = Now.Date.AddDays(2);
        _validApplication.Camp.EndDate = Now.Date.AddDays(10);
        _fields["Checkbox"].EditableAfterSubmit = true;

        var (_, error, statusCode) = await _service.UpdateValuesAsync(
            _applicationId, _parentUserId, CreateRequest((_fields["Checkbox"].Id, "true")));

        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(ParentEditWindow.DeadlinePassedError));
        AssertNoValuesSaved();
    }

    [Test]
    public async Task UpdateValuesAsync_SensitiveQuestion_IsInTheHistoryWithoutItsValues()
    {
        _validApplication.Status = ApplicationStatus.New;
        _validApplication.SubmittedAt = Now.AddDays(-1);
        var sensitive = _fields["ShortText"];
        sensitive.EditableAfterSubmit = true;
        sensitive.IsSensitive = true;
        _customFieldValueRepositoryMock.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CustomFieldValue> { new() { Id = Guid.NewGuid(), ApplicationId = _applicationId, CustomFieldId = sensitive.Id, StringValue = "Old secret", CreatedAt = Now.AddDays(-2), UpdatedAt = Now.AddDays(-2) } });

        var (_, error, statusCode) = await _service.UpdateValuesAsync(_applicationId, _parentUserId, CreateRequest((sensitive.Id, "\"New secret\"")));

        Assert.That(statusCode, Is.EqualTo(200), error);
        var row = _changeLog.Rows.Single();
        Assert.That(row.FieldLabel, Is.EqualTo("Nickname"));
        Assert.That(row.ValuesHidden, Is.True);
        Assert.That(row.OldValue, Is.Null);
        Assert.That(row.NewValue, Is.Null);
    }

    [Test]
    public async Task UpdateValuesAsync_PlainQuestion_KeepsTheValuesInTheHistory()
    {
        _validApplication.Status = ApplicationStatus.New;
        _validApplication.SubmittedAt = Now.AddDays(-1);
        var field = _fields["Select"];
        field.EditableAfterSubmit = true;
        var vegan = field.Options.Single(o => o.Value == "vegan");

        var (_, error, statusCode) = await _service.UpdateValuesAsync(_applicationId, _parentUserId, CreateRequest((field.Id, "\"vegan\"")));

        Assert.That(statusCode, Is.EqualTo(200), error);
        var row = _changeLog.Rows.Single();
        Assert.That(row.ValuesHidden, Is.False);
        Assert.That(row.OldValue, Is.Null);
        Assert.That(row.NewValue, Is.EqualTo(vegan.Label));
    }

    // The existing answer is overwritten in place; the uploaded file reference (set by the upload endpoint) stays.
    [Test]
    public async Task UpdateValuesAsync_ExistingAnswer_IsOverwrittenInPlaceAndKeepsItsFile()
    {
        var field = _fields["ShortText"];
        var existing = new CustomFieldValue
        {
            Id = Guid.NewGuid(),
            ApplicationId = _applicationId,
            CustomFieldId = field.Id,
            StringValue = "Old value",
            FileValue = "/uploads/file.pdf",
            CreatedAt = Now.AddDays(-1),
            UpdatedAt = Now.AddDays(-1)
        };
        _customFieldValueRepositoryMock.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CustomFieldValue> { existing });

        var (response, _, statusCode) = await _service.UpdateValuesAsync(
            _applicationId, _parentUserId, CreateRequest((field.Id, "\"New value\"")));

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.Multiple(() =>
        {
            Assert.That(existing.StringValue, Is.EqualTo("New value"));
            Assert.That(existing.FileValue, Is.EqualTo("/uploads/file.pdf"));
            Assert.That(existing.CreatedAt, Is.EqualTo(Now.AddDays(-1)));
            Assert.That(existing.UpdatedAt, Is.EqualTo(Now));
            Assert.That(response!.Values.Single().Id, Is.EqualTo(existing.Id));
            Assert.That(response.Values.Single().FileName, Is.EqualTo("Nickname.pdf"));
        });
        Assert.That(_added, Is.Empty);
        _customFieldValueRepositoryMock.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task UpdateValuesAsync_SeveralFields_StoresEachAnswerOnce()
    {
        var (response, _, statusCode) = await _service.UpdateValuesAsync(_applicationId, _parentUserId, CreateRequest(
            (_fields["ShortText"].Id, "\"Nick\""),
            (_fields["Number"].Id, "100"),
            (_fields["Checkbox"].Id, "true")));

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(_added.Select(v => v.CustomFieldId), Is.EqualTo(new[] { _fields["ShortText"].Id, _fields["Number"].Id, _fields["Checkbox"].Id }));
        Assert.That(_added[0].StringValue, Is.EqualTo("Nick"));
        Assert.That(_added[1].NumberValue, Is.EqualTo(100m));
        Assert.That(_added[2].BoolValue, Is.True);
        Assert.That(response!.Values, Has.Count.EqualTo(3));
        _customFieldValueRepositoryMock.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    // Guard against a double-rendered form posting the same field twice: the last value wins, stored once.
    [Test]
    public async Task UpdateValuesAsync_SameFieldTwice_StoresTheLastValueOnce()
    {
        var field = _fields["ShortText"];

        var (response, _, statusCode) = await _service.UpdateValuesAsync(
            _applicationId, _parentUserId, CreateRequest((field.Id, "\"First\""), (field.Id, "\"Second\"")));

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(_added.Single().StringValue, Is.EqualTo("Second"));
        Assert.That(response!.Values.Single().StringValue, Is.EqualTo("Second"));
    }

    // Audit O22: "Hodnota musí být alespoň 200.00." — the bound of a number field in the invariant format of the process.
    [TestCase("200.00", "Hodnota musí být alespoň 200.")]
    [TestCase("2.5", "Hodnota musí být alespoň 2,5.")]
    [TestCase("1200.50", "Hodnota musí být alespoň 1 200,5.")]
    public async Task UpdateValuesAsync_MinimumIsFormattedInCzech(string min, string expected)
    {
        _fields["Number"].ValidationMinValue = decimal.Parse(min, System.Globalization.CultureInfo.InvariantCulture);
        _fields["Number"].ValidationMaxValue = null;
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        try
        {
            var (_, error, statusCode) = await _service.UpdateValuesAsync(_applicationId, _parentUserId, CreateRequest(
                (_fields["Number"].Id, "0")));

            Assert.That(statusCode, Is.EqualTo(400));
            Assert.That(error, Is.EqualTo($"Pole 'T-shirt size': {expected}"));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = previous;
        }
    }

    [Test]
    public async Task UpdateValuesAsync_MaximumIsFormattedInCzech()
    {
        _fields["Number"].ValidationMinValue = null;
        _fields["Number"].ValidationMaxValue = 50.00m;

        var (_, error, statusCode) = await _service.UpdateValuesAsync(_applicationId, _parentUserId, CreateRequest(
            (_fields["Number"].Id, "51")));

        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo("Pole 'T-shirt size': Hodnota smí být nejvýše 50."));
    }

    // One invalid answer rejects the whole request: the valid answers before it are not saved either.
    [Test]
    public async Task UpdateValuesAsync_ValidAnswerFollowedByInvalidOne_SavesNothing()
    {
        var (response, error, statusCode) = await _service.UpdateValuesAsync(_applicationId, _parentUserId, CreateRequest(
            (_fields["ShortText"].Id, "\"Nick\""),
            (_fields["Number"].Id, "0")));

        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Pole 'T-shirt size': Hodnota musí být alespoň 1."));
        AssertNoValuesSaved();
    }

    [Test]
    public async Task UpdateValuesAsync_EmptyValuesList_ReturnsNoValues()
    {
        var (response, error, statusCode) = await _service.UpdateValuesAsync(
            _applicationId, _parentUserId, new UpdateCustomFieldValuesRequest { Values = new() });

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(error, Is.Null);
        Assert.That(response!.Values, Is.Empty);
        Assert.That(_added, Is.Empty);
    }

    [TestCase("ApplicationNotFound", 404, "Přihláška nenalezena.")]
    [TestCase("ForeignParent", 403, "Nemáte oprávnění upravovat tuto přihlášku.")]
    [TestCase("UnknownField", 400, null)]
    public async Task UpdateValuesAsync_UnknownApplicationParentOrField_ReturnsErrorAndSavesNothing(string scenario, int expectedStatus, string? expectedError)
    {
        if (scenario == "ApplicationNotFound")
            _applicationRepositoryMock.Setup(r => r.GetByIdWithCampAsync(_applicationId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((CampApplication?)null);
        var fieldId = scenario == "UnknownField" ? Guid.NewGuid() : _fields["ShortText"].Id;
        expectedError ??= $"Vlastní pole '{fieldId}' nenalezeno nebo nepatří k tomuto táboru.";

        var (response, error, statusCode) = await _service.UpdateValuesAsync(
            _applicationId, scenario == "ForeignParent" ? Guid.NewGuid() : _parentUserId, CreateRequest((fieldId, "\"Hello\"")));

        Assert.That(statusCode, Is.EqualTo(expectedStatus));
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(expectedError));
        Assert.That(_added, Is.Empty);
        AssertNoValuesSaved();
    }

    // ===== UploadFileAsync =====

    private CustomField SetupFileField(string[]? allowedTypes = null, int? maxSizeMb = null)
    {
        var field = _fields["File"];
        field.ValidationAllowedFileTypes = allowedTypes;
        field.ValidationMaxFileSizeMB = maxSizeMb;
        _customFieldRepositoryMock.Setup(r => r.GetByIdAsync(field.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(field);
        _customFieldValueRepositoryMock.Setup(r => r.GetByApplicationAndFieldAsync(_applicationId, field.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync((CustomFieldValue?)null);
        _fileStorageServiceMock.Setup(s => s.UploadCustomFieldFileAsync(
                _applicationId, field.Id, It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<long>(), It.IsAny<CancellationToken>()))
            .Returns((Guid _, Guid _, string name, Stream _, long _, CancellationToken _) =>
                Task.FromResult<(string?, string?, int)>(($"custom-fields/app/field/{name}", null, 200)));
        return field;
    }

    private void VerifyNothingUploaded()
    {
        _fileStorageServiceMock.Verify(s => s.UploadCustomFieldFileAsync(
            It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<long>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.That(_added, Is.Empty);
        AssertNoValuesSaved();
    }

    // Allowed types are compared case-insensitively; the size limit is inclusive; a field without an own list of types
    // (or with an empty one) accepts the default whitelist, a field without an own size limit the default cap (B6).
    [TestCase("pdf,jpg", 10, "test.pdf", 1024L, TestName = "UploadFileAsync_AllowedTypeWithinSizeLimit_StoresANewAnswer")]
    [TestCase("pdf", 1, "SCAN.PDF", 1024L * 1024, TestName = "UploadFileAsync_FileExactlyAtSizeLimit_StoresANewAnswer")]
    [TestCase(null, null, "posudek.PDF", 1024L, TestName = "UploadFileAsync_NoTypeRestriction_AcceptsADefaultType")]
    [TestCase("", null, "foto.jpeg", 1024L, TestName = "UploadFileAsync_EmptyTypeRestriction_AcceptsADefaultType")]
    [TestCase(null, null, "sken.docx", 10L * 1024 * 1024, TestName = "UploadFileAsync_NoSizeLimit_AcceptsFileExactlyAtTheDefaultCap")]
    [TestCase("zip", null, "archiv.zip", 1024L, TestName = "UploadFileAsync_OwnTypeList_AcceptsATypeOutsideTheDefaultWhitelist")]
    [TestCase("pdf", 20, "velky.pdf", 15L * 1024 * 1024, TestName = "UploadFileAsync_OwnSizeLimit_OverridesTheDefaultCap")]
    [TestCase(".pdf, .PNG", 5, "ockovani.pdf", 1024L, TestName = "UploadFileAsync_TypesEnteredWithDotsAndCapitals_AcceptsTheFile")]
    public async Task UploadFileAsync_AcceptedFile_IsStoredAsANewAnswer(string? allowedTypes, int? maxSizeMb, string fileName, long size)
    {
        var field = SetupFileField(allowedTypes is null ? null : allowedTypes.Split(',', StringSplitOptions.RemoveEmptyEntries), maxSizeMb);
        using var stream = new MemoryStream(new byte[16]);

        var (response, error, statusCode) = await _service.UploadFileAsync(_applicationId, field.Id, _parentUserId, fileName, stream, size);

        Assert.That(statusCode, Is.EqualTo(200), error);
        var stored = _added.Single();
        Assert.Multiple(() =>
        {
            Assert.That(stored.ApplicationId, Is.EqualTo(_applicationId));
            Assert.That(stored.CustomFieldId, Is.EqualTo(field.Id));
            Assert.That(stored.FileValue, Is.EqualTo($"custom-fields/app/field/{fileName}"));
            Assert.That(stored.CreatedAt, Is.EqualTo(Now));
            Assert.That(response!.CustomFieldValueId, Is.EqualTo(stored.Id));
            Assert.That(response.ApplicationId, Is.EqualTo(_applicationId));
            Assert.That(response.CustomFieldId, Is.EqualTo(field.Id));
            Assert.That(response.FileName, Is.EqualTo("Medical certificate" + Path.GetExtension(fileName)));
            Assert.That(response.UploadedAt, Is.EqualTo(Now));
        });
        _fileStorageServiceMock.Verify(s => s.UploadCustomFieldFileAsync(_applicationId, field.Id, fileName, stream, size, It.IsAny<CancellationToken>()), Times.Once);
        _customFieldValueRepositoryMock.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task UploadFileAsync_FailedSaveRemovesOnlyTheNewFile()
    {
        var field = SetupFileField();
        _customFieldValueRepositoryMock.Setup(r => r.GetByApplicationAndFieldAsync(_applicationId, field.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CustomFieldValue { FileValue = "custom-fields/old/path.pdf" });
        _customFieldValueRepositoryMock.Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException());
        using var stream = new MemoryStream(new byte[16]);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.UploadFileAsync(_applicationId, field.Id, _parentUserId, "new.pdf", stream, 16));
        _fileStorageServiceMock.Verify(s => s.DeleteFileAsync("custom-fields/old/path.pdf", It.IsAny<CancellationToken>()), Times.Never);
        _fileStorageServiceMock.Verify(s => s.DeleteFileAsync("custom-fields/app/field/new.pdf", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task UploadFileAsync_LinkedDraftAlsoParticipatesInTheApplicationVersionCheck()
    {
        var field = SetupFileField();
        _validApplication.DraftProfileId = Guid.NewGuid();
        _validApplication.UpdatedAt = Now.AddDays(-1);
        using var stream = new MemoryStream(new byte[16]);
        var (_, error, status) = await _service.UploadFileAsync(_applicationId, field.Id, _parentUserId, "new.pdf", stream, 16,
            draftProfileId: _validApplication.DraftProfileId);
        Assert.That(status, Is.EqualTo(200), error);
        Assert.That(_validApplication.UpdatedAt, Is.EqualTo(Now));
    }

    [Test]
    public async Task UploadFileAsync_ExistingAnswer_ReplacesTheFileAndDeletesTheOldOne()
    {
        var field = SetupFileField();
        var existing = new CustomFieldValue
        {
            Id = Guid.NewGuid(),
            ApplicationId = _applicationId,
            CustomFieldId = field.Id,
            FileValue = "custom-fields/old/path.pdf",
            CreatedAt = Now.AddDays(-1),
            UpdatedAt = Now.AddDays(-1)
        };
        _customFieldValueRepositoryMock.Setup(r => r.GetByApplicationAndFieldAsync(_applicationId, field.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(existing);
        using var stream = new MemoryStream(new byte[16]);

        var (response, _, statusCode) = await _service.UploadFileAsync(_applicationId, field.Id, _parentUserId, "new.pdf", stream, 2048);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(existing.FileValue, Is.EqualTo("custom-fields/app/field/new.pdf"));
        Assert.That(existing.UpdatedAt, Is.EqualTo(Now));
        Assert.That(response!.CustomFieldValueId, Is.EqualTo(existing.Id));
        Assert.That(_added, Is.Empty);
        _fileStorageServiceMock.Verify(s => s.DeleteFileAsync("custom-fields/old/path.pdf", It.IsAny<CancellationToken>()), Times.Once);
        _customFieldValueRepositoryMock.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    // A file is uploaded in a draft and in a completion the organizer asked for; a sent application takes no upload (a file question cannot be marked "měnit po odeslání", D-143).
    [TestCase(ApplicationStatus.New, false, true, Description = "unsubmitted draft")]
    [TestCase(ApplicationStatus.New, true, false, Description = "submitted, waiting for the organizer")]
    [TestCase(ApplicationStatus.PendingCompletion, true, true)]
    [TestCase(ApplicationStatus.Approved, true, false)]
    [TestCase(ApplicationStatus.Rejected, true, false)]
    [TestCase(ApplicationStatus.Cancelled, true, false)]
    public async Task UploadFileAsync_AllowedOnlyInADraftOrACompletion(ApplicationStatus status, bool submitted, bool allowed)
    {
        var field = SetupFileField();
        _validApplication.Status = status;
        _validApplication.SubmittedAt = submitted ? Now.AddDays(-1) : null;
        using var stream = new MemoryStream(new byte[16]);

        var (response, error, statusCode) = await _service.UploadFileAsync(_applicationId, field.Id, _parentUserId, "test.pdf", stream, 1024);

        if (allowed)
        {
            Assert.That(statusCode, Is.EqualTo(200), error);
            Assert.That(response!.FileName, Is.EqualTo("Medical certificate.pdf"));
        }
        else
        {
            Assert.That(statusCode, Is.EqualTo(400));
            Assert.That(error, Is.EqualTo("Soubory lze nahrávat pouze u rozepsané přihlášky nebo u přihlášky, kterou pořadatel vrátil k doplnění."));
            VerifyNothingUploaded();
        }
    }

    [TestCase("ApplicationNotFound", 404, "Přihláška nenalezena.")]
    [TestCase("ForeignParent", 403, "Nemáte oprávnění upravovat tuto přihlášku.")]
    [TestCase("FieldNotFound", 404, "Vlastní pole nenalezeno.")]
    [TestCase("FieldOfAnotherCamp", 400, "Vlastní pole nepatří k tomuto táboru.")]
    [TestCase("NotAFileField", 400, "Toto vlastní pole není pole pro nahrávání souborů.")]
    [TestCase("DisallowedType", 400, "Typ souboru 'exe' není povolen. Povolené typy: pdf, doc.")]
    [TestCase("OneByteOverSizeLimit", 400, "Soubor překračuje maximální povolenou velikost 1 MB.")]
    public async Task UploadFileAsync_Rejected_ReturnsExactErrorAndUploadsNothing(string scenario, int expectedStatus, string expectedError)
    {
        var field = SetupFileField(["pdf", "doc"], 1);
        var fieldId = field.Id;
        var userId = _parentUserId;
        var fileName = "test.pdf";
        var size = 1024L;
        switch (scenario)
        {
            case "ApplicationNotFound":
                _applicationRepositoryMock.Setup(r => r.GetByIdWithCampAsync(_applicationId, It.IsAny<CancellationToken>()))
                    .ReturnsAsync((CampApplication?)null);
                break;
            case "ForeignParent":
                userId = Guid.NewGuid();
                break;
            case "FieldNotFound":
                fieldId = Guid.NewGuid();
                break;
            case "FieldOfAnotherCamp":
                field.CampId = Guid.NewGuid();
                break;
            case "NotAFileField":
                fieldId = _fields["ShortText"].Id;
                _customFieldRepositoryMock.Setup(r => r.GetByIdAsync(fieldId, It.IsAny<CancellationToken>()))
                    .ReturnsAsync(_fields["ShortText"]);
                break;
            case "DisallowedType":
                fileName = "test.exe";
                break;
            case "OneByteOverSizeLimit":
                size = 1024L * 1024 + 1;
                break;
        }
        using var stream = new MemoryStream(new byte[16]);

        var (response, error, statusCode) = await _service.UploadFileAsync(_applicationId, fieldId, userId, fileName, stream, size);

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(expectedError));
        Assert.That(statusCode, Is.EqualTo(expectedStatus));
        VerifyNothingUploaded();
    }

    // B6: a field without an own validation still rejects arbitrary types and oversized files.
    [TestCase("test.exe", 1024L, "Typ souboru 'exe' není povolen. Povolené typy: pdf, jpg, jpeg, png, heic, doc, docx, odt, xls, xlsx, txt.", TestName = "UploadFileAsync_NoOwnValidation_RejectsAnExecutable")]
    [TestCase("stranka.html", 1024L, "Typ souboru 'html' není povolen. Povolené typy: pdf, jpg, jpeg, png, heic, doc, docx, odt, xls, xlsx, txt.", TestName = "UploadFileAsync_NoOwnValidation_RejectsHtml")]
    [TestCase("bezpripony", 1024L, "Typ souboru '' není povolen. Povolené typy: pdf, jpg, jpeg, png, heic, doc, docx, odt, xls, xlsx, txt.", TestName = "UploadFileAsync_NoOwnValidation_RejectsAFileWithoutExtension")]
    [TestCase("posudek.pdf", 10L * 1024 * 1024 + 1, "Soubor překračuje maximální povolenou velikost 10 MB.", TestName = "UploadFileAsync_NoOwnValidation_RejectsOneByteOverTheDefaultCap")]
    public async Task UploadFileAsync_NoOwnValidation_AppliesTheDefaultWhitelistAndCap(string fileName, long size, string expectedError)
    {
        var field = SetupFileField();
        using var stream = new MemoryStream(new byte[16]);

        var (response, error, statusCode) = await _service.UploadFileAsync(_applicationId, field.Id, _parentUserId, fileName, stream, size);

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(expectedError));
        Assert.That(statusCode, Is.EqualTo(400));
        VerifyNothingUploaded();
    }

    [Test]
    public async Task UploadFileAsync_FileStorageError_PropagatesAndStoresNoAnswer()
    {
        var field = SetupFileField();
        _fileStorageServiceMock.Setup(s => s.UploadCustomFieldFileAsync(
                _applicationId, field.Id, "test.pdf", It.IsAny<Stream>(), 1024, It.IsAny<CancellationToken>()))
            .ReturnsAsync(((string?)null, "Úložiště je dočasně nedostupné.", 503));
        using var stream = new MemoryStream(new byte[16]);

        var (response, error, statusCode) = await _service.UploadFileAsync(_applicationId, field.Id, _parentUserId, "test.pdf", stream, 1024);

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Úložiště je dočasně nedostupné."));
        Assert.That(statusCode, Is.EqualTo(503));
        Assert.That(_added, Is.Empty);
        AssertNoValuesSaved();
    }

    // ===== GetValuesAsync =====

    private void SetupAnswers(params CustomFieldValue[] values)
    {
        _validApplication.Status = ApplicationStatus.Approved;
        _validApplication.SubmittedAt = new DateTime(2026, 5, 4, 9, 30, 0, DateTimeKind.Utc);
        _customFieldRepositoryMock.Setup(r => r.GetByCampIdWithOptionsAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CustomField>
            {
                _fields["ShortText"], _fields["Number"], _fields["Date"], _fields["Checkbox"], _fields["File"], _fields["MultiSelect"]
            });
        _customFieldValueRepositoryMock.Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(values.ToList());
    }

    private CustomFieldValue Answer(string fieldKey, Action<CustomFieldValue> set)
    {
        var value = new CustomFieldValue { Id = Guid.NewGuid(), ApplicationId = _applicationId, CustomFieldId = _fields[fieldKey].Id };
        set(value);
        return value;
    }

    // Every camp field is listed in the field order with its label, type and the parent's answer (if any).
    [Test]
    public async Task GetValuesAsync_ParentOwner_ReturnsEveryFieldWithItsAnswer()
    {
        SetupAnswers(
            Answer("ShortText", v => v.StringValue = "Nick"),
            Answer("Number", v => v.NumberValue = 10m),
            Answer("Date", v => v.DateValue = new DateTime(2026, 6, 15)),
            Answer("Checkbox", v => v.BoolValue = true),
            Answer("File", v => v.FileValue = "uploads/cert.pdf"),
            Answer("MultiSelect", v => v.MultiSelectValues = ["swimming", "hiking"]));

        var (response, error, statusCode) = await _service.GetValuesAsync(_applicationId, _parentUserId, "Parent", false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(error, Is.Null);
        Assert.That(response!.ApplicationId, Is.EqualTo(_applicationId));
        Assert.That(response.Values.Select(v => v.CustomFieldLabel),
            Is.EqualTo(new[] { "Nickname", "T-shirt size", "Arrival date", "Swimming certificate", "Medical certificate", "Activities" }));
        Assert.That(response.Values.Select(v => v.FieldType),
            Is.EqualTo(new[] { CustomFieldType.ShortText, CustomFieldType.Number, CustomFieldType.Date, CustomFieldType.Checkbox, CustomFieldType.File, CustomFieldType.MultiSelect }));
        Assert.Multiple(() =>
        {
            Assert.That(response.Values[0].CustomFieldId, Is.EqualTo(_fields["ShortText"].Id));
            Assert.That(response.Values[0].StringValue, Is.EqualTo("Nick"));
            Assert.That(response.Values[1].NumberValue, Is.EqualTo(10m));
            Assert.That(response.Values[2].DateValue, Is.EqualTo(new DateTime(2026, 6, 15)));
            Assert.That(response.Values[3].BoolValue, Is.True);
            Assert.That(response.Values[4].FileName, Is.EqualTo("Medical certificate.pdf"));
            Assert.That(response.Values[5].MultiSelectValues, Is.EqualTo(new[] { "swimming", "hiking" }));
        });
    }

    // The stored value is the option value ("vegetarian"); the organizer reads the label. A removed option keeps its value.
    [Test]
    public async Task GetValuesAsync_SelectAndMultiSelect_ReturnTheOptionLabelsNextToTheStoredValues()
    {
        _fields["Select"].Options = [new CustomFieldOption { Value = "vegetarian", Label = "Vegetariánská", IsActive = true }];
        _fields["MultiSelect"].Options =
        [
            new CustomFieldOption { Value = "swimming", Label = "Plavání", IsActive = true },
            new CustomFieldOption { Value = "hiking", Label = "Turistika", IsActive = false }
        ];
        SetupAnswers(
            Answer("Select", v => v.StringValue = "vegetarian"),
            Answer("MultiSelect", v => v.MultiSelectValues = ["swimming", "removed", "hiking"]));
        _customFieldRepositoryMock.Setup(r => r.GetByCampIdWithOptionsAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CustomField> { _fields["Select"], _fields["MultiSelect"] });

        var (response, _, statusCode) = await _service.GetValuesAsync(_applicationId, _organizerUserId, "Organizer", false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.Multiple(() =>
        {
            Assert.That(response!.Values[0].StringValue, Is.EqualTo("vegetarian"));
            Assert.That(response.Values[0].SelectedOptionLabels, Is.EqualTo(new[] { "Vegetariánská" }));
            Assert.That(response.Values[1].MultiSelectValues, Is.EqualTo(new[] { "swimming", "removed", "hiking" }));
            Assert.That(response.Values[1].SelectedOptionLabels, Is.EqualTo(new[] { "Plavání", "removed", "Turistika" }));
        });
    }

    // D-108, D-113: the answer of a sensitive field is still returned (the organizer and the parent read it); the item says it is sensitive so that the
    // MCP tool can leave the value out.
    [Test]
    public async Task GetValuesAsync_SaysWhichFieldsAreSensitive_AndKeepsTheirValues()
    {
        _fields["ShortText"].IsSensitive = true;
        SetupAnswers(Answer("ShortText", v => v.StringValue = "alergie na arašídy"), Answer("Number", v => v.NumberValue = 10m));

        var (response, _, statusCode) = await _service.GetValuesAsync(_applicationId, _organizerUserId, "Organizer", false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.Multiple(() =>
        {
            Assert.That(response!.Values[0].IsSensitive, Is.True);
            Assert.That(response.Values[0].StringValue, Is.EqualTo("alergie na arašídy"));
            Assert.That(response.Values.Skip(1).Any(v => v.IsSensitive), Is.False);
        });
    }

    [Test]
    public async Task GetValuesAsync_NoAnswers_ListsTheFieldsWithEmptyValues()
    {
        SetupAnswers();

        var (response, _, statusCode) = await _service.GetValuesAsync(_applicationId, _parentUserId, "Parent", false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Values, Has.Count.EqualTo(6));
        Assert.That(response.Values.All(v => v.StringValue is null && v.NumberValue is null && v.DateValue is null
            && v.BoolValue is null && v.FileName is null && v.MultiSelectValues is null), Is.True);
    }

    // Regression (domain#4, gdpr-email#7): custom-field answers of an unsubmitted draft reached the organizer; the parent
    // still sees the own draft.
    [TestCase("Organizer", false, true, 200, null, TestName = "GetValuesAsync_OrganizerOfTheCamp_SeesTheAnswers")]
    [TestCase("Admin", true, true, 200, null, TestName = "GetValuesAsync_Admin_SeesTheAnswers")]
    [TestCase("Parent", false, false, 200, null, TestName = "GetValuesAsync_ParentOwnerOfUnsubmittedDraft_SeesTheAnswers")]
    [TestCase("Foreign", false, true, 403, "Nemáte oprávnění zobrazit tuto přihlášku.", TestName = "GetValuesAsync_AnyoneElse_Returns403")]
    [TestCase("Organizer", false, false, 404, "Přihláška nenalezena.", TestName = "GetValuesAsync_OrganizerOfUnsubmittedDraft_Returns404")]
    public async Task GetValuesAsync_Viewer(string viewer, bool isAdmin, bool submitted, int expectedStatus, string? expectedError)
    {
        SetupAnswers(Answer("ShortText", v => v.StringValue = "Kuba"));
        if (!submitted)
            _validApplication.SubmittedAt = null;
        var userId = viewer switch
        {
            "Parent" => _parentUserId,
            "Organizer" => _organizerUserId,
            _ => Guid.NewGuid()
        };

        var (response, error, statusCode) = await _service.GetValuesAsync(_applicationId, userId, viewer, isAdmin);

        Assert.That(statusCode, Is.EqualTo(expectedStatus));
        Assert.That(error, Is.EqualTo(expectedError));
        if (expectedStatus == 200)
            Assert.That(response!.Values[0].StringValue, Is.EqualTo("Kuba"));
        else
            Assert.That(response, Is.Null);
    }

    [Test]
    public async Task GetValuesAsync_ApplicationNotFound_Returns404()
    {
        _applicationRepositoryMock.Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((CampApplication?)null);

        var (response, error, statusCode) = await _service.GetValuesAsync(_applicationId, _parentUserId, "Parent", false);

        Assert.That(statusCode, Is.EqualTo(404));
        Assert.That(error, Is.EqualTo("Přihláška nenalezena."));
        Assert.That(response, Is.Null);
    }

    // ===== GetFileAsync =====

    private const string StoredPath = "custom-fields/app/field/3f2a.pdf";

    private CustomField SetupStoredFile(string storedPath = StoredPath)
    {
        var field = _fields["File"];
        _validApplication.Status = ApplicationStatus.Approved;
        _validApplication.SubmittedAt = new DateTime(2026, 5, 4, 9, 30, 0, DateTimeKind.Utc);
        _customFieldRepositoryMock.Setup(r => r.GetByIdAsync(field.Id, It.IsAny<CancellationToken>())).ReturnsAsync(field);
        _customFieldValueRepositoryMock.Setup(r => r.GetByApplicationAndFieldAsync(_applicationId, field.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CustomFieldValue { Id = Guid.NewGuid(), ApplicationId = _applicationId, CustomFieldId = field.Id, FileValue = storedPath });
        _fileStorageServiceMock.Setup(s => s.GetFileAsync(storedPath, It.IsAny<CancellationToken>()))
            .ReturnsAsync(("%PDF"u8.ToArray(), (string?)null, 200));
        return field;
    }

    [Test]
    public async Task GetFileAsync_ParentOwner_ReturnsTheBytesWithADisplayNameAndContentType()
    {
        var field = SetupStoredFile();

        var (bytes, fileName, contentType, error, statusCode) = await _service.GetFileAsync(_applicationId, field.Id, _parentUserId, false);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(bytes, Is.EqualTo("%PDF"u8.ToArray()));
            Assert.That(fileName, Is.EqualTo("Medical certificate.pdf"));
            Assert.That(contentType, Is.EqualTo("application/pdf"));
            Assert.That(error, Is.Null);
        });
        _fileStorageServiceMock.Verify(s => s.GetFileAsync(StoredPath, It.IsAny<CancellationToken>()), Times.Once);
    }

    // Same rule as the application document download; an unsubmitted draft does not exist for the organizer.
    [TestCase("Organizer", false, true, 200, null, TestName = "GetFileAsync_OrganizerOfTheCamp_Downloads")]
    [TestCase("Admin", true, true, 200, null, TestName = "GetFileAsync_Admin_Downloads")]
    [TestCase("Admin", true, false, 200, null, TestName = "GetFileAsync_AdminOfUnsubmittedDraft_Downloads")]
    [TestCase("Parent", false, false, 200, null, TestName = "GetFileAsync_ParentOwnerOfUnsubmittedDraft_Downloads")]
    [TestCase("Foreign", false, true, 403, "Nemáte oprávnění stáhnout tento soubor.", TestName = "GetFileAsync_AnyoneElse_Returns403")]
    [TestCase("Organizer", false, false, 404, "Přihláška nenalezena.", TestName = "GetFileAsync_OrganizerOfUnsubmittedDraft_Returns404")]
    public async Task GetFileAsync_Viewer(string viewer, bool isAdmin, bool submitted, int expectedStatus, string? expectedError)
    {
        var field = SetupStoredFile();
        if (!submitted)
            _validApplication.SubmittedAt = null;
        var userId = viewer switch
        {
            "Parent" => _parentUserId,
            "Organizer" => _organizerUserId,
            _ => Guid.NewGuid()
        };

        var (bytes, _, _, error, statusCode) = await _service.GetFileAsync(_applicationId, field.Id, userId, isAdmin);

        Assert.That(statusCode, Is.EqualTo(expectedStatus));
        Assert.That(error, Is.EqualTo(expectedError));
        if (expectedStatus == 200)
        {
            Assert.That(bytes, Is.Not.Null);
        }
        else
        {
            Assert.That(bytes, Is.Null);
            _fileStorageServiceMock.Verify(s => s.GetFileAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        }
    }

    [Test]
    public async Task GetFileAsync_ApplicationNotFound_Returns404()
    {
        var field = SetupStoredFile();
        _applicationRepositoryMock.Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((CampApplication?)null);

        var (bytes, _, _, error, statusCode) = await _service.GetFileAsync(_applicationId, field.Id, _parentUserId, false);

        Assert.That(statusCode, Is.EqualTo(404));
        Assert.That(error, Is.EqualTo("Přihláška nenalezena."));
        Assert.That(bytes, Is.Null);
    }

    [TestCase("NoAnswer")]
    [TestCase("AnswerWithoutFile")]
    [TestCase("UnknownField")]
    [TestCase("NotAFileField")]
    public async Task GetFileAsync_NoStoredFileForTheField_Returns404(string scenario)
    {
        var field = SetupStoredFile();
        var fieldId = field.Id;
        switch (scenario)
        {
            case "NoAnswer":
                _customFieldValueRepositoryMock.Setup(r => r.GetByApplicationAndFieldAsync(_applicationId, field.Id, It.IsAny<CancellationToken>()))
                    .ReturnsAsync((CustomFieldValue?)null);
                break;
            case "AnswerWithoutFile":
                _customFieldValueRepositoryMock.Setup(r => r.GetByApplicationAndFieldAsync(_applicationId, field.Id, It.IsAny<CancellationToken>()))
                    .ReturnsAsync(new CustomFieldValue { Id = Guid.NewGuid(), ApplicationId = _applicationId, CustomFieldId = field.Id, StringValue = "text" });
                break;
            case "UnknownField":
                fieldId = Guid.NewGuid();
                break;
            case "NotAFileField":
                var text = _fields["ShortText"];
                fieldId = text.Id;
                _customFieldRepositoryMock.Setup(r => r.GetByIdAsync(text.Id, It.IsAny<CancellationToken>())).ReturnsAsync(text);
                _customFieldValueRepositoryMock.Setup(r => r.GetByApplicationAndFieldAsync(_applicationId, text.Id, It.IsAny<CancellationToken>()))
                    .ReturnsAsync(new CustomFieldValue { Id = Guid.NewGuid(), ApplicationId = _applicationId, CustomFieldId = text.Id, FileValue = StoredPath });
                break;
        }

        var (bytes, _, _, error, statusCode) = await _service.GetFileAsync(_applicationId, fieldId, _parentUserId, false);

        Assert.That(statusCode, Is.EqualTo(404));
        Assert.That(error, Is.EqualTo("Soubor nenalezen."));
        Assert.That(bytes, Is.Null);
        _fileStorageServiceMock.Verify(s => s.GetFileAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task GetFileAsync_StorageCannotFindTheFile_PropagatesTheStorageError()
    {
        var field = SetupStoredFile();
        _fileStorageServiceMock.Setup(s => s.GetFileAsync(StoredPath, It.IsAny<CancellationToken>()))
            .ReturnsAsync(((byte[]?)null, "Soubor nebyl nalezen.", 404));

        var (bytes, _, _, error, statusCode) = await _service.GetFileAsync(_applicationId, field.Id, _parentUserId, false);

        Assert.That(statusCode, Is.EqualTo(404));
        Assert.That(error, Is.EqualTo("Soubor nebyl nalezen."));
        Assert.That(bytes, Is.Null);
    }

    // A type outside the known list (e.g. an organizer-allowed html) is never served under its own active type.
    [Test]
    public async Task GetFileAsync_UnknownExtension_IsServedAsOctetStream()
    {
        const string htmlPath = "custom-fields/app/field/3f2a.html";
        var field = SetupStoredFile(htmlPath);

        var (_, fileName, contentType, _, statusCode) = await _service.GetFileAsync(_applicationId, field.Id, _parentUserId, false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(contentType, Is.EqualTo("application/octet-stream"));
        Assert.That(fileName, Is.EqualTo("Medical certificate.html"));
    }
}
