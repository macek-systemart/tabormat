using Moq;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Tests.Application;

// Regrese (domain#12): odeslání přihlášky neověřovalo dítě, zákonného zástupce, povinná vlastní pole ani povinné dokumenty.
[TestFixture]
public class ApplicationSubmissionValidatorTests
{
    private Mock<IChildInfoRepository> _childInfoRepository = null!;
    private Mock<IPrimaryGuardianRepository> _primaryGuardianRepository = null!;
    private Mock<ISecondaryGuardianRepository> _secondaryGuardianRepository = null!;
    private Mock<IApplicationConsentsRepository> _consentsRepository = null!;
    private Mock<ICustomFieldRepository> _customFieldRepository = null!;
    private Mock<ICustomFieldValueRepository> _customFieldValueRepository = null!;
    private Mock<ICampRequiredDocumentRepository> _requiredDocumentRepository = null!;
    private Mock<IApplicationDocumentRepository> _applicationDocumentRepository = null!;
    private ApplicationSubmissionValidator _validator = null!;
    private CampApplication _application = null!;
    private ChildInfo _child = null!;

    [SetUp]
    public void SetUp()
    {
        _application = new CampApplication { Id = Guid.NewGuid(), CampId = Guid.NewGuid(), ParentId = Guid.NewGuid() };

        _childInfoRepository = new Mock<IChildInfoRepository>();
        _childInfoRepository.Setup(x => x.GetByApplicationIdAsync(_application.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(_child = new ChildInfo
            {
                ApplicationId = _application.Id, FirstName = "Tomáš", LastName = "Novák", Nationality = "CZ", BirthNumber = "150615/0006",
                DateOfBirth = new DateTime(2015, 6, 15, 0, 0, 0, DateTimeKind.Utc), Gender = Gender.Male, HealthInsuranceCompanyOther = "Zahraniční pojišťovna",
            });
        _primaryGuardianRepository = new Mock<IPrimaryGuardianRepository>();
        _primaryGuardianRepository.Setup(x => x.GetByApplicationIdAsync(_application.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PrimaryGuardian { ApplicationId = _application.Id, FirstName = "Jana", LastName = "Nováková", Relationship = Relationship.Mother, Phone = "777123456" });
        _secondaryGuardianRepository = new Mock<ISecondaryGuardianRepository>();
        _consentsRepository = new Mock<IApplicationConsentsRepository>();
        _customFieldRepository = new Mock<ICustomFieldRepository>();
        _customFieldRepository.Setup(x => x.GetByCampIdAsync(_application.CampId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CustomField>());
        _customFieldValueRepository = new Mock<ICustomFieldValueRepository>();
        _customFieldValueRepository.Setup(x => x.GetByApplicationIdAsync(_application.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CustomFieldValue>());
        _requiredDocumentRepository = new Mock<ICampRequiredDocumentRepository>();
        _requiredDocumentRepository.Setup(x => x.GetByCampIdAsync(_application.CampId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CampRequiredDocument>());
        _applicationDocumentRepository = new Mock<IApplicationDocumentRepository>();
        _applicationDocumentRepository.Setup(x => x.GetByApplicationIdAsync(_application.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ApplicationDocument>());

        _validator = new ApplicationSubmissionValidator(
            _childInfoRepository.Object,
            _primaryGuardianRepository.Object,
            _secondaryGuardianRepository.Object,
            _consentsRepository.Object,
            _customFieldRepository.Object,
            _customFieldValueRepository.Object,
            _requiredDocumentRepository.Object,
            _applicationDocumentRepository.Object);
    }

    private CustomField RequiredField(CustomFieldType type, string label) =>
        new() { Id = Guid.NewGuid(), CampId = _application.CampId, FieldType = type, Label = label, IsRequired = true };

    private void SetFields(params CustomField[] fields) =>
        _customFieldRepository.Setup(x => x.GetByCampIdAsync(_application.CampId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(fields.ToList());

    private void SetValues(params CustomFieldValue[] values) =>
        _customFieldValueRepository.Setup(x => x.GetByApplicationIdAsync(_application.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(values.ToList());

    [Test]
    public async Task ValidateAsync_CompleteApplication_ReturnsNull()
    {
        Assert.That(await _validator.ValidateAsync(_application), Is.Null);
    }

    [Test]
    public async Task ValidateAsync_WithoutChild_ReturnsChildError()
    {
        _childInfoRepository.Setup(x => x.GetByApplicationIdAsync(_application.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync((ChildInfo?)null);

        Assert.That(await _validator.ValidateAsync(_application), Is.EqualTo("Před odesláním vyplňte údaje o dítěti."));
    }

    [Test]
    public async Task ValidateAsync_WithoutPrimaryGuardian_ReturnsGuardianError()
    {
        _primaryGuardianRepository.Setup(x => x.GetByApplicationIdAsync(_application.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync((PrimaryGuardian?)null);

        Assert.That(await _validator.ValidateAsync(_application), Is.EqualTo("Před odesláním vyplňte údaje zákonného zástupce."));
    }

    [Test]
    public async Task ValidateAsync_MissingRequiredFields_ListsTheirLabels()
    {
        var text = RequiredField(CustomFieldType.ShortText, "Velikost trička");
        var file = RequiredField(CustomFieldType.File, "Fotka");
        var checkbox = RequiredField(CustomFieldType.Checkbox, "Souhlas s focením");
        var optional = new CustomField { Id = Guid.NewGuid(), CampId = _application.CampId, FieldType = CustomFieldType.ShortText, Label = "Poznámka" };
        SetFields(text, file, checkbox, optional);
        SetValues(
            new CustomFieldValue { CustomFieldId = text.Id, StringValue = "  " },
            new CustomFieldValue { CustomFieldId = checkbox.Id, BoolValue = false });

        var error = await _validator.ValidateAsync(_application);

        Assert.That(error, Is.EqualTo("Vyplňte povinná pole: Velikost trička, Fotka, Souhlas s focením."));
    }

    [Test]
    public async Task ValidateAsync_RequiredFieldsFilled_ReturnsNull()
    {
        var text = RequiredField(CustomFieldType.ShortText, "Velikost trička");
        var number = RequiredField(CustomFieldType.Number, "Výška");
        var date = RequiredField(CustomFieldType.Date, "Datum očkování");
        var checkbox = RequiredField(CustomFieldType.Checkbox, "Souhlas");
        var multi = RequiredField(CustomFieldType.MultiSelect, "Aktivity");
        var file = RequiredField(CustomFieldType.File, "Fotka");
        SetFields(text, number, date, checkbox, multi, file);
        SetValues(
            new CustomFieldValue { CustomFieldId = text.Id, StringValue = "M" },
            new CustomFieldValue { CustomFieldId = number.Id, NumberValue = 140 },
            new CustomFieldValue { CustomFieldId = date.Id, DateValue = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc) },
            new CustomFieldValue { CustomFieldId = checkbox.Id, BoolValue = true },
            new CustomFieldValue { CustomFieldId = multi.Id, MultiSelectValues = ["plavani"] },
            new CustomFieldValue { CustomFieldId = file.Id, FileValue = "applications/x/foto.jpg" });

        Assert.That(await _validator.ValidateAsync(_application), Is.Null);
    }

    [Test]
    public async Task ValidateAsync_MissingOrRejectedRequiredDocument_ListsIt()
    {
        var required = new CampRequiredDocument { Id = Guid.NewGuid(), CampId = _application.CampId, Name = "Potvrzení od lékaře", SubmissionRequired = true };
        var rejected = new CampRequiredDocument { Id = Guid.NewGuid(), CampId = _application.CampId, Name = "Bezinfekčnost", SubmissionRequired = true };
        var optional = new CampRequiredDocument { Id = Guid.NewGuid(), CampId = _application.CampId, Name = "Kartička pojišťovny", SubmissionRequired = false };
        _requiredDocumentRepository.Setup(x => x.GetByCampIdAsync(_application.CampId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CampRequiredDocument> { required, rejected, optional });
        _applicationDocumentRepository.Setup(x => x.GetByApplicationIdAsync(_application.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ApplicationDocument>
            {
                new() { RequiredDocumentId = rejected.Id, Status = ApplicationDocumentStatus.Rejected },
            });

        var error = await _validator.ValidateAsync(_application);

        Assert.That(error, Is.EqualTo("Nahrajte povinné dokumenty: Potvrzení od lékaře, Bezinfekčnost."));
    }

    [Test]
    public async Task ValidateAsync_RequiredDocumentUploaded_ReturnsNull()
    {
        var required = new CampRequiredDocument { Id = Guid.NewGuid(), CampId = _application.CampId, Name = "Potvrzení od lékaře", SubmissionRequired = true };
        _requiredDocumentRepository.Setup(x => x.GetByCampIdAsync(_application.CampId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CampRequiredDocument> { required });
        _applicationDocumentRepository.Setup(x => x.GetByApplicationIdAsync(_application.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ApplicationDocument>
            {
                new() { RequiredDocumentId = required.Id, Status = ApplicationDocumentStatus.PendingReview },
            });

        Assert.That(await _validator.ValidateAsync(_application), Is.Null);
    }
}
