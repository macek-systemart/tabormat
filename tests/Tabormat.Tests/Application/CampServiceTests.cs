using Tabormat.Application.Authorization;
using Tabormat.Application.Models;
using Tabormat.Shared.DTOs;
using Tabormat.Application.Demo;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.Enums;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Tabormat.Tests.Application;

[TestFixture]
public class CampServiceTests
{
    private Mock<ICampRepository> _campRepositoryMock = null!;
    private Mock<IOrganizerRepository> _organizerRepositoryMock = null!;
    private Mock<IApplicationRepository> _applicationRepositoryMock = null!;
    private Mock<IPdfGeneratorService> _pdfGeneratorServiceMock = null!;
    private Mock<IFileStorageService> _fileStorageServiceMock = null!;
    private Mock<IWaitlistService> _waitlistServiceMock = null!;
    private Mock<IDemoMode> _demoMock = null!;
    private Mock<ICustomFieldRepository> _customFieldRepositoryMock = null!;
    private CampService _campService = null!;

    // Manual registration toggle reads this clock; a past instant, so a service that read the real clock instead
    // would see every "future" schedule boundary below as already passed
    private static readonly DateTime Now = new(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc);
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(Now));

    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _organizerId = Guid.NewGuid();

    [SetUp]
    public void Setup()
    {
        _campRepositoryMock = new Mock<ICampRepository>();
        _organizerRepositoryMock = new Mock<IOrganizerRepository>();
        _applicationRepositoryMock = new Mock<IApplicationRepository>();
        _pdfGeneratorServiceMock = new Mock<IPdfGeneratorService>();
        _fileStorageServiceMock = new Mock<IFileStorageService>();
        _waitlistServiceMock = new Mock<IWaitlistService>();
        _demoMock = new Mock<IDemoMode>();
        _customFieldRepositoryMock = new Mock<ICustomFieldRepository>();
        // Batch stats delegate to the per-camp setups of each test (batch = union of single lookups)
        _campRepositoryMock.Setup(x => x.GetApplicationStatsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .Returns(async (List<Guid> ids, CancellationToken ct) =>
            {
                var result = new Dictionary<Guid, CampApplicationStats>();
                foreach (var id in ids)
                {
                    result[id] = new CampApplicationStats(
                        await _campRepositoryMock.Object.CountOccupiedPlacesAsync(id, ct),
                        await _applicationRepositoryMock.Object.CountByCampIdAndStatusAsync(id, ApplicationStatus.New, ct),
                        await _campRepositoryMock.Object.GetGenderBreakdownByCampIdAsync(id, ct) ?? new GenderBreakdownResponse(),
                        await _campRepositoryMock.Object.CountWaitingWithoutOfferAsync(id, ct));
                }
                return result;
            });
        _campService = new CampService(_campRepositoryMock.Object, _organizerRepositoryMock.Object, new RegistrationOpeningGuard(_organizerRepositoryMock.Object), _applicationRepositoryMock.Object, _pdfGeneratorServiceMock.Object, _fileStorageServiceMock.Object, _waitlistServiceMock.Object, _customFieldRepositoryMock.Object, _clock, _demoMock.Object);

        _organizerRepositoryMock.Setup(x => x.GetByUserIdAsync(_userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Organizer { Id = _organizerId, UserId = _userId, OrganizationName = "Test Org", ContactEmail = "org@test.com" });

        _campRepositoryMock.Setup(x => x.AddAsync(It.IsAny<Camp>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Camp c, CancellationToken _) => c);

        _campRepositoryMock.Setup(x => x.CountOccupiedPlacesAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(0);

        _campRepositoryMock.Setup(x => x.GetGenderBreakdownByCampIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Tabormat.Shared.DTOs.GenderBreakdownResponse());

        // Default GDPR setup: the organizer has a privacy policy and consent texts (the conditions of opening a registration)
        _organizerRepositoryMock.Setup(x => x.GetByIdWithLegalTextsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Organizer
            {
                Id = _organizerId,
                UserId = _userId,
                OrganizationName = "Test Org",
                ContactEmail = "org@test.com",
                PrivacyPolicy = new OrganizerPrivacyPolicy
                {
                    Id = Guid.NewGuid(),
                    OrganizerId = _organizerId,
                    Content = new string('x', 200),
                    Version = 1,
                    CreatedAt = Now,
                    UpdatedAt = Now
                },
                ConsentTexts = new OrganizerConsentTexts
                {
                    DataProcessingText = "Ukázkový text A (test).", DataProcessingVersion = 1,
                    PrivacyPolicyConsentText = "Ukázkový text B (test).", PrivacyPolicyConsentVersion = 1,
                    SelfDepartureText = "Ukázkový text C (test).", SelfDepartureVersion = 1,
                }
            });
    }

    private CreateCampRequest CreateValidRequest() => new()
    {
        Name = "Summer Camp 2026",
        StartDate = Now.AddMonths(3),
        EndDate = Now.AddMonths(3).AddDays(14),
        Capacity = 50,
        Price = 5000m,
        Currency = "CZK"
    };

    // D-050: the admin does not create camps in an organizer's name; the refusal comes before the missing profile (404).
    [Test]
    public async Task CreateCampAsync_Admin_IsRefusedAndStoresNothing()
    {
        var (response, error, statusCode) = await _campService.CreateCampAsync(Guid.NewGuid(), isAdmin: true, CreateValidRequest());

        Assert.That((response, error, statusCode), Is.EqualTo(((CreateCampResponse?)null, (string?)"Administrátor nemůže jednat za rodiče ani pořadatele.", 403)));
        _campRepositoryMock.Verify(x => x.AddAsync(It.IsAny<Camp>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // The camp is created closed for registration, for the caller's organizer, priced in CZK whatever the request says
    // and stamped with the server instant.
    [Test]
    public async Task CreateCampAsync_ValidRequest_StoresTheClosedCampForTheOrganizer()
    {
        // Arrange
        var request = CreateValidRequest();
        request.Currency = "EUR";
        request.Description = "A great camp";
        request.WebsiteUrl = "https://camp.com";
        request.Location = "Mountains";
        request.MinAge = 8;
        request.MaxAge = 14;
        request.RegistrationOpenFrom = Now.AddDays(1);
        request.RegistrationOpenTo = Now.AddMonths(2);
        Camp? capturedCamp = null;
        _campRepositoryMock.Setup(x => x.AddAsync(It.IsAny<Camp>(), It.IsAny<CancellationToken>()))
            .Callback<Camp, CancellationToken>((c, _) => capturedCamp = c)
            .ReturnsAsync((Camp c, CancellationToken _) => c);

        // Act
        var (response, error, statusCode) = await _campService.CreateCampAsync(_userId, isAdmin: false, request);

        // Assert
        Assert.That(statusCode, Is.EqualTo(201));
        Assert.That(error, Is.Null);
        Assert.Multiple(() =>
        {
            Assert.That(capturedCamp!.OrganizerId, Is.EqualTo(_organizerId));
            Assert.That(capturedCamp.IsRegistrationOpen, Is.False);
            Assert.That(capturedCamp.Name, Is.EqualTo("Summer Camp 2026"));
            Assert.That(capturedCamp.StartDate, Is.EqualTo(request.StartDate));
            Assert.That(capturedCamp.EndDate, Is.EqualTo(request.EndDate));
            Assert.That(capturedCamp.Capacity, Is.EqualTo(50));
            Assert.That(capturedCamp.Price, Is.EqualTo(5000m));
            Assert.That(capturedCamp.Currency, Is.EqualTo("CZK"), "currency is always CZK regardless of the request");
            Assert.That(capturedCamp.Description, Is.EqualTo("A great camp"));
            Assert.That(capturedCamp.WebsiteUrl, Is.EqualTo("https://camp.com"));
            Assert.That(capturedCamp.Location, Is.EqualTo("Mountains"));
            Assert.That(capturedCamp.MinAge, Is.EqualTo(8));
            Assert.That(capturedCamp.MaxAge, Is.EqualTo(14));
            Assert.That(capturedCamp.RegistrationOpenFrom, Is.EqualTo(Now.AddDays(1)));
            Assert.That(capturedCamp.RegistrationOpenTo, Is.EqualTo(Now.AddMonths(2)));
            Assert.That(capturedCamp.CreatedAt, Is.EqualTo(Now));
            Assert.That(capturedCamp.UpdatedAt, Is.EqualTo(Now));

            Assert.That(response!.CampId, Is.EqualTo(capturedCamp.Id));
            Assert.That(response.Name, Is.EqualTo("Summer Camp 2026"));
            Assert.That(response.Capacity, Is.EqualTo(50));
            Assert.That(response.Price, Is.EqualTo(5000m));
            Assert.That(response.Currency, Is.EqualTo("CZK"));
        });
        _campRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    // Inclusive bounds and half-open ranges are accepted and stored as sent. The registration schedule (B-014) needs the
    // closing after the opening and both in the future: a minute apart and a minute from now are the boundaries (they
    // used to be "equal" and "now").
    [TestCase(10, 10, null, null, TestName = "CreateCampAsync_MinAgeEqualToMaxAge_IsAccepted")]
    [TestCase(6, null, null, null, TestName = "CreateCampAsync_OnlyMinAge_IsAccepted")]
    [TestCase(null, null, 30 * 24 * 60, 30 * 24 * 60 + 1, TestName = "CreateCampAsync_RegistrationOpenToAMinuteAfterFrom_IsAccepted")]
    [TestCase(null, null, 1, null, TestName = "CreateCampAsync_OnlyRegistrationOpenFrom_IsAccepted")]
    public async Task CreateCampAsync_BoundaryRanges_AreStoredAsSent(int? minAge, int? maxAge, int? openFromMinutes, int? openToMinutes)
    {
        // Arrange
        var request = CreateValidRequest();
        request.MinAge = minAge;
        request.MaxAge = maxAge;
        request.RegistrationOpenFrom = openFromMinutes is { } from ? Now.AddMinutes(from) : null;
        request.RegistrationOpenTo = openToMinutes is { } to ? Now.AddMinutes(to) : null;
        Camp? capturedCamp = null;
        _campRepositoryMock.Setup(x => x.AddAsync(It.IsAny<Camp>(), It.IsAny<CancellationToken>()))
            .Callback<Camp, CancellationToken>((c, _) => capturedCamp = c)
            .ReturnsAsync((Camp c, CancellationToken _) => c);

        // Act
        var (_, error, statusCode) = await _campService.CreateCampAsync(_userId, isAdmin: false, request);

        // Assert
        Assert.That(statusCode, Is.EqualTo(201), error);
        Assert.That(capturedCamp!.MinAge, Is.EqualTo(minAge));
        Assert.That(capturedCamp.MaxAge, Is.EqualTo(maxAge));
        Assert.That(capturedCamp.RegistrationOpenFrom, Is.EqualTo(request.RegistrationOpenFrom));
        Assert.That(capturedCamp.RegistrationOpenTo, Is.EqualTo(request.RegistrationOpenTo));
    }

    [Test]
    public async Task UpdateCampAsync_AlwaysUsesCZK_EvenWhenRequestHasEUR()
    {
        // Arrange
        var camp = CreateExistingCamp();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        var request = CreateValidUpdateRequest();
        request.Currency = "EUR"; // Request says EUR, but system should hardcode CZK

        // Act
        var (response, error, statusCode) = await _campService.UpdateCampAsync(_campId, _userId, false, request);

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.Currency, Is.EqualTo("CZK"), "Currency should always be CZK regardless of request");
        Assert.That(camp.Currency, Is.EqualTo("CZK"), "Camp entity currency should be CZK");
    }

    [Test]
    public async Task CreateCampAsync_UserWithNoOrganizerProfile_Returns404()
    {
        // Arrange
        var userId = Guid.NewGuid();
        _organizerRepositoryMock.Setup(x => x.GetByUserIdAsync(userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Organizer?)null);
        var request = CreateValidRequest();

        // Act
        var (response, error, statusCode) = await _campService.CreateCampAsync(userId, isAdmin: false, request);

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Uživatel nemá profil pořadatele."));
        Assert.That(statusCode, Is.EqualTo(404));
        _campRepositoryMock.Verify(x => x.AddAsync(It.IsAny<Camp>(), It.IsAny<CancellationToken>()), Times.Never);
        _campRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // The start must be after the server instant: a start exactly now is already rejected.
    [TestCase(-24 * 60)]
    [TestCase(0)]
    public async Task CreateCampAsync_StartDateNotInFuture_Returns400(int startOffsetMinutes)
    {
        // Arrange
        var request = CreateValidRequest();
        request.StartDate = Now.AddMinutes(startOffsetMinutes);

        // Act
        var (response, error, statusCode) = await _campService.CreateCampAsync(_userId, isAdmin: false, request);

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Datum zahájení musí být v budoucnosti."));
        Assert.That(statusCode, Is.EqualTo(400));
    }

    [Test]
    public async Task CreateCampAsync_EndDateBeforeStartDate_Returns400()
    {
        // Arrange
        var request = CreateValidRequest();
        request.EndDate = request.StartDate.AddDays(-1);

        // Act
        var (response, error, statusCode) = await _campService.CreateCampAsync(_userId, isAdmin: false, request);

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Datum ukončení nesmí být před datem zahájení."));
        Assert.That(statusCode, Is.EqualTo(400));
    }

    // D-051: a one-day event ends on the day it starts, for every event type.
    [TestCase(EventType.Camp)]
    [TestCase(EventType.Training)]
    [TestCase(EventType.Other)]
    public async Task CreateCampAsync_EndDateEqualToStartDate_CreatesOneDayEvent(EventType eventType)
    {
        // Arrange
        var request = CreateValidRequest();
        request.EventType = eventType;
        request.EndDate = request.StartDate;
        Camp? saved = null;
        _campRepositoryMock.Setup(x => x.AddAsync(It.IsAny<Camp>(), It.IsAny<CancellationToken>()))
            .Callback<Camp, CancellationToken>((c, _) => saved = c)
            .ReturnsAsync((Camp c, CancellationToken _) => c);

        // Act
        var (response, error, statusCode) = await _campService.CreateCampAsync(_userId, isAdmin: false, request);

        // Assert
        Assert.That(error, Is.Null);
        Assert.That(statusCode, Is.EqualTo(201));
        Assert.That(response!.EndDate, Is.EqualTo(response.StartDate));
        Assert.That(saved!.EndDate, Is.EqualTo(saved.StartDate));
    }

    [Test]
    public async Task CreateCampAsync_MinAgeGreaterThanMaxAge_Returns400()
    {
        // Arrange
        var request = CreateValidRequest();
        request.MinAge = 15;
        request.MaxAge = 6;

        // Act
        var (response, error, statusCode) = await _campService.CreateCampAsync(_userId, isAdmin: false, request);

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Minimální věk musí být menší nebo roven maximálnímu věku."));
        Assert.That(statusCode, Is.EqualTo(400));
    }

    [Test]
    public async Task CreateCampAsync_RegistrationOpenFromAfterTo_Returns400()
    {
        // Arrange
        var request = CreateValidRequest();
        request.RegistrationOpenFrom = Now.AddMonths(2);
        request.RegistrationOpenTo = Now.AddMonths(1);

        // Act
        var (response, error, statusCode) = await _campService.CreateCampAsync(_userId, isAdmin: false, request);

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Uzavření registrace musí být později než její otevření."));
        Assert.That(statusCode, Is.EqualTo(400));
    }

    // B-014: the schedule of a new camp is checked by RegistrationScheduleRules (each rule: RegistrationScheduleRulesTests);
    // a refused schedule stores nothing.
    [TestCase(0, null, "Otevření registrace nesmí být v minulosti.", TestName = "CreateCampAsync_RegistrationOpenFromNow_Returns400")]
    [TestCase(null, -1, "Uzavření registrace nesmí být v minulosti.", TestName = "CreateCampAsync_RegistrationOpenToInThePast_Returns400")]
    [TestCase(60, 60, "Uzavření registrace musí být později než její otevření.", TestName = "CreateCampAsync_RegistrationOpenFromEqualToTo_Returns400")]
    public async Task CreateCampAsync_InvalidSchedule_Returns400AndStoresNothing(int? fromMinutes, int? toMinutes, string expected)
    {
        var request = CreateValidRequest();
        request.RegistrationOpenFrom = fromMinutes is { } from ? Now.AddMinutes(from) : null;
        request.RegistrationOpenTo = toMinutes is { } to ? Now.AddMinutes(to) : null;

        var (response, error, statusCode) = await _campService.CreateCampAsync(_userId, isAdmin: false, request);

        Assert.That((response, error, statusCode), Is.EqualTo(((CreateCampResponse?)null, (string?)expected, 400)));
        _campRepositoryMock.Verify(x => x.AddAsync(It.IsAny<Camp>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // The registration closes on the last day of the event at the latest, a Prague calendar day: the end date is
    // 15. 9. 2026 (CEST), so 23:59 Prague time (21:59 UTC) is the last minute and midnight after it is too late.
    [TestCase(21, 59, 201, TestName = "CreateCampAsync_RegistrationClosingOnTheLastDay_IsAccepted")]
    [TestCase(22, 1, 400, TestName = "CreateCampAsync_RegistrationClosingAfterTheLastDay_Returns400")]
    public async Task CreateCampAsync_RegistrationClosing_AtTheLatestOnTheLastDayOfTheEvent(int hourUtc, int minuteUtc, int expectedStatus)
    {
        var request = CreateValidRequest();
        request.EndDate = new DateTime(2026, 9, 15);
        request.RegistrationOpenTo = new DateTime(2026, 9, 15, hourUtc, minuteUtc, 0, DateTimeKind.Utc);

        var (_, error, statusCode) = await _campService.CreateCampAsync(_userId, isAdmin: false, request);

        Assert.That(statusCode, Is.EqualTo(expectedStatus), error);
        if (expectedStatus == 400)
            Assert.That(error, Is.EqualTo("Registrace se musí uzavřít nejpozději v poslední den akce."));
    }

    [Test]
    public async Task CreateCampAsync_OptionalFieldsNull_CreatesSuccessfully()
    {
        // Arrange
        var request = CreateValidRequest();
        request.Description = null;
        request.WebsiteUrl = null;
        request.Location = null;
        request.MinAge = null;
        request.MaxAge = null;
        request.RegistrationOpenFrom = null;
        request.RegistrationOpenTo = null;

        Camp? capturedCamp = null;
        _campRepositoryMock.Setup(x => x.AddAsync(It.IsAny<Camp>(), It.IsAny<CancellationToken>()))
            .Callback<Camp, CancellationToken>((c, _) => capturedCamp = c)
            .ReturnsAsync((Camp c, CancellationToken _) => c);

        // Act
        var (response, error, statusCode) = await _campService.CreateCampAsync(_userId, isAdmin: false, request);

        // Assert
        Assert.That(statusCode, Is.EqualTo(201));
        Assert.That(capturedCamp, Is.Not.Null);
        Assert.That(capturedCamp!.Description, Is.Null);
        Assert.That(capturedCamp.WebsiteUrl, Is.Null);
        Assert.That(capturedCamp.Location, Is.Null);
        Assert.That(capturedCamp.MinAge, Is.Null);
        Assert.That(capturedCamp.MaxAge, Is.Null);
        Assert.That(capturedCamp.RegistrationOpenFrom, Is.Null);
        Assert.That(capturedCamp.RegistrationOpenTo, Is.Null);
    }

    // --- UpdateCampAsync Tests ---

    private readonly Guid _campId = Guid.NewGuid();

    private Camp CreateExistingCamp() => new()
    {
        Id = _campId,
        OrganizerId = _organizerId,
        Name = "Old Camp Name",
        StartDate = Now.AddMonths(3),
        EndDate = Now.AddMonths(3).AddDays(14),
        Capacity = 30,
        Price = 3000m,
        Currency = "CZK",
        IsRegistrationOpen = false,
        CreatedAt = Now.AddDays(-10),
        UpdatedAt = Now.AddDays(-10),
        Organizer = new Organizer { Id = _organizerId, UserId = _userId, OrganizationName = "Test Org", ContactEmail = "org@test.com" }
    };

    private UpdateCampRequest CreateValidUpdateRequest() => new()
    {
        Name = "Updated Camp Name",
        StartDate = Now.AddMonths(4),
        EndDate = Now.AddMonths(4).AddDays(14),
        Capacity = 60,
        Price = 6000m,
        Currency = "CZK"
    };

    [Test]
    public async Task UpdateCampAsync_ValidData_Returns200WithUpdatedCamp()
    {
        // Arrange
        var camp = CreateExistingCamp();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        var request = CreateValidUpdateRequest();

        // Act
        var (response, error, statusCode) = await _campService.UpdateCampAsync(_campId, _userId, false, request);

        // Assert
        Assert.That(response, Is.Not.Null);
        Assert.That(error, Is.Null);
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.CampId, Is.EqualTo(_campId));
        Assert.That(response.Name, Is.EqualTo("Updated Camp Name"));
        Assert.That(response.Capacity, Is.EqualTo(60));
        Assert.That(response.Price, Is.EqualTo(6000m));
        Assert.That(response.Currency, Is.EqualTo("CZK"));
        _campRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    // D-129: a raised capacity frees places, so the organizer is told when somebody waits; the same or a lower one frees nothing.
    [TestCase(60, true)]
    [TestCase(31, true)]
    [TestCase(30, false)]
    [TestCase(10, false)]
    public async Task UpdateCampAsync_CapacityChange_NotifiesAboutFreePlacesOnlyWhenRaised(int newCapacity, bool notified)
    {
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateExistingCamp());
        var request = CreateValidUpdateRequest();
        request.Capacity = newCapacity;

        var (_, _, statusCode) = await _campService.UpdateCampAsync(_campId, _userId, false, request);

        Assert.That(statusCode, Is.EqualTo(200));
        _waitlistServiceMock.Verify(x => x.NotifyFreePlaceAsync(_campId, It.IsAny<CancellationToken>()), notified ? Times.Once() : Times.Never());
    }

    [Test]
    public async Task UpdateCampAsync_CampNotFound_Returns404()
    {
        // Arrange
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Camp?)null);
        var request = CreateValidUpdateRequest();

        // Act
        var (response, error, statusCode) = await _campService.UpdateCampAsync(_campId, _userId, false, request);

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Akce nenalezena."));
        Assert.That(statusCode, Is.EqualTo(404));
        _campRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task UpdateCampAsync_NonOwner_Returns403()
    {
        // Arrange
        var camp = CreateExistingCamp();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        var nonOwnerId = Guid.NewGuid();
        var request = CreateValidUpdateRequest();

        // Act
        var (response, error, statusCode) = await _campService.UpdateCampAsync(_campId, nonOwnerId, false, request);

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Přístup odepřen."));
        Assert.That(statusCode, Is.EqualTo(403));
        _campRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task UpdateCampAsync_Admin_IsRefusedAndChangesNothing()
    {
        // Arrange
        var camp = CreateExistingCamp();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        var nonOwnerId = Guid.NewGuid();
        var request = CreateValidUpdateRequest();

        // Act
        var (response, error, statusCode) = await _campService.UpdateCampAsync(_campId, nonOwnerId, true, request);

        // Assert: D-050, the admin does not edit an organizer's camp.
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(ResourceAccess.AdminCannotAct));
        Assert.That(statusCode, Is.EqualTo(403));
        Assert.That(camp.Name, Is.Not.EqualTo("Updated Camp Name"));
        _campRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task UpdateCampAsync_EndDateBeforeStartDate_Returns400()
    {
        // Arrange
        var camp = CreateExistingCamp();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        var request = CreateValidUpdateRequest();
        request.EndDate = request.StartDate.AddDays(-1);

        // Act
        var (response, error, statusCode) = await _campService.UpdateCampAsync(_campId, _userId, false, request);

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Datum ukončení nesmí být před datem zahájení."));
        Assert.That(statusCode, Is.EqualTo(400));
    }

    // D-051: an event can be changed to a one-day event.
    [Test]
    public async Task UpdateCampAsync_EndDateEqualToStartDate_SavesOneDayEvent()
    {
        // Arrange
        var camp = CreateExistingCamp();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        var request = CreateValidUpdateRequest();
        request.EndDate = request.StartDate;

        // Act
        var (response, error, statusCode) = await _campService.UpdateCampAsync(_campId, _userId, false, request);

        // Assert
        Assert.That(error, Is.Null);
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.EndDate, Is.EqualTo(response.StartDate));
        Assert.That(camp.EndDate, Is.EqualTo(camp.StartDate));
        _campRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task UpdateCampAsync_MinAgeGreaterThanMaxAge_Returns400()
    {
        // Arrange
        var camp = CreateExistingCamp();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        var request = CreateValidUpdateRequest();
        request.MinAge = 15;
        request.MaxAge = 6;

        // Act
        var (response, error, statusCode) = await _campService.UpdateCampAsync(_campId, _userId, false, request);

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Minimální věk musí být menší nebo roven maximálnímu věku."));
        Assert.That(statusCode, Is.EqualTo(400));
    }

    [Test]
    public async Task UpdateCampAsync_RegistrationOpenFromAfterTo_Returns400()
    {
        // Arrange
        var camp = CreateExistingCamp();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        var request = CreateValidUpdateRequest();
        request.RegistrationOpenFrom = Now.AddMonths(2);
        request.RegistrationOpenTo = Now.AddMonths(1);

        // Act
        var (response, error, statusCode) = await _campService.UpdateCampAsync(_campId, _userId, false, request);

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Uzavření registrace musí být později než její otevření."));
        Assert.That(statusCode, Is.EqualTo(400));
    }

    // B-014: the schedule already ran (the opening passed and the scheduler opened the registration). The edit form sends
    // the stored times back unchanged; that must save, while a time the organizer changes must be in the future.
    [Test]
    public async Task UpdateCampAsync_PassedOpeningKeptAsStored_IsAccepted()
    {
        var camp = CreateExistingCamp();
        camp.RegistrationOpenFrom = Now.AddDays(-3);
        camp.RegistrationOpenTo = Now.AddDays(20);
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(camp);
        var request = CreateValidUpdateRequest();
        request.RegistrationOpenFrom = Now.AddDays(-3);
        request.RegistrationOpenTo = Now.AddDays(20);

        var (_, error, statusCode) = await _campService.UpdateCampAsync(_campId, _userId, false, request);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(camp.RegistrationOpenFrom, Is.EqualTo(Now.AddDays(-3)));
    }

    [Test]
    public async Task UpdateCampAsync_PassedOpeningMovedToAnotherPastTime_Returns400AndKeepsTheCamp()
    {
        var camp = CreateExistingCamp();
        camp.RegistrationOpenFrom = Now.AddDays(-3);
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(camp);
        var request = CreateValidUpdateRequest();
        request.RegistrationOpenFrom = Now.AddDays(-2);

        var (_, error, statusCode) = await _campService.UpdateCampAsync(_campId, _userId, false, request);

        Assert.That((error, statusCode), Is.EqualTo(((string?)"Otevření registrace nesmí být v minulosti.", 400)));
        Assert.That(camp.RegistrationOpenFrom, Is.EqualTo(Now.AddDays(-3)));
        Assert.That(camp.Name, Is.EqualTo("Old Camp Name"), "nothing of the refused edit is applied");
        _campRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task UpdateCampAsync_ClearingAPassedSchedule_IsAccepted()
    {
        var camp = CreateExistingCamp();
        camp.RegistrationOpenFrom = Now.AddDays(-3);
        camp.RegistrationOpenTo = Now.AddDays(-1);
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(camp);
        var request = CreateValidUpdateRequest();

        var (_, error, statusCode) = await _campService.UpdateCampAsync(_campId, _userId, false, request);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That((camp.RegistrationOpenFrom, camp.RegistrationOpenTo), Is.EqualTo(((DateTime?)null, (DateTime?)null)));
    }

    [Test]
    public async Task UpdateCampAsync_UpdatesAllFields()
    {
        // Arrange
        var camp = CreateExistingCamp();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        var request = CreateValidUpdateRequest();
        request.Description = "New description";
        request.WebsiteUrl = "https://newcamp.com";
        request.Location = "Beach";
        request.MinAge = 5;
        request.MaxAge = 12;
        request.RegistrationOpenFrom = Now.AddDays(1);
        request.RegistrationOpenTo = Now.AddMonths(2);

        // Act
        await _campService.UpdateCampAsync(_campId, _userId, false, request);

        // Assert
        Assert.That(camp.Name, Is.EqualTo("Updated Camp Name"));
        Assert.That(camp.Capacity, Is.EqualTo(60));
        Assert.That(camp.Price, Is.EqualTo(6000m));
        Assert.That(camp.Currency, Is.EqualTo("CZK"));
        Assert.That(camp.Description, Is.EqualTo("New description"));
        Assert.That(camp.WebsiteUrl, Is.EqualTo("https://newcamp.com"));
        Assert.That(camp.Location, Is.EqualTo("Beach"));
        Assert.That(camp.MinAge, Is.EqualTo(5));
        Assert.That(camp.MaxAge, Is.EqualTo(12));
        Assert.That(camp.RegistrationOpenFrom, Is.EqualTo(request.RegistrationOpenFrom));
        Assert.That(camp.RegistrationOpenTo, Is.EqualTo(request.RegistrationOpenTo));
    }

    [Test]
    public async Task UpdateCampAsync_UpdatesUpdatedAtTimestamp()
    {
        // Arrange
        var camp = CreateExistingCamp();
        var originalUpdatedAt = camp.UpdatedAt;
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        var request = CreateValidUpdateRequest();

        // Act
        await _campService.UpdateCampAsync(_campId, _userId, false, request);

        // Assert
        Assert.That(camp.UpdatedAt, Is.EqualTo(Now));
        Assert.That(camp.UpdatedAt, Is.Not.EqualTo(originalUpdatedAt));
    }

    [Test]
    public async Task UpdateCampAsync_DoesNotChangeCreatedAt()
    {
        // Arrange
        var camp = CreateExistingCamp();
        var originalCreatedAt = camp.CreatedAt;
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        var request = CreateValidUpdateRequest();

        // Act
        await _campService.UpdateCampAsync(_campId, _userId, false, request);

        // Assert
        Assert.That(camp.CreatedAt, Is.EqualTo(originalCreatedAt));
    }

    [Test]
    public async Task UpdateCampAsync_ResponseMapsAllFieldsCorrectly()
    {
        // Arrange
        var camp = CreateExistingCamp();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        var request = CreateValidUpdateRequest();
        request.Description = "Desc";
        request.WebsiteUrl = "https://camp.cz";
        request.Location = "Forest";
        request.MinAge = 7;
        request.MaxAge = 16;
        request.RegistrationOpenFrom = Now.AddDays(1);
        request.RegistrationOpenTo = Now.AddMonths(1);

        // Act
        var (response, _, _) = await _campService.UpdateCampAsync(_campId, _userId, false, request);

        // Assert
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.CampId, Is.EqualTo(_campId));
        Assert.That(response.Name, Is.EqualTo(request.Name));
        Assert.That(response.StartDate, Is.EqualTo(request.StartDate));
        Assert.That(response.EndDate, Is.EqualTo(request.EndDate));
        Assert.That(response.Capacity, Is.EqualTo(request.Capacity));
        Assert.That(response.Price, Is.EqualTo(request.Price));
        Assert.That(response.Currency, Is.EqualTo(request.Currency));
        Assert.That(response.Description, Is.EqualTo("Desc"));
        Assert.That(response.WebsiteUrl, Is.EqualTo("https://camp.cz"));
        Assert.That(response.Location, Is.EqualTo("Forest"));
        Assert.That(response.MinAge, Is.EqualTo(7));
        Assert.That(response.MaxAge, Is.EqualTo(16));
        Assert.That(response.RegistrationOpenFrom, Is.EqualTo(request.RegistrationOpenFrom));
        Assert.That(response.RegistrationOpenTo, Is.EqualTo(request.RegistrationOpenTo));
    }

    [Test]
    public async Task UpdateCampAsync_OptionalFieldsNull_UpdatesSuccessfully()
    {
        // Arrange
        var camp = CreateExistingCamp();
        camp.Description = "Old desc";
        camp.WebsiteUrl = "https://old.com";
        camp.Location = "Old location";
        camp.MinAge = 6;
        camp.MaxAge = 14;
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        var request = CreateValidUpdateRequest();
        request.Description = null;
        request.WebsiteUrl = null;
        request.Location = null;
        request.MinAge = null;
        request.MaxAge = null;
        request.RegistrationOpenFrom = null;
        request.RegistrationOpenTo = null;

        // Act
        var (response, error, statusCode) = await _campService.UpdateCampAsync(_campId, _userId, false, request);

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(camp.Description, Is.Null);
        Assert.That(camp.WebsiteUrl, Is.Null);
        Assert.That(camp.Location, Is.Null);
        Assert.That(camp.MinAge, Is.Null);
        Assert.That(camp.MaxAge, Is.Null);
        Assert.That(camp.RegistrationOpenFrom, Is.Null);
        Assert.That(camp.RegistrationOpenTo, Is.Null);
    }

    // --- ToggleRegistrationAsync Tests ---

    [Test]
    public async Task ToggleRegistrationAsync_OpenRegistration_Returns200WithOpenState()
    {
        // Arrange
        var camp = CreateExistingCamp();
        camp.IsRegistrationOpen = false;
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        var request = new ToggleRegistrationRequest { IsOpen = true };

        // Act
        var (response, error, statusCode) = await _campService.ToggleRegistrationAsync(_campId, _userId, false, request);

        // Assert
        Assert.That(response, Is.Not.Null);
        Assert.That(error, Is.Null);
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.CampId, Is.EqualTo(_campId));
        Assert.That(response.IsRegistrationOpen, Is.True);
        _campRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task ToggleRegistrationAsync_CloseRegistration_Returns200WithClosedState()
    {
        // Arrange
        var camp = CreateExistingCamp();
        camp.IsRegistrationOpen = true;
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        var request = new ToggleRegistrationRequest { IsOpen = false };

        // Act
        var (response, error, statusCode) = await _campService.ToggleRegistrationAsync(_campId, _userId, false, request);

        // Assert
        Assert.That(response, Is.Not.Null);
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.IsRegistrationOpen, Is.False);
    }

    [Test]
    public async Task ToggleRegistrationAsync_Close_ClearsAlreadyPassedScheduledOpening()
    {
        // Arrange (domain#3): the scheduler must not reopen a registration the organizer closed manually
        var camp = CreateExistingCamp();
        camp.IsRegistrationOpen = true;
        camp.RegistrationOpenFrom = Now.AddDays(-2);
        camp.RegistrationOpenTo = Now.AddDays(20);
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        // Act
        var (_, _, statusCode) = await _campService.ToggleRegistrationAsync(_campId, _userId, false, new ToggleRegistrationRequest { IsOpen = false });

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(camp.RegistrationOpenFrom, Is.Null);
        Assert.That(camp.RegistrationOpenTo, Is.Not.Null);
    }

    [Test]
    public async Task ToggleRegistrationAsync_Close_KeepsFutureScheduledOpening()
    {
        // Arrange
        var camp = CreateExistingCamp();
        camp.IsRegistrationOpen = true;
        var futureOpening = Now.AddDays(5);
        camp.RegistrationOpenFrom = futureOpening;
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        // Act
        await _campService.ToggleRegistrationAsync(_campId, _userId, false, new ToggleRegistrationRequest { IsOpen = false });

        // Assert
        Assert.That(camp.RegistrationOpenFrom, Is.EqualTo(futureOpening));
    }

    [Test]
    public async Task ToggleRegistrationAsync_Open_ClearsAlreadyPassedScheduledClosing()
    {
        // Arrange (domain#3): the scheduler must not close a registration the organizer opened manually after the
        // scheduled closing had passed
        var camp = CreateExistingCamp();
        camp.IsRegistrationOpen = false;
        camp.RegistrationOpenFrom = Now.AddDays(-20);
        camp.RegistrationOpenTo = Now.AddMinutes(-1);
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        // Act
        var (_, _, statusCode) = await _campService.ToggleRegistrationAsync(_campId, _userId, false, new ToggleRegistrationRequest { IsOpen = true });

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(camp.IsRegistrationOpen, Is.True);
        Assert.That(camp.RegistrationOpenTo, Is.Null);
        Assert.That(camp.RegistrationOpenFrom, Is.EqualTo(Now.AddDays(-20)));
        _campRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task ToggleRegistrationAsync_Open_KeepsFutureScheduledClosing()
    {
        // Arrange
        var camp = CreateExistingCamp();
        camp.IsRegistrationOpen = false;
        var futureClosing = Now.AddMinutes(1);
        camp.RegistrationOpenTo = futureClosing;
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        // Act
        await _campService.ToggleRegistrationAsync(_campId, _userId, false, new ToggleRegistrationRequest { IsOpen = true });

        // Assert
        Assert.That(camp.IsRegistrationOpen, Is.True);
        Assert.That(camp.RegistrationOpenTo, Is.EqualTo(futureClosing));
    }

    [Test]
    public async Task ToggleRegistrationAsync_CampNotFound_Returns404()
    {
        // Arrange
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Camp?)null);
        var request = new ToggleRegistrationRequest { IsOpen = true };

        // Act
        var (response, error, statusCode) = await _campService.ToggleRegistrationAsync(_campId, _userId, false, request);

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Akce nenalezena."));
        Assert.That(statusCode, Is.EqualTo(404));
        _campRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task ToggleRegistrationAsync_NonOwner_Returns403()
    {
        // Arrange
        var camp = CreateExistingCamp();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        var nonOwnerId = Guid.NewGuid();
        var request = new ToggleRegistrationRequest { IsOpen = true };

        // Act
        var (response, error, statusCode) = await _campService.ToggleRegistrationAsync(_campId, nonOwnerId, false, request);

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Přístup odepřen."));
        Assert.That(statusCode, Is.EqualTo(403));
        _campRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task ToggleRegistrationAsync_Admin_IsRefusedAndKeepsItClosed()
    {
        // Arrange
        var camp = CreateExistingCamp();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        var nonOwnerId = Guid.NewGuid();
        var request = new ToggleRegistrationRequest { IsOpen = true };

        // Act
        var (response, error, statusCode) = await _campService.ToggleRegistrationAsync(_campId, nonOwnerId, true, request);

        // Assert: D-050, the admin does not open an organizer's registration.
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(ResourceAccess.AdminCannotAct));
        Assert.That(statusCode, Is.EqualTo(403));
        Assert.That(camp.IsRegistrationOpen, Is.False);
        _campRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task ToggleRegistrationAsync_UpdatesIsRegistrationOpenField()
    {
        // Arrange
        var camp = CreateExistingCamp();
        camp.IsRegistrationOpen = false;
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        var request = new ToggleRegistrationRequest { IsOpen = true };

        // Act
        await _campService.ToggleRegistrationAsync(_campId, _userId, false, request);

        // Assert
        Assert.That(camp.IsRegistrationOpen, Is.True);
    }

    [Test]
    public async Task ToggleRegistrationAsync_UpdatesUpdatedAtTimestamp()
    {
        // Arrange
        var camp = CreateExistingCamp();
        var originalUpdatedAt = camp.UpdatedAt;
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        var request = new ToggleRegistrationRequest { IsOpen = true };

        // Act
        await _campService.ToggleRegistrationAsync(_campId, _userId, false, request);

        // Assert
        Assert.That(camp.UpdatedAt, Is.EqualTo(Now));
        Assert.That(camp.UpdatedAt, Is.Not.EqualTo(originalUpdatedAt));
    }

    [Test]
    public async Task ToggleRegistrationAsync_OpenWithTheGuardSatisfied_Returns200()
    {
        // Arrange
        var camp = CreateExistingCamp();
        camp.IsRegistrationOpen = false;
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        var request = new ToggleRegistrationRequest { IsOpen = true };

        // Act
        var (response, error, statusCode) = await _campService.ToggleRegistrationAsync(_campId, _userId, false, request);

        // Assert
        Assert.That(response, Is.Not.Null);
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.IsRegistrationOpen, Is.True);
        Assert.That(camp.IsRegistrationOpen, Is.True);
        _campRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task ToggleRegistrationAsync_GuardRefusesOpening_PropagatesErrorAndSavesNothing()
    {
        // Arrange
        var camp = CreateExistingCamp();
        camp.IsRegistrationOpen = false;
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        _organizerRepositoryMock.Setup(x => x.GetByIdWithLegalTextsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Organizer { Id = _organizerId, UserId = _userId, PrivacyPolicy = null });
        var request = new ToggleRegistrationRequest { IsOpen = true };

        // Act
        var (response, error, statusCode) = await _campService.ToggleRegistrationAsync(_campId, _userId, false, request);

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Před otevřením registrace musíte vyplnit zásady ochrany osobních údajů. Přejděte do sekce Ochrana osobních údajů."));
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(camp.IsRegistrationOpen, Is.False);
        _campRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // --- GetCampDetailAsync Tests ---

    [Test]
    public async Task GetCampDetailAsync_NonExistingCamp_Returns404()
    {
        // Arrange
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Camp?)null);

        // Act
        var (response, error, statusCode) = await _campService.GetCampDetailAsync(_campId, _userId, false);

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Akce nenalezena."));
        Assert.That(statusCode, Is.EqualTo(404));
    }

    [Test]
    public async Task GetCampDetailAsync_OwnerSeesExtendedData()
    {
        // Arrange
        var camp = CreateExistingCamp();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        // Act
        var (response, error, statusCode) = await _campService.GetCampDetailAsync(_campId, _userId, false);

        // Assert
        Assert.That(response, Is.Not.Null);
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.TotalApplications, Is.Not.Null);
        Assert.That(response.TotalApplications, Is.EqualTo(0));
    }

    // B-081: anyone (also a visitor) learns which optional wizard steps the camp has.
    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    [TestCase(true, true)]
    public async Task GetCampDetailAsync_Anonymous_SaysWhichWizardStepsTheCampHas(bool hasCustomFields, bool hasDocuments)
    {
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateExistingCamp());
        _campRepositoryMock.Setup(x => x.GetApplicationStepsAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((hasCustomFields, hasDocuments));

        var (response, _, statusCode) = await _campService.GetCampDetailAsync(_campId, userId: null, isAdmin: false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That((response!.HasCustomFields, response.HasRequiredDocuments), Is.EqualTo((hasCustomFields, hasDocuments)));
    }

    [Test]
    public async Task GetCampDetailAsync_AdminSeesExtendedData()
    {
        // Arrange
        var camp = CreateExistingCamp();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        var nonOwnerId = Guid.NewGuid();

        // Act
        var (response, error, statusCode) = await _campService.GetCampDetailAsync(_campId, nonOwnerId, true);

        // Assert
        Assert.That(response, Is.Not.Null);
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.TotalApplications, Is.Not.Null);
        Assert.That(response.TotalApplications, Is.EqualTo(0));
    }

    [Test]
    public async Task GetCampDetailAsync_NonOwnerNonAdmin_DoesNotSeeExtendedData()
    {
        // Arrange
        var camp = CreateExistingCamp();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        var nonOwnerId = Guid.NewGuid();

        // Act
        var (response, error, statusCode) = await _campService.GetCampDetailAsync(_campId, nonOwnerId, false);

        // Assert
        Assert.That(response, Is.Not.Null);
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.TotalApplications, Is.Null);
    }

    [Test]
    public async Task GetCampDetailAsync_NonOwnerCanAccessPublicData()
    {
        // Arrange
        var camp = CreateExistingCamp();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        var nonOwnerId = Guid.NewGuid();

        // Act
        var (response, error, statusCode) = await _campService.GetCampDetailAsync(_campId, nonOwnerId, false);

        // Assert
        Assert.That(response, Is.Not.Null);
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Id, Is.EqualTo(_campId));
        Assert.That(response.Name, Is.EqualTo("Old Camp Name"));
        Assert.That(response.Capacity, Is.EqualTo(30));
        Assert.That(response.Price, Is.EqualTo(3000m));
    }

    // B-020: the public detail names the organizer and what it already publishes (the profile's contact e-mail and web;
    // never the phone), and with ShowCapacity the free places the catalog shows.
    [Test]
    public async Task GetCampDetailAsync_Public_NamesTheOrganizerAndItsContact()
    {
        var camp = CreateExistingCamp();
        camp.Organizer.OrganizationName = "Tábory u Vody z.s.";
        camp.Organizer.ContactEmail = " info@tabory-u-vody.cz ";
        camp.Organizer.ContactPhone = "+420 777 111 222";
        camp.Organizer.Website = "https://tabory-u-vody.cz";
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var (response, _, statusCode) = await _campService.GetCampDetailAsync(_campId, null, false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.Multiple(() =>
        {
            Assert.That(response!.OrganizerName, Is.EqualTo("Tábory u Vody z.s."));
            Assert.That(response.OrganizerContactEmail, Is.EqualTo("info@tabory-u-vody.cz"));
            Assert.That(response.OrganizerWebsite, Is.EqualTo("https://tabory-u-vody.cz"));
        });
    }

    [Test]
    public async Task GetCampDetailAsync_Public_OrganizerWithoutWeb_LeavesItEmpty()
    {
        var camp = CreateExistingCamp();
        camp.Organizer.Website = "  ";
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var (response, _, _) = await _campService.GetCampDetailAsync(_campId, null, false);

        Assert.That(response!.OrganizerWebsite, Is.Null);
    }

    [TestCase(true, 12, 30, 18)]
    [TestCase(true, 30, 30, 0)]
    [TestCase(true, 31, 30, 0)]
    [TestCase(false, 12, 30, null)]
    public async Task GetCampDetailAsync_Public_FreePlacesOnlyWhenTheOrganizerShowsTheCapacity(
        bool showCapacity, int occupied, int capacity, int? expectedFree)
    {
        var camp = CreateExistingCamp();
        camp.Capacity = capacity;
        camp.ShowCapacity = showCapacity;
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        _campRepositoryMock.Setup(x => x.CountOccupiedPlacesAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(occupied);

        var (response, _, _) = await _campService.GetCampDetailAsync(_campId, Guid.NewGuid(), false);

        Assert.That(response!.FreePlaces, Is.EqualTo(expectedFree));
    }

    // Audit P5: the public detail said "Registrace otevřena" for a camp whose places were all taken. IsFull comes from
    // the same count the submit checks and is public whatever ShowCapacity says about the numbers (D-046).
    [TestCase(29, 30, false, false)]
    [TestCase(30, 30, false, true)]
    [TestCase(31, 30, false, true)]
    [TestCase(30, 30, true, true)]
    public async Task GetCampDetailAsync_NonOwner_ReportsIsFullFromTheOccupiedPlaces(int occupied, int capacity, bool showCapacity, bool expectedFull)
    {
        var camp = CreateExistingCamp();
        camp.Capacity = capacity;
        camp.ShowCapacity = showCapacity;
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        _campRepositoryMock.Setup(x => x.CountOccupiedPlacesAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(occupied);

        var (response, _, statusCode) = await _campService.GetCampDetailAsync(_campId, Guid.NewGuid(), false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.IsFull, Is.EqualTo(expectedFull));
        Assert.That(response.TotalApplications, Is.Null, "the number of applications stays private to the owner and admin");
    }

    [Test]
    public async Task GetCampDetailAsync_Owner_SeesIsFullAndTheCountFromOneQuery()
    {
        var camp = CreateExistingCamp();
        camp.Capacity = 5;
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        _campRepositoryMock.Setup(x => x.CountOccupiedPlacesAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(5);

        var (response, _, _) = await _campService.GetCampDetailAsync(_campId, _userId, false);

        Assert.That(response!.IsFull, Is.True);
        Assert.That(response.TotalApplications, Is.EqualTo(5));
        _campRepositoryMock.Verify(x => x.CountOccupiedPlacesAsync(_campId, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task GetCampDetailAsync_MapsAllPublicFields()
    {
        // Arrange
        var camp = CreateExistingCamp();
        camp.Description = "Desc";
        camp.WebsiteUrl = "https://web.com";
        camp.PhotoPath = "photos/test.jpg";
        camp.Location = "Mountain";
        camp.MinAge = 8;
        camp.MaxAge = 14;
        camp.IsRegistrationOpen = true;
        camp.RegistrationOpenFrom = new DateTime(2026, 3, 1);
        camp.RegistrationOpenTo = new DateTime(2026, 5, 1);
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        // Act
        var (response, _, _) = await _campService.GetCampDetailAsync(_campId, _userId, false);

        // Assert
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.Id, Is.EqualTo(camp.Id));
        Assert.That(response.Name, Is.EqualTo(camp.Name));
        Assert.That(response.EventType, Is.EqualTo(camp.EventType));
        Assert.That(response.StartDate, Is.EqualTo(camp.StartDate));
        Assert.That(response.EndDate, Is.EqualTo(camp.EndDate));
        Assert.That(response.Capacity, Is.EqualTo(camp.Capacity));
        Assert.That(response.Price, Is.EqualTo(camp.Price));
        Assert.That(response.Currency, Is.EqualTo(camp.Currency));
        Assert.That(response.Description, Is.EqualTo("Desc"));
        Assert.That(response.WebsiteUrl, Is.EqualTo("https://web.com"));
        Assert.That(response.PhotoUrl, Is.EqualTo($"/api/camps/{camp.Id}/photo"));
        Assert.That(response.Location, Is.EqualTo("Mountain"));
        Assert.That(response.MinAge, Is.EqualTo(8));
        Assert.That(response.MaxAge, Is.EqualTo(14));
        Assert.That(response.IsRegistrationOpen, Is.True);
        Assert.That(response.RequireBirthNumber, Is.True);
        Assert.That(response.RegistrationOpenFrom, Is.EqualTo(new DateTime(2026, 3, 1)));
        Assert.That(response.RegistrationOpenTo, Is.EqualTo(new DateTime(2026, 5, 1)));
        Assert.That(response.CreatedAt, Is.EqualTo(camp.CreatedAt));
        Assert.That(response.UpdatedAt, Is.EqualTo(camp.UpdatedAt));
        Assert.That(response.OrganizerId, Is.EqualTo(camp.OrganizerId));
    }

    [Test]
    public async Task GetCampDetailAsync_OptionalFieldsNull_ReturnsNulls()
    {
        // Arrange
        var camp = CreateExistingCamp();
        camp.Description = null;
        camp.WebsiteUrl = null;
        camp.PhotoPath = null;
        camp.Location = null;
        camp.MinAge = null;
        camp.MaxAge = null;
        camp.RegistrationOpenFrom = null;
        camp.RegistrationOpenTo = null;
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        // Act
        var (response, _, _) = await _campService.GetCampDetailAsync(_campId, _userId, false);

        // Assert
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.Description, Is.Null);
        Assert.That(response.WebsiteUrl, Is.Null);
        Assert.That(response.PhotoUrl, Is.Null);
        Assert.That(response.Location, Is.Null);
        Assert.That(response.MinAge, Is.Null);
        Assert.That(response.MaxAge, Is.Null);
        Assert.That(response.RegistrationOpenFrom, Is.Null);
        Assert.That(response.RegistrationOpenTo, Is.Null);
    }

    [Test]
    public async Task GetCampDetailAsync_WithPhotoPath_ReturnsPhotoUrl()
    {
        // Arrange
        var camp = CreateExistingCamp();
        camp.PhotoPath = "photos/camp/photo.jpg";
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        // Act
        var (response, _, _) = await _campService.GetCampDetailAsync(_campId, _userId, false);

        // Assert
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.PhotoUrl, Is.EqualTo($"/api/camps/{_campId}/photo"));
    }

    [Test]
    public async Task GetCampDetailAsync_WithoutPhotoPath_ReturnsNullPhotoUrl()
    {
        // Arrange
        var camp = CreateExistingCamp();
        camp.PhotoPath = null;
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        // Act
        var (response, _, _) = await _campService.GetCampDetailAsync(_campId, _userId, false);

        // Assert
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.PhotoUrl, Is.Null);
    }

    [Test]
    public async Task GetCampDetailAsync_AnonymousUser_ReturnsPublicDataWithoutExtended()
    {
        // Arrange
        var camp = CreateExistingCamp();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        // Act - null userId simulates anonymous access
        var (response, error, statusCode) = await _campService.GetCampDetailAsync(_campId, null, false);

        // Assert
        Assert.That(response, Is.Not.Null);
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(error, Is.Null);
        Assert.That(response!.Name, Is.EqualTo(camp.Name));
        Assert.That(response.TotalApplications, Is.Null);
    }

    [Test]
    public async Task GetCampDetailAsync_AnonymousUser_NonExistingCamp_Returns404()
    {
        // Arrange
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Camp?)null);

        // Act
        var (response, error, statusCode) = await _campService.GetCampDetailAsync(_campId, null, false);

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(statusCode, Is.EqualTo(404));
    }

    [Test]
    public async Task GetCampsByOrganizerIdAsync_WithPhotoPath_ReturnsPhotoUrl()
    {
        // Arrange
        var camps = CreateSampleCamps(1);
        camps[0].PhotoPath = "photos/camp1.jpg";
        _organizerRepositoryMock.Setup(x => x.GetByIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Organizer { Id = _organizerId, UserId = _userId, OrganizationName = "Test Org", ContactEmail = "org@test.com" });
        _campRepositoryMock.Setup(x => x.GetByOrganizerIdAsync(_organizerId, 1, 10, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync((camps, 1));

        // Act
        var (response, _, _) = await _campService.GetCampsByOrganizerIdAsync(
            _organizerId, _userId, false, 1, 10, "createdAt");

        // Assert
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.Items[0].PhotoUrl, Is.EqualTo($"/api/camps/{camps[0].Id}/photo"));
    }

    [Test]
    public async Task GetCampsByOrganizerIdAsync_WithoutPhotoPath_ReturnsNullPhotoUrl()
    {
        // Arrange
        var camps = CreateSampleCamps(1);
        camps[0].PhotoPath = null;
        _organizerRepositoryMock.Setup(x => x.GetByIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Organizer { Id = _organizerId, UserId = _userId, OrganizationName = "Test Org", ContactEmail = "org@test.com" });
        _campRepositoryMock.Setup(x => x.GetByOrganizerIdAsync(_organizerId, 1, 10, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync((camps, 1));

        // Act
        var (response, _, _) = await _campService.GetCampsByOrganizerIdAsync(
            _organizerId, _userId, false, 1, 10, "createdAt");

        // Assert
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.Items[0].PhotoUrl, Is.Null);
    }

    // --- GetCampsByOrganizerIdAsync Tests ---

    private List<Camp> CreateSampleCamps(int count)
    {
        var camps = new List<Camp>();
        for (int i = 0; i < count; i++)
        {
            camps.Add(new Camp
            {
                Id = Guid.NewGuid(),
                OrganizerId = _organizerId,
                Name = $"Camp {i + 1}",
                StartDate = Now.AddMonths(i + 1),
                EndDate = Now.AddMonths(i + 1).AddDays(14),
                Capacity = 30 + i * 10,
                Price = 3000m,
                Currency = "CZK",
                IsRegistrationOpen = i % 2 == 0,
                CreatedAt = Now.AddDays(-count + i),
                UpdatedAt = Now
            });
        }
        return camps;
    }

    [Test]
    public async Task GetCampsByOrganizerIdAsync_OwnerWithCamps_Returns200WithList()
    {
        // Arrange
        var camps = CreateSampleCamps(3);
        _organizerRepositoryMock.Setup(x => x.GetByIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Organizer { Id = _organizerId, UserId = _userId, OrganizationName = "Test Org", ContactEmail = "org@test.com" });
        _campRepositoryMock.Setup(x => x.GetByOrganizerIdAsync(_organizerId, 1, 10, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync((camps, 3));

        // Act
        var (response, error, statusCode) = await _campService.GetCampsByOrganizerIdAsync(
            _organizerId, _userId, false, 1, 10, "createdAt");

        // Assert
        Assert.That(response, Is.Not.Null);
        Assert.That(error, Is.Null);
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Items.Count, Is.EqualTo(3));
        Assert.That(response.TotalCount, Is.EqualTo(3));
        Assert.That(response.Page, Is.EqualTo(1));
        Assert.That(response.PageSize, Is.EqualTo(10));
    }

    [Test]
    public async Task GetCampsByOrganizerIdAsync_EmptyList_Returns200WithEmptyItems()
    {
        // Arrange
        _organizerRepositoryMock.Setup(x => x.GetByIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Organizer { Id = _organizerId, UserId = _userId, OrganizationName = "Test Org", ContactEmail = "org@test.com" });
        _campRepositoryMock.Setup(x => x.GetByOrganizerIdAsync(_organizerId, 1, 10, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<Camp>(), 0));

        // Act
        var (response, error, statusCode) = await _campService.GetCampsByOrganizerIdAsync(
            _organizerId, _userId, false, 1, 10, "createdAt");

        // Assert
        Assert.That(response, Is.Not.Null);
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Items, Is.Empty);
        Assert.That(response.TotalCount, Is.EqualTo(0));
    }

    [Test]
    public async Task GetCampsByOrganizerIdAsync_OrganizerNotFound_Returns404()
    {
        // Arrange
        var nonExistentOrganizerId = Guid.NewGuid();
        _organizerRepositoryMock.Setup(x => x.GetByIdAsync(nonExistentOrganizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Organizer?)null);

        // Act
        var (response, error, statusCode) = await _campService.GetCampsByOrganizerIdAsync(
            nonExistentOrganizerId, _userId, false, 1, 10, "createdAt");

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Pořadatel nenalezen."));
        Assert.That(statusCode, Is.EqualTo(404));
    }

    [Test]
    public async Task GetCampsByOrganizerIdAsync_NonOwner_Returns403()
    {
        // Arrange
        var nonOwnerId = Guid.NewGuid();
        _organizerRepositoryMock.Setup(x => x.GetByIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Organizer { Id = _organizerId, UserId = _userId, OrganizationName = "Test Org", ContactEmail = "org@test.com" });

        // Act
        var (response, error, statusCode) = await _campService.GetCampsByOrganizerIdAsync(
            _organizerId, nonOwnerId, false, 1, 10, "createdAt");

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Přístup odepřen."));
        Assert.That(statusCode, Is.EqualTo(403));
    }

    [Test]
    public async Task GetCampsByOrganizerIdAsync_AdminBypassesOwnership_Returns200()
    {
        // Arrange
        var nonOwnerId = Guid.NewGuid();
        _organizerRepositoryMock.Setup(x => x.GetByIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Organizer { Id = _organizerId, UserId = _userId, OrganizationName = "Test Org", ContactEmail = "org@test.com" });
        _campRepositoryMock.Setup(x => x.GetByOrganizerIdAsync(_organizerId, 1, 10, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<Camp> { CreateExistingCamp() }, 1));

        // Act
        var (response, error, statusCode) = await _campService.GetCampsByOrganizerIdAsync(
            _organizerId, nonOwnerId, true, 1, 10, "createdAt");

        // Assert
        Assert.That(response, Is.Not.Null);
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Items.Single().Id, Is.EqualTo(_campId));
    }

    [Test]
    public async Task GetCampsByOrganizerIdAsync_PaginationPage2_ReturnsCorrectPage()
    {
        // Arrange
        var camps = CreateSampleCamps(2);
        _organizerRepositoryMock.Setup(x => x.GetByIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Organizer { Id = _organizerId, UserId = _userId, OrganizationName = "Test Org", ContactEmail = "org@test.com" });
        _campRepositoryMock.Setup(x => x.GetByOrganizerIdAsync(_organizerId, 2, 5, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync((camps, 7));

        // Act
        var (response, error, statusCode) = await _campService.GetCampsByOrganizerIdAsync(
            _organizerId, _userId, false, 2, 5, "createdAt");

        // Assert
        Assert.That(response, Is.Not.Null);
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Page, Is.EqualTo(2));
        Assert.That(response.PageSize, Is.EqualTo(5));
        Assert.That(response.TotalCount, Is.EqualTo(7));
        Assert.That(response.TotalPages, Is.EqualTo(2));
        Assert.That(response.Items.Count, Is.EqualTo(2));
    }

    [Test]
    public async Task GetCampsByOrganizerIdAsync_PassesSortByToRepository()
    {
        // Arrange
        _organizerRepositoryMock.Setup(x => x.GetByIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Organizer { Id = _organizerId, UserId = _userId, OrganizationName = "Test Org", ContactEmail = "org@test.com" });
        _campRepositoryMock.Setup(x => x.GetByOrganizerIdAsync(_organizerId, 1, 10, "name", It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<Camp>(), 0));

        // Act
        await _campService.GetCampsByOrganizerIdAsync(
            _organizerId, _userId, false, 1, 10, "name");

        // Assert
        _campRepositoryMock.Verify(x => x.GetByOrganizerIdAsync(_organizerId, 1, 10, "name", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task GetCampsByOrganizerIdAsync_MapsAllFieldsCorrectly()
    {
        // Arrange
        var camp = new Camp
        {
            Id = Guid.NewGuid(),
            OrganizerId = _organizerId,
            Name = "Summer Camp",
            StartDate = new DateTime(2026, 7, 1),
            EndDate = new DateTime(2026, 7, 15),
            Capacity = 50,
            Price = 5000m,
            Currency = "CZK",
            Location = "Prague",
            IsRegistrationOpen = true,
            CreatedAt = Now,
            UpdatedAt = Now
        };
        _organizerRepositoryMock.Setup(x => x.GetByIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Organizer { Id = _organizerId, UserId = _userId, OrganizationName = "Test Org", ContactEmail = "org@test.com" });
        _campRepositoryMock.Setup(x => x.GetByOrganizerIdAsync(_organizerId, 1, 10, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<Camp> { camp }, 1));

        // Act
        var (response, _, _) = await _campService.GetCampsByOrganizerIdAsync(
            _organizerId, _userId, false, 1, 10, "createdAt");

        // Assert
        Assert.That(response, Is.Not.Null);
        var item = response!.Items[0];
        Assert.That(item.Id, Is.EqualTo(camp.Id));
        Assert.That(item.Name, Is.EqualTo("Summer Camp"));
        Assert.That(item.StartDate, Is.EqualTo(new DateTime(2026, 7, 1)));
        Assert.That(item.EndDate, Is.EqualTo(new DateTime(2026, 7, 15)));
        Assert.That(item.Capacity, Is.EqualTo(50));
        Assert.That(item.IsRegistrationOpen, Is.True);
        Assert.That(item.Price, Is.EqualTo(5000m));
        Assert.That(item.Currency, Is.EqualTo("CZK"));
        Assert.That(item.Location, Is.EqualTo("Prague"));
    }

    [Test]
    public async Task GetCampsByOrganizerIdAsync_TotalPagesCalculation_RoundsUp()
    {
        // Arrange
        _organizerRepositoryMock.Setup(x => x.GetByIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Organizer { Id = _organizerId, UserId = _userId, OrganizationName = "Test Org", ContactEmail = "org@test.com" });
        _campRepositoryMock.Setup(x => x.GetByOrganizerIdAsync(_organizerId, 1, 3, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync((CreateSampleCamps(3), 7));

        // Act
        var (response, _, _) = await _campService.GetCampsByOrganizerIdAsync(
            _organizerId, _userId, false, 1, 3, "createdAt");

        // Assert
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.TotalPages, Is.EqualTo(3)); // ceil(7/3) = 3
    }

    [Test]
    public async Task GetCampsByOrganizerIdAsync_ReturnsPriceCurrencyLocation()
    {
        // Arrange
        var camp = new Camp
        {
            Id = Guid.NewGuid(),
            OrganizerId = _organizerId,
            Name = "Camp with Price",
            StartDate = new DateTime(2026, 8, 1),
            EndDate = new DateTime(2026, 8, 10),
            Capacity = 30,
            Price = 12500.50m,
            Currency = "CZK",
            Location = "Brno",
            IsRegistrationOpen = true,
            CreatedAt = Now,
            UpdatedAt = Now
        };
        _organizerRepositoryMock.Setup(x => x.GetByIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Organizer { Id = _organizerId, UserId = _userId, OrganizationName = "Test Org", ContactEmail = "org@test.com" });
        _campRepositoryMock.Setup(x => x.GetByOrganizerIdAsync(_organizerId, 1, 10, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<Camp> { camp }, 1));

        // Act
        var (response, _, statusCode) = await _campService.GetCampsByOrganizerIdAsync(
            _organizerId, _userId, false, 1, 10, "createdAt");

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response, Is.Not.Null);
        var item = response!.Items[0];
        Assert.That(item.Price, Is.EqualTo(12500.50m));
        Assert.That(item.Currency, Is.EqualTo("CZK"));
        Assert.That(item.Location, Is.EqualTo("Brno"));
    }

    [Test]
    public async Task GetCampsByOrganizerIdAsync_NullLocation_ReturnsNullLocation()
    {
        // Arrange
        var camp = new Camp
        {
            Id = Guid.NewGuid(),
            OrganizerId = _organizerId,
            Name = "Camp without Location",
            StartDate = new DateTime(2026, 8, 1),
            EndDate = new DateTime(2026, 8, 10),
            Capacity = 20,
            Price = 3000m,
            Currency = "CZK",
            Location = null,
            IsRegistrationOpen = false,
            CreatedAt = Now,
            UpdatedAt = Now
        };
        _organizerRepositoryMock.Setup(x => x.GetByIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Organizer { Id = _organizerId, UserId = _userId, OrganizationName = "Test Org", ContactEmail = "org@test.com" });
        _campRepositoryMock.Setup(x => x.GetByOrganizerIdAsync(_organizerId, 1, 10, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<Camp> { camp }, 1));

        // Act
        var (response, _, statusCode) = await _campService.GetCampsByOrganizerIdAsync(
            _organizerId, _userId, false, 1, 10, "createdAt");

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response, Is.Not.Null);
        var item = response!.Items[0];
        Assert.That(item.Price, Is.EqualTo(3000m));
        Assert.That(item.Currency, Is.EqualTo("CZK"));
        Assert.That(item.Location, Is.Null);
    }

    // --- DeleteCampAsync Tests ---

    [Test]
    public async Task DeleteCampAsync_ValidOwner_Returns204()
    {
        // Arrange
        var camp = CreateExistingCamp();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        _campRepositoryMock.Setup(x => x.HasSubmittedApplicationsAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        // Act
        var (error, statusCode) = await _campService.DeleteCampAsync(_campId, _userId, false);

        // Assert
        Assert.That(error, Is.Null);
        Assert.That(statusCode, Is.EqualTo(204));
        _campRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task DeleteCampAsync_CampNotFound_Returns404()
    {
        // Arrange
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Camp?)null);

        // Act
        var (error, statusCode) = await _campService.DeleteCampAsync(_campId, _userId, false);

        // Assert
        Assert.That(error, Is.EqualTo("Akce nenalezena."));
        Assert.That(statusCode, Is.EqualTo(404));
        _campRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task DeleteCampAsync_AlreadyDeleted_Returns404()
    {
        // Arrange
        var camp = CreateExistingCamp();
        camp.DeletedAt = Now.AddDays(-1);
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        // Act
        var (error, statusCode) = await _campService.DeleteCampAsync(_campId, _userId, false);

        // Assert
        Assert.That(error, Is.EqualTo("Akce nenalezena."));
        Assert.That(statusCode, Is.EqualTo(404));
    }

    [Test]
    public async Task DeleteCampAsync_NonOwner_Returns403()
    {
        // Arrange
        var camp = CreateExistingCamp();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        var nonOwnerId = Guid.NewGuid();

        // Act
        var (error, statusCode) = await _campService.DeleteCampAsync(_campId, nonOwnerId, false);

        // Assert
        Assert.That(error, Is.EqualTo("Přístup odepřen."));
        Assert.That(statusCode, Is.EqualTo(403));
        _campRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task DeleteCampAsync_Admin_IsRefusedAndKeepsTheCamp()
    {
        // Arrange
        var camp = CreateExistingCamp();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        _campRepositoryMock.Setup(x => x.HasSubmittedApplicationsAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        var nonOwnerId = Guid.NewGuid();

        // Act
        var (error, statusCode) = await _campService.DeleteCampAsync(_campId, nonOwnerId, true);

        // Assert: D-050, the admin does not delete an organizer's camp.
        Assert.That(error, Is.EqualTo(ResourceAccess.AdminCannotAct));
        Assert.That(statusCode, Is.EqualTo(403));
        Assert.That(camp.DeletedAt, Is.Null);
        _campRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // B-233, D-092: the refusal names the type of the event ("tábor" / "soustředění" / "akci" after "smazat").
    [TestCase(EventType.Camp, "Nelze smazat tábor s existujícími přihláškami.")]
    [TestCase(EventType.Training, "Nelze smazat soustředění s existujícími přihláškami.")]
    [TestCase(EventType.Other, "Nelze smazat akci s existujícími přihláškami.")]
    public async Task DeleteCampAsync_CampWithApplications_Returns409(EventType eventType, string expectedError)
    {
        // Arrange
        var camp = CreateExistingCamp();
        camp.EventType = eventType;
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        _campRepositoryMock.Setup(x => x.HasSubmittedApplicationsAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        // Act
        var (error, statusCode) = await _campService.DeleteCampAsync(_campId, _userId, false);

        // Assert
        Assert.That(error, Is.EqualTo(expectedError));
        Assert.That(statusCode, Is.EqualTo(409));
        _campRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task DeleteCampAsync_SetsDeletedAtTimestamp()
    {
        // Arrange
        var camp = CreateExistingCamp();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        _campRepositoryMock.Setup(x => x.HasSubmittedApplicationsAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        // Act
        await _campService.DeleteCampAsync(_campId, _userId, false);

        // Assert
        Assert.That(camp.DeletedAt, Is.EqualTo(Now));
        Assert.That(camp.DeletedAt!.Value, Is.EqualTo(Now));
    }

    [Test]
    public async Task DeleteCampAsync_UpdatesUpdatedAtTimestamp()
    {
        // Arrange
        var camp = CreateExistingCamp();
        var originalUpdatedAt = camp.UpdatedAt;
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        _campRepositoryMock.Setup(x => x.HasSubmittedApplicationsAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        // Act
        await _campService.DeleteCampAsync(_campId, _userId, false);

        // Assert
        Assert.That(camp.UpdatedAt, Is.EqualTo(Now));
        Assert.That(camp.UpdatedAt, Is.Not.EqualTo(originalUpdatedAt));
    }

    // === The catalog of the demo ===

    // The demo holds the trial organizations of its visitors: their events are for who has the link, the catalog and its types are the sample organization's.
    [TestCase(true)]
    [TestCase(false)]
    public async Task TheCatalog_IsOfTheSampleOrganization_OnlyOnTheDemo(bool demo)
    {
        var sample = new Organizer { Id = Guid.NewGuid(), OrganizationName = "Ukázka" };
        _demoMock.Setup(x => x.IsEnabled).Returns(demo);
        _organizerRepositoryMock.Setup(x => x.GetInstanceOrganizerAsync(It.IsAny<CancellationToken>())).ReturnsAsync(sample);
        var asked = new List<Guid?>();
        _campRepositoryMock.Setup(x => x.GetPublicCampsAsync(
            null, null, null, null, null, null, 1, 10, "createdAt", Capture.In(asked), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<Camp>(), 0));
        _campRepositoryMock.Setup(x => x.GetPublicEventTypesAsync(Capture.In(asked), It.IsAny<CancellationToken>())).ReturnsAsync([]);

        await _campService.GetPublicCampsAsync(null, null, null, null, null, null, 1, 10, "createdAt");
        await _campService.GetCatalogEventTypesAsync();

        Guid? expected = demo ? sample.Id : null;
        Assert.That(asked, Is.EqualTo(new[] { expected, expected }));
    }

    // === GetPublicCampsAsync Tests ===

    private Camp CreatePublicCamp(string name = "Summer Camp", string orgName = "Test Org", string? location = "Prague", string? photoPath = null, bool showCapacity = true)
    {
        var campId = Guid.NewGuid();
        return new Camp
        {
            Id = campId,
            Name = name,
            StartDate = Now.AddMonths(1),
            EndDate = Now.AddMonths(1).AddDays(7),
            Capacity = 50,
            Price = 5000m,
            Currency = "CZK",
            Location = location,
            MinAge = 6,
            MaxAge = 15,
            IsRegistrationOpen = true,
            ShowCapacity = showCapacity,
            PhotoPath = photoPath,
            Organizer = new Organizer { OrganizationName = orgName, ContactEmail = "test@test.com" }
        };
    }

    [Test]
    public async Task GetPublicCampsAsync_ReturnsListOfPublicCamps()
    {
        // Arrange
        var camps = new List<Camp> { CreatePublicCamp(), CreatePublicCamp("Winter Camp", "Other Org", "Brno") };
        _campRepositoryMock.Setup(x => x.GetPublicCampsAsync(
            null, null, null, null, null, null, 1, 10, "createdAt", It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((camps, 2));
        _campRepositoryMock.Setup(x => x.CountOccupiedPlacesAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(5);

        // Act
        var (response, error, statusCode) = await _campService.GetPublicCampsAsync(
            null, null, null, null, null, null, 1, 10, "createdAt");

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(error, Is.Null);
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.Items, Has.Count.EqualTo(2));
        Assert.That(response.TotalCount, Is.EqualTo(2));
        Assert.That(response.Page, Is.EqualTo(1));
        Assert.That(response.PageSize, Is.EqualTo(10));
    }

    [Test]
    public async Task GetPublicCampsAsync_ReturnsCorrectFields()
    {
        // Arrange
        var camp = CreatePublicCamp("Test Camp", "My Org", "Liberec", "/photos/camp.jpg");
        _campRepositoryMock.Setup(x => x.GetPublicCampsAsync(
            null, null, null, null, null, null, 1, 10, "createdAt", It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<Camp> { camp }, 1));
        _campRepositoryMock.Setup(x => x.CountOccupiedPlacesAsync(camp.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(3);

        // Act
        var (response, _, _) = await _campService.GetPublicCampsAsync(
            null, null, null, null, null, null, 1, 10, "createdAt");

        // Assert
        var item = response!.Items[0];
        Assert.That(item.Id, Is.EqualTo(camp.Id));
        Assert.That(item.Name, Is.EqualTo("Test Camp"));
        Assert.That(item.Capacity, Is.EqualTo(50));
        Assert.That(item.CurrentApplicationCount, Is.EqualTo(3));
        Assert.That(item.Price, Is.EqualTo(5000m));
        Assert.That(item.Currency, Is.EqualTo("CZK"));
        Assert.That(item.Location, Is.EqualTo("Liberec"));
        Assert.That(item.MinAge, Is.EqualTo(6));
        Assert.That(item.MaxAge, Is.EqualTo(15));
        Assert.That(item.OrganizerName, Is.EqualTo("My Org"));
        Assert.That(item.PhotoUrl, Is.EqualTo($"/api/camps/{camp.Id}/photo"));
    }

    [Test]
    public async Task GetPublicCampsAsync_NoPhotoPath_ReturnsNullPhotoUrl()
    {
        // Arrange
        var camp = CreatePublicCamp();
        camp.PhotoPath = null;
        _campRepositoryMock.Setup(x => x.GetPublicCampsAsync(
            It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<DateTime?>(), It.IsAny<DateTime?>(), It.IsAny<string?>(),
            It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<Camp> { camp }, 1));
        _campRepositoryMock.Setup(x => x.CountOccupiedPlacesAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(0);

        // Act
        var (response, _, _) = await _campService.GetPublicCampsAsync(
            null, null, null, null, null, null, 1, 10, "createdAt");

        // Assert
        Assert.That(response!.Items[0].PhotoUrl, Is.Null);
    }

    [Test]
    public async Task GetPublicCampsAsync_EmptyResult_ReturnsEmptyList()
    {
        // Arrange
        _campRepositoryMock.Setup(x => x.GetPublicCampsAsync(
            It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<DateTime?>(), It.IsAny<DateTime?>(), It.IsAny<string?>(),
            It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<Camp>(), 0));

        // Act
        var (response, error, statusCode) = await _campService.GetPublicCampsAsync(
            null, null, null, null, null, null, 1, 10, "createdAt");

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.Items, Is.Empty);
        Assert.That(response.TotalCount, Is.EqualTo(0));
    }

    [Test]
    public async Task GetPublicCampsAsync_PassesFiltersToRepository()
    {
        // Arrange
        var dateFrom = new DateTime(2026, 6, 1);
        var dateTo = new DateTime(2026, 8, 31);
        _campRepositoryMock.Setup(x => x.GetPublicCampsAsync(
            "summer", 8, 14, dateFrom, dateTo, "Prague", 2, 5, "name", It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<Camp>(), 0));

        // Act
        await _campService.GetPublicCampsAsync(
            "summer", 8, 14, dateFrom, dateTo, "Prague", 2, 5, "name");

        // Assert
        _campRepositoryMock.Verify(x => x.GetPublicCampsAsync(
            "summer", 8, 14, dateFrom, dateTo, "Prague", 2, 5, "name", It.IsAny<Guid?>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task GetPublicCampsAsync_PaginationWorks()
    {
        // Arrange
        var camps = new List<Camp> { CreatePublicCamp() };
        _campRepositoryMock.Setup(x => x.GetPublicCampsAsync(
            null, null, null, null, null, null, 3, 5, "createdAt", It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((camps, 12));
        _campRepositoryMock.Setup(x => x.CountOccupiedPlacesAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(0);

        // Act
        var (response, _, _) = await _campService.GetPublicCampsAsync(
            null, null, null, null, null, null, 3, 5, "createdAt");

        // Assert
        Assert.That(response!.Page, Is.EqualTo(3));
        Assert.That(response.PageSize, Is.EqualTo(5));
        Assert.That(response.TotalCount, Is.EqualTo(12));
        Assert.That(response.TotalPages, Is.EqualTo(3));
    }

    [Test]
    public async Task GetPublicCampsAsync_CountsApplicationsPerCamp()
    {
        // Arrange
        var camp1 = CreatePublicCamp("Camp A");
        var camp2 = CreatePublicCamp("Camp B");
        _campRepositoryMock.Setup(x => x.GetPublicCampsAsync(
            It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<DateTime?>(), It.IsAny<DateTime?>(), It.IsAny<string?>(),
            It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<Camp> { camp1, camp2 }, 2));
        _campRepositoryMock.Setup(x => x.CountOccupiedPlacesAsync(camp1.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(10);
        _campRepositoryMock.Setup(x => x.CountOccupiedPlacesAsync(camp2.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(25);

        // Act
        var (response, _, _) = await _campService.GetPublicCampsAsync(
            null, null, null, null, null, null, 1, 10, "createdAt");

        // Assert
        Assert.That(response!.Items[0].CurrentApplicationCount, Is.EqualTo(10));
        Assert.That(response.Items[1].CurrentApplicationCount, Is.EqualTo(25));
    }

    [Test]
    public async Task GetPublicCampsAsync_SearchFilter_PassedToRepository()
    {
        // Arrange
        _campRepositoryMock.Setup(x => x.GetPublicCampsAsync(
            "adventure", null, null, null, null, null, 1, 10, "createdAt", It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<Camp>(), 0));

        // Act
        await _campService.GetPublicCampsAsync(
            "adventure", null, null, null, null, null, 1, 10, "createdAt");

        // Assert
        _campRepositoryMock.Verify(x => x.GetPublicCampsAsync(
            "adventure", null, null, null, null, null, 1, 10, "createdAt", It.IsAny<Guid?>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task GetPublicCampsAsync_LocationFilter_PassedToRepository()
    {
        // Arrange
        _campRepositoryMock.Setup(x => x.GetPublicCampsAsync(
            null, null, null, null, null, "Brno", 1, 10, "createdAt", It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<Camp>(), 0));

        // Act
        await _campService.GetPublicCampsAsync(
            null, null, null, null, null, "Brno", 1, 10, "createdAt");

        // Assert
        _campRepositoryMock.Verify(x => x.GetPublicCampsAsync(
            null, null, null, null, null, "Brno", 1, 10, "createdAt", It.IsAny<Guid?>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    // --- ShowCapacity Tests ---

    [Test]
    public async Task GetPublicCampsAsync_ShowCapacityFalse_ReturnsNullCapacityFields()
    {
        // Arrange
        var camp = CreatePublicCamp(showCapacity: false);
        _campRepositoryMock.Setup(x => x.GetPublicCampsAsync(
            It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<DateTime?>(), It.IsAny<DateTime?>(), It.IsAny<string?>(),
            It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<Camp> { camp }, 1));
        _campRepositoryMock.Setup(x => x.CountOccupiedPlacesAsync(camp.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(10);

        // Act
        var (response, _, _) = await _campService.GetPublicCampsAsync(
            null, null, null, null, null, null, 1, 10, "createdAt");

        // Assert
        var item = response!.Items[0];
        Assert.That(item.Capacity, Is.Null);
        Assert.That(item.CurrentApplicationCount, Is.Null);
        Assert.That(item.IsRegistrationOpen, Is.True);
    }

    [Test]
    public async Task GetPublicCampsAsync_ShowCapacityTrue_ReturnsCapacityFields()
    {
        // Arrange
        var camp = CreatePublicCamp(showCapacity: true);
        _campRepositoryMock.Setup(x => x.GetPublicCampsAsync(
            It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<DateTime?>(), It.IsAny<DateTime?>(), It.IsAny<string?>(),
            It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<Camp> { camp }, 1));
        _campRepositoryMock.Setup(x => x.CountOccupiedPlacesAsync(camp.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(10);

        // Act
        var (response, _, _) = await _campService.GetPublicCampsAsync(
            null, null, null, null, null, null, 1, 10, "createdAt");

        // Assert
        var item = response!.Items[0];
        Assert.That(item.Capacity, Is.EqualTo(50));
        Assert.That(item.CurrentApplicationCount, Is.EqualTo(10));
        Assert.That(item.IsRegistrationOpen, Is.True);
    }

    [Test]
    public async Task CreateCampAsync_ShowCapacity_MappedCorrectly()
    {
        var request = CreateValidRequest();
        request.ShowCapacity = true;

        Camp? savedCamp = null;
        _campRepositoryMock.Setup(x => x.AddAsync(It.IsAny<Camp>(), It.IsAny<CancellationToken>()))
            .Callback<Camp, CancellationToken>((c, _) => savedCamp = c)
            .ReturnsAsync((Camp c, CancellationToken _) => c);

        await _campService.CreateCampAsync(_userId, isAdmin: false, request);

        Assert.That(savedCamp!.ShowCapacity, Is.True);
    }

    [Test]
    public async Task UpdateCampAsync_ShowCapacity_MappedCorrectly()
    {
        var camp = CreateExistingCamp();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var request = CreateValidUpdateRequest();
        request.ShowCapacity = true;

        var (response, _, statusCode) = await _campService.UpdateCampAsync(
            _campId, _userId, false, request);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.ShowCapacity, Is.True);
        Assert.That(camp.ShowCapacity, Is.True);
    }

    [Test]
    public async Task GetCampDetailAsync_ShowCapacity_MappedToResponse()
    {
        var camp = CreateExistingCamp();
        camp.ShowCapacity = true;
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var (response, _, statusCode) = await _campService.GetCampDetailAsync(_campId, _userId, false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.ShowCapacity, Is.True);
    }

    // --- Waitlist (D-128, D-129) ---

    [Test]
    public async Task CreateCampAsync_WaitlistSettings_DefaultToOnWithThreeDays()
    {
        Camp? savedCamp = null;
        _campRepositoryMock.Setup(x => x.AddAsync(It.IsAny<Camp>(), It.IsAny<CancellationToken>()))
            .Callback<Camp, CancellationToken>((c, _) => savedCamp = c)
            .ReturnsAsync((Camp c, CancellationToken _) => c);

        await _campService.CreateCampAsync(_userId, isAdmin: false, CreateValidRequest());

        Assert.That(savedCamp!.AllowWaitlist, Is.True);
        Assert.That(savedCamp.WaitlistOfferDays, Is.EqualTo(WaitlistRules.DefaultOfferDays));
    }

    [Test]
    public async Task CreateCampAsync_WaitlistSettings_AreStoredAsSent()
    {
        var request = CreateValidRequest();
        request.AllowWaitlist = false;
        request.WaitlistOfferDays = 7;
        Camp? savedCamp = null;
        _campRepositoryMock.Setup(x => x.AddAsync(It.IsAny<Camp>(), It.IsAny<CancellationToken>()))
            .Callback<Camp, CancellationToken>((c, _) => savedCamp = c)
            .ReturnsAsync((Camp c, CancellationToken _) => c);

        await _campService.CreateCampAsync(_userId, isAdmin: false, request);

        Assert.That(savedCamp!.AllowWaitlist, Is.False);
        Assert.That(savedCamp.WaitlistOfferDays, Is.EqualTo(7));
    }

    [Test]
    public async Task UpdateCampAsync_WaitlistSettings_AreChangedWhenSent()
    {
        var camp = CreateExistingCamp();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(camp);
        var request = CreateValidUpdateRequest();
        request.AllowWaitlist = false;
        request.WaitlistOfferDays = 10;

        var (response, _, statusCode) = await _campService.UpdateCampAsync(_campId, _userId, false, request);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(camp.AllowWaitlist, Is.False);
        Assert.That(camp.WaitlistOfferDays, Is.EqualTo(10));
        Assert.That(response!.AllowWaitlist, Is.False);
        Assert.That(response.WaitlistOfferDays, Is.EqualTo(10));
    }

    // A client that does not know the waitlist (an older form, a tool that edits other fields) must not switch it back to the default.
    [Test]
    public async Task UpdateCampAsync_WaitlistSettingsNotSent_StayAsStored()
    {
        var camp = CreateExistingCamp();
        camp.AllowWaitlist = false;
        camp.WaitlistOfferDays = 9;
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(camp);

        var (response, _, statusCode) = await _campService.UpdateCampAsync(_campId, _userId, false, CreateValidUpdateRequest());

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(camp.AllowWaitlist, Is.False);
        Assert.That(camp.WaitlistOfferDays, Is.EqualTo(9));
        Assert.That(response!.WaitlistOfferDays, Is.EqualTo(9));
    }

    // IsFull stays the truth about the places (a full event takes no participant); AllowWaitlist tells what a new application becomes.
    [Test]
    public async Task GetCampDetailAsync_FullEventWithWaitlist_IsFullAndOffersTheWaitlist()
    {
        var camp = CreateExistingCamp();
        camp.Capacity = 5;
        camp.AllowWaitlist = true;
        camp.WaitlistOfferDays = 4;
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(camp);
        _campRepositoryMock.Setup(x => x.CountOccupiedPlacesAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(5);
        _applicationRepositoryMock.Setup(x => x.CountByCampIdAndStatusAsync(_campId, ApplicationStatus.Waitlisted, It.IsAny<CancellationToken>())).ReturnsAsync(3);

        var (asParent, _, _) = await _campService.GetCampDetailAsync(_campId, Guid.NewGuid(), false);
        var (asOwner, _, _) = await _campService.GetCampDetailAsync(_campId, _userId, false);

        Assert.Multiple(() =>
        {
            Assert.That(asParent!.IsFull, Is.True);
            Assert.That(asParent.AllowWaitlist, Is.True);
            Assert.That(asParent.WaitlistOfferDays, Is.EqualTo(4));
            Assert.That(asParent.WaitlistCount, Is.Null, "how many wait stays private to the organizer");
            Assert.That(asOwner!.WaitlistCount, Is.EqualTo(3));
        });
    }

    // D-133 (S1): a place is free, but somebody who waits (and was not yet offered a place) is first for it, so a new application would not get it: the detail says the
    // event is full for a newcomer, as the submit then decides. Without a waitlist nobody is before the newcomer. Only the organizer sees how many wait for the place.
    [TestCase(true, 2, true)]
    [TestCase(true, 0, false)]
    [TestCase(false, 2, false)]
    public async Task GetCampDetailAsync_FreePlaceThatSubstitutesWaitFor_IsFullForANewcomerOnlyWithAWaitlist(bool allowWaitlist, int waitingWithoutOffer, bool expectedFull)
    {
        var camp = CreateExistingCamp();
        camp.Capacity = 5;
        camp.ShowCapacity = true;
        camp.AllowWaitlist = allowWaitlist;
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(camp);
        _campRepositoryMock.Setup(x => x.CountOccupiedPlacesAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(4);
        _campRepositoryMock.Setup(x => x.CountWaitingWithoutOfferAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(waitingWithoutOffer);
        _applicationRepositoryMock.Setup(x => x.CountByCampIdAndStatusAsync(_campId, ApplicationStatus.Waitlisted, It.IsAny<CancellationToken>())).ReturnsAsync(3);

        var (asParent, _, _) = await _campService.GetCampDetailAsync(_campId, Guid.NewGuid(), false);
        var (asOwner, _, _) = await _campService.GetCampDetailAsync(_campId, _userId, false);

        Assert.Multiple(() =>
        {
            Assert.That(asParent!.IsFull, Is.EqualTo(expectedFull));
            Assert.That(asOwner!.IsFull, Is.EqualTo(expectedFull));
            Assert.That(asParent.WaitlistWithoutOfferCount, Is.Null, "how many wait stays private to the organizer");
            Assert.That(asOwner.WaitlistWithoutOfferCount, Is.EqualTo(waitingWithoutOffer));
            Assert.That(asOwner.FreePlaces, Is.EqualTo(1), "the number of free places is the truth about the places, whatever IsFull says to a newcomer");
        });
    }

    // The catalog says the same as the detail (one rule, WaitlistRules.IsFull), also when the capacity is not shown.
    [TestCase(true, 1, true, false)]
    [TestCase(true, 0, false, false)]
    [TestCase(false, 3, false, false)]
    [TestCase(true, 0, true, true)]
    public async Task GetPublicCampsAsync_IsFull_FollowsTheRuleThatDecidesWhereANewApplicationGoes(bool allowWaitlist, int waitingWithoutOffer, bool expectedFull, bool noPlaceLeft)
    {
        var camp = CreatePublicCamp(showCapacity: false);
        camp.AllowWaitlist = allowWaitlist;
        camp.Capacity = 10;
        _campRepositoryMock.Setup(x => x.GetPublicCampsAsync(
            It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<DateTime?>(), It.IsAny<DateTime?>(), It.IsAny<string?>(),
            It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<Camp> { camp }, 1));
        _campRepositoryMock.Setup(x => x.CountOccupiedPlacesAsync(camp.Id, It.IsAny<CancellationToken>())).ReturnsAsync(noPlaceLeft ? 10 : 9);
        _campRepositoryMock.Setup(x => x.CountWaitingWithoutOfferAsync(camp.Id, It.IsAny<CancellationToken>())).ReturnsAsync(waitingWithoutOffer);

        var (response, _, _) = await _campService.GetPublicCampsAsync(null, null, null, null, null, null, 1, 10, "createdAt");

        Assert.That(response!.Items[0].IsFull, Is.EqualTo(expectedFull));
        Assert.That(response.Items[0].Capacity, Is.Null.Or.EqualTo(10), "the capacity is shown or hidden as the organizer chose; IsFull does not depend on it");
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task GetPublicCampsAsync_TellsWhetherTheEventTakesWaitingApplications(bool allowWaitlist)
    {
        var camp = CreatePublicCamp(showCapacity: false);
        camp.AllowWaitlist = allowWaitlist;
        _campRepositoryMock.Setup(x => x.GetPublicCampsAsync(
            It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<DateTime?>(), It.IsAny<DateTime?>(), It.IsAny<string?>(),
            It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<Camp> { camp }, 1));

        var (response, _, _) = await _campService.GetPublicCampsAsync(null, null, null, null, null, null, 1, 10, "createdAt");

        Assert.That(response!.Items[0].AllowWaitlist, Is.EqualTo(allowWaitlist));
    }

    // --- RequireBirthNumber Tests ---

    [Test]
    public async Task CreateCampAsync_DefaultRequireBirthNumber_IsTrue()
    {
        var request = CreateValidRequest();
        // RequireBirthNumber defaults to true in CreateCampRequest

        Camp? savedCamp = null;
        _campRepositoryMock.Setup(x => x.AddAsync(It.IsAny<Camp>(), It.IsAny<CancellationToken>()))
            .Callback<Camp, CancellationToken>((c, _) => savedCamp = c)
            .ReturnsAsync((Camp c, CancellationToken _) => c);

        var (response, error, statusCode) = await _campService.CreateCampAsync(_userId, isAdmin: false, request);

        Assert.That(statusCode, Is.EqualTo(201));
        Assert.That(savedCamp, Is.Not.Null);
        Assert.That(savedCamp!.RequireBirthNumber, Is.True);
    }

    [Test]
    public async Task CreateCampAsync_RequireBirthNumberFalse_SavedCorrectly()
    {
        var request = CreateValidRequest();
        request.RequireBirthNumber = false;

        Camp? savedCamp = null;
        _campRepositoryMock.Setup(x => x.AddAsync(It.IsAny<Camp>(), It.IsAny<CancellationToken>()))
            .Callback<Camp, CancellationToken>((c, _) => savedCamp = c)
            .ReturnsAsync((Camp c, CancellationToken _) => c);

        var (response, error, statusCode) = await _campService.CreateCampAsync(_userId, isAdmin: false, request);

        Assert.That(statusCode, Is.EqualTo(201));
        Assert.That(savedCamp, Is.Not.Null);
        Assert.That(savedCamp!.RequireBirthNumber, Is.False);
    }

    [TestCase(true, false)]
    [TestCase(false, true)]
    public async Task UpdateCampAsync_ChangesRequireBirthNumber(bool before, bool after)
    {
        var camp = CreateExistingCamp();
        camp.RequireBirthNumber = before;
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var request = CreateValidUpdateRequest();
        request.RequireBirthNumber = after;

        var (response, error, statusCode) = await _campService.UpdateCampAsync(_campId, _userId, false, request);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.RequireBirthNumber, Is.EqualTo(after));
        Assert.That(camp.RequireBirthNumber, Is.EqualTo(after));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task GetCampDetailAsync_MapsRequireBirthNumber(bool requireBirthNumber)
    {
        var camp = CreateExistingCamp();
        camp.RequireBirthNumber = requireBirthNumber;
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var (response, _, statusCode) = await _campService.GetCampDetailAsync(_campId, _userId, false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.RequireBirthNumber, Is.EqualTo(requireBirthNumber));
    }

    [Test]
    public async Task GetCampsByOrganizerIdAsync_RequireBirthNumber_MappedInListItems()
    {
        _organizerRepositoryMock.Setup(x => x.GetByIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Organizer { Id = _organizerId, UserId = _userId, OrganizationName = "Test Org", ContactEmail = "org@test.com" });

        var camps = new List<Camp>
        {
            new() { Id = Guid.NewGuid(), OrganizerId = _organizerId, Name = "Camp A", StartDate = Now.AddMonths(1), EndDate = Now.AddMonths(1).AddDays(7), Capacity = 20, Price = 1000m, Currency = "CZK", RequireBirthNumber = true, CreatedAt = Now, UpdatedAt = Now, Organizer = new Organizer { Id = _organizerId, UserId = _userId, OrganizationName = "Test Org", ContactEmail = "org@test.com" } },
            new() { Id = Guid.NewGuid(), OrganizerId = _organizerId, Name = "Camp B", StartDate = Now.AddMonths(2), EndDate = Now.AddMonths(2).AddDays(7), Capacity = 30, Price = 2000m, Currency = "CZK", RequireBirthNumber = false, CreatedAt = Now, UpdatedAt = Now, Organizer = new Organizer { Id = _organizerId, UserId = _userId, OrganizationName = "Test Org", ContactEmail = "org@test.com" } }
        };

        _campRepositoryMock.Setup(x => x.GetByOrganizerIdAsync(_organizerId, 1, 10, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync((camps, 2));

        var (response, _, statusCode) = await _campService.GetCampsByOrganizerIdAsync(_organizerId, _userId, false, 1, 10, "createdAt");

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.Items[0].RequireBirthNumber, Is.True);
        Assert.That(response.Items[1].RequireBirthNumber, Is.False);
    }

    // --- TermsEnabled / TermsText Tests ---

    [Test]
    public async Task CreateCampAsync_DefaultTermsEnabled_IsFalse()
    {
        var request = CreateValidRequest();
        // TermsEnabled defaults to false in CreateCampRequest

        Camp? savedCamp = null;
        _campRepositoryMock.Setup(x => x.AddAsync(It.IsAny<Camp>(), It.IsAny<CancellationToken>()))
            .Callback<Camp, CancellationToken>((c, _) => savedCamp = c)
            .ReturnsAsync((Camp c, CancellationToken _) => c);

        var (response, error, statusCode) = await _campService.CreateCampAsync(_userId, isAdmin: false, request);

        Assert.That(statusCode, Is.EqualTo(201));
        Assert.That(savedCamp, Is.Not.Null);
        Assert.That(savedCamp!.TermsEnabled, Is.False);
        Assert.That(savedCamp.TermsText, Is.Null);
    }

    [Test]
    public async Task CreateCampAsync_TermsEnabledWithText_SavedCorrectly()
    {
        var request = CreateValidRequest();
        request.TermsEnabled = true;
        request.TermsText = "Podmínky tábora: účastník souhlasí s řádem.";

        Camp? savedCamp = null;
        _campRepositoryMock.Setup(x => x.AddAsync(It.IsAny<Camp>(), It.IsAny<CancellationToken>()))
            .Callback<Camp, CancellationToken>((c, _) => savedCamp = c)
            .ReturnsAsync((Camp c, CancellationToken _) => c);

        var (response, error, statusCode) = await _campService.CreateCampAsync(_userId, isAdmin: false, request);

        Assert.That(statusCode, Is.EqualTo(201));
        Assert.That(savedCamp, Is.Not.Null);
        Assert.That(savedCamp!.TermsEnabled, Is.True);
        Assert.That(savedCamp.TermsText, Is.EqualTo("Podmínky tábora: účastník souhlasí s řádem."));
    }

    [Test]
    public async Task UpdateCampAsync_TermsEnabledWithText_UpdatedCorrectly()
    {
        var camp = CreateExistingCamp();
        camp.TermsEnabled = false;
        camp.TermsText = null;
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var request = CreateValidUpdateRequest();
        request.TermsEnabled = true;
        request.TermsText = "Nové podmínky tábora.";

        var (response, error, statusCode) = await _campService.UpdateCampAsync(_campId, _userId, false, request);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.TermsEnabled, Is.True);
        Assert.That(response.TermsText, Is.EqualTo("Nové podmínky tábora."));
        Assert.That(camp.TermsEnabled, Is.True);
        Assert.That(camp.TermsText, Is.EqualTo("Nové podmínky tábora."));
    }

    [Test]
    public async Task UpdateCampAsync_TermsDisabled_ClearsText()
    {
        var camp = CreateExistingCamp();
        camp.TermsEnabled = true;
        camp.TermsText = "Staré podmínky.";
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var request = CreateValidUpdateRequest();
        request.TermsEnabled = false;
        request.TermsText = null;

        var (response, error, statusCode) = await _campService.UpdateCampAsync(_campId, _userId, false, request);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.TermsEnabled, Is.False);
        Assert.That(response.TermsText, Is.Null);
        Assert.That(camp.TermsEnabled, Is.False);
        Assert.That(camp.TermsText, Is.Null);
    }

    [TestCase(true, "Text podmínek pro detail.")]
    [TestCase(false, null)]
    public async Task GetCampDetailAsync_MapsTerms(bool enabled, string? text)
    {
        var camp = CreateExistingCamp();
        camp.TermsEnabled = enabled;
        camp.TermsText = text;
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var (response, _, statusCode) = await _campService.GetCampDetailAsync(_campId, _userId, false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.TermsEnabled, Is.EqualTo(enabled));
        Assert.That(response.TermsText, Is.EqualTo(text));
    }

    // --- EventType Tests ---

    [Test]
    public async Task CreateCampAsync_DefaultEventType_IsCamp()
    {
        var request = CreateValidRequest();
        // EventType defaults to Camp in CreateCampRequest

        Camp? savedCamp = null;
        _campRepositoryMock.Setup(x => x.AddAsync(It.IsAny<Camp>(), It.IsAny<CancellationToken>()))
            .Callback<Camp, CancellationToken>((c, _) => savedCamp = c)
            .ReturnsAsync((Camp c, CancellationToken _) => c);

        var (response, error, statusCode) = await _campService.CreateCampAsync(_userId, isAdmin: false, request);

        Assert.That(statusCode, Is.EqualTo(201));
        Assert.That(savedCamp, Is.Not.Null);
        Assert.That(savedCamp!.EventType, Is.EqualTo(EventType.Camp));
    }

    [TestCase(EventType.Training)]
    [TestCase(EventType.Other)]
    public async Task CreateCampAsync_SavesRequestedEventType(EventType eventType)
    {
        var request = CreateValidRequest();
        request.EventType = eventType;

        Camp? savedCamp = null;
        _campRepositoryMock.Setup(x => x.AddAsync(It.IsAny<Camp>(), It.IsAny<CancellationToken>()))
            .Callback<Camp, CancellationToken>((c, _) => savedCamp = c)
            .ReturnsAsync((Camp c, CancellationToken _) => c);

        var (response, error, statusCode) = await _campService.CreateCampAsync(_userId, isAdmin: false, request);

        Assert.That(statusCode, Is.EqualTo(201));
        Assert.That(savedCamp, Is.Not.Null);
        Assert.That(savedCamp!.EventType, Is.EqualTo(eventType));
    }

    [TestCase(EventType.Camp, EventType.Training)]
    [TestCase(EventType.Training, EventType.Other)]
    public async Task UpdateCampAsync_ChangesEventType(EventType before, EventType after)
    {
        var camp = CreateExistingCamp();
        camp.EventType = before;
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var request = CreateValidUpdateRequest();
        request.EventType = after;

        var (response, error, statusCode) = await _campService.UpdateCampAsync(_campId, _userId, false, request);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.EventType, Is.EqualTo(after));
        Assert.That(camp.EventType, Is.EqualTo(after));
    }

    [TestCase(EventType.Camp)]
    [TestCase(EventType.Training)]
    [TestCase(EventType.Other)]
    public async Task GetCampDetailAsync_MapsEventType(EventType eventType)
    {
        var camp = CreateExistingCamp();
        camp.EventType = eventType;
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        var (response, _, statusCode) = await _campService.GetCampDetailAsync(_campId, _userId, false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.EventType, Is.EqualTo(eventType));
    }

    [Test]
    public async Task GetCampsByOrganizerIdAsync_EventType_MappedInListItems()
    {
        _organizerRepositoryMock.Setup(x => x.GetByIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Organizer { Id = _organizerId, UserId = _userId, OrganizationName = "Test Org", ContactEmail = "org@test.com" });

        var camps = new List<Camp>
        {
            new() { Id = Guid.NewGuid(), OrganizerId = _organizerId, Name = "Camp A", EventType = EventType.Camp, StartDate = Now.AddMonths(1), EndDate = Now.AddMonths(1).AddDays(7), Capacity = 20, Price = 1000m, Currency = "CZK", CreatedAt = Now, UpdatedAt = Now, Organizer = new Organizer { Id = _organizerId, UserId = _userId, OrganizationName = "Test Org", ContactEmail = "org@test.com" } },
            new() { Id = Guid.NewGuid(), OrganizerId = _organizerId, Name = "Training B", EventType = EventType.Training, StartDate = Now.AddMonths(2), EndDate = Now.AddMonths(2).AddDays(7), Capacity = 30, Price = 2000m, Currency = "CZK", CreatedAt = Now, UpdatedAt = Now, Organizer = new Organizer { Id = _organizerId, UserId = _userId, OrganizationName = "Test Org", ContactEmail = "org@test.com" } },
            new() { Id = Guid.NewGuid(), OrganizerId = _organizerId, Name = "Event C", EventType = EventType.Other, StartDate = Now.AddMonths(3), EndDate = Now.AddMonths(3).AddDays(7), Capacity = 40, Price = 3000m, Currency = "CZK", CreatedAt = Now, UpdatedAt = Now, Organizer = new Organizer { Id = _organizerId, UserId = _userId, OrganizationName = "Test Org", ContactEmail = "org@test.com" } }
        };

        _campRepositoryMock.Setup(x => x.GetByOrganizerIdAsync(_organizerId, 1, 10, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync((camps, 3));

        var (response, _, statusCode) = await _campService.GetCampsByOrganizerIdAsync(_organizerId, _userId, false, 1, 10, "createdAt");

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.Items[0].EventType, Is.EqualTo(EventType.Camp));
        Assert.That(response.Items[1].EventType, Is.EqualTo(EventType.Training));
        Assert.That(response.Items[2].EventType, Is.EqualTo(EventType.Other));
    }

    // --- PendingApplicationCount Tests ---

    [Test]
    public async Task GetCampDetailAsync_OwnerSeesPendingApplicationCount()
    {
        // Arrange
        var camp = CreateExistingCamp();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        _campRepositoryMock.Setup(x => x.CountOccupiedPlacesAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(10);
        _applicationRepositoryMock.Setup(x => x.CountByCampIdAndStatusAsync(_campId, ApplicationStatus.New, It.IsAny<CancellationToken>()))
            .ReturnsAsync(3);

        // Act
        var (response, _, statusCode) = await _campService.GetCampDetailAsync(_campId, _userId, false);

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.TotalApplications, Is.EqualTo(10));
        Assert.That(response.PendingApplicationCount, Is.EqualTo(3));
    }

    [Test]
    public async Task GetCampDetailAsync_NonOwner_DoesNotSeePendingApplicationCount()
    {
        // Arrange
        var camp = CreateExistingCamp();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        var nonOwnerId = Guid.NewGuid();

        // Act
        var (response, _, statusCode) = await _campService.GetCampDetailAsync(_campId, nonOwnerId, false);

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.PendingApplicationCount, Is.Null);
    }

    [Test]
    public async Task GetCampsByOrganizerIdAsync_IncludesPendingCount()
    {
        // Arrange
        var organizer = new Organizer { Id = _organizerId, UserId = _userId, OrganizationName = "Test", ContactEmail = "t@t.com" };
        _organizerRepositoryMock.Setup(x => x.GetByIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(organizer);

        var campId = Guid.NewGuid();
        var camps = new List<Camp>
        {
            new Camp
            {
                Id = campId, OrganizerId = _organizerId, Name = "Camp 1",
                StartDate = Now.AddMonths(1), EndDate = Now.AddMonths(1).AddDays(7),
                Capacity = 30, Price = 3000m, Currency = "CZK",
                IsRegistrationOpen = true, CreatedAt = Now, UpdatedAt = Now
            }
        };

        _campRepositoryMock.Setup(x => x.GetByOrganizerIdAsync(_organizerId, 1, 10, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync((camps, 1));
        _campRepositoryMock.Setup(x => x.CountOccupiedPlacesAsync(campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(5);
        _applicationRepositoryMock.Setup(x => x.CountByCampIdAndStatusAsync(campId, ApplicationStatus.New, It.IsAny<CancellationToken>()))
            .ReturnsAsync(2);

        // Act
        var (response, _, statusCode) = await _campService.GetCampsByOrganizerIdAsync(_organizerId, _userId, false, 1, 10, "createdAt");

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.Items[0].PendingApplicationCount, Is.EqualTo(2));
        Assert.That(response.Items[0].CurrentApplicationCount, Is.EqualTo(5));
    }

    // --- GenderBreakdown Tests ---

    [Test]
    public async Task GetCampsByOrganizerIdAsync_IncludesGenderBreakdown()
    {
        // Arrange
        var campId = Guid.NewGuid();
        var camps = new List<Camp>
        {
            new Camp { Id = campId, OrganizerId = _organizerId, Name = "Camp 1", StartDate = Now.AddMonths(1), EndDate = Now.AddMonths(1).AddDays(14), Capacity = 50, Price = 3000m, Currency = "CZK", CreatedAt = Now, UpdatedAt = Now }
        };
        _organizerRepositoryMock.Setup(x => x.GetByIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Organizer { Id = _organizerId, UserId = _userId, OrganizationName = "Test Org", ContactEmail = "org@test.com" });
        _campRepositoryMock.Setup(x => x.GetByOrganizerIdAsync(_organizerId, 1, 10, "createdAt", It.IsAny<CancellationToken>()))
            .ReturnsAsync((camps, 1));
        _campRepositoryMock.Setup(x => x.CountOccupiedPlacesAsync(campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(15);
        _campRepositoryMock.Setup(x => x.GetGenderBreakdownByCampIdAsync(campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Tabormat.Shared.DTOs.GenderBreakdownResponse { MaleCount = 7, FemaleCount = 5, OtherCount = 3 });

        // Act
        var (response, _, statusCode) = await _campService.GetCampsByOrganizerIdAsync(_organizerId, _userId, false, 1, 10, "createdAt");

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.Items[0].GenderBreakdown, Is.Not.Null);
        Assert.That(response.Items[0].GenderBreakdown!.MaleCount, Is.EqualTo(7));
        Assert.That(response.Items[0].GenderBreakdown.FemaleCount, Is.EqualTo(5));
        Assert.That(response.Items[0].GenderBreakdown.OtherCount, Is.EqualTo(3));
    }

    [Test]
    public async Task GetCampDetailAsync_OwnerSeesGenderBreakdown()
    {
        // Arrange
        var camp = CreateExistingCamp();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        _campRepositoryMock.Setup(x => x.GetGenderBreakdownByCampIdAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Tabormat.Shared.DTOs.GenderBreakdownResponse { MaleCount = 3, FemaleCount = 4, OtherCount = 1 });

        // Act
        var (response, _, statusCode) = await _campService.GetCampDetailAsync(_campId, _userId, false);

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response, Is.Not.Null);
        Assert.That(response!.GenderBreakdown, Is.Not.Null);
        Assert.That(response.GenderBreakdown!.MaleCount, Is.EqualTo(3));
        Assert.That(response.GenderBreakdown.FemaleCount, Is.EqualTo(4));
        Assert.That(response.GenderBreakdown.OtherCount, Is.EqualTo(1));
    }

    [Test]
    public async Task GetCampDetailAsync_AdminSeesGenderBreakdown()
    {
        // Arrange
        var camp = CreateExistingCamp();
        var nonOwnerId = Guid.NewGuid();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        _campRepositoryMock.Setup(x => x.GetGenderBreakdownByCampIdAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Tabormat.Shared.DTOs.GenderBreakdownResponse { MaleCount = 2, FemaleCount = 3, OtherCount = 0 });

        // Act
        var (response, _, statusCode) = await _campService.GetCampDetailAsync(_campId, nonOwnerId, true);

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.GenderBreakdown, Is.Not.Null);
        Assert.That(response.GenderBreakdown!.MaleCount, Is.EqualTo(2));
        Assert.That(response.GenderBreakdown.FemaleCount, Is.EqualTo(3));
        Assert.That(response.GenderBreakdown.OtherCount, Is.EqualTo(0));
    }

    [Test]
    public async Task GetCampDetailAsync_NonOwnerNonAdmin_DoesNotSeeGenderBreakdown()
    {
        // Arrange
        var camp = CreateExistingCamp();
        var nonOwnerId = Guid.NewGuid();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);

        // Act
        var (response, _, statusCode) = await _campService.GetCampDetailAsync(_campId, nonOwnerId, false);

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.GenderBreakdown, Is.Null);
        _campRepositoryMock.Verify(x => x.GetGenderBreakdownByCampIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task GetPublicCampsAsync_ShowCapacityTrue_IncludesGenderBreakdown()
    {
        // Arrange
        var camp = CreatePublicCamp(showCapacity: true);
        _campRepositoryMock.Setup(x => x.GetPublicCampsAsync(
            It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<DateTime?>(), It.IsAny<DateTime?>(), It.IsAny<string?>(),
            It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<Camp> { camp }, 1));
        _campRepositoryMock.Setup(x => x.CountOccupiedPlacesAsync(camp.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(10);
        _campRepositoryMock.Setup(x => x.GetGenderBreakdownByCampIdAsync(camp.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Tabormat.Shared.DTOs.GenderBreakdownResponse { MaleCount = 5, FemaleCount = 3, OtherCount = 2 });

        // Act
        var (response, _, _) = await _campService.GetPublicCampsAsync(
            null, null, null, null, null, null, 1, 10, "createdAt");

        // Assert
        var item = response!.Items[0];
        Assert.That(item.GenderBreakdown, Is.Not.Null);
        Assert.That(item.GenderBreakdown!.MaleCount, Is.EqualTo(5));
        Assert.That(item.GenderBreakdown.FemaleCount, Is.EqualTo(3));
        Assert.That(item.GenderBreakdown.OtherCount, Is.EqualTo(2));
    }

    [Test]
    public async Task GetPublicCampsAsync_LoadsCountsForAllCampsInOneBatch()
    {
        // Arrange (domain#24): the anonymous catalog ran one or two count queries per camp
        var camps = new List<Camp> { CreatePublicCamp(showCapacity: true), CreatePublicCamp(showCapacity: true) };
        camps[1].Id = Guid.NewGuid();
        _campRepositoryMock.Setup(x => x.GetPublicCampsAsync(
            It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<DateTime?>(), It.IsAny<DateTime?>(), It.IsAny<string?>(),
            It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((camps, 2));
        _campRepositoryMock.Setup(x => x.GetApplicationStatsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, CampApplicationStats>
            {
                [camps[0].Id] = new(7, 2, new GenderBreakdownResponse { MaleCount = 4, FemaleCount = 3 }),
            });

        // Act
        var (response, _, _) = await _campService.GetPublicCampsAsync(null, null, null, null, null, null, 1, 10, "createdAt");

        // Assert
        Assert.That(response!.Items[0].CurrentApplicationCount, Is.EqualTo(7));
        Assert.That(response.Items[0].GenderBreakdown!.MaleCount, Is.EqualTo(4));
        Assert.That(response.Items[1].CurrentApplicationCount, Is.EqualTo(0));
        _campRepositoryMock.Verify(x => x.GetApplicationStatsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()), Times.Once);
        _campRepositoryMock.Verify(x => x.CountOccupiedPlacesAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task GetPublicCampsAsync_PageZeroAndHugePageSize_AreNormalizedBeforeQuerying()
    {
        // Arrange
        _campRepositoryMock.Setup(x => x.GetPublicCampsAsync(
            It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<DateTime?>(), It.IsAny<DateTime?>(), It.IsAny<string?>(),
            1, 100, It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<Camp>(), 0));

        // Act
        var (response, _, statusCode) = await _campService.GetPublicCampsAsync(null, null, null, null, null, null, 0, 100000, "createdAt");

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.Page, Is.EqualTo(1));
        Assert.That(response.PageSize, Is.EqualTo(100));
    }

    [Test]
    public async Task GetPublicCampsAsync_ShowCapacityFalse_DoesNotIncludeGenderBreakdown()
    {
        // Arrange
        var camp = CreatePublicCamp(showCapacity: false);
        _campRepositoryMock.Setup(x => x.GetPublicCampsAsync(
            It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<DateTime?>(), It.IsAny<DateTime?>(), It.IsAny<string?>(),
            It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((new List<Camp> { camp }, 1));

        // Act
        var (response, _, _) = await _campService.GetPublicCampsAsync(
            null, null, null, null, null, null, 1, 10, "createdAt");

        // Assert
        var item = response!.Items[0];
        Assert.That(item.GenderBreakdown, Is.Null);
        Assert.That(item.CurrentApplicationCount, Is.Null);
    }

    // --- GDPR Registration Toggle Validation Tests ---

    [Test]
    public async Task ToggleRegistrationAsync_OpenWithAPrivacyPolicy_Succeeds()
    {
        var camp = CreateExistingCamp();
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        var request = new ToggleRegistrationRequest { IsOpen = true };

        var (response, error, statusCode) = await _campService.ToggleRegistrationAsync(_campId, _userId, false, request);

        Assert.That(response, Is.Not.Null);
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.IsRegistrationOpen, Is.True);
    }

    [Test]
    public async Task ToggleRegistrationAsync_CloseRegistration_SkipsGdprValidation()
    {
        var camp = CreateExistingCamp();
        camp.IsRegistrationOpen = true;
        _campRepositoryMock.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(camp);
        // No GDPR mock override - should not check when closing
        _organizerRepositoryMock.Setup(x => x.GetByIdWithLegalTextsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Organizer?)null);
        var request = new ToggleRegistrationRequest { IsOpen = false };

        var (response, error, statusCode) = await _campService.ToggleRegistrationAsync(_campId, _userId, false, request);

        Assert.That(response, Is.Not.Null);
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.IsRegistrationOpen, Is.False);
    }
}
