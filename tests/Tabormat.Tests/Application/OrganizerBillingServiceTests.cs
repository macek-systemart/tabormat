using Tabormat.Application.Authorization;
using Tabormat.Shared.DTOs;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Tabormat.Tests.Application;

[TestFixture]
public class OrganizerBillingServiceTests
{
    private static readonly DateTime Now = new(2026, 4, 14, 8, 0, 0, DateTimeKind.Utc);

    private Mock<IOrganizerBillingRepository> _billingRepositoryMock = null!;
    private Mock<IOrganizerRepository> _organizerRepositoryMock = null!;
    private OrganizerBillingService _billingService = null!;

    private static UpdateBillingInfoRequest CreateValidRequest() => new()
    {
        BillingName = "Test Company s.r.o.",
        ICO = "12345678",
        DIC = "CZ12345678",
        Street = "Test Street 123",
        City = "Praha",
        PostalCode = "11000",
        Country = "CZ",
        BankAccount = "1234567890/0100"
    };

    private static Organizer CreateOrganizer(Guid organizerId, Guid userId) => new()
    {
        Id = organizerId,
        UserId = userId,
        OrganizationName = "Test Org",
        ContactEmail = "org@test.com",
        CreatedAt = Now.AddMonths(-1),
        UpdatedAt = Now.AddMonths(-1)
    };

    [SetUp]
    public void Setup()
    {
        _billingRepositoryMock = new Mock<IOrganizerBillingRepository>();
        _organizerRepositoryMock = new Mock<IOrganizerRepository>();
        _billingService = new OrganizerBillingService(
            _billingRepositoryMock.Object, _organizerRepositoryMock.Object, new FakeTimeProvider(new DateTimeOffset(Now)));
    }

    [Test]
    public async Task UpdateBillingInfoAsync_NewBillingInfo_StoresAllFieldsAndReturnsThem()
    {
        var organizerId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var request = CreateValidRequest();
        request.IsVatPayer = true;
        var organizer = CreateOrganizer(organizerId, userId);

        OrganizerBillingInfo? stored = null;
        _organizerRepositoryMock.Setup(x => x.GetByIdWithUserAsync(organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(organizer);
        _billingRepositoryMock.Setup(x => x.GetByOrganizerIdAsync(organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((OrganizerBillingInfo?)null);
        _billingRepositoryMock.Setup(x => x.AddAsync(It.IsAny<OrganizerBillingInfo>(), It.IsAny<CancellationToken>()))
            .Callback<OrganizerBillingInfo, CancellationToken>((b, _) => stored = b)
            .ReturnsAsync((OrganizerBillingInfo b, CancellationToken _) => b);

        var (response, error, statusCode) = await _billingService.UpdateBillingInfoAsync(organizerId, userId, false, request);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(error, Is.Null);
        Assert.That(stored, Is.Not.Null);
        Assert.That(stored!.Id, Is.Not.EqualTo(Guid.Empty));
        Assert.That(stored.OrganizerId, Is.EqualTo(organizerId));
        Assert.That(stored.BillingName, Is.EqualTo("Test Company s.r.o."));
        Assert.That(stored.ICO, Is.EqualTo("12345678"));
        Assert.That(stored.DIC, Is.EqualTo("CZ12345678"));
        Assert.That(stored.Street, Is.EqualTo("Test Street 123"));
        Assert.That(stored.City, Is.EqualTo("Praha"));
        Assert.That(stored.PostalCode, Is.EqualTo("11000"));
        Assert.That(stored.Country, Is.EqualTo("CZ"));
        Assert.That(stored.BankAccount, Is.EqualTo("1234567890/0100"));
        Assert.That(organizer.IsVatPayer, Is.True);
        Assert.That(organizer.UpdatedAt, Is.EqualTo(Now));
        _billingRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);

        Assert.That(response!.BillingInfoId, Is.EqualTo(stored.Id));
        Assert.That(response.OrganizerId, Is.EqualTo(organizerId));
        Assert.That(response.BillingName, Is.EqualTo("Test Company s.r.o."));
        Assert.That(response.ICO, Is.EqualTo("12345678"));
        Assert.That(response.DIC, Is.EqualTo("CZ12345678"));
        Assert.That(response.Street, Is.EqualTo("Test Street 123"));
        Assert.That(response.City, Is.EqualTo("Praha"));
        Assert.That(response.PostalCode, Is.EqualTo("11000"));
        Assert.That(response.Country, Is.EqualTo("CZ"));
        Assert.That(response.BankAccount, Is.EqualTo("1234567890/0100"));
    }

    [Test]
    public async Task UpdateBillingInfoAsync_ExistingBillingInfo_OverwritesAllFieldsInPlace()
    {
        var organizerId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var billingId = Guid.NewGuid();
        var request = CreateValidRequest();
        request.IsVatPayer = true;
        var organizer = CreateOrganizer(organizerId, userId);

        var existingBilling = new OrganizerBillingInfo
        {
            Id = billingId,
            OrganizerId = organizerId,
            BillingName = "Old Name",
            ICO = "00000000",
            DIC = "CZ00000000",
            Street = "Old Street",
            City = "Old City",
            PostalCode = "00000",
            Country = "SK",
            BankAccount = "old/account"
        };

        _organizerRepositoryMock.Setup(x => x.GetByIdWithUserAsync(organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(organizer);
        _billingRepositoryMock.Setup(x => x.GetByOrganizerIdAsync(organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(existingBilling);

        var (response, _, statusCode) = await _billingService.UpdateBillingInfoAsync(organizerId, userId, false, request);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(existingBilling.BillingName, Is.EqualTo("Test Company s.r.o."));
        Assert.That(existingBilling.ICO, Is.EqualTo("12345678"));
        Assert.That(existingBilling.DIC, Is.EqualTo("CZ12345678"));
        Assert.That(existingBilling.Street, Is.EqualTo("Test Street 123"));
        Assert.That(existingBilling.City, Is.EqualTo("Praha"));
        Assert.That(existingBilling.PostalCode, Is.EqualTo("11000"));
        Assert.That(existingBilling.Country, Is.EqualTo("CZ"));
        Assert.That(existingBilling.BankAccount, Is.EqualTo("1234567890/0100"));
        Assert.That(organizer.IsVatPayer, Is.True);
        Assert.That(organizer.UpdatedAt, Is.EqualTo(Now));
        _billingRepositoryMock.Verify(x => x.AddAsync(It.IsAny<OrganizerBillingInfo>(), It.IsAny<CancellationToken>()), Times.Never);
        _billingRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        Assert.That(response!.BillingInfoId, Is.EqualTo(billingId));
        Assert.That(response.BillingName, Is.EqualTo("Test Company s.r.o."));
    }

    [Test]
    public async Task UpdateBillingInfoAsync_OrganizerNotFound_Returns404()
    {
        // Arrange
        var organizerId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var request = CreateValidRequest();

        _organizerRepositoryMock.Setup(x => x.GetByIdWithUserAsync(organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Organizer?)null);

        // Act
        var (response, error, statusCode) = await _billingService.UpdateBillingInfoAsync(organizerId, userId, false, request);

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Pořadatel nenalezen."));
        Assert.That(statusCode, Is.EqualTo(404));
    }

    [Test]
    public async Task UpdateBillingInfoAsync_NonOwner_Returns403()
    {
        // Arrange
        var organizerId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();
        var nonOwnerId = Guid.NewGuid();
        var request = CreateValidRequest();

        _organizerRepositoryMock.Setup(x => x.GetByIdWithUserAsync(organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateOrganizer(organizerId, ownerId));

        // Act
        var (response, error, statusCode) = await _billingService.UpdateBillingInfoAsync(organizerId, nonOwnerId, false, request);

        // Assert
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo("Přístup odepřen."));
        Assert.That(statusCode, Is.EqualTo(403));
        _billingRepositoryMock.Verify(x => x.AddAsync(It.IsAny<OrganizerBillingInfo>(), It.IsAny<CancellationToken>()), Times.Never);
        _billingRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task UpdateBillingInfoAsync_Admin_IsRefusedAndSavesNothing()
    {
        // Arrange
        var organizerId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();
        var adminId = Guid.NewGuid();
        var request = CreateValidRequest();

        _organizerRepositoryMock.Setup(x => x.GetByIdWithUserAsync(organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateOrganizer(organizerId, ownerId));
        _billingRepositoryMock.Setup(x => x.GetByOrganizerIdAsync(organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((OrganizerBillingInfo?)null);
        _billingRepositoryMock.Setup(x => x.AddAsync(It.IsAny<OrganizerBillingInfo>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((OrganizerBillingInfo b, CancellationToken _) => b);

        // Act
        var (response, error, statusCode) = await _billingService.UpdateBillingInfoAsync(organizerId, adminId, true, request);

        // Assert: D-050, the admin does not fill in an organizer's billing details.
        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(ResourceAccess.AdminCannotAct));
        Assert.That(statusCode, Is.EqualTo(403));
        _billingRepositoryMock.Verify(x => x.AddAsync(It.IsAny<OrganizerBillingInfo>(), It.IsAny<CancellationToken>()), Times.Never);
        _billingRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task UpdateBillingInfoAsync_OptionalFieldsNull_CreatesSuccessfully()
    {
        // Arrange
        var organizerId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var request = new UpdateBillingInfoRequest
        {
            BillingName = "Minimal Billing",
            Street = "Main St",
            City = "Brno",
            PostalCode = "60200",
            Country = "CZ",
            ICO = null,
            DIC = null,
            BankAccount = null
        };

        OrganizerBillingInfo? capturedBilling = null;
        _organizerRepositoryMock.Setup(x => x.GetByIdWithUserAsync(organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateOrganizer(organizerId, userId));
        _billingRepositoryMock.Setup(x => x.GetByOrganizerIdAsync(organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((OrganizerBillingInfo?)null);
        _billingRepositoryMock.Setup(x => x.AddAsync(It.IsAny<OrganizerBillingInfo>(), It.IsAny<CancellationToken>()))
            .Callback<OrganizerBillingInfo, CancellationToken>((b, _) => capturedBilling = b)
            .ReturnsAsync((OrganizerBillingInfo b, CancellationToken _) => b);

        // Act
        var (response, error, statusCode) = await _billingService.UpdateBillingInfoAsync(organizerId, userId, false, request);

        // Assert
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(capturedBilling, Is.Not.Null);
        Assert.That(capturedBilling!.ICO, Is.Null);
        Assert.That(capturedBilling.DIC, Is.Null);
        Assert.That(capturedBilling.BankAccount, Is.Null);
    }

    // Regression (domain#22, payments#15): "plátce DPH" without DIČ and malformed IČO/DIČ were saved unchecked.
    [TestCase(true, "12345678", null, "Plátce DPH musí mít ve fakturačních údajích vyplněné DIČ.")]
    [TestCase(false, "1234567", "CZ12345678", "IČO musí mít přesně 8 číslic.")]
    [TestCase(false, "12345678", "12345678", "DIČ musí mít tvar CZ a 8 až 10 číslic (např. CZ12345678).")]
    [TestCase(false, "12345678", "CZ123", "DIČ musí mít tvar CZ a 8 až 10 číslic (např. CZ12345678).")]
    public async Task UpdateBillingInfoAsync_InvalidTaxIdentification_Returns400WithoutSaving(
        bool isVatPayer, string ico, string? dic, string expectedError)
    {
        var organizerId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var request = CreateValidRequest();
        request.IsVatPayer = isVatPayer;
        request.ICO = ico;
        request.DIC = dic;
        var organizer = CreateOrganizer(organizerId, userId);
        _organizerRepositoryMock.Setup(x => x.GetByIdWithUserAsync(organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(organizer);
        _billingRepositoryMock.Setup(x => x.GetByOrganizerIdAsync(organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((OrganizerBillingInfo?)null);

        var (response, error, statusCode) = await _billingService.UpdateBillingInfoAsync(organizerId, userId, false, request);

        Assert.That(response, Is.Null);
        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(expectedError));
        Assert.That(organizer.IsVatPayer, Is.False);
        _billingRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task UpdateBillingInfoAsync_UnchangedLegacyIco_StillSavesOtherFields()
    {
        var organizerId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var existing = new OrganizerBillingInfo
        {
            Id = Guid.NewGuid(), OrganizerId = organizerId, BillingName = "Old", ICO = "123", DIC = null,
            Street = "Old 1", City = "Praha", PostalCode = "11000", Country = "CZ"
        };
        var request = CreateValidRequest();
        request.ICO = "123";
        request.DIC = null;
        request.Street = "Nová 7";
        _organizerRepositoryMock.Setup(x => x.GetByIdWithUserAsync(organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateOrganizer(organizerId, userId));
        _billingRepositoryMock.Setup(x => x.GetByOrganizerIdAsync(organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(existing);

        var (_, error, statusCode) = await _billingService.UpdateBillingInfoAsync(organizerId, userId, false, request);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.That(existing.Street, Is.EqualTo("Nová 7"));
    }

    [Test]
    public async Task UpdateBillingInfoAsync_NormalizesIcoAndDic()
    {
        var organizerId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var request = CreateValidRequest();
        request.ICO = " 12345678 ";
        request.DIC = " cz12345678 ";
        OrganizerBillingInfo? saved = null;
        _organizerRepositoryMock.Setup(x => x.GetByIdWithUserAsync(organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateOrganizer(organizerId, userId));
        _billingRepositoryMock.Setup(x => x.GetByOrganizerIdAsync(organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((OrganizerBillingInfo?)null);
        _billingRepositoryMock.Setup(x => x.AddAsync(It.IsAny<OrganizerBillingInfo>(), It.IsAny<CancellationToken>()))
            .Callback<OrganizerBillingInfo, CancellationToken>((b, _) => saved = b)
            .ReturnsAsync((OrganizerBillingInfo b, CancellationToken _) => b);

        await _billingService.UpdateBillingInfoAsync(organizerId, userId, false, request);

        Assert.That(saved!.ICO, Is.EqualTo("12345678"));
        Assert.That(saved.DIC, Is.EqualTo("CZ12345678"));
    }

    [Test]
    public async Task UpdateBillingInfoAsync_IsVatPayerFalse_SetsToFalse()
    {
        // Arrange
        var organizerId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var request = CreateValidRequest();
        request.IsVatPayer = false;

        var organizer = CreateOrganizer(organizerId, userId);
        organizer.IsVatPayer = true; // was true before
        _organizerRepositoryMock.Setup(x => x.GetByIdWithUserAsync(organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(organizer);
        _billingRepositoryMock.Setup(x => x.GetByOrganizerIdAsync(organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((OrganizerBillingInfo?)null);
        _billingRepositoryMock.Setup(x => x.AddAsync(It.IsAny<OrganizerBillingInfo>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((OrganizerBillingInfo b, CancellationToken _) => b);

        // Act
        await _billingService.UpdateBillingInfoAsync(organizerId, userId, false, request);

        // Assert
        Assert.That(organizer.IsVatPayer, Is.False);
    }

}
