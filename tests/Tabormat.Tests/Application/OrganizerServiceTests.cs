using Tabormat.Application.Authorization;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Services;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Moq;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Application;

[TestFixture]
public class OrganizerServiceTests
{
    private static readonly DateTime Now = new(2026, 3, 2, 9, 0, 0, DateTimeKind.Utc);
    private const string InvalidContactEmail = "Kontaktní e-mail musí být jedna platná e-mailová adresa, například info@tabor.cz.";

    private Mock<IOrganizerRepository> _organizerRepositoryMock = null!;
    private Mock<IOrganizerBillingRepository> _billingRepositoryMock = null!;
    private Mock<ICampRepository> _campRepositoryMock = null!;
    private Mock<IApplicationRepository> _applicationRepositoryMock = null!;
    private Mock<IApplicationDocumentRepository> _applicationDocumentRepositoryMock = null!;
    private Mock<IInvoiceRepository> _invoiceRepositoryMock = null!;
    private Mock<IApplicationChangeRepository> _changeRepositoryMock = null!;
    private OrganizerService _organizerService = null!;

    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _organizerId = Guid.NewGuid();
    private Organizer _organizer = null!;

    [SetUp]
    public void Setup()
    {
        _organizerRepositoryMock = new Mock<IOrganizerRepository>();
        _billingRepositoryMock = new Mock<IOrganizerBillingRepository>();
        _campRepositoryMock = new Mock<ICampRepository>();
        _applicationRepositoryMock = new Mock<IApplicationRepository>();
        _applicationDocumentRepositoryMock = new Mock<IApplicationDocumentRepository>();
        _invoiceRepositoryMock = new Mock<IInvoiceRepository>();
        _changeRepositoryMock = new Mock<IApplicationChangeRepository>();

        // Nobody waits for a place unless a test says so (D-128).
        _applicationRepositoryMock.Setup(x => x.GetWaitlistCountsByOrganizerIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => []);

        _organizer = new Organizer
        {
            Id = _organizerId,
            UserId = _userId,
            OrganizationName = "Old Name",
            ShortName = "ON",
            Website = "https://old.com",
            ContactEmail = "old@test.com",
            ContactPhone = "+420000000000",
            CreatedAt = Now.AddDays(-10),
            UpdatedAt = Now.AddDays(-5)
        };
        _organizerRepositoryMock.Setup(x => x.GetByIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _organizer);

        _organizerService = CreateOrganizerService();
    }

    private OrganizerService CreateOrganizerService() =>
        new(_organizerRepositoryMock.Object, _billingRepositoryMock.Object,
            _campRepositoryMock.Object, _applicationRepositoryMock.Object, _applicationDocumentRepositoryMock.Object,
            _invoiceRepositoryMock.Object, _changeRepositoryMock.Object,
            new FakeTimeProvider(new DateTimeOffset(Now)));

    // --- GetOrganizerProfileAsync ---

    // The owner and the admin see the full profile; the logo is served by the organizer's logo endpoint.
    [TestCase(true, false)]
    [TestCase(false, true)]
    public async Task GetOrganizerProfileAsync_OwnerOrAdmin_ReturnsTheProfileWithBillingInfo(bool isOwner, bool isAdmin)
    {
        _organizer.LogoPath = "logos/org/logo.jpg";
        _organizer.IsVatPayer = true;
        var billingInfoId = Guid.NewGuid();
        _billingRepositoryMock.Setup(x => x.GetByOrganizerIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OrganizerBillingInfo
            {
                Id = billingInfoId,
                OrganizerId = _organizerId,
                BillingName = "Billing Test",
                ICO = "12345678",
                DIC = "CZ12345678",
                Street = "Test Street 1",
                City = "Prague",
                PostalCode = "11000",
                Country = "CZ",
                BankAccount = "CZ1234567890"
            });

        var (response, error, statusCode) = await _organizerService.GetOrganizerProfileAsync(
            _organizerId, isOwner ? _userId : Guid.NewGuid(), isAdmin);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(error, Is.Null);
        Assert.Multiple(() =>
        {
            Assert.That(response!.OrganizerId, Is.EqualTo(_organizerId));
            Assert.That(response.OrganizationName, Is.EqualTo("Old Name"));
            Assert.That(response.ShortName, Is.EqualTo("ON"));
            Assert.That(response.Website, Is.EqualTo("https://old.com"));
            Assert.That(response.ContactEmail, Is.EqualTo("old@test.com"));
            Assert.That(response.ContactPhone, Is.EqualTo("+420000000000"));
            Assert.That(response.LogoUrl, Is.EqualTo($"/api/organizers/{_organizerId}/logo"));
            Assert.That(response.IsVatPayer, Is.True);
            Assert.That(response.BillingInfo!.BillingInfoId, Is.EqualTo(billingInfoId));
            Assert.That(response.BillingInfo.OrganizerId, Is.EqualTo(_organizerId));
            Assert.That(response.BillingInfo.BillingName, Is.EqualTo("Billing Test"));
            Assert.That(response.BillingInfo.ICO, Is.EqualTo("12345678"));
            Assert.That(response.BillingInfo.DIC, Is.EqualTo("CZ12345678"));
            Assert.That(response.BillingInfo.Street, Is.EqualTo("Test Street 1"));
            Assert.That(response.BillingInfo.City, Is.EqualTo("Prague"));
            Assert.That(response.BillingInfo.PostalCode, Is.EqualTo("11000"));
            Assert.That(response.BillingInfo.Country, Is.EqualTo("CZ"));
            Assert.That(response.BillingInfo.BankAccount, Is.EqualTo("CZ1234567890"));
        });
    }

    [Test]
    public async Task GetOrganizerProfileAsync_WithoutBillingInfoAndLogo_ReturnsNullsForThem()
    {
        _billingRepositoryMock.Setup(x => x.GetByOrganizerIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((OrganizerBillingInfo?)null);

        var (response, _, statusCode) = await _organizerService.GetOrganizerProfileAsync(_organizerId, _userId, false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.BillingInfo, Is.Null);
        Assert.That(response.LogoUrl, Is.Null);
        Assert.That(response.IsVatPayer, Is.False);
    }

    [TestCase(false, 404, "Pořadatel nenalezen.")]
    [TestCase(true, 403, "Přístup odepřen.")]
    public async Task GetOrganizerProfileAsync_UnknownOrForeignOrganizer_ReturnsExactError(bool exists, int expectedStatus, string expectedError)
    {
        var (response, error, statusCode) = await _organizerService.GetOrganizerProfileAsync(
            exists ? _organizerId : Guid.NewGuid(), Guid.NewGuid(), false);

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(expectedError));
        Assert.That(statusCode, Is.EqualTo(expectedStatus));
    }

    // --- UpdateOrganizerProfileAsync ---

    // D-050: the admin edits an organizer only through the admin endpoints (AdminService), not as the organizer.
    [Test]
    public async Task UpdateOrganizerProfileAsync_Admin_IsRefusedAndChangesNothing()
    {
        var name = _organizer.OrganizationName;

        var (response, error, statusCode) = await _organizerService.UpdateOrganizerProfileAsync(
            _organizerId, Guid.NewGuid(), true, new UpdateOrganizerRequest { OrganizationName = "New Name", ContactEmail = "new@test.com" });

        Assert.That((response, error, statusCode), Is.EqualTo(((UpdateOrganizerResponse?)null, (string?)ResourceAccess.AdminCannotAct, 403)));
        Assert.That(_organizer.OrganizationName, Is.EqualTo(name));
        _organizerRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // The owner overwrites every field; CreatedAt stays, UpdatedAt is the server instant.
    [Test]
    public async Task UpdateOrganizerProfileAsync_Owner_OverwritesEveryFieldAndSaves()
    {
        var (response, error, statusCode) = await _organizerService.UpdateOrganizerProfileAsync(
            _organizerId, _userId, false, new UpdateOrganizerRequest
            {
                OrganizationName = "New Name",
                ShortName = "NN",
                Website = "https://new.com",
                ContactEmail = "new@test.com",
                ContactPhone = "+420999999999"
            });

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(error, Is.Null);
        Assert.Multiple(() =>
        {
            Assert.That(_organizer.OrganizationName, Is.EqualTo("New Name"));
            Assert.That(_organizer.ShortName, Is.EqualTo("NN"));
            Assert.That(_organizer.Website, Is.EqualTo("https://new.com"));
            Assert.That(_organizer.ContactEmail, Is.EqualTo("new@test.com"));
            Assert.That(_organizer.ContactPhone, Is.EqualTo("+420999999999"));
            Assert.That(_organizer.CreatedAt, Is.EqualTo(Now.AddDays(-10)));
            Assert.That(_organizer.UpdatedAt, Is.EqualTo(Now));
            Assert.That(response!.OrganizerId, Is.EqualTo(_organizerId));
            Assert.That(response.OrganizationName, Is.EqualTo("New Name"));
            Assert.That(response.ShortName, Is.EqualTo("NN"));
            Assert.That(response.Website, Is.EqualTo("https://new.com"));
            Assert.That(response.ContactEmail, Is.EqualTo("new@test.com"));
            Assert.That(response.ContactPhone, Is.EqualTo("+420999999999"));
        });
        _organizerRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task UpdateOrganizerProfileAsync_OptionalFieldsNull_ClearsThem()
    {
        var (_, _, statusCode) = await _organizerService.UpdateOrganizerProfileAsync(_organizerId, _userId, false,
            new UpdateOrganizerRequest { OrganizationName = "New Name", ContactEmail = "new@test.com" });

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(_organizer.ShortName, Is.Null);
        Assert.That(_organizer.Website, Is.Null);
        Assert.That(_organizer.ContactPhone, Is.Null);
    }

    // The brand color is a field the form of the profile and the proposals of the AI do not carry: null keeps it, an empty text clears it.
    [Test]
    public async Task UpdateOrganizerProfileAsync_BrandColorNull_KeepsTheStoredColor()
    {
        _organizer.BrandColor = "#1A7F4B";

        var (response, _, statusCode) = await _organizerService.UpdateOrganizerProfileAsync(_organizerId, _userId, false,
            new UpdateOrganizerRequest { OrganizationName = "New Name", ContactEmail = "new@test.com" });

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(_organizer.BrandColor, Is.EqualTo("#1A7F4B"));
        Assert.That(response!.BrandColor, Is.EqualTo("#1A7F4B"));
    }

    [TestCase("#1a7f4b", "#1A7F4B")]
    [TestCase("  #1A7F4B ", "#1A7F4B")]
    [TestCase("#FFFFFF", "#FFFFFF")]
    public async Task UpdateOrganizerProfileAsync_ValidBrandColor_IsStoredUpperCase(string sent, string stored)
    {
        var (response, error, statusCode) = await _organizerService.UpdateOrganizerProfileAsync(_organizerId, _userId, false,
            new UpdateOrganizerRequest { OrganizationName = "New Name", ContactEmail = "new@test.com", BrandColor = sent });

        Assert.That(error, Is.Null);
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(_organizer.BrandColor, Is.EqualTo(stored));
        Assert.That(response!.BrandColor, Is.EqualTo(stored));
    }

    [TestCase("")]
    [TestCase("   ")]
    public async Task UpdateOrganizerProfileAsync_EmptyBrandColor_ClearsTheStoredColor(string sent)
    {
        _organizer.BrandColor = "#1A7F4B";

        var (response, _, statusCode) = await _organizerService.UpdateOrganizerProfileAsync(_organizerId, _userId, false,
            new UpdateOrganizerRequest { OrganizationName = "New Name", ContactEmail = "new@test.com", BrandColor = sent });

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(_organizer.BrandColor, Is.Null);
        Assert.That(response!.BrandColor, Is.Null);
    }

    [TestCase("1A7F4B")]
    [TestCase("#1A7F4")]
    [TestCase("#1A7F4B0")]
    [TestCase("#GGGGGG")]
    [TestCase("red")]
    [TestCase("#1A7F4B; background:url(x)")]
    public async Task UpdateOrganizerProfileAsync_InvalidBrandColor_IsRefusedAndChangesNothing(string sent)
    {
        _organizer.BrandColor = "#1A7F4B";
        var name = _organizer.OrganizationName;

        var (response, error, statusCode) = await _organizerService.UpdateOrganizerProfileAsync(_organizerId, _userId, false,
            new UpdateOrganizerRequest { OrganizationName = "New Name", ContactEmail = "new@test.com", BrandColor = sent });

        Assert.That((response, error, statusCode), Is.EqualTo(((UpdateOrganizerResponse?)null, (string?)BrandColor.InvalidMessage, 400)));
        Assert.That(_organizer.BrandColor, Is.EqualTo("#1A7F4B"));
        Assert.That(_organizer.OrganizationName, Is.EqualTo(name));
        _organizerRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task GetOrganizerProfileAsync_ReturnsTheBrandColor()
    {
        _organizer.BrandColor = "#1A7F4B";

        var (response, _, _) = await _organizerService.GetOrganizerProfileAsync(_organizerId, _userId, false);

        Assert.That(response!.BrandColor, Is.EqualTo("#1A7F4B"));
    }

    [Test]
    public async Task UpdateOrganizerProfileAsync_ContactEmailWithSurroundingSpaces_StoresTrimmedAddress()
    {
        var (response, error, statusCode) = await _organizerService.UpdateOrganizerProfileAsync(_organizerId, _userId, false,
            new UpdateOrganizerRequest { OrganizationName = "Old Name", ContactEmail = " nova@tabor.cz  " });

        Assert.That(error, Is.Null);
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(_organizer.ContactEmail, Is.EqualTo("nova@tabor.cz"));
        Assert.That(response!.ContactEmail, Is.EqualTo("nova@tabor.cz"));
    }

    // I7a-backend#4: an older invalid contact e-mail does not block editing other fields (only new values are validated).
    [Test]
    public async Task UpdateOrganizerProfileAsync_UnchangedLegacyInvalidContactEmail_SavesOtherFields()
    {
        _organizer.ContactEmail = "a@b";

        var (response, error, statusCode) = await _organizerService.UpdateOrganizerProfileAsync(_organizerId, _userId, false,
            new UpdateOrganizerRequest { OrganizationName = "New Name", ContactEmail = "a@b" });

        Assert.That(error, Is.Null);
        Assert.That(statusCode, Is.EqualTo(200));
        Assert.That(response!.OrganizationName, Is.EqualTo("New Name"));
        Assert.That(_organizer.ContactEmail, Is.EqualTo("a@b"));
        _organizerRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    // Regression (I7a-backend#4): [EmailAddress] let through contact e-mails MimeKit cannot use, so the e-mail worker
    // silently dropped the organizer's Reply-To.
    [TestCase("NotFound", "new@test.com", 404, "Pořadatel nenalezen.")]
    [TestCase("ForeignOrganizer", "new@test.com", 403, "Přístup odepřen.")]
    [TestCase("Owner", "a@b", 400, InvalidContactEmail)]
    [TestCase("Owner", "jan novak@x.cz", 400, InvalidContactEmail)]
    [TestCase("Owner", "x@y.cz, z@w.cz", 400, InvalidContactEmail)]
    [TestCase("Owner", "<a@b.cz>", 400, InvalidContactEmail)]
    public async Task UpdateOrganizerProfileAsync_Rejected_ReturnsExactErrorAndKeepsTheProfile(string scenario, string contactEmail, int expectedStatus, string expectedError)
    {
        var organizerId = scenario == "NotFound" ? Guid.NewGuid() : _organizerId;
        var userId = scenario == "ForeignOrganizer" ? Guid.NewGuid() : _userId;

        var (response, error, statusCode) = await _organizerService.UpdateOrganizerProfileAsync(
            organizerId, userId, false, new UpdateOrganizerRequest { OrganizationName = "New Name", ContactEmail = contactEmail });

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(expectedError));
        Assert.That(statusCode, Is.EqualTo(expectedStatus));
        Assert.That(_organizer.OrganizationName, Is.EqualTo("Old Name"));
        Assert.That(_organizer.ContactEmail, Is.EqualTo("old@test.com"));
        Assert.That(_organizer.UpdatedAt, Is.EqualTo(Now.AddDays(-5)));
        _organizerRepositoryMock.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // --- GetDashboardAsync ---

    // "Pending" = new applications waiting for the organizer's decision; the owner and the admin see the same numbers.
    [TestCase(true, false)]
    [TestCase(false, true)]
    public async Task GetDashboardAsync_OwnerOrAdmin_ReturnsEveryMetric(bool isOwner, bool isAdmin)
    {
        _campRepositoryMock.Setup(x => x.CountByOrganizerIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(5);
        _campRepositoryMock.Setup(x => x.CountActiveCampsByOrganizerIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(2);
        _applicationRepositoryMock.Setup(x => x.CountByOrganizerIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(40);
        _applicationRepositoryMock.Setup(x => x.CountByOrganizerIdAndStatusAsync(_organizerId, ApplicationStatus.New, It.IsAny<CancellationToken>()))
            .ReturnsAsync(7);
        _applicationDocumentRepositoryMock.Setup(x => x.CountByOrganizerIdAndStatusAsync(
                _organizerId, ApplicationDocumentStatus.PendingReview, It.IsAny<CancellationToken>()))
            .ReturnsAsync(4);
        _invoiceRepositoryMock.Setup(x => x.CountUnpaidByOrganizerIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(20);
        _changeRepositoryMock.Setup(x => x.CountPendingByOrganizerIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(3);

        var (response, error, statusCode) = await _organizerService.GetDashboardAsync(
            _organizerId, isOwner ? _userId : Guid.NewGuid(), isAdmin);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(response!.TotalCamps, Is.EqualTo(5));
            Assert.That(response.ActiveCamps, Is.EqualTo(2));
            Assert.That(response.TotalApplications, Is.EqualTo(40));
            Assert.That(response.PendingApplications, Is.EqualTo(7));
            Assert.That(response.PendingDocuments, Is.EqualTo(4));
            // Regression (domain#26): UnpaidInvoices was hardcoded to 0
            Assert.That(response.UnpaidInvoices, Is.EqualTo(20));
            Assert.That(response.PendingChangeRequests, Is.EqualTo(3));
            // Nobody waits, so the tile of the free place says nothing (D-128).
            Assert.That(response.WaitlistedWithFreePlace, Is.EqualTo(0));
            Assert.That(response.CampsWithFreePlaceForWaitlist, Is.EqualTo(0));
            Assert.That(response.WaitlistCampId, Is.Null);
        });
    }

    // D-128: the tile counts the applications that wait for a place in the events that have one free; a full event, an event whose free places are all
    // held by offers (nothing is left to offer) and an event where every waiting application already has an offer are not in it.
    [Test]
    public async Task GetDashboardAsync_WaitlistTile_CountsOnlyEventsWithAFreePlaceToOffer()
    {
        var freeCamp = Guid.NewGuid();
        var fullCamp = Guid.NewGuid();
        var allOfferedCamp = Guid.NewGuid();
        _applicationRepositoryMock.Setup(x => x.GetWaitlistCountsByOrganizerIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync([
                new WaitlistCampCount(freeCamp, 10, 4, 3),
                new WaitlistCampCount(fullCamp, 10, 5, 5),
                new WaitlistCampCount(allOfferedCamp, 10, 2, 0)
            ]);
        _campRepositoryMock.Setup(x => x.CountOccupiedPlacesAsync(freeCamp, It.IsAny<CancellationToken>())).ReturnsAsync(9);
        _campRepositoryMock.Setup(x => x.CountOccupiedPlacesAsync(fullCamp, It.IsAny<CancellationToken>())).ReturnsAsync(10);
        _campRepositoryMock.Setup(x => x.CountOccupiedPlacesAsync(allOfferedCamp, It.IsAny<CancellationToken>())).ReturnsAsync(8);

        var (response, error, statusCode) = await _organizerService.GetDashboardAsync(_organizerId, _userId, false);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(response!.WaitlistedWithFreePlace, Is.EqualTo(3));
            Assert.That(response.CampsWithFreePlaceForWaitlist, Is.EqualTo(1));
            Assert.That(response.WaitlistCampId, Is.EqualTo(freeCamp));
        });
        _campRepositoryMock.Verify(x => x.CountOccupiedPlacesAsync(allOfferedCamp, It.IsAny<CancellationToken>()), Times.Never);
    }

    // With more events that have a free place the tile does not point at one of them.
    [Test]
    public async Task GetDashboardAsync_WaitlistTile_SeveralEventsHaveNoSingleTarget()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        _applicationRepositoryMock.Setup(x => x.GetWaitlistCountsByOrganizerIdAsync(_organizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync([new WaitlistCampCount(first, 10, 2, 2), new WaitlistCampCount(second, 5, 1, 1)]);
        _campRepositoryMock.Setup(x => x.CountOccupiedPlacesAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(4);

        var (response, _, statusCode) = await _organizerService.GetDashboardAsync(_organizerId, _userId, false);

        Assert.That(statusCode, Is.EqualTo(200));
        Assert.Multiple(() =>
        {
            Assert.That(response!.WaitlistedWithFreePlace, Is.EqualTo(3));
            Assert.That(response.CampsWithFreePlaceForWaitlist, Is.EqualTo(2));
            Assert.That(response.WaitlistCampId, Is.Null);
        });
    }

    [TestCase(false, 404, "Pořadatel nenalezen.")]
    [TestCase(true, 403, "Přístup odepřen.")]
    public async Task GetDashboardAsync_UnknownOrForeignOrganizer_ReturnsExactError(bool exists, int expectedStatus, string expectedError)
    {
        var (response, error, statusCode) = await _organizerService.GetDashboardAsync(
            exists ? _organizerId : Guid.NewGuid(), Guid.NewGuid(), false);

        Assert.That(response, Is.Null);
        Assert.That(error, Is.EqualTo(expectedError));
        Assert.That(statusCode, Is.EqualTo(expectedStatus));
    }
}
