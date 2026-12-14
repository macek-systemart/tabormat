using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;
using Tabormat.Infrastructure.Data;
using Tabormat.Infrastructure.Repositories;
using Tabormat.Tests.TestDoubles;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Tests.Infrastructure;

[TestFixture]
public class ApplicationEmailLogRepositoryTests
{
    private InMemoryDb _db = null!;
    private TabormatDbContext _context = null!;
    private TabormatDbContext _repositoryContext = null!;
    private ApplicationEmailLogRepository _repository = null!;

    // Seed jde přes _context, repozitář čte vlastním kontextem: Include SentByUser se ověřuje proti uloženým datům.
    [SetUp]
    public void Setup()
    {
        _db = new InMemoryDb();
        _context = _db.Context;
        _repositoryContext = _db.NewContext();
        _repository = new ApplicationEmailLogRepository(_repositoryContext);
    }

    [TearDown]
    public void TearDown()
    {
        _repositoryContext.Dispose();
        _db.Dispose();
    }

    private async Task<(User parentUser, User organizerUser, CampApplication application)> SeedHierarchyAsync()
    {
        var organizerUser = new User
        {
            Id = Guid.NewGuid(),
            Email = "org@test.com",
            PasswordHash = "hash",
            Role = UserRole.Organizer,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        await _context.Users.AddAsync(organizerUser);

        var parentUser = new User
        {
            Id = Guid.NewGuid(),
            Email = "parent@test.com",
            PasswordHash = "hash",
            Role = UserRole.Parent,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        await _context.Users.AddAsync(parentUser);

        var organizer = new Organizer
        {
            Id = Guid.NewGuid(),
            UserId = organizerUser.Id,
            OrganizationName = "Test Org",
            ContactEmail = "org@test.com",
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        await _context.Organizers.AddAsync(organizer);

        var camp = new Camp
        {
            Id = Guid.NewGuid(),
            OrganizerId = organizer.Id,
            Name = "Summer Camp",
            StartDate = DateTime.UtcNow.AddMonths(1),
            EndDate = DateTime.UtcNow.AddMonths(2),
            Capacity = 50,
            Price = 5000m,
            Currency = "CZK",
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        await _context.Camps.AddAsync(camp);

        var application = new CampApplication
        {
            Id = Guid.NewGuid(),
            CampId = camp.Id,
            ParentId = parentUser.Id,
            Status = ApplicationStatus.New,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        await _context.Applications.AddAsync(application);

        await _context.SaveChangesAsync();
        return (parentUser, organizerUser, application);
    }

    [Test]
    public async Task GetByApplicationIdAsync_ReturnsLogsOrderedByNewest()
    {
        // Arrange
        var (_, organizerUser, application) = await SeedHierarchyAsync();
        var oldLog = new ApplicationEmailLog
        {
            Id = Guid.NewGuid(),
            ApplicationId = application.Id,
            Subject = "Starý e-mail",
            BodyPreview = "Starší zpráva",
            EmailType = ApplicationEmailType.System,
            SentAt = DateTime.UtcNow.AddDays(-2),
            SentByUserId = organizerUser.Id,
            TemplateCode = "application_submitted"
        };
        var newLog = new ApplicationEmailLog
        {
            Id = Guid.NewGuid(),
            ApplicationId = application.Id,
            Subject = "Nový e-mail",
            BodyPreview = "Novější zpráva",
            EmailType = ApplicationEmailType.Invoice,
            SentAt = DateTime.UtcNow,
            SentByUserId = organizerUser.Id,
            TemplateCode = "invoice_sent"
        };
        await _context.ApplicationEmailLogs.AddRangeAsync(oldLog, newLog);
        await _context.SaveChangesAsync();

        // Act
        var result = await _repository.GetByApplicationIdAsync(application.Id);

        // Assert
        Assert.That(result, Has.Count.EqualTo(2));
        Assert.That(result[0].Id, Is.EqualTo(newLog.Id));
        Assert.That(result[1].Id, Is.EqualTo(oldLog.Id));
    }

    [Test]
    public async Task GetByApplicationIdAsync_IncludesSentByUser()
    {
        // Arrange
        var (_, organizerUser, application) = await SeedHierarchyAsync();
        var log = new ApplicationEmailLog
        {
            Id = Guid.NewGuid(),
            ApplicationId = application.Id,
            Subject = "Test",
            BodyPreview = "Test preview",
            EmailType = ApplicationEmailType.Custom,
            SentAt = DateTime.UtcNow,
            SentByUserId = organizerUser.Id,
            TemplateCode = null
        };
        await _context.ApplicationEmailLogs.AddAsync(log);
        await _context.SaveChangesAsync();

        // Act
        var result = await _repository.GetByApplicationIdAsync(application.Id);

        // Assert
        Assert.That(result, Has.Count.EqualTo(1));
        Assert.That(result[0].SentByUser, Is.Not.Null);
        Assert.That(result[0].SentByUser!.Email, Is.EqualTo("org@test.com"));
    }

    [Test]
    public async Task GetByApplicationIdAsync_NoLogs_ReturnsEmptyList()
    {
        // Arrange
        var (_, _, application) = await SeedHierarchyAsync();

        // Act
        var result = await _repository.GetByApplicationIdAsync(application.Id);

        // Assert
        Assert.That(result, Is.Empty);
    }

    [Test]
    public async Task GetByApplicationIdAsync_OnlyReturnsLogsForSpecificApplication()
    {
        // Arrange
        var (parentUser, organizerUser, application1) = await SeedHierarchyAsync();

        var camp2 = new Camp
        {
            Id = Guid.NewGuid(),
            OrganizerId = _context.Organizers.First().Id,
            Name = "Winter Camp",
            StartDate = DateTime.UtcNow.AddMonths(3),
            EndDate = DateTime.UtcNow.AddMonths(4),
            Capacity = 30,
            Price = 3000m,
            Currency = "CZK",
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        await _context.Camps.AddAsync(camp2);

        var application2 = new CampApplication
        {
            Id = Guid.NewGuid(),
            CampId = camp2.Id,
            ParentId = parentUser.Id,
            Status = ApplicationStatus.New,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        await _context.Applications.AddAsync(application2);

        var log1 = new ApplicationEmailLog
        {
            Id = Guid.NewGuid(),
            ApplicationId = application1.Id,
            Subject = "E-mail pro přihlášku 1",
            BodyPreview = "Preview 1",
            EmailType = ApplicationEmailType.System,
            SentAt = DateTime.UtcNow,
            SentByUserId = organizerUser.Id,
            TemplateCode = "application_approved"
        };
        var log2 = new ApplicationEmailLog
        {
            Id = Guid.NewGuid(),
            ApplicationId = application2.Id,
            Subject = "E-mail pro přihlášku 2",
            BodyPreview = "Preview 2",
            EmailType = ApplicationEmailType.System,
            SentAt = DateTime.UtcNow,
            SentByUserId = organizerUser.Id,
            TemplateCode = "application_approved"
        };
        await _context.ApplicationEmailLogs.AddRangeAsync(log1, log2);
        await _context.SaveChangesAsync();

        // Act
        var result = await _repository.GetByApplicationIdAsync(application1.Id);

        // Assert
        Assert.That(result, Has.Count.EqualTo(1));
        Assert.That(result[0].Subject, Is.EqualTo("E-mail pro přihlášku 1"));
    }

    [Test]
    public async Task GetByApplicationIdAsync_NullSentByUser_ReturnsLogWithNullUser()
    {
        // Arrange
        var (_, _, application) = await SeedHierarchyAsync();
        var log = new ApplicationEmailLog
        {
            Id = Guid.NewGuid(),
            ApplicationId = application.Id,
            Subject = "Auto e-mail",
            BodyPreview = "Automatická zpráva",
            EmailType = ApplicationEmailType.System,
            SentAt = DateTime.UtcNow,
            SentByUserId = null,
            TemplateCode = "application_submitted"
        };
        await _context.ApplicationEmailLogs.AddAsync(log);
        await _context.SaveChangesAsync();

        // Act
        var result = await _repository.GetByApplicationIdAsync(application.Id);

        // Assert
        Assert.That(result, Has.Count.EqualTo(1));
        Assert.That(result[0].SentByUser, Is.Null);
    }
}
