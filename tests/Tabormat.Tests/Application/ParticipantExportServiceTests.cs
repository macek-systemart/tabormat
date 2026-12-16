using Tabormat.Shared.DTOs;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.Enums;
using Moq;
using Tabormat.Tests.TestDoubles;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Tests.Application;

/// <summary>Exporty účastníků do CSV a Excelu: přístup, sloupce, české popisky, vlastní pole.</summary>
[TestFixture]
public class ParticipantExportServiceTests
{
    /// <summary>The service's fixed clock; test data is dated relative to it, never to the real clock.</summary>
    private static readonly DateTime Now = ApplicationFixtureDefaults.Now;

    private Mock<IApplicationRepository> _applicationRepositoryMock = null!;
    private Mock<ICampRepository> _campRepositoryMock = null!;
    private Mock<IInvoiceRepository> _invoiceRepositoryMock = null!;
    private Mock<IChildInfoRepository> _childInfoRepositoryMock = null!;
    private Mock<IPrimaryGuardianRepository> _primaryGuardianRepositoryMock = null!;
    private Mock<ISecondaryGuardianRepository> _secondaryGuardianRepositoryMock = null!;
    private Mock<ICustomFieldRepository> _customFieldRepositoryMock = null!;
    private Mock<ICustomFieldValueRepository> _customFieldValueRepositoryMock = null!;
    private Mock<IHealthInsuranceCompanyRepository> _healthInsuranceCompanyRepositoryMock = null!;
    private ParticipantExportService _applicationService = null!;

    private readonly Guid _parentUserId = Guid.NewGuid();
    private readonly Guid _campId = Guid.NewGuid();

    private readonly Guid _organizerUserId = Guid.NewGuid();

    [SetUp]
    public void Setup()
    {
        var fixture = new ParticipantExportFixture();
        _applicationRepositoryMock = fixture.ApplicationRepository;
        _campRepositoryMock = fixture.CampRepository;
        _invoiceRepositoryMock = fixture.InvoiceRepository;
        _childInfoRepositoryMock = fixture.ChildInfoRepository;
        _primaryGuardianRepositoryMock = fixture.PrimaryGuardianRepository;
        _secondaryGuardianRepositoryMock = fixture.SecondaryGuardianRepository;
        _customFieldRepositoryMock = fixture.CustomFieldRepository;
        _customFieldValueRepositoryMock = fixture.CustomFieldValueRepository;
        _healthInsuranceCompanyRepositoryMock = fixture.HealthInsuranceCompanyRepository;
        _applicationService = fixture.Service;
    }

    // ===== Shared arrangement helpers =====

    private Camp CreateCampWithOrganizer(Guid? organizerUserId = null) =>
        TestEntities.Camp(_campId, TestEntities.Organizer(organizerUserId ?? _organizerUserId, contactEmail: "org@example.com"));

    // ===== ExportParticipantsCsvAsync tests =====

    [TestCase(true, false, 200, Description = "owner of the camp")]
    [TestCase(false, true, 200, Description = "admin bypasses ownership")]
    [TestCase(false, false, 403, Description = "another organizer")]
    public async Task ExportParticipantsCsvAsync_OnlyOwnerOrAdminCanExport(bool isOwner, bool isAdmin, int expectedStatus)
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var appId = Guid.NewGuid();
        var applications = new List<CampApplication>
        {
            new CampApplication
            {
                Id = appId, CampId = _campId, ParentId = _parentUserId,
                Status = ApplicationStatus.Approved, SubmittedAt = Now.AddDays(-1),
                CreatedAt = Now.AddDays(-2), UpdatedAt = Now,
                Parent = TestEntities.Parent(_parentUserId)
            }
        };

        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(
                _campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdAsync(appId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChildInfo { FirstName = "Jan", LastName = "Novák", DateOfBirth = new DateTime(2015, 5, 10), Gender = Gender.Male, ApplicationId = appId });

        _primaryGuardianRepositoryMock.Setup(x => x.GetByApplicationIdAsync(appId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PrimaryGuardian { FirstName = "Karel", LastName = "Novák", Email = "karel@example.com", Phone = "+420123456789", Relationship = Relationship.Father, ApplicationId = appId });
        var userId = isOwner ? _organizerUserId : Guid.NewGuid();

        // Act
        var (csvData, error, statusCode) = await _applicationService.ExportParticipantsCsvAsync(
            _campId, userId, isAdmin, null, null, null, "createdAt");

        // Assert
        Assert.That(statusCode, Is.EqualTo(expectedStatus));
        if (expectedStatus == 200)
        {
            Assert.That(error, Is.Null);
            var row = CsvRows(csvData!).Single();
            Assert.Multiple(() =>
            {
                Assert.That(row["Jméno"], Is.EqualTo("Jan"));
                Assert.That(row["Příjmení"], Is.EqualTo("Novák"));
                Assert.That(row["Pohlaví"], Is.EqualTo("Chlapec"));
                Assert.That(row["Stav přihlášky"], Is.EqualTo("Schváleno"));
                Assert.That(row["Zákonný zástupce - email"], Is.EqualTo("karel@example.com"));
                Assert.That(row["Zákonný zástupce - vztah"], Is.EqualTo("Otec"));
            });
        }
        else
        {
            Assert.That(csvData, Is.Null);
            Assert.That(error, Is.EqualTo("Přístup odepřen."));
        }
    }

    [Test]
    public async Task ExportParticipantsCsvAsync_EmptyExport_IsUtf8BomAndExactHeaderLine()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(
                _campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CampApplication>());

        // Act
        var (csvData, error, statusCode) = await _applicationService.ExportParticipantsCsvAsync(
            _campId, _organizerUserId, false, null, null, null, "createdAt");

        // Assert — Czech Excel needs the BOM to read the file as UTF-8 and ";" (the list separator of Czech Windows) to
        // put the values into columns; with "," everything landed in column A (audit O23)
        Assert.That(statusCode, Is.EqualTo(200), error);
        var bytes = csvData!;
        Assert.That(bytes.Take(3), Is.EqualTo(new byte[] { 0xEF, 0xBB, 0xBF }));
        Assert.That(System.Text.Encoding.UTF8.GetString(bytes.Skip(3).ToArray()), Is.EqualTo(
            "Jméno;Příjmení;Datum narození;Věk;Pohlaví;Rodné číslo;Zdravotní pojišťovna;Zdravotní omezení;" +
            "Stav přihlášky;Datum odeslání;Datum vytvoření;Stav platby;Uhrazeno (Kč);Zbývá (Kč);" +
            "Zákonný zástupce - jméno;Zákonný zástupce - příjmení;Zákonný zástupce - vztah;Zákonný zástupce - email;" +
            "Zákonný zástupce - telefon;Zákonný zástupce - adresa;" +
            "Druhý zástupce - jméno;Druhý zástupce - příjmení;Druhý zástupce - vztah;Druhý zástupce - email;Druhý zástupce - telefon;Druhý zástupce - adresa" +
            Environment.NewLine));
    }

    private static readonly string[] SystemHeadersOfNoFields =
    [
        "Jméno", "Příjmení", "Stav přihlášky", "Datum odeslání", "Datum vytvoření", "Stav platby", "Uhrazeno (Kč)", "Zbývá (Kč)", "E-mail účtu",
    ];

    /// <summary>One application of an event with everything hidden.</summary>
    private Guid ApplicationOfAnEventThatHidesEverything(ChildInfo child)
    {
        var camp = CreateCampWithOrganizer();
        camp.RequireBirthNumber = false;
        camp.FieldSettings = ApplicationFieldCatalog.All.Where(f => !f.IsLocked && f.Key != ApplicationFieldCatalog.ChildBirthNumber).ToDictionary(f => f.Key, _ => nameof(ApplicationFieldMode.Hidden));
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(camp);
        var application = TestEntities.Application(Guid.NewGuid(), camp, _parentUserId, ApplicationStatus.Approved, withParent: true);
        application.Parent.Email = "ucet@example.com";
        child.ApplicationId = application.Id;
        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(_campId, null, null, null, "createdAt", It.IsAny<CancellationToken>())).ReturnsAsync([application]);
        _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdAsync(application.Id, It.IsAny<CancellationToken>())).ReturnsAsync(child);
        return application.Id;
    }

    [Test]
    public async Task ExportParticipantsCsvAsync_HiddenFields_HaveNoColumn_AndTheEmailIsTheOneOfTheAccount()
    {
        ApplicationOfAnEventThatHidesEverything(new ChildInfo { FirstName = "Jan", LastName = "Novák", Nationality = "CZ" });

        var (csvData, error, _) = await _applicationService.ExportParticipantsCsvAsync(_campId, _organizerUserId, false, null, null, null, "createdAt");

        Assert.That(error, Is.Null);
        var row = CsvRows(csvData!).Single();
        Assert.That(row.Keys, Is.EqualTo(SystemHeadersOfNoFields));
        Assert.That(row["E-mail účtu"], Is.EqualTo("ucet@example.com"));
    }

    [Test]
    public async Task ExportParticipantsCsvAsync_AHiddenFieldWithAValueFromBefore_KeepsItsColumn()
    {
        var id = ApplicationOfAnEventThatHidesEverything(new ChildInfo { FirstName = "Jan", LastName = "Novák", Gender = Gender.Male, BirthNumber = "1505101234" });
        _primaryGuardianRepositoryMock.Setup(x => x.GetByApplicationIdAsync(id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PrimaryGuardian { FirstName = "Karel", LastName = "Novák", Email = "karel@example.com", ApplicationId = id });

        var (csvData, error, _) = await _applicationService.ExportParticipantsCsvAsync(_campId, _organizerUserId, false, null, null, null, "createdAt");

        Assert.That(error, Is.Null);
        var row = CsvRows(csvData!).Single();
        Assert.Multiple(() =>
        {
            Assert.That(row["Pohlaví"], Is.EqualTo("Chlapec"));
            Assert.That((row["Zákonný zástupce - jméno"], row["Zákonný zástupce - email"]), Is.EqualTo(("Karel", "karel@example.com")));
            Assert.That(row.Keys, Has.None.EqualTo("Rodné číslo"), "a birth number the event does not ask for is nothing the organizer may read, not even an older one");
            Assert.That(row.Keys, Has.None.EqualTo("Datum narození").And.None.EqualTo("Věk").And.None.EqualTo("Druhý zástupce - jméno"));
        });
    }

    /// <summary>Data rows of a CSV export (BOM skipped) as "column header → value"; the test data contain no quoted semicolons.</summary>
    private static List<Dictionary<string, string>> CsvRows(byte[] csvData)
    {
        var lines = System.Text.Encoding.UTF8.GetString(csvData.Skip(3).ToArray())
            .Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        var headers = lines[0].Split(';');
        return lines.Skip(1)
            .Select(line => line.Split(';'))
            .Select(values => headers.Select((h, i) => (h, v: values[i])).ToDictionary(p => p.h, p => p.v))
            .ToList();
    }

    [Test]
    public async Task ExportParticipantsCsvAsync_CampNotFound_Returns404()
    {
        // Arrange
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Camp?)null);

        // Act
        var (csvData, error, statusCode) = await _applicationService.ExportParticipantsCsvAsync(
            Guid.NewGuid(), _organizerUserId, false, null, null, null, "createdAt");

        // Assert
        Assert.That(csvData, Is.Null);
        Assert.That(error, Is.EqualTo("Akce nenalezena."));
        Assert.That(statusCode, Is.EqualTo(404));
    }

    [Test]
    public async Task ExportParticipantsCsvAsync_InvalidStatusFilter_Returns400()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        // Act
        var (csvData, error, statusCode) = await _applicationService.ExportParticipantsCsvAsync(
            _campId, _organizerUserId, false, "InvalidStatus", null, null, "createdAt");

        // Assert
        Assert.That(csvData, Is.Null);
        Assert.That(error, Is.EqualTo("Neplatná hodnota filtru stavu."));
        Assert.That(statusCode, Is.EqualTo(400));
    }

    [Test]
    public async Task ExportParticipantsCsvAsync_StatusFilter_PassesToRepository()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(
                _campId, ApplicationStatus.Approved, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CampApplication>());

        // Act
        var (csvData, error, statusCode) = await _applicationService.ExportParticipantsCsvAsync(
            _campId, _organizerUserId, false, "Approved", null, null, "createdAt");

        // Assert
        Assert.That(csvData, Is.Not.Null);
        Assert.That(statusCode, Is.EqualTo(200));
        _applicationRepositoryMock.Verify(x => x.GetAllByCampIdAsync(
            _campId, ApplicationStatus.Approved, null, null, "createdAt", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task ExportParticipantsCsvAsync_DateFilters_PassedToRepository()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var submittedFrom = new DateTime(2026, 1, 1);
        var submittedTo = new DateTime(2026, 6, 30);

        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(
                _campId, null, submittedFrom, submittedTo, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CampApplication>());

        // Act
        var (csvData, error, statusCode) = await _applicationService.ExportParticipantsCsvAsync(
            _campId, _organizerUserId, false, null, submittedFrom, submittedTo, "createdAt");

        // Assert
        Assert.That(csvData, Is.Not.Null);
        Assert.That(statusCode, Is.EqualTo(200));
        _applicationRepositoryMock.Verify(x => x.GetAllByCampIdAsync(
            _campId, null, submittedFrom, submittedTo, "createdAt", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task ExportParticipantsCsvAsync_MultipleApplications_OneRowPerApplicationWithItsStatus()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var appId1 = Guid.NewGuid();
        var appId2 = Guid.NewGuid();
        var appId3 = Guid.NewGuid();

        var applications = new List<CampApplication>
        {
            new CampApplication
            {
                Id = appId1, CampId = _campId, ParentId = _parentUserId,
                Status = ApplicationStatus.Approved, SubmittedAt = Now,
                CreatedAt = Now, UpdatedAt = Now,
                Parent = new User { Id = _parentUserId, Email = "parent1@example.com", PasswordHash = "hash", Role = UserRole.Parent, CreatedAt = Now, UpdatedAt = Now }
            },
            new CampApplication
            {
                Id = appId2, CampId = _campId, ParentId = Guid.NewGuid(),
                Status = ApplicationStatus.New, SubmittedAt = null,
                CreatedAt = Now, UpdatedAt = Now,
                Parent = new User { Id = Guid.NewGuid(), Email = "parent2@example.com", PasswordHash = "hash", Role = UserRole.Parent, CreatedAt = Now, UpdatedAt = Now }
            },
            new CampApplication
            {
                Id = appId3, CampId = _campId, ParentId = Guid.NewGuid(),
                Status = ApplicationStatus.Rejected, SubmittedAt = Now.AddDays(-2),
                CreatedAt = Now, UpdatedAt = Now,
                Parent = new User { Id = Guid.NewGuid(), Email = "parent3@example.com", PasswordHash = "hash", Role = UserRole.Parent, CreatedAt = Now, UpdatedAt = Now }
            }
        };

        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(
                _campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdAsync(appId1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChildInfo { FirstName = "Anna", LastName = "Malá", DateOfBirth = new DateTime(2014, 3, 15), Gender = Gender.Female, ApplicationId = appId1 });
        _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdAsync(appId2, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChildInfo { FirstName = "Petr", LastName = "Novotný", DateOfBirth = new DateTime(2013, 7, 20), Gender = Gender.Male, ApplicationId = appId2 });
        _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdAsync(appId3, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChildInfo { FirstName = "Eva", LastName = "Dvořáková", DateOfBirth = new DateTime(2015, 1, 5), Gender = Gender.Female, ApplicationId = appId3 });

        // Act
        var (csvData, error, statusCode) = await _applicationService.ExportParticipantsCsvAsync(
            _campId, _organizerUserId, false, null, null, null, "createdAt");

        // Assert — one row per application with its own translated status
        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(CsvRows(csvData!).Select(r => (r["Jméno"], r["Stav přihlášky"])), Is.EqualTo(new[]
        {
            ("Anna", "Schváleno"),
            ("Petr", "Nová"),
            ("Eva", "Zamítnuto"),
        }));
    }

    [Test]
    public async Task ExportParticipantsCsvAsync_ChildInfoPopulated_ContainsAllChildFields()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var appId = Guid.NewGuid();
        var insuranceId = Guid.NewGuid();
        var applications = new List<CampApplication>
        {
            new CampApplication
            {
                Id = appId, CampId = _campId, ParentId = _parentUserId,
                Status = ApplicationStatus.Approved, SubmittedAt = new DateTime(2026, 2, 15, 10, 30, 0),
                CreatedAt = new DateTime(2026, 2, 10, 8, 0, 0), UpdatedAt = Now,
                Parent = new User { Id = _parentUserId, Email = "parent@test.com", PasswordHash = "hash", Role = UserRole.Parent, CreatedAt = Now, UpdatedAt = Now }
            }
        };

        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(_campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdAsync(appId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChildInfo
            {
                FirstName = "Tereza", LastName = "Dvořáková", DateOfBirth = new DateTime(2015, 6, 20),
                Gender = Gender.Female, BirthNumber = "1556201234", Nationality = "CZ",
                HealthInsuranceCompanyId = insuranceId, HealthRestrictions = "Alergie na ořechy",
                ApplicationId = appId
            });

        _healthInsuranceCompanyRepositoryMock.Setup(x => x.GetAllAsync(true, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<HealthInsuranceCompany>
            {
                new HealthInsuranceCompany { Id = insuranceId, Code = "111", Name = "Všeobecná zdravotní pojišťovna" }
            });

        // Act
        var (csvData, _, _) = await _applicationService.ExportParticipantsCsvAsync(
            _campId, _organizerUserId, false, null, null, null, "createdAt");

        // Assert
        var csvString = System.Text.Encoding.UTF8.GetString(csvData!);
        Assert.That(csvString, Does.Contain("Tereza"));
        Assert.That(csvString, Does.Contain("Dvořáková"));
        Assert.That(csvString, Does.Contain("20.06.2015"));
        Assert.That(csvString, Does.Contain("Dívka"));
        Assert.That(csvString, Does.Contain("1556201234"));
        Assert.That(csvString, Does.Contain("Všeobecná zdravotní pojišťovna"));
        Assert.That(csvString, Does.Contain("Alergie na ořechy"));
        Assert.That(csvString, Does.Contain("Schváleno"));
        Assert.That(csvString, Does.Contain("15.02.2026"));
        Assert.That(csvString, Does.Contain("10.02.2026"));
    }

    [Test]
    public async Task ExportParticipantsCsvAsync_GuardiansPopulated_ContainsGuardianFields()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var appId = Guid.NewGuid();
        var applications = new List<CampApplication>
        {
            new CampApplication
            {
                Id = appId, CampId = _campId, ParentId = _parentUserId,
                Status = ApplicationStatus.New, CreatedAt = Now, UpdatedAt = Now,
                Parent = new User { Id = _parentUserId, Email = "p@test.com", PasswordHash = "hash", Role = UserRole.Parent, CreatedAt = Now, UpdatedAt = Now }
            }
        };

        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(_campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        _primaryGuardianRepositoryMock.Setup(x => x.GetByApplicationIdAsync(appId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PrimaryGuardian
            {
                FirstName = "Marie", LastName = "Svobodová", Relationship = Relationship.Mother,
                Email = "marie@test.cz", Phone = "+420111222333", Address = "Pražská 123, Praha",
                ApplicationId = appId
            });

        _secondaryGuardianRepositoryMock.Setup(x => x.GetByApplicationIdAsync(appId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SecondaryGuardian
            {
                FirstName = "Josef", LastName = "Svoboda", Relationship = Relationship.Father,
                Email = "josef@test.cz", Phone = "+420444555666",
                ApplicationId = appId
            });

        // Act
        var (csvData, _, _) = await _applicationService.ExportParticipantsCsvAsync(
            _campId, _organizerUserId, false, null, null, null, "createdAt");

        // Assert
        var csvString = System.Text.Encoding.UTF8.GetString(csvData!);
        Assert.That(csvString, Does.Contain("Marie"));
        Assert.That(csvString, Does.Contain("Svobodová"));
        Assert.That(csvString, Does.Contain("Matka"));
        Assert.That(csvString, Does.Contain("marie@test.cz"));
        Assert.That(csvString, Does.Contain("+420111222333"));
        Assert.That(csvString, Does.Contain("Pražská 123"));
        Assert.That(csvString, Does.Contain("Josef"));
        Assert.That(csvString, Does.Contain("Svoboda"));
        Assert.That(csvString, Does.Contain("Otec"));
        Assert.That(csvString, Does.Contain("josef@test.cz"));
        Assert.That(csvString, Does.Contain("+420444555666"));
    }

    // The export names the invoice status with the words of the UI (StatusPill, the invoice filters): it said
    // "Vystavena / Odeslána / Zaplacena / Zrušena" next to "Vystaveno / Odesláno / Uhrazeno / Stornováno" on screen.
    [TestCase(InvoiceStatus.Draft, "Koncept")]
    [TestCase(InvoiceStatus.Issued, "Vystaveno")]
    [TestCase(InvoiceStatus.Sent, "Odesláno")]
    [TestCase(InvoiceStatus.Paid, "Uhrazeno")]
    [TestCase(InvoiceStatus.PartiallyPaid, "Částečně uhrazeno")]
    [TestCase(InvoiceStatus.Overdue, "Po splatnosti")]
    [TestCase(InvoiceStatus.Cancelled, "Stornováno")]
    public async Task ExportParticipantsCsvAsync_InvoiceStatus_ShowsPaymentStatusInTheWordsOfTheUi(InvoiceStatus status, string expected)
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var appId = Guid.NewGuid();
        var applications = new List<CampApplication>
        {
            new CampApplication
            {
                Id = appId, CampId = _campId, ParentId = _parentUserId,
                Status = ApplicationStatus.Approved, CreatedAt = Now, UpdatedAt = Now,
                Parent = new User { Id = _parentUserId, Email = "p@test.com", PasswordHash = "hash", Role = UserRole.Parent, CreatedAt = Now, UpdatedAt = Now }
            }
        };

        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(_campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        _invoiceRepositoryMock.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Invoice>
            {
                new Invoice { ApplicationId = appId, Status = status, InvoiceNumber = "F-001", Amount = 5000, CreatedAt = Now }
            });

        // Act
        var (csvData, _, _) = await _applicationService.ExportParticipantsCsvAsync(
            _campId, _organizerUserId, false, null, null, null, "createdAt");
        var (excelData, _, _) = await _applicationService.ExportParticipantsExcelAsync(
            _campId, _organizerUserId, false, null, null, null, "createdAt");

        // Assert
        Assert.That(CsvRows(csvData!).Single()["Stav platby"], Is.EqualTo(expected));
        using var workbook = new ClosedXML.Excel.XLWorkbook(new MemoryStream(excelData!));
        var sheet = workbook.Worksheet(1);
        var column = sheet.Row(1).CellsUsed().Single(c => c.GetString() == "Stav platby").Address.ColumnNumber;
        Assert.That(sheet.Cell(2, column).GetString(), Is.EqualTo(expected));
    }

    // Regression (BE4): the export took the newest invoice, so a cancelled invoice created after the paid one showed
    // "Stornováno" while the list, the detail and the bulk e-mail (ParticipantLookups.SelectCurrentInvoice) said paid.
    // The newest non-cancelled invoice decides; a cancelled one only when there is no other.
    [TestCase(InvoiceStatus.Paid, InvoiceStatus.Cancelled, "Uhrazeno")]
    [TestCase(InvoiceStatus.Cancelled, InvoiceStatus.Sent, "Odesláno")]
    [TestCase(InvoiceStatus.Cancelled, InvoiceStatus.Cancelled, "Stornováno")]
    public async Task ExportParticipants_PaymentStatus_IsThatOfTheCurrentInvoice(InvoiceStatus older, InvoiceStatus newer, string expected)
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        var appId = Guid.NewGuid();
        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(_campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CampApplication>
            {
                new CampApplication
                {
                    Id = appId, CampId = _campId, ParentId = _parentUserId,
                    Status = ApplicationStatus.Approved, CreatedAt = Now, UpdatedAt = Now,
                    Parent = new User { Id = _parentUserId, Email = "p@test.com", PasswordHash = "hash", Role = UserRole.Parent, CreatedAt = Now, UpdatedAt = Now }
                }
            });
        _invoiceRepositoryMock.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Invoice>
            {
                new Invoice { ApplicationId = appId, Status = newer, InvoiceNumber = "F-002", Amount = 5000, CreatedAt = Now.AddDays(1) },
                new Invoice { ApplicationId = appId, Status = older, InvoiceNumber = "F-001", Amount = 5000, CreatedAt = Now }
            });

        // Act
        var (csvData, _, _) = await _applicationService.ExportParticipantsCsvAsync(
            _campId, _organizerUserId, false, null, null, null, "createdAt");
        var (excelData, _, _) = await _applicationService.ExportParticipantsExcelAsync(
            _campId, _organizerUserId, false, null, null, null, "createdAt");

        // Assert
        Assert.That(CsvRows(csvData!).Single()["Stav platby"], Is.EqualTo(expected));
        using var workbook = new ClosedXML.Excel.XLWorkbook(new MemoryStream(excelData!));
        var sheet = workbook.Worksheet(1);
        var column = sheet.Row(1).CellsUsed().Single(c => c.GetString() == "Stav platby").Address.ColumnNumber;
        Assert.That(sheet.Cell(2, column).GetString(), Is.EqualTo(expected));
    }

    // D-053: the exports say what is paid and what is still due on the current invoice (partial payments).
    // CsvField quotes the decimal comma; the CSV reader of the test keeps the quotes.
    [TestCase(InvoiceStatus.PartiallyPaid, 1500, "\"1500,00\"", "\"3500,00\"", 1500, 3500)]
    [TestCase(InvoiceStatus.Paid, 5000, "\"5000,00\"", "\"0,00\"", 5000, 0)]
    [TestCase(InvoiceStatus.Sent, 0, "\"0,00\"", "\"5000,00\"", 0, 5000)]
    [TestCase(InvoiceStatus.Cancelled, 0, "\"0,00\"", "\"0,00\"", 0, 0)]
    public async Task ExportParticipants_PaidAndRemainingAmounts(InvoiceStatus status, decimal paid, string csvPaid, string csvDue,
        decimal excelPaid, decimal excelDue)
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        var appId = Guid.NewGuid();
        var withoutInvoice = Guid.NewGuid();
        var parent = new User { Id = _parentUserId, Email = "p@test.com", PasswordHash = "hash", Role = UserRole.Parent, CreatedAt = Now, UpdatedAt = Now };
        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(_campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CampApplication>
            {
                new() { Id = appId, CampId = _campId, ParentId = _parentUserId, Status = ApplicationStatus.Approved, CreatedAt = Now, UpdatedAt = Now, Parent = parent },
                new() { Id = withoutInvoice, CampId = _campId, ParentId = _parentUserId, Status = ApplicationStatus.New, CreatedAt = Now.AddMinutes(1), UpdatedAt = Now, Parent = parent }
            });
        _invoiceRepositoryMock.Setup(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Invoice>
            {
                new Invoice { ApplicationId = appId, Status = status, InvoiceNumber = "F-001", Amount = 5000, PaidAmount = paid, CreatedAt = Now }
            });

        // Act
        var (csvData, _, _) = await _applicationService.ExportParticipantsCsvAsync(
            _campId, _organizerUserId, false, null, null, null, "createdAt");
        var (excelData, _, _) = await _applicationService.ExportParticipantsExcelAsync(
            _campId, _organizerUserId, false, null, null, null, "createdAt");

        // Assert
        var rows = CsvRows(csvData!);
        Assert.That((rows[0]["Uhrazeno (Kč)"], rows[0]["Zbývá (Kč)"]), Is.EqualTo((csvPaid, csvDue)));
        Assert.That((rows[1]["Uhrazeno (Kč)"], rows[1]["Zbývá (Kč)"]), Is.EqualTo(("", "")), "no invoice, no amounts");
        using var workbook = new ClosedXML.Excel.XLWorkbook(new MemoryStream(excelData!));
        var sheet = workbook.Worksheet(1);
        var paidColumn = sheet.Row(1).CellsUsed().Single(c => c.GetString() == "Uhrazeno (Kč)").Address.ColumnNumber;
        var dueColumn = sheet.Row(1).CellsUsed().Single(c => c.GetString() == "Zbývá (Kč)").Address.ColumnNumber;
        Assert.That(sheet.Cell(2, paidColumn).GetValue<decimal>(), Is.EqualTo(excelPaid));
        Assert.That(sheet.Cell(2, dueColumn).GetValue<decimal>(), Is.EqualTo(excelDue));
        Assert.That(sheet.Cell(3, paidColumn).IsEmpty(), Is.True);
    }

    [Test]
    public async Task ExportParticipantsCsvAsync_CustomFields_IncludedInHeaderAndData()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var appId = Guid.NewGuid();
        var cfId1 = Guid.NewGuid();
        var cfId2 = Guid.NewGuid();
        var cfId3 = Guid.NewGuid();

        var applications = new List<CampApplication>
        {
            new CampApplication
            {
                Id = appId, CampId = _campId, ParentId = _parentUserId,
                Status = ApplicationStatus.Approved, CreatedAt = Now, UpdatedAt = Now,
                Parent = new User { Id = _parentUserId, Email = "p@test.com", PasswordHash = "hash", Role = UserRole.Parent, CreatedAt = Now, UpdatedAt = Now }
            }
        };

        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(_campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        _customFieldRepositoryMock.Setup(x => x.GetByCampIdAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CustomField>
            {
                new CustomField { Id = cfId1, CampId = _campId, Label = "Velikost trička", FieldType = CustomFieldType.ShortText, SortOrder = 1 },
                new CustomField { Id = cfId2, CampId = _campId, Label = "Plavec", FieldType = CustomFieldType.Checkbox, SortOrder = 2 },
                new CustomField { Id = cfId3, CampId = _campId, Label = "Aktivity", FieldType = CustomFieldType.MultiSelect, SortOrder = 3 }
            });

        _customFieldValueRepositoryMock.Setup(x => x.GetByApplicationIdAsync(appId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CustomFieldValue>
            {
                new CustomFieldValue { CustomFieldId = cfId1, StringValue = "XL", ApplicationId = appId },
                new CustomFieldValue { CustomFieldId = cfId2, BoolValue = true, ApplicationId = appId },
                new CustomFieldValue { CustomFieldId = cfId3, MultiSelectValues = new[] { "Kanoistika", "Horolezectví" }, ApplicationId = appId }
            });

        // Act
        var (csvData, _, _) = await _applicationService.ExportParticipantsCsvAsync(
            _campId, _organizerUserId, false, null, null, null, "createdAt");

        // Assert
        var csvString = System.Text.Encoding.UTF8.GetString(csvData!);
        var headerLine = csvString.Split('\n')[0];
        Assert.That(headerLine, Does.Contain("Velikost trička"));
        Assert.That(headerLine, Does.Contain("Plavec"));
        Assert.That(headerLine, Does.Contain("Aktivity"));
        Assert.That(csvString, Does.Contain("XL"));
        Assert.That(csvString, Does.Contain("Ano"));
        Assert.That(csvString, Does.Contain("Kanoistika; Horolezectví"));
    }

    [Test]
    public async Task ExportParticipantsCsvAsync_NoChildInfo_EmptyFieldsInRow()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var appId = Guid.NewGuid();
        var applications = new List<CampApplication>
        {
            new CampApplication
            {
                Id = appId, CampId = _campId, ParentId = _parentUserId,
                Status = ApplicationStatus.New, CreatedAt = Now, UpdatedAt = Now,
                Parent = new User { Id = _parentUserId, Email = "p@test.com", PasswordHash = "hash", Role = UserRole.Parent, CreatedAt = Now, UpdatedAt = Now }
            }
        };

        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(_campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        // childInfoRepository returns null (no setup = default null)

        // Act
        var (csvData, _, statusCode) = await _applicationService.ExportParticipantsCsvAsync(
            _campId, _organizerUserId, false, null, null, null, "createdAt");

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(csvData, Is.Not.Null);
        var csvString = System.Text.Encoding.UTF8.GetString(csvData!.Skip(3).ToArray());
        var lines = csvString.Trim().Split('\n');
        Assert.That(lines.Length, Is.EqualTo(2)); // header + 1 data row
        Assert.That(csvString, Does.Contain("Nová")); // status is still populated
    }

    [Test]
    public async Task ExportParticipantsCsvAsync_HealthInsuranceOther_ShowsCustomName()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var appId = Guid.NewGuid();
        var applications = new List<CampApplication>
        {
            new CampApplication
            {
                Id = appId, CampId = _campId, ParentId = _parentUserId,
                Status = ApplicationStatus.Approved, CreatedAt = Now, UpdatedAt = Now,
                Parent = new User { Id = _parentUserId, Email = "p@test.com", PasswordHash = "hash", Role = UserRole.Parent, CreatedAt = Now, UpdatedAt = Now }
            }
        };

        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(_campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdAsync(appId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChildInfo
            {
                FirstName = "Jan", LastName = "Test", DateOfBirth = new DateTime(2015, 1, 1),
                HealthInsuranceCompanyOther = "Zahraniční pojišťovna XYZ",
                ApplicationId = appId
            });

        // Act
        var (csvData, _, _) = await _applicationService.ExportParticipantsCsvAsync(
            _campId, _organizerUserId, false, null, null, null, "createdAt");

        // Assert
        var csvString = System.Text.Encoding.UTF8.GetString(csvData!);
        Assert.That(csvString, Does.Contain("Zahraniční pojišťovna XYZ"));
    }

    [Test]
    public async Task ExportParticipantsCsvAsync_CustomFieldNumber_FormattedWithCzechLocale()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var appId = Guid.NewGuid();
        var cfId = Guid.NewGuid();

        var applications = new List<CampApplication>
        {
            new CampApplication
            {
                Id = appId, CampId = _campId, ParentId = _parentUserId,
                Status = ApplicationStatus.Approved, CreatedAt = Now, UpdatedAt = Now,
                Parent = new User { Id = _parentUserId, Email = "p@test.com", PasswordHash = "hash", Role = UserRole.Parent, CreatedAt = Now, UpdatedAt = Now }
            }
        };

        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(_campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        _customFieldRepositoryMock.Setup(x => x.GetByCampIdAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CustomField>
            {
                new CustomField { Id = cfId, CampId = _campId, Label = "Výška (cm)", FieldType = CustomFieldType.Number, SortOrder = 1 }
            });

        _customFieldValueRepositoryMock.Setup(x => x.GetByApplicationIdAsync(appId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CustomFieldValue>
            {
                new CustomFieldValue { CustomFieldId = cfId, NumberValue = 165.5m, ApplicationId = appId }
            });

        // Act
        var (csvData, _, _) = await _applicationService.ExportParticipantsCsvAsync(
            _campId, _organizerUserId, false, null, null, null, "createdAt");

        // Assert
        var csvString = System.Text.Encoding.UTF8.GetString(csvData!);
        Assert.That(csvString, Does.Contain("165,5")); // Czech decimal separator
    }

    [Test]
    public async Task ExportParticipantsCsvAsync_CustomFieldDate_FormattedCzech()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var appId = Guid.NewGuid();
        var cfId = Guid.NewGuid();

        var applications = new List<CampApplication>
        {
            new CampApplication
            {
                Id = appId, CampId = _campId, ParentId = _parentUserId,
                Status = ApplicationStatus.Approved, CreatedAt = Now, UpdatedAt = Now,
                Parent = new User { Id = _parentUserId, Email = "p@test.com", PasswordHash = "hash", Role = UserRole.Parent, CreatedAt = Now, UpdatedAt = Now }
            }
        };

        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(_campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        _customFieldRepositoryMock.Setup(x => x.GetByCampIdAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CustomField>
            {
                new CustomField { Id = cfId, CampId = _campId, Label = "Datum příjezdu", FieldType = CustomFieldType.Date, SortOrder = 1 }
            });

        _customFieldValueRepositoryMock.Setup(x => x.GetByApplicationIdAsync(appId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CustomFieldValue>
            {
                new CustomFieldValue { CustomFieldId = cfId, DateValue = new DateTime(2026, 7, 1), ApplicationId = appId }
            });

        // Act
        var (csvData, _, _) = await _applicationService.ExportParticipantsCsvAsync(
            _campId, _organizerUserId, false, null, null, null, "createdAt");

        // Assert
        var csvString = System.Text.Encoding.UTF8.GetString(csvData!);
        Assert.That(csvString, Does.Contain("01.07.2026"));
    }

    [Test]
    public async Task ExportParticipantsCsvAsync_CsvFieldWithComma_EscapedCorrectly()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var appId = Guid.NewGuid();
        var applications = new List<CampApplication>
        {
            new CampApplication
            {
                Id = appId, CampId = _campId, ParentId = _parentUserId,
                Status = ApplicationStatus.Approved, CreatedAt = Now, UpdatedAt = Now,
                Parent = new User { Id = _parentUserId, Email = "p@test.com", PasswordHash = "hash", Role = UserRole.Parent, CreatedAt = Now, UpdatedAt = Now }
            }
        };

        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(_campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdAsync(appId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChildInfo
            {
                FirstName = "Jan", LastName = "Test", DateOfBirth = new DateTime(2015, 1, 1),
                HealthRestrictions = "Alergie na ořechy, mléko a lepek",
                ApplicationId = appId
            });

        // Act
        var (csvData, _, _) = await _applicationService.ExportParticipantsCsvAsync(
            _campId, _organizerUserId, false, null, null, null, "createdAt");

        // Assert
        var csvString = System.Text.Encoding.UTF8.GetString(csvData!);
        // Field with comma should be quoted
        Assert.That(csvString, Does.Contain("\"Alergie na ořechy, mléko a lepek\""));
    }

    [Test]
    public async Task ExportParticipantsCsvAsync_GenderTranslation_AllValues()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var appId1 = Guid.NewGuid();
        var appId2 = Guid.NewGuid();
        var appId3 = Guid.NewGuid();

        var applications = new List<CampApplication>
        {
            new CampApplication { Id = appId1, CampId = _campId, ParentId = _parentUserId, Status = ApplicationStatus.New, CreatedAt = Now, UpdatedAt = Now, Parent = new User { Id = _parentUserId, Email = "p1@test.com", PasswordHash = "hash", Role = UserRole.Parent, CreatedAt = Now, UpdatedAt = Now } },
            new CampApplication { Id = appId2, CampId = _campId, ParentId = Guid.NewGuid(), Status = ApplicationStatus.New, CreatedAt = Now, UpdatedAt = Now, Parent = new User { Id = Guid.NewGuid(), Email = "p2@test.com", PasswordHash = "hash", Role = UserRole.Parent, CreatedAt = Now, UpdatedAt = Now } },
            new CampApplication { Id = appId3, CampId = _campId, ParentId = Guid.NewGuid(), Status = ApplicationStatus.New, CreatedAt = Now, UpdatedAt = Now, Parent = new User { Id = Guid.NewGuid(), Email = "p3@test.com", PasswordHash = "hash", Role = UserRole.Parent, CreatedAt = Now, UpdatedAt = Now } }
        };

        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(_campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdAsync(appId1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChildInfo { FirstName = "A", LastName = "B", DateOfBirth = new DateTime(2015, 1, 1), Gender = Gender.Male, ApplicationId = appId1 });
        _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdAsync(appId2, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChildInfo { FirstName = "C", LastName = "D", DateOfBirth = new DateTime(2015, 1, 1), Gender = Gender.Female, ApplicationId = appId2 });
        _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdAsync(appId3, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChildInfo { FirstName = "E", LastName = "F", DateOfBirth = new DateTime(2015, 1, 1), Gender = Gender.Other, ApplicationId = appId3 });

        // Act
        var (csvData, _, _) = await _applicationService.ExportParticipantsCsvAsync(
            _campId, _organizerUserId, false, null, null, null, "createdAt");

        // Assert
        var csvString = System.Text.Encoding.UTF8.GetString(csvData!);
        Assert.That(csvString, Does.Contain("Chlapec"));
        Assert.That(csvString, Does.Contain("Dívka"));
        Assert.That(csvString, Does.Contain("Jiné"));
    }

    // ===== ExportParticipantsExcelAsync tests =====

    [TestCase(true, false, 200, Description = "owner of the camp")]
    [TestCase(false, true, 200, Description = "admin bypasses ownership")]
    [TestCase(false, false, 403, Description = "another organizer")]
    public async Task ExportParticipantsExcelAsync_OnlyOwnerOrAdminCanExport(bool isOwner, bool isAdmin, int expectedStatus)
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var appId = Guid.NewGuid();
        var applications = new List<CampApplication>
        {
            new CampApplication
            {
                Id = appId, CampId = _campId, ParentId = _parentUserId,
                Status = ApplicationStatus.Approved, SubmittedAt = Now.AddDays(-1),
                CreatedAt = Now.AddDays(-2), UpdatedAt = Now,
                Parent = new User { Id = _parentUserId, Email = "parent@example.com", PasswordHash = "hash", Role = UserRole.Parent, CreatedAt = Now, UpdatedAt = Now }
            }
        };

        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(
                _campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdAsync(appId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChildInfo { FirstName = "Jan", LastName = "Novák", DateOfBirth = new DateTime(2015, 5, 10), Gender = Gender.Male, ApplicationId = appId });

        _primaryGuardianRepositoryMock.Setup(x => x.GetByApplicationIdAsync(appId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PrimaryGuardian { FirstName = "Karel", LastName = "Novák", Email = "karel@example.com", Phone = "+420123456789", Relationship = Relationship.Father, ApplicationId = appId });

        var userId = isOwner ? _organizerUserId : Guid.NewGuid();

        // Act
        var (excelData, error, statusCode) = await _applicationService.ExportParticipantsExcelAsync(
            _campId, userId, isAdmin, null, null, null, "createdAt");

        // Assert
        Assert.That(statusCode, Is.EqualTo(expectedStatus));
        if (expectedStatus == 403)
        {
            Assert.That(excelData, Is.Null);
            Assert.That(error, Is.EqualTo("Přístup odepřen."));
            return;
        }

        Assert.That(error, Is.Null);
        using var stream = new MemoryStream(excelData!);
        using var workbook = new ClosedXML.Excel.XLWorkbook(stream);
        var ws = workbook.Worksheets.First();
        Assert.That(ws.Name, Is.EqualTo("Účastníci"));
        Assert.That(ws.Cell(1, 1).GetString(), Is.EqualTo("Jméno"));
        Assert.That(ws.Cell(2, 1).GetString(), Is.EqualTo("Jan"));
        Assert.That(ws.Cell(2, 2).GetString(), Is.EqualTo("Novák"));
        Assert.That(ws.Cell(2, 9).GetString(), Is.EqualTo("Schváleno"));
        Assert.That(ws.Cell(2, 18).GetString(), Is.EqualTo("karel@example.com"));
    }

    [Test]
    public async Task ExportParticipantsExcelAsync_EmptyExport_ReturnsHeaderOnly()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(
                _campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CampApplication>());

        // Act
        var (excelData, _, statusCode) = await _applicationService.ExportParticipantsExcelAsync(
            _campId, _organizerUserId, false, null, null, null, "createdAt");

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        using var stream = new MemoryStream(excelData!);
        using var workbook = new ClosedXML.Excel.XLWorkbook(stream);
        var ws = workbook.Worksheets.First();
        Assert.That(ws.Cell(1, 1).GetString(), Is.EqualTo("Jméno"));
        Assert.That(ws.Cell(1, 2).GetString(), Is.EqualTo("Příjmení"));
        Assert.That(ws.Cell(2, 1).GetString(), Is.Empty);
    }

    [Test]
    public async Task ExportParticipantsExcelAsync_CampNotFound_Returns404()
    {
        // Arrange
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Camp?)null);

        // Act
        var (excelData, error, statusCode) = await _applicationService.ExportParticipantsExcelAsync(
            Guid.NewGuid(), _organizerUserId, false, null, null, null, "createdAt");

        // Assert
        Assert.That(excelData, Is.Null);
        Assert.That(error, Is.EqualTo("Akce nenalezena."));
        Assert.That(statusCode, Is.EqualTo(404));
    }

    [Test]
    public async Task ExportParticipantsExcelAsync_MultipleApplications_AllInExcel()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var appId1 = Guid.NewGuid();
        var appId2 = Guid.NewGuid();
        var applications = new List<CampApplication>
        {
            new CampApplication { Id = appId1, CampId = _campId, ParentId = _parentUserId, Status = ApplicationStatus.Approved, CreatedAt = Now, UpdatedAt = Now,
                Parent = new User { Id = _parentUserId, Email = "p@e.com", PasswordHash = "hash", Role = UserRole.Parent, CreatedAt = Now, UpdatedAt = Now } },
            new CampApplication { Id = appId2, CampId = _campId, ParentId = _parentUserId, Status = ApplicationStatus.New, CreatedAt = Now, UpdatedAt = Now,
                Parent = new User { Id = _parentUserId, Email = "p@e.com", PasswordHash = "hash", Role = UserRole.Parent, CreatedAt = Now, UpdatedAt = Now } }
        };

        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(
                _campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdAsync(appId1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChildInfo { FirstName = "Anna", LastName = "A", DateOfBirth = new DateTime(2015, 1, 1), Gender = Gender.Female, ApplicationId = appId1 });
        _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdAsync(appId2, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChildInfo { FirstName = "Bob", LastName = "B", DateOfBirth = new DateTime(2016, 6, 15), Gender = Gender.Male, ApplicationId = appId2 });

        // Act
        var (excelData, _, _) = await _applicationService.ExportParticipantsExcelAsync(
            _campId, _organizerUserId, false, null, null, null, "createdAt");

        // Assert
        using var stream = new MemoryStream(excelData!);
        using var workbook = new ClosedXML.Excel.XLWorkbook(stream);
        var ws = workbook.Worksheets.First();
        Assert.That(ws.Cell(2, 1).GetString(), Is.EqualTo("Anna"));
        Assert.That(ws.Cell(3, 1).GetString(), Is.EqualTo("Bob"));
        Assert.That(ws.Cell(2, 9).GetString(), Is.EqualTo("Schváleno"));
        Assert.That(ws.Cell(3, 9).GetString(), Is.EqualTo("Nová"));
    }

    [Test]
    public async Task ExportParticipantsExcelAsync_CustomFields_IncludedInHeaderAndData()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var appId = Guid.NewGuid();
        var cfId = Guid.NewGuid();
        var applications = new List<CampApplication>
        {
            new CampApplication { Id = appId, CampId = _campId, ParentId = _parentUserId, Status = ApplicationStatus.Approved, CreatedAt = Now, UpdatedAt = Now,
                Parent = new User { Id = _parentUserId, Email = "p@e.com", PasswordHash = "hash", Role = UserRole.Parent, CreatedAt = Now, UpdatedAt = Now } }
        };

        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(
                _campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        _customFieldRepositoryMock.Setup(x => x.GetByCampIdAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CustomField> { new CustomField { Id = cfId, CampId = _campId, Label = "Alergie", FieldType = CustomFieldType.ShortText, SortOrder = 1 } });

        _customFieldValueRepositoryMock.Setup(x => x.GetByApplicationIdAsync(appId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CustomFieldValue> { new CustomFieldValue { CustomFieldId = cfId, ApplicationId = appId, StringValue = "Pyl" } });

        // Act
        var (excelData, _, _) = await _applicationService.ExportParticipantsExcelAsync(
            _campId, _organizerUserId, false, null, null, null, "createdAt");

        // Assert
        using var stream = new MemoryStream(excelData!);
        using var workbook = new ClosedXML.Excel.XLWorkbook(stream);
        var ws = workbook.Worksheets.First();
        // Custom field should be column 24 (23 system columns + 1 custom)
        Assert.That(ws.Cell(1, 27).GetString(), Is.EqualTo("Alergie"));
        Assert.That(ws.Cell(2, 27).GetString(), Is.EqualTo("Pyl"));
    }

    // The stored value of a Select / MultiSelect answer is the option value ("vegetariánská"), the export shows the label.
    private void SetUpExportWithOptionAnswers(Guid appId)
    {
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateCampWithOrganizer());
        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(_campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CampApplication>
            {
                new CampApplication
                {
                    Id = appId, CampId = _campId, ParentId = _parentUserId,
                    Status = ApplicationStatus.Approved, CreatedAt = Now, UpdatedAt = Now,
                    Parent = new User { Id = _parentUserId, Email = "p@e.com", PasswordHash = "hash", Role = UserRole.Parent, CreatedAt = Now, UpdatedAt = Now }
                }
            });

        var dietId = Guid.NewGuid();
        var activitiesId = Guid.NewGuid();
        _customFieldRepositoryMock.Setup(x => x.GetByCampIdWithOptionsAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CustomField>
            {
                new CustomField
                {
                    Id = dietId, CampId = _campId, Label = "Strava", FieldType = CustomFieldType.Select, SortOrder = 1,
                    Options = [new CustomFieldOption { Value = "vegetariánská", Label = "Vegetariánská" }]
                },
                new CustomField
                {
                    Id = activitiesId, CampId = _campId, Label = "Aktivity", FieldType = CustomFieldType.MultiSelect, SortOrder = 2,
                    Options =
                    [
                        new CustomFieldOption { Value = "kanoistika", Label = "Kanoistika" },
                        new CustomFieldOption { Value = "horolezectví", Label = "Horolezectví" }
                    ]
                }
            });
        _customFieldValueRepositoryMock.Setup(x => x.GetByApplicationIdAsync(appId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CustomFieldValue>
            {
                new CustomFieldValue { ApplicationId = appId, CustomFieldId = dietId, StringValue = "vegetariánská" },
                // "smazaná" is an option the organizer has since removed: the stored value stays
                new CustomFieldValue { ApplicationId = appId, CustomFieldId = activitiesId, MultiSelectValues = new[] { "kanoistika", "smazaná", "horolezectví" } }
            });
    }

    [Test]
    public async Task ExportParticipantsCsvAsync_SelectAndMultiSelectFields_ShowOptionLabels()
    {
        SetUpExportWithOptionAnswers(Guid.NewGuid());

        var (csvData, _, _) = await _applicationService.ExportParticipantsCsvAsync(
            _campId, _organizerUserId, false, null, null, null, "createdAt");

        var csvString = System.Text.Encoding.UTF8.GetString(csvData!);
        Assert.That(csvString, Does.Contain("Vegetariánská"));
        Assert.That(csvString, Does.Not.Contain("vegetariánská"));
        Assert.That(csvString, Does.Contain("Kanoistika; smazaná; Horolezectví"));
    }

    [Test]
    public async Task ExportParticipantsExcelAsync_SelectAndMultiSelectFields_ShowOptionLabels()
    {
        SetUpExportWithOptionAnswers(Guid.NewGuid());

        var (excelData, _, _) = await _applicationService.ExportParticipantsExcelAsync(
            _campId, _organizerUserId, false, null, null, null, "createdAt");

        using var stream = new MemoryStream(excelData!);
        using var workbook = new ClosedXML.Excel.XLWorkbook(stream);
        var ws = workbook.Worksheets.First();
        Assert.That(ws.Cell(2, 27).GetString(), Is.EqualTo("Vegetariánská"));
        Assert.That(ws.Cell(2, 28).GetString(), Is.EqualTo("Kanoistika; smazaná; Horolezectví"));
    }

    [Test]
    public async Task ExportParticipantsExcelAsync_DateField_FormattedCorrectly()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var appId = Guid.NewGuid();
        var applications = new List<CampApplication>
        {
            new CampApplication { Id = appId, CampId = _campId, ParentId = _parentUserId, Status = ApplicationStatus.Approved,
                CreatedAt = new DateTime(2026, 1, 15, 10, 30, 0), UpdatedAt = Now,
                SubmittedAt = new DateTime(2026, 1, 14, 9, 0, 0),
                Parent = new User { Id = _parentUserId, Email = "p@e.com", PasswordHash = "hash", Role = UserRole.Parent, CreatedAt = Now, UpdatedAt = Now } }
        };

        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(
                _campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdAsync(appId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChildInfo { FirstName = "Jan", LastName = "N", DateOfBirth = new DateTime(2015, 3, 25), Gender = Gender.Male, ApplicationId = appId });

        // Act
        var (excelData, _, _) = await _applicationService.ExportParticipantsExcelAsync(
            _campId, _organizerUserId, false, null, null, null, "createdAt");

        // Assert
        using var stream = new MemoryStream(excelData!);
        using var workbook = new ClosedXML.Excel.XLWorkbook(stream);
        var ws = workbook.Worksheets.First();
        // Date of birth (col 3) should be a date value
        Assert.That(ws.Cell(2, 3).DataType, Is.EqualTo(ClosedXML.Excel.XLDataType.DateTime));
        Assert.That(ws.Cell(2, 3).Style.DateFormat.Format, Is.EqualTo("dd.MM.yyyy"));
        // SubmittedAt (col 10) should have datetime format
        Assert.That(ws.Cell(2, 10).DataType, Is.EqualTo(ClosedXML.Excel.XLDataType.DateTime));
        Assert.That(ws.Cell(2, 10).Style.DateFormat.Format, Is.EqualTo("dd.MM.yyyy HH:mm"));
    }

    [Test]
    public async Task ExportParticipantsExcelAsync_NumericAge_StoredAsNumber()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var appId = Guid.NewGuid();
        var applications = new List<CampApplication>
        {
            new CampApplication { Id = appId, CampId = _campId, ParentId = _parentUserId, Status = ApplicationStatus.New, CreatedAt = Now, UpdatedAt = Now,
                Parent = new User { Id = _parentUserId, Email = "p@e.com", PasswordHash = "hash", Role = UserRole.Parent, CreatedAt = Now, UpdatedAt = Now } }
        };

        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(
                _campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);

        _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdAsync(appId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChildInfo { FirstName = "Jan", LastName = "N", DateOfBirth = new DateTime(2015, 1, 1), Gender = Gender.Male, ApplicationId = appId });

        // Act
        var (excelData, _, _) = await _applicationService.ExportParticipantsExcelAsync(
            _campId, _organizerUserId, false, null, null, null, "createdAt");

        // Assert
        using var stream = new MemoryStream(excelData!);
        using var workbook = new ClosedXML.Excel.XLWorkbook(stream);
        var ws = workbook.Worksheets.First();
        // Age (col 4) is a number: born 1. 1. 2015, eleven at the camp start (TestEntities default 1. 7. 2026)
        Assert.That(ws.Cell(2, 4).DataType, Is.EqualTo(ClosedXML.Excel.XLDataType.Number));
        Assert.That(ws.Cell(2, 4).GetDouble(), Is.EqualTo(11));
    }

    // D-051: the age column of a one-day event (end = start) is the age on its only day, like any camp's first day.
    [TestCase("2015-07-01", 11, Description = "eleventh birthday on the event day")]
    [TestCase("2015-07-02", 10, Description = "eleventh birthday the day after")]
    public async Task ExportParticipantsExcelAsync_OneDayEvent_AgeOnTheEventDay(string dateOfBirth, int expectedAge)
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        camp.StartDate = new DateTime(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc);
        camp.EndDate = camp.StartDate;
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var appId = Guid.NewGuid();
        var applications = new List<CampApplication>
        {
            new CampApplication { Id = appId, CampId = _campId, ParentId = _parentUserId, Status = ApplicationStatus.New, CreatedAt = Now, UpdatedAt = Now,
                Parent = new User { Id = _parentUserId, Email = "p@e.com", PasswordHash = "hash", Role = UserRole.Parent, CreatedAt = Now, UpdatedAt = Now } }
        };
        _applicationRepositoryMock.Setup(x => x.GetAllByCampIdAsync(
                _campId, null, null, null, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(applications);
        _childInfoRepositoryMock.Setup(x => x.GetByApplicationIdAsync(appId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChildInfo { FirstName = "Jan", LastName = "N", DateOfBirth = DateTime.Parse(dateOfBirth, System.Globalization.CultureInfo.InvariantCulture), Gender = Gender.Male, ApplicationId = appId });

        // Act
        var (excelData, _, _) = await _applicationService.ExportParticipantsExcelAsync(
            _campId, _organizerUserId, false, null, null, null, "createdAt");

        // Assert
        using var stream = new MemoryStream(excelData!);
        using var workbook = new ClosedXML.Excel.XLWorkbook(stream);
        Assert.That(workbook.Worksheets.First().Cell(2, 4).GetDouble(), Is.EqualTo(expectedAge));
    }

    [Test]
    public async Task ExportParticipantsExcelAsync_InvalidStatusFilter_Returns400()
    {
        // Arrange
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        // Act
        var (excelData, error, statusCode) = await _applicationService.ExportParticipantsExcelAsync(
            _campId, _organizerUserId, false, "InvalidStatus", null, null, "createdAt");

        // Assert
        Assert.That(excelData, Is.Null);
        Assert.That(error, Is.EqualTo("Neplatná hodnota filtru stavu."));
        Assert.That(statusCode, Is.EqualTo(400));
    }

    // ===== Batch loading instead of N+1 (domain#24) =====

    [Test]
    public async Task ExportPrintFormsZipAsync_TooManyApplications_Returns400()
    {
        // Arrange: the whole ZIP is built in memory (~37 kB per PDF); the export is capped well above real camp sizes
        var camp = CreateCampWithOrganizer();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        var ids = Enumerable.Range(0, ParticipantExportService.MaxPrintFormsPerExport + 1).Select(_ => Guid.NewGuid()).ToList();

        // Act
        var (zip, error, statusCode) = await _applicationService.ExportPrintFormsZipAsync(_campId, _organizerUserId, false, ids);

        // Assert
        Assert.That(zip, Is.Null);
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo("Najednou lze exportovat nejvýše 1000 přihlášek. Vyberte méně přihlášek a export opakujte."));
        _applicationRepositoryMock.Verify(x => x.GetByIdsAndCampIdAsync(It.IsAny<List<Guid>>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
