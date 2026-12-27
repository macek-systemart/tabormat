using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using Moq;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Tests.Application;

[TestFixture]
public class ApplicationPrintFormServiceTests
{
    private Mock<IApplicationRepository> _mockApplicationRepo = null!;
    private Mock<IChildInfoRepository> _mockChildInfoRepo = null!;
    private Mock<IPrimaryGuardianRepository> _mockPrimaryGuardianRepo = null!;
    private Mock<ISecondaryGuardianRepository> _mockSecondaryGuardianRepo = null!;
    private Mock<IApplicationConsentsRepository> _mockConsentsRepo = null!;
    private Mock<IOrganizerPrivacyPolicyRepository> _policies = null!;
    private Mock<ICustomFieldValueRepository> _mockCustomFieldValueRepo = null!;
    private Mock<IHealthInsuranceCompanyRepository> _mockHealthInsuranceRepo = null!;
    private Mock<ICampRequiredDocumentRepository> _required = null!;
    private Mock<IApplicationDocumentRepository> _documents = null!;
    private Mock<ILogisticsRepository> _logistics = null!;
    private ApplicationPrintFormService _service = null!;

    private readonly Guid _applicationId = Guid.NewGuid();
    private readonly Guid _organizerUserId = Guid.NewGuid();
    private readonly Guid _organizerId = Guid.NewGuid();
    private readonly Guid _campId = Guid.NewGuid();
    private readonly Guid _parentUserId = Guid.NewGuid();

    [SetUp]
    public void SetUp()
    {
        _mockApplicationRepo = new Mock<IApplicationRepository>();
        _mockChildInfoRepo = new Mock<IChildInfoRepository>();
        _mockPrimaryGuardianRepo = new Mock<IPrimaryGuardianRepository>();
        _mockSecondaryGuardianRepo = new Mock<ISecondaryGuardianRepository>();
        _mockConsentsRepo = new Mock<IApplicationConsentsRepository>();
        _policies = new Mock<IOrganizerPrivacyPolicyRepository>();
        _mockCustomFieldValueRepo = new Mock<ICustomFieldValueRepository>();
        _mockHealthInsuranceRepo = new Mock<IHealthInsuranceCompanyRepository>();
        _required = new Mock<ICampRequiredDocumentRepository>();
        _documents = new Mock<IApplicationDocumentRepository>();
        _logistics = new Mock<ILogisticsRepository>();
        _required.Setup(r => r.GetByCampIdAsync(_campId, default)).ReturnsAsync([]);
        _documents.Setup(r => r.GetByApplicationIdAsync(_applicationId, default)).ReturnsAsync([]);
        _logistics.Setup(r => r.GetOptionsByCampIdAsync(_campId, default)).ReturnsAsync([]);
        _logistics.Setup(r => r.GetByApplicationIdsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), default)).ReturnsAsync([]);
        _service = new ApplicationPrintFormService(
            _mockApplicationRepo.Object,
            _mockChildInfoRepo.Object,
            _mockPrimaryGuardianRepo.Object,
            _mockSecondaryGuardianRepo.Object,
            _mockConsentsRepo.Object,
            _policies.Object,
            _mockCustomFieldValueRepo.Object,
            _mockHealthInsuranceRepo.Object,
            _required.Object, _documents.Object, _logistics.Object);
    }

    private CampApplication CreateTestApplication()
    {
        return new CampApplication
        {
            Id = _applicationId,
            CampId = _campId,
            ParentId = _parentUserId,
            Status = ApplicationStatus.Approved,
            SubmittedAt = new DateTime(2026, 1, 15, 10, 30, 0),
            Camp = new Camp
            {
                Id = _campId,
                Name = "Letní tábor 2026",
                StartDate = new DateTime(2026, 7, 1),
                EndDate = new DateTime(2026, 7, 14),
                Location = "Lipno nad Vltavou",
                OrganizerId = _organizerId,
                Organizer = new Organizer
                {
                    Id = _organizerId,
                    UserId = _organizerUserId,
                    OrganizationName = "Tábory s.r.o.",
                    ContactEmail = "info@tabory.cz",
                    ContactPhone = "+420 123 456 789"
                }
            },
            Parent = new User
            {
                Id = _parentUserId,
                Email = "parent@example.com",
                PasswordHash = "hash"
            }
        };
    }

    private ChildInfo CreateTestChildInfo()
    {
        return new ChildInfo
        {
            Id = Guid.NewGuid(),
            ApplicationId = _applicationId,
            FirstName = "Jan",
            LastName = "Novák",
            DateOfBirth = new DateTime(2015, 3, 20),
            Gender = Gender.Male,
            Nationality = "CZ",
            BirthNumber = "1503201234",
            HealthInsuranceCompanyId = Guid.NewGuid(),
            HealthRestrictions = "Alergie na ořechy"
        };
    }

    private PrimaryGuardian CreateTestPrimaryGuardian()
    {
        return new PrimaryGuardian
        {
            Id = Guid.NewGuid(),
            ApplicationId = _applicationId,
            FirstName = "Karel",
            LastName = "Novák",
            Relationship = Relationship.Father,
            Email = "karel@example.com",
            Phone = "+420 111 222 333",
            Address = "Hlavní 123, Praha 1, 110 00"
        };
    }

    private SecondaryGuardian CreateTestSecondaryGuardian()
    {
        return new SecondaryGuardian
        {
            Id = Guid.NewGuid(),
            ApplicationId = _applicationId,
            FirstName = "Marie",
            LastName = "Nováková",
            Relationship = Relationship.Mother,
            Email = "marie@example.com",
            Phone = "+420 444 555 666"
        };
    }

    private ApplicationConsents CreateTestConsents()
    {
        return new ApplicationConsents
        {
            Id = Guid.NewGuid(),
            ApplicationId = _applicationId,
            DataProcessingConsent = true,
            DataProcessingConsentAt = new DateTime(2026, 1, 15, 10, 29, 0),
            CampTermsConsent = true,
            CampTermsConsentAt = new DateTime(2026, 1, 15, 10, 29, 30),
            ParentNote = "Syn neumí plavat."
        };
    }

    private void SetupDefaultMocks()
    {
        var application = CreateTestApplication();
        var childInfo = CreateTestChildInfo();
        var primaryGuardian = CreateTestPrimaryGuardian();
        var secondaryGuardian = CreateTestSecondaryGuardian();
        var consents = CreateTestConsents();

        _mockApplicationRepo
            .Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);
        _mockChildInfoRepo
            .Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(childInfo);
        _mockPrimaryGuardianRepo
            .Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(primaryGuardian);
        _mockSecondaryGuardianRepo
            .Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(secondaryGuardian);
        _mockConsentsRepo
            .Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(consents);
        _mockCustomFieldValueRepo
            .Setup(r => r.GetByApplicationIdWithFieldAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CustomFieldValue>());
        _mockHealthInsuranceRepo
            .Setup(r => r.GetByIdAsync(childInfo.HealthInsuranceCompanyId!.Value, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new HealthInsuranceCompany { Id = childInfo.HealthInsuranceCompanyId!.Value, Name = "VZP" });
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task ParentForm_OnlyTheParentOwnerMayReadIt(bool forPdf)
    {
        SetupDefaultMocks();
        foreach (var (caller, admin) in new[] { (_organizerUserId, false), (Guid.NewGuid(), false), (_parentUserId, true) })
        {
            var (form, _, status) = await _service.GetParentFormAsync(_applicationId, caller, admin, forPdf);
            Assert.That(status, Is.EqualTo(403));
            Assert.That(form, Is.Null);
        }
        var (_, _, printStatus) = await _service.GetPrintFormDataAsync(_applicationId, _parentUserId, false);
        Assert.That(printStatus, Is.EqualTo(403), "the organizer's operation stays separate");
        _mockChildInfoRepo.Verify(r => r.GetByApplicationIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task ParentForm_DraftCanBeViewedButNotDownloaded()
    {
        SetupDefaultMocks();
        var application = CreateTestApplication();
        application.SubmittedAt = null;
        _mockApplicationRepo.Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, default)).ReturnsAsync(application);
        _mockChildInfoRepo.Setup(r => r.GetByApplicationIdAsync(_applicationId, default)).ReturnsAsync((ChildInfo?)null);

        var (pdf, _, status) = await _service.GetParentFormAsync(_applicationId, _parentUserId, false, forPdf: true);
        Assert.That(status, Is.EqualTo(404));
        Assert.That(pdf, Is.Null);
        var (form, _, viewStatus) = await _service.GetParentFormAsync(_applicationId, _parentUserId, false, forPdf: false);
        Assert.That(viewStatus, Is.EqualTo(200));
        Assert.That(form!.SubmittedAt, Is.Null);
        Assert.That(form.Sections.Any(s => s.Title == "Dítě"), Is.False);
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task ParentForm_NoConsentRecord_DoesNotPrintRefusals(bool submitted)
    {
        SetupDefaultMocks();
        var application = CreateTestApplication();
        if (!submitted) application.SubmittedAt = null;
        _mockApplicationRepo.Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, default)).ReturnsAsync(application);
        _mockConsentsRepo.Setup(r => r.GetByApplicationIdAsync(_applicationId, default)).ReturnsAsync((ApplicationConsents?)null);

        var (form, error, status) = await _service.GetParentFormAsync(_applicationId, _parentUserId, false, forPdf: submitted);

        Assert.That(status, Is.EqualTo(200), error);
        var sections = form!.Sections.Where(s => s.Title.StartsWith("Souhlasy", StringComparison.Ordinal)).ToList();
        Assert.That(sections.SelectMany(s => s.Fields).Select(f => f.Value), Does.Not.Contain("Ne"));
        if (!submitted) Assert.That(sections, Is.Empty);
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task ParentForm_OwnerGetsTheCurrentAnswersWithoutFilesNotesOrPickupPersons(bool forPdf)
    {
        SetupDefaultMocks();
        var application = CreateTestApplication();
        application.Camp.RequireBirthNumber = false;
        _mockApplicationRepo.Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, default)).ReturnsAsync(application);
        _mockCustomFieldValueRepo.Setup(r => r.GetByApplicationIdWithFieldAsync(_applicationId, default)).ReturnsAsync([
            new() { CustomField = new() { Label = "Tričko", FieldType = CustomFieldType.ShortText }, StringValue = "XL" },
            new() { CustomField = new() { Label = "Příloha", FieldType = CustomFieldType.File }, FileValue = "private-file" }
        ]);
        var required = new CampRequiredDocument { Id = Guid.NewGuid(), Name = "Posudek" };
        _required.Setup(r => r.GetByCampIdAsync(_campId, default)).ReturnsAsync([required, new() { Name = "Potvrzení" }]);
        _documents.Setup(r => r.GetByApplicationIdAsync(_applicationId, default)).ReturnsAsync([
            new() { RequiredDocumentId = required.Id, Status = ApplicationDocumentStatus.Rejected },
            new() { RequiredDocumentId = required.Id, UploadedAt = new DateTime(2026, 1, 21), Status = ApplicationDocumentStatus.Approved,
                StoragePath = "private-path", ReviewComment = "private-review" }
        ]);
        var bus = new CampTransportOption { Id = Guid.NewGuid(), Name = "Autobus", Time = new TimeOnly(8, 15) };
        _logistics.Setup(r => r.GetOptionsByCampIdAsync(_campId, default)).ReturnsAsync([bus]);
        _logistics.Setup(r => r.GetByApplicationIdsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), default)).ReturnsAsync(new Dictionary<Guid, ApplicationLogistics>
        {
            [_applicationId] = new() { OutboundOptionId = bus.Id, ReturnOwnTransport = true, SelfDepartureConsent = true,
                AuthorizedPersons = [new AuthorizedPickupPerson { Name = "private-person" }] }
        });

        var (form, _, status) = await _service.GetParentFormAsync(_applicationId, _parentUserId, false, forPdf);

        Assert.That(status, Is.EqualTo(200));
        var fields = form!.Sections.SelectMany(s => s.Fields).ToList();
        string Value(string label) => fields.Single(f => f.Label == label).Value;
        Assert.That(Value("Rodné číslo"), Is.EqualTo(CreateTestChildInfo().BirthNumber));
        Assert.That(fields.Select(f => f.Value), Is.SupersetOf(new[] { "Jan Novák", "Karel Novák", "Marie Nováková", "VZP", "Syn neumí plavat." }));
        Assert.That(Value("Zpracování osobních údajů"), Is.EqualTo("Ano (15.01.2026 11:29)"));
        Assert.That(Value("Tričko"), Is.EqualTo("XL"));
        Assert.That(Value("Příloha"), Is.EqualTo("Soubor nahrán"));
        Assert.That(Value("Posudek"), Is.EqualTo("Schváleno"));
        Assert.That(Value("Potvrzení"), Is.EqualTo("Nenahráno"));
        Assert.That(Value("Cesta tam"), Is.EqualTo("Autobus, 08:15"));
        Assert.That(Value("Cesta zpět"), Is.EqualTo("Vlastní doprava"));
        Assert.That(Value("Souhlas se samostatným odjezdem"), Is.EqualTo("Ano"));
        Assert.That(System.Text.Json.JsonSerializer.Serialize(form), Does.Not.Contain("private-"));
        _logistics.Verify(r => r.GetByApplicationIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // --- Authorization tests ---

    [Test]
    public async Task GetPrintFormDataAsync_ApplicationNotFound_Returns404()
    {
        _mockApplicationRepo
            .Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((CampApplication?)null);

        var (data, error, statusCode) = await _service.GetPrintFormDataAsync(_applicationId, _organizerUserId, false);

        Assert.That(statusCode, Is.EqualTo(404));
        Assert.That(error, Is.EqualTo("Přihláška nenalezena."));
        Assert.That(data, Is.Null);
    }

    // B-233, D-092: the print form carries the type of the event so the PDF can name it.
    [TestCase(EventType.Camp)]
    [TestCase(EventType.Training)]
    [TestCase(EventType.Other)]
    public async Task GetPrintFormDataAsync_CarriesTheTypeOfTheEvent(EventType eventType)
    {
        SetupDefaultMocks();
        var application = CreateTestApplication();
        application.Camp.EventType = eventType;
        _mockApplicationRepo
            .Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);

        var (data, _, statusCode) = await _service.GetPrintFormDataAsync(_applicationId, _organizerUserId, false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(data!.EventType, Is.EqualTo(eventType));
    }

    [TestCase(true, false, "1503201234")]
    [TestCase(false, false, null)]
    [TestCase(false, true, "1503201234")]
    public async Task GetPrintFormDataAsync_BirthNumberFollowsCampPolicy(bool requireBirthNumber, bool isAdmin, string? expected)
    {
        // Regression (domain#25): the print form uses the same birth-number policy as the API and exports
        SetupDefaultMocks();
        var application = CreateTestApplication();
        application.Camp.RequireBirthNumber = requireBirthNumber;
        _mockApplicationRepo
            .Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);

        var (data, _, statusCode) = await _service.GetPrintFormDataAsync(_applicationId, isAdmin ? Guid.NewGuid() : _organizerUserId, isAdmin);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(data!.ChildBirthNumber, Is.EqualTo(expected));
    }

    // Regression (domain#4): the organizer must not process drafts the parent never submitted; the admin still can.
    [TestCase(true, false, true, 200, null, TestName = "GetPrintFormDataAsync_OrganizerOwner_GetsTheForm")]
    [TestCase(false, true, true, 200, null, TestName = "GetPrintFormDataAsync_Admin_GetsTheForm")]
    [TestCase(false, true, false, 200, null, TestName = "GetPrintFormDataAsync_AdminAndUnsubmittedDraft_GetsTheForm")]
    [TestCase(false, false, true, 403, "Nemáte oprávnění zobrazit tiskovou přihlášku.", TestName = "GetPrintFormDataAsync_ForeignOrganizer_Returns403")]
    [TestCase(true, false, false, 404, "Přihláška nenalezena.", TestName = "GetPrintFormDataAsync_OrganizerOwnerAndUnsubmittedDraft_Returns404")]
    public async Task GetPrintFormDataAsync_Access(bool isOwner, bool isAdmin, bool submitted, int expectedStatus, string? expectedError)
    {
        SetupDefaultMocks();
        var application = CreateTestApplication();
        if (!submitted)
            application.SubmittedAt = null;
        _mockApplicationRepo
            .Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);

        var (data, error, statusCode) = await _service.GetPrintFormDataAsync(_applicationId, isOwner ? _organizerUserId : Guid.NewGuid(), isAdmin);

        Assert.That(statusCode, Is.EqualTo(expectedStatus));
        Assert.That(error, Is.EqualTo(expectedError));
        if (expectedStatus == 200)
        {
            Assert.That(data!.CampName, Is.EqualTo("Letní tábor 2026"));
            Assert.That(data.ChildFirstName, Is.EqualTo("Jan"));
        }
        else
        {
            Assert.That(data, Is.Null);
        }
    }

    // --- Camp header mapping ---

    [Test]
    public async Task GetPrintFormDataAsync_MapsCampHeader()
    {
        SetupDefaultMocks();

        var (data, _, _) = await _service.GetPrintFormDataAsync(_applicationId, _organizerUserId, false);

        Assert.That(data!.CampName, Is.EqualTo("Letní tábor 2026"));
        Assert.That(data.CampStartDate, Is.EqualTo(new DateTime(2026, 7, 1)));
        Assert.That(data.CampEndDate, Is.EqualTo(new DateTime(2026, 7, 14)));
        Assert.That(data.CampLocation, Is.EqualTo("Lipno nad Vltavou"));
        Assert.That(data.OrganizerName, Is.EqualTo("Tábory s.r.o."));
        Assert.That(data.OrganizerContactEmail, Is.EqualTo("info@tabory.cz"));
        Assert.That(data.OrganizerContactPhone, Is.EqualTo("+420 123 456 789"));
    }

    // --- Child info mapping ---

    [Test]
    public async Task GetPrintFormDataAsync_MapsChildInfo()
    {
        SetupDefaultMocks();

        var (data, _, _) = await _service.GetPrintFormDataAsync(_applicationId, _organizerUserId, false);

        Assert.That(data!.ChildFirstName, Is.EqualTo("Jan"));
        Assert.That(data.ChildLastName, Is.EqualTo("Novák"));
        Assert.That(data.ChildDateOfBirth, Is.EqualTo(new DateTime(2015, 3, 20)));
        Assert.That(data.ChildGender, Is.EqualTo("Chlapec"));
        Assert.That(data.ChildNationality, Is.EqualTo("CZ"));
        Assert.That(data.ChildBirthNumber, Is.EqualTo("1503201234"));
        Assert.That(data.ChildHealthInsuranceCompanyName, Is.EqualTo("VZP"));
        Assert.That(data.ChildHealthRestrictions, Is.EqualTo("Alergie na ořechy"));
    }

    [Test]
    public async Task GetPrintFormDataAsync_HealthInsuranceCompanyOther_UsesOtherText()
    {
        var application = CreateTestApplication();
        var childInfo = CreateTestChildInfo();
        childInfo.HealthInsuranceCompanyId = null;
        childInfo.HealthInsuranceCompanyOther = "Zahraniční pojišťovna";

        _mockApplicationRepo
            .Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(application);
        _mockChildInfoRepo
            .Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(childInfo);
        _mockPrimaryGuardianRepo
            .Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateTestPrimaryGuardian());
        _mockSecondaryGuardianRepo
            .Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((SecondaryGuardian?)null);
        _mockConsentsRepo
            .Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateTestConsents());
        _mockCustomFieldValueRepo
            .Setup(r => r.GetByApplicationIdWithFieldAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CustomFieldValue>());

        var (data, _, _) = await _service.GetPrintFormDataAsync(_applicationId, _organizerUserId, false);

        Assert.That(data!.ChildHealthInsuranceCompanyName, Is.EqualTo("Zahraniční pojišťovna"));
    }

    // --- Primary guardian mapping ---

    [Test]
    public async Task GetPrintFormDataAsync_MapsPrimaryGuardian()
    {
        SetupDefaultMocks();

        var (data, _, _) = await _service.GetPrintFormDataAsync(_applicationId, _organizerUserId, false);

        Assert.That(data!.PrimaryGuardianFirstName, Is.EqualTo("Karel"));
        Assert.That(data.PrimaryGuardianLastName, Is.EqualTo("Novák"));
        Assert.That(data.PrimaryGuardianRelationship, Is.EqualTo("Otec"));
        Assert.That(data.PrimaryGuardianEmail, Is.EqualTo("karel@example.com"));
        Assert.That(data.PrimaryGuardianPhone, Is.EqualTo("+420 111 222 333"));
        Assert.That(data.PrimaryGuardianAddress, Is.EqualTo("Hlavní 123, Praha 1, 110 00"));
    }

    // --- Secondary guardian mapping ---

    [Test]
    public async Task GetPrintFormDataAsync_MapsSecondaryGuardian()
    {
        SetupDefaultMocks();

        var (data, _, _) = await _service.GetPrintFormDataAsync(_applicationId, _organizerUserId, false);

        Assert.That(data!.HasSecondaryGuardian, Is.True);
        Assert.That(data.SecondaryGuardianFirstName, Is.EqualTo("Marie"));
        Assert.That(data.SecondaryGuardianLastName, Is.EqualTo("Nováková"));
        Assert.That(data.SecondaryGuardianRelationship, Is.EqualTo("Matka"));
        Assert.That(data.SecondaryGuardianEmail, Is.EqualTo("marie@example.com"));
        Assert.That(data.SecondaryGuardianPhone, Is.EqualTo("+420 444 555 666"));
    }

    [Test]
    public async Task GetPrintFormDataAsync_NoSecondaryGuardian_HasSecondaryGuardianFalse()
    {
        SetupDefaultMocks();
        _mockSecondaryGuardianRepo
            .Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((SecondaryGuardian?)null);

        var (data, _, _) = await _service.GetPrintFormDataAsync(_applicationId, _organizerUserId, false);

        Assert.That(data!.HasSecondaryGuardian, Is.False);
        Assert.That(data.SecondaryGuardianFirstName, Is.Null);
    }

    [Test]
    public async Task GetPrintFormDataAsync_SecondaryGuardianEmptyFirstName_HasSecondaryGuardianFalse()
    {
        SetupDefaultMocks();
        _mockSecondaryGuardianRepo
            .Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SecondaryGuardian { Id = Guid.NewGuid(), ApplicationId = _applicationId, FirstName = " " });

        var (data, _, _) = await _service.GetPrintFormDataAsync(_applicationId, _organizerUserId, false);

        Assert.That(data!.HasSecondaryGuardian, Is.False);
    }

    // --- Consents mapping ---

    [Test]
    public async Task GetPrintFormDataAsync_MapsConsents()
    {
        SetupDefaultMocks();

        var (data, _, _) = await _service.GetPrintFormDataAsync(_applicationId, _organizerUserId, false);

        Assert.That(data!.DataProcessingConsent, Is.True);
        Assert.That(data.DataProcessingConsentAt, Is.EqualTo(new DateTime(2026, 1, 15, 10, 29, 0)));
        Assert.That(data.CampTermsConsent, Is.True);
        Assert.That(data.CampTermsConsentAt, Is.EqualTo(new DateTime(2026, 1, 15, 10, 29, 30)));
        Assert.That(data.ParentNote, Is.EqualTo("Syn neumí plavat."));
    }

    // --- Custom fields mapping ---

    [Test]
    public async Task GetPrintFormDataAsync_MapsCustomFields()
    {
        SetupDefaultMocks();

        var textField = new CustomField { Id = Guid.NewGuid(), CampId = _campId, Label = "Jméno školy", FieldType = CustomFieldType.ShortText, SortOrder = 0 };
        var numberField = new CustomField { Id = Guid.NewGuid(), CampId = _campId, Label = "Velikost trička", FieldType = CustomFieldType.Number, SortOrder = 1 };
        var dateField = new CustomField { Id = Guid.NewGuid(), CampId = _campId, Label = "Datum očkování", FieldType = CustomFieldType.Date, SortOrder = 2 };
        var checkboxField = new CustomField { Id = Guid.NewGuid(), CampId = _campId, Label = "Umí plavat", FieldType = CustomFieldType.Checkbox, SortOrder = 3 };
        var multiSelectField = new CustomField { Id = Guid.NewGuid(), CampId = _campId, Label = "Stravování", FieldType = CustomFieldType.MultiSelect, SortOrder = 4 };

        var customFieldValues = new List<CustomFieldValue>
        {
            new() { Id = Guid.NewGuid(), ApplicationId = _applicationId, CustomFieldId = textField.Id, CustomField = textField, StringValue = "ZŠ Lipová" },
            new() { Id = Guid.NewGuid(), ApplicationId = _applicationId, CustomFieldId = numberField.Id, CustomField = numberField, NumberValue = 140 },
            new() { Id = Guid.NewGuid(), ApplicationId = _applicationId, CustomFieldId = dateField.Id, CustomField = dateField, DateValue = new DateTime(2025, 6, 15) },
            new() { Id = Guid.NewGuid(), ApplicationId = _applicationId, CustomFieldId = checkboxField.Id, CustomField = checkboxField, BoolValue = true },
            new() { Id = Guid.NewGuid(), ApplicationId = _applicationId, CustomFieldId = multiSelectField.Id, CustomField = multiSelectField, MultiSelectValues = new[] { "Bezlepková", "Vegetariánská" } },
        };

        _mockCustomFieldValueRepo
            .Setup(r => r.GetByApplicationIdWithFieldAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(customFieldValues);

        var (data, _, _) = await _service.GetPrintFormDataAsync(_applicationId, _organizerUserId, false);

        Assert.That(data!.CustomFields, Has.Count.EqualTo(5));
        Assert.That(data.CustomFields[0].Label, Is.EqualTo("Jméno školy"));
        Assert.That(data.CustomFields[0].Value, Is.EqualTo("ZŠ Lipová"));
        Assert.That(data.CustomFields[1].Label, Is.EqualTo("Velikost trička"));
        Assert.That(data.CustomFields[1].Value, Is.EqualTo("140,00"));
        Assert.That(data.CustomFields[2].Label, Is.EqualTo("Datum očkování"));
        Assert.That(data.CustomFields[2].Value, Is.EqualTo("15.06.2025"));
        Assert.That(data.CustomFields[3].Label, Is.EqualTo("Umí plavat"));
        Assert.That(data.CustomFields[3].Value, Is.EqualTo("Ano"));
        Assert.That(data.CustomFields[4].Label, Is.EqualTo("Stravování"));
        Assert.That(data.CustomFields[4].Value, Is.EqualTo("Bezlepková, Vegetariánská"));
    }

    [Test]
    public async Task GetPrintFormDataAsync_FileCustomField_ShowsSouborNahran()
    {
        SetupDefaultMocks();

        var fileField = new CustomField { Id = Guid.NewGuid(), CampId = _campId, Label = "Lékařské potvrzení", FieldType = CustomFieldType.File, SortOrder = 0 };
        var customFieldValues = new List<CustomFieldValue>
        {
            new() { Id = Guid.NewGuid(), ApplicationId = _applicationId, CustomFieldId = fileField.Id, CustomField = fileField, FileValue = "uploads/file.pdf" },
        };

        _mockCustomFieldValueRepo
            .Setup(r => r.GetByApplicationIdWithFieldAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(customFieldValues);

        var (data, _, _) = await _service.GetPrintFormDataAsync(_applicationId, _organizerUserId, false);

        Assert.That(data!.CustomFields, Has.Count.EqualTo(1));
        Assert.That(data.CustomFields[0].Value, Is.EqualTo("Soubor nahrán"));
    }

    // --- Application metadata ---

    [Test]
    public async Task GetPrintFormDataAsync_MapsSubmittedAt()
    {
        SetupDefaultMocks();

        var (data, _, _) = await _service.GetPrintFormDataAsync(_applicationId, _organizerUserId, false);

        Assert.That(data!.SubmittedAt, Is.EqualTo(new DateTime(2026, 1, 15, 10, 30, 0)));
    }

    // --- Labels (Tabormat.Shared.CzechLabels, D-055) ---

    // Regression: the print form said „Poručník“ while the wizard, the detail and the exports said „Zákonný zástupce“.
    [TestCase(Relationship.Guardian, "Zákonný zástupce")]
    [TestCase(Relationship.Other, "Jiné")]
    public async Task GetPrintFormDataAsync_GuardianRelationship_IsTheSharedWord(Relationship relationship, string expected)
    {
        SetupDefaultMocks();
        var primary = CreateTestPrimaryGuardian();
        primary.Relationship = relationship;
        _mockPrimaryGuardianRepo
            .Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(primary);

        var (data, _, _) = await _service.GetPrintFormDataAsync(_applicationId, _organizerUserId, false);

        Assert.That(data!.PrimaryGuardianRelationship, Is.EqualTo(expected));
    }

    [TestCase(Gender.Female, "Dívka")]
    [TestCase(Gender.Other, "Jiné")]
    public async Task GetPrintFormDataAsync_ChildGender_IsTheSharedWord(Gender gender, string expected)
    {
        SetupDefaultMocks();
        var child = CreateTestChildInfo();
        child.Gender = gender;
        _mockChildInfoRepo
            .Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(child);

        var (data, _, _) = await _service.GetPrintFormDataAsync(_applicationId, _organizerUserId, false);

        Assert.That(data!.ChildGender, Is.EqualTo(expected));
    }

    [Test]
    public void FormatCustomFieldValue_CheckboxFalse_ReturnsNe()
    {
        var field = new CustomField { FieldType = CustomFieldType.Checkbox, Label = "Test" };
        var cfv = new CustomFieldValue { CustomField = field, BoolValue = false };

        var result = ApplicationPrintFormService.FormatCustomFieldValue(cfv);

        Assert.That(result, Is.EqualTo("Ne"));
    }

    [Test]
    public void FormatCustomFieldValue_Select_ReturnsTheOptionLabel()
    {
        var field = SelectField(CustomFieldType.Select);
        var cfv = new CustomFieldValue { CustomField = field, CustomFieldId = field.Id, StringValue = "vegetariánská" };

        Assert.That(ApplicationPrintFormService.FormatCustomFieldValue(cfv), Is.EqualTo("Vegetariánská"));
    }

    [Test]
    public void FormatCustomFieldValue_MultiSelect_ReturnsTheLabelsAndKeepsAnUnknownValue()
    {
        var field = SelectField(CustomFieldType.MultiSelect);
        var cfv = new CustomFieldValue { CustomField = field, CustomFieldId = field.Id, MultiSelectValues = ["vegetariánská", "smazaná"] };

        Assert.That(ApplicationPrintFormService.FormatCustomFieldValue(cfv), Is.EqualTo("Vegetariánská, smazaná"));
    }

    private static CustomField SelectField(CustomFieldType type) => new()
    {
        Id = Guid.NewGuid(),
        FieldType = type,
        Label = "Strava",
        Options = [new CustomFieldOption { Value = "vegetariánská", Label = "Vegetariánská" }]
    };

    [Test]
    public async Task GetPrintFormDataAsync_NoChildInfo_DefaultValues()
    {
        SetupDefaultMocks();
        _mockChildInfoRepo
            .Setup(r => r.GetByApplicationIdAsync(_applicationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((ChildInfo?)null);

        var (data, _, statusCode) = await _service.GetPrintFormDataAsync(_applicationId, _organizerUserId, false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(data!.ChildFirstName, Is.EqualTo(string.Empty));
        Assert.That(data.ChildHealthInsuranceCompanyName, Is.Null);
    }

    // ===== Batch for the ZIP export (domain#24): a fixed number of queries instead of ~7 per application =====

    private (CampApplication First, CampApplication Second) SetupBatch()
    {
        var first = CreateTestApplication();
        var second = CreateTestApplication();
        second.Id = Guid.NewGuid();
        second.Camp = first.Camp;

        var firstChild = CreateTestChildInfo();
        var secondChild = CreateTestChildInfo();
        secondChild.ApplicationId = second.Id;
        secondChild.FirstName = "Eva";
        secondChild.HealthInsuranceCompanyId = null;
        secondChild.HealthInsuranceCompanyOther = "Jiná pojišťovna";

        _mockChildInfoRepo
            .Setup(r => r.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ChildInfo> { firstChild, secondChild });
        _mockPrimaryGuardianRepo
            .Setup(r => r.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<PrimaryGuardian> { CreateTestPrimaryGuardian() });
        _mockSecondaryGuardianRepo
            .Setup(r => r.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<SecondaryGuardian>());
        _mockConsentsRepo
            .Setup(r => r.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ApplicationConsents> { CreateTestConsents() });
        _mockCustomFieldValueRepo
            .Setup(r => r.GetByApplicationIdsWithFieldAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CustomFieldValue>
            {
                new()
                {
                    ApplicationId = second.Id,
                    BoolValue = true,
                    CustomField = new CustomField { Label = "Plavec", FieldType = CustomFieldType.Checkbox }
                }
            });
        _mockHealthInsuranceRepo
            .Setup(r => r.GetAllAsync(true, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<HealthInsuranceCompany>
            {
                new() { Id = firstChild.HealthInsuranceCompanyId!.Value, Name = "VZP" }
            });

        return (first, second);
    }

    [Test]
    public async Task GetPrintFormDataForCampAsync_LooksUpLegacyPolicyVersionsOnceForTheWholeCamp()
    {
        var (first, second) = SetupBatch();
        _mockConsentsRepo.Setup(r => r.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), default)).ReturnsAsync([
            new() { ApplicationId = first.Id, OrganizerPrivacyPolicyConsent = true, OrganizerPrivacyPolicyVersion = 2 },
            new() { ApplicationId = second.Id, OrganizerPrivacyPolicyConsent = true, OrganizerPrivacyPolicyVersion = 1 }
        ]);
        _policies.Setup(r => r.GetRevisionTextsAsync(_organizerId, It.IsAny<int[]>(), default))
            .ReturnsAsync(new Dictionary<int, string> { [1] = "Starší zásady", [2] = "Novější zásady" });

        var result = await _service.GetPrintFormDataForCampAsync(first.Camp, [first, second], false);

        Assert.That(result.Select(r => r.Data.ConsentSections.Single().Fields.Single(f => f.Label == "Znění").Value),
            Is.EqualTo(new[] { "Novější zásady", "Starší zásady" }));
        _policies.Verify(r => r.GetRevisionTextsAsync(_organizerId, It.Is<int[]>(v => v.Length == 2 && v.Contains(1) && v.Contains(2)), default), Times.Once);
        _policies.VerifyNoOtherCalls();
    }

    private static ConsentAnswer Answer(string name, ApplicationFieldMode mode, bool accepted) =>
        new(new(Guid.NewGuid().ToString(), mode, name, $"Popisek: {name}", $"Znění: {name}", 1), accepted, null);

    private static ApplicationConsents Sent(Guid applicationId, List<ConsentAnswer> draft, params List<ConsentAnswer>[] submissions) => new()
    {
        ApplicationId = applicationId,
        Evidence = new(draft, submissions.Select(answers => new ConsentSubmission(new DateTime(2026, 1, 15), null, answers)).ToList()),
    };

    [Test]
    public async Task PrintForm_AsksToSignOnlyTheOptionalConsentsNotGivenInTheLatestSubmission()
    {
        SetupDefaultMocks();
        List<ConsentAnswer> first = [Answer("Zdraví", ApplicationFieldMode.Required, true), Answer("Dříve odmítnuté", ApplicationFieldMode.Optional, false)];
        List<ConsentAnswer> latest = [Answer("Zdraví", ApplicationFieldMode.Required, true), Answer("Fotografie", ApplicationFieldMode.Optional, false),
            Answer("Dříve odmítnuté", ApplicationFieldMode.Optional, true)];
        // The parent has since ticked everything in a completion that is not sent yet.
        var draft = latest.Select(a => a with { Accepted = true }).ToList();
        _mockConsentsRepo.Setup(r => r.GetByApplicationIdAsync(_applicationId, default)).ReturnsAsync(Sent(_applicationId, draft, first, latest));

        var (data, _, _) = await _service.GetPrintFormDataAsync(_applicationId, _organizerUserId, false);

        Assert.That(data!.ConsentsToSign, Is.EqualTo(new[] { latest[1].Definition }));
        var (parentForm, _, _) = await _service.GetParentFormAsync(_applicationId, _parentUserId, false, forPdf: true);
        Assert.That(parentForm!.Sections.Count(s => s.Fields.Any(f => f.Value == "Znění: Fotografie")), Is.EqualTo(2), "the history and the unsent changes only");
        var fields = data.ConsentSections.Concat(parentForm.Sections).SelectMany(s => s.Fields).ToList();
        Assert.That(fields.Where(f => f.Label == "Zdraví").Select(f => f.Value), Has.All.EqualTo("Ano, povinné, verze 1"));
        Assert.That(fields.Where(f => f.Label == "Fotografie").Select(f => f.Value).Distinct(), Is.EquivalentTo(new[] { "Ne, verze 1", "Ano, verze 1" }), "only the required consents are marked");
    }

    [TestCase(true, TestName = "PrintForm_LegacySubmission_HasNoConsentToSign")]
    [TestCase(false, TestName = "PrintForm_UnsentDraft_HasNoConsentToSign")]
    public async Task PrintForm_WithoutKnownRefusals_HasNoConsentToSign(bool legacy)
    {
        SetupDefaultMocks();
        if (!legacy)
        {
            var application = CreateTestApplication();
            application.SubmittedAt = null;
            _mockApplicationRepo.Setup(r => r.GetByIdWithCampAndOrganizerAsync(_applicationId, default)).ReturnsAsync(application);
            _mockConsentsRepo.Setup(r => r.GetByApplicationIdAsync(_applicationId, default))
                .ReturnsAsync(Sent(_applicationId, [Answer("Fotografie", ApplicationFieldMode.Optional, false)]));
        }

        var (data, _, status) = await _service.GetPrintFormDataAsync(_applicationId, Guid.NewGuid(), isAdmin: true);

        Assert.That(status, Is.EqualTo(200));
        Assert.That(data!.ConsentsToSign, Is.Empty);
    }

    [Test]
    public async Task GetPrintFormDataForCampAsync_AsksToSignTheConsentsOfEachApplication()
    {
        var (first, second) = SetupBatch();
        var refused = Answer("Fotografie", ApplicationFieldMode.Optional, false);
        _mockConsentsRepo.Setup(r => r.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), default)).ReturnsAsync([
            Sent(first.Id, [refused], [refused]), Sent(second.Id, [refused with { Accepted = true }], [refused with { Accepted = true }])
        ]);

        var result = await _service.GetPrintFormDataForCampAsync(first.Camp, [first, second], false);

        Assert.That(result.Select(r => r.Data.ConsentsToSign.Count), Is.EqualTo(new[] { 1, 0 }));
    }

    [Test]
    public async Task GetPrintFormDataForCampAsync_LoadsEachEntityOnceForAllApplications()
    {
        var (first, second) = SetupBatch();

        var result = await _service.GetPrintFormDataForCampAsync(first.Camp, new List<CampApplication> { first, second }, false);

        Assert.That(result.Select(r => r.ApplicationId), Is.EqualTo(new[] { first.Id, second.Id }));
        var (_, firstData) = result[0];
        Assert.That(firstData.CampName, Is.EqualTo("Letní tábor 2026"));
        Assert.That(firstData.OrganizerName, Is.EqualTo("Tábory s.r.o."));
        Assert.That(firstData.SubmittedAt, Is.EqualTo(first.SubmittedAt));
        Assert.That(firstData.ChildFirstName, Is.EqualTo("Jan"));
        Assert.That(firstData.ChildHealthInsuranceCompanyName, Is.EqualTo("VZP"));
        Assert.That(firstData.PrimaryGuardianEmail, Is.EqualTo("karel@example.com"));
        Assert.That(firstData.DataProcessingConsent, Is.True);
        Assert.That(firstData.HasSecondaryGuardian, Is.False);
        Assert.That(firstData.CustomFields, Is.Empty);
        var (_, secondData) = result[1];
        Assert.That(secondData.ChildFirstName, Is.EqualTo("Eva"));
        Assert.That(secondData.ChildHealthInsuranceCompanyName, Is.EqualTo("Jiná pojišťovna"));
        Assert.That(secondData.PrimaryGuardianEmail, Is.EqualTo(second.Parent.Email), "without a guardian the family is reached at the e-mail of the account");
        Assert.That(secondData.CustomFields.Select(f => (f.Label, f.Value)), Is.EqualTo(new[] { ("Plavec", "Ano") }));

        _mockChildInfoRepo.Verify(r => r.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()), Times.Once);
        _mockPrimaryGuardianRepo.Verify(r => r.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()), Times.Once);
        _mockSecondaryGuardianRepo.Verify(r => r.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()), Times.Once);
        _mockConsentsRepo.Verify(r => r.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()), Times.Once);
        _mockCustomFieldValueRepo.Verify(r => r.GetByApplicationIdsWithFieldAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()), Times.Once);
        _mockHealthInsuranceRepo.Verify(r => r.GetAllAsync(true, It.IsAny<CancellationToken>()), Times.Once);
        _mockChildInfoRepo.Verify(r => r.GetByApplicationIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        _mockConsentsRepo.Verify(r => r.GetByApplicationIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        _mockCustomFieldValueRepo.Verify(r => r.GetByApplicationIdWithFieldAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        _mockHealthInsuranceRepo.Verify(r => r.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        _mockApplicationRepo.Verify(r => r.GetByIdWithCampAndOrganizerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestCase(true, false, "1503201234")]
    [TestCase(false, false, null)]
    [TestCase(false, true, "1503201234")]
    public async Task GetPrintFormDataForCampAsync_BirthNumberFollowsCampPolicy(bool requireBirthNumber, bool isAdmin, string? expected)
    {
        var (first, second) = SetupBatch();
        first.Camp.RequireBirthNumber = requireBirthNumber;

        var result = await _service.GetPrintFormDataForCampAsync(first.Camp, new List<CampApplication> { first, second }, isAdmin);

        Assert.That(result[0].Data.ChildBirthNumber, Is.EqualTo(expected));
    }

    [Test]
    public async Task GetPrintFormDataForCampAsync_NoApplications_RunsNoQueries()
    {
        var camp = CreateTestApplication().Camp;

        var result = await _service.GetPrintFormDataForCampAsync(camp, new List<CampApplication>(), false);

        Assert.That(result, Is.Empty);
        _mockChildInfoRepo.Verify(r => r.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()), Times.Never);
        _mockHealthInsuranceRepo.Verify(r => r.GetAllAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
