using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Infrastructure.Repositories;
using Tabormat.Shared.Enums;
using Microsoft.EntityFrameworkCore;
using Tabormat.Tests.TestDoubles;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Tests.Infrastructure;

[TestFixture]
public class CampRepositoryTests
{
    private InMemoryDb _db = null!;
    private TabormatDbContext _context = null!;
    private TabormatDbContext _repositoryContext = null!;
    private CampRepository _repository = null!;

    // Seed jde přes _context, repozitář čte vlastním kontextem (Include a filtry proti uloženým datům).
    [SetUp]
    public void Setup()
    {
        _db = new InMemoryDb();
        _context = _db.Context;
        _repositoryContext = _db.NewContext();
        _repository = new CampRepository(_repositoryContext);
    }

    [TearDown]
    public void TearDown()
    {
        _repositoryContext.Dispose();
        _db.Dispose();
    }

    private async Task<(User user, Organizer organizer)> SeedOrganizerAsync()
    {
        var user = new User
        {
            Id = Guid.NewGuid(),
            Email = "org@test.com",
            PasswordHash = "hash",
            Role = Tabormat.Shared.Enums.UserRole.Organizer,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        await _context.Users.AddAsync(user);

        var organizer = new Organizer
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            OrganizationName = "Test Org",
            ContactEmail = "org@test.com",
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        await _context.Organizers.AddAsync(organizer);
        await _context.SaveChangesAsync();

        return (user, organizer);
    }

    [Test]
    public async Task ParentInfoAttachments_BothListAndLookupAreScopedToOneCamp()
    {
        var first = new CampParentInfoAttachment { Id = Guid.NewGuid(), CampId = Guid.NewGuid(), FileName = "sraz.pdf", StoragePath = "first" };
        var second = new CampParentInfoAttachment { Id = Guid.NewGuid(), CampId = Guid.NewGuid(), FileName = "cesta.pdf", StoragePath = "second" };
        _context.CampParentInfoAttachments.AddRange(first, second);
        await _context.SaveChangesAsync();

        var files = await _repository.GetParentInfoAttachmentsAsync(first.CampId);
        Assert.That(files.Select(f => f.Id), Is.EqualTo(new[] { first.Id }));
        Assert.That(await _repository.GetParentInfoAttachmentAsync(first.CampId, second.Id), Is.Null);
        var own = await _repository.GetParentInfoAttachmentAsync(first.CampId, first.Id);
        Assert.That(own!.StoragePath, Is.EqualTo(first.StoragePath));
        _repository.RemoveParentInfoAttachment(own);
        await _repository.SaveChangesAsync();
        Assert.That(await _repository.GetParentInfoAttachmentAsync(first.CampId, first.Id), Is.Null);
        Assert.That(await _repository.GetParentInfoAttachmentAsync(second.CampId, second.Id), Is.Not.Null);
    }

    [Test]
    public async Task GetByIdAsync_ExistingCamp_ReturnsCamp()
    {
        // Arrange
        var (_, organizer) = await SeedOrganizerAsync();
        var camp = new Camp
        {
            Id = Guid.NewGuid(),
            OrganizerId = organizer.Id,
            Name = "Test Camp",
            StartDate = DateTime.UtcNow.AddMonths(1),
            EndDate = DateTime.UtcNow.AddMonths(1).AddDays(14),
            Capacity = 30,
            Price = 3000m,
            Currency = "CZK",
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        await _context.Camps.AddAsync(camp);
        await _context.SaveChangesAsync();

        // Act
        var result = await _repository.GetByIdAsync(camp.Id);

        // Assert
        Assert.That(result, Is.Not.Null);
        Assert.That(result!.Id, Is.EqualTo(camp.Id));
        Assert.That(result.Name, Is.EqualTo("Test Camp"));
    }

    [Test]
    public async Task GetByIdAsync_NonExistingCamp_ReturnsNull()
    {
        // Act
        var result = await _repository.GetByIdAsync(Guid.NewGuid());

        // Assert
        Assert.That(result, Is.Null);
    }

    [Test]
    public async Task GetByIdWithOrganizerAsync_ExistingCamp_ReturnsCampWithOrganizer()
    {
        // Arrange
        var (user, organizer) = await SeedOrganizerAsync();
        var camp = new Camp
        {
            Id = Guid.NewGuid(),
            OrganizerId = organizer.Id,
            Name = "Camp With Organizer",
            StartDate = DateTime.UtcNow.AddMonths(1),
            EndDate = DateTime.UtcNow.AddMonths(1).AddDays(14),
            Capacity = 30,
            Price = 3000m,
            Currency = "CZK",
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        await _context.Camps.AddAsync(camp);
        await _context.SaveChangesAsync();

        // Act
        var result = await _repository.GetByIdWithOrganizerAsync(camp.Id);

        // Assert
        Assert.That(result, Is.Not.Null);
        Assert.That(result!.Id, Is.EqualTo(camp.Id));
        Assert.That(result.Organizer, Is.Not.Null);
        Assert.That(result.Organizer.Id, Is.EqualTo(organizer.Id));
        Assert.That(result.Organizer.UserId, Is.EqualTo(user.Id));
    }

    [Test]
    public async Task GetByIdWithOrganizerAsync_NonExistingCamp_ReturnsNull()
    {
        // Act
        var result = await _repository.GetByIdWithOrganizerAsync(Guid.NewGuid());

        // Assert
        Assert.That(result, Is.Null);
    }

    // --- GetByOrganizerIdAsync Tests ---

    [Test]
    public async Task GetByOrganizerIdAsync_ReturnsCampsForOrganizer()
    {
        // Arrange
        var (_, organizer) = await SeedOrganizerAsync();
        for (int i = 0; i < 3; i++)
        {
            await _context.Camps.AddAsync(new Camp
            {
                Id = Guid.NewGuid(),
                OrganizerId = organizer.Id,
                Name = $"Camp {i + 1}",
                StartDate = DateTime.UtcNow.AddMonths(i + 1),
                EndDate = DateTime.UtcNow.AddMonths(i + 1).AddDays(14),
                Capacity = 30,
                Price = 3000m,
                Currency = "CZK",
                CreatedAt = DateTime.UtcNow.AddDays(-3 + i),
                UpdatedAt = DateTime.UtcNow
            });
        }
        await _context.SaveChangesAsync();

        // Act
        var (items, totalCount) = await _repository.GetByOrganizerIdAsync(organizer.Id, 1, 10, "createdAt");

        // Assert
        Assert.That(items.Count, Is.EqualTo(3));
        Assert.That(totalCount, Is.EqualTo(3));
    }

    [Test]
    public async Task GetByOrganizerIdAsync_EmptyList_ReturnsEmptyResult()
    {
        // Arrange
        var (_, organizer) = await SeedOrganizerAsync();

        // Act
        var (items, totalCount) = await _repository.GetByOrganizerIdAsync(organizer.Id, 1, 10, "createdAt");

        // Assert
        Assert.That(items, Is.Empty);
        Assert.That(totalCount, Is.EqualTo(0));
    }

    [Test]
    public async Task GetByOrganizerIdAsync_Pagination_ReturnsCorrectPage()
    {
        // Arrange
        var (_, organizer) = await SeedOrganizerAsync();
        for (int i = 0; i < 5; i++)
        {
            await _context.Camps.AddAsync(new Camp
            {
                Id = Guid.NewGuid(),
                OrganizerId = organizer.Id,
                Name = $"Camp {i + 1}",
                StartDate = DateTime.UtcNow.AddMonths(i + 1),
                EndDate = DateTime.UtcNow.AddMonths(i + 1).AddDays(14),
                Capacity = 30,
                Price = 3000m,
                Currency = "CZK",
                CreatedAt = DateTime.UtcNow.AddDays(-5 + i),
                UpdatedAt = DateTime.UtcNow
            });
        }
        await _context.SaveChangesAsync();

        // Act
        var (items, totalCount) = await _repository.GetByOrganizerIdAsync(organizer.Id, 2, 2, "createdAt");

        // Assert
        Assert.That(items.Count, Is.EqualTo(2));
        Assert.That(totalCount, Is.EqualTo(5));
    }

    [Test]
    public async Task GetByOrganizerIdAsync_SortByName_ReturnsSortedByName()
    {
        // Arrange
        var (_, organizer) = await SeedOrganizerAsync();
        await _context.Camps.AddAsync(new Camp
        {
            Id = Guid.NewGuid(), OrganizerId = organizer.Id, Name = "Zebra Camp",
            StartDate = DateTime.UtcNow.AddMonths(1), EndDate = DateTime.UtcNow.AddMonths(1).AddDays(14),
            Capacity = 30, Price = 3000m, Currency = "CZK",
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        });
        await _context.Camps.AddAsync(new Camp
        {
            Id = Guid.NewGuid(), OrganizerId = organizer.Id, Name = "Alpha Camp",
            StartDate = DateTime.UtcNow.AddMonths(2), EndDate = DateTime.UtcNow.AddMonths(2).AddDays(14),
            Capacity = 30, Price = 3000m, Currency = "CZK",
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        });
        await _context.SaveChangesAsync();

        // Act
        var (items, _) = await _repository.GetByOrganizerIdAsync(organizer.Id, 1, 10, "name");

        // Assert
        Assert.That(items[0].Name, Is.EqualTo("Alpha Camp"));
        Assert.That(items[1].Name, Is.EqualTo("Zebra Camp"));
    }

    [Test]
    public async Task GetByOrganizerIdAsync_SortByStartDate_ReturnsSortedByStartDate()
    {
        // Arrange
        var (_, organizer) = await SeedOrganizerAsync();
        await _context.Camps.AddAsync(new Camp
        {
            Id = Guid.NewGuid(), OrganizerId = organizer.Id, Name = "Later Camp",
            StartDate = DateTime.UtcNow.AddMonths(3), EndDate = DateTime.UtcNow.AddMonths(3).AddDays(14),
            Capacity = 30, Price = 3000m, Currency = "CZK",
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        });
        await _context.Camps.AddAsync(new Camp
        {
            Id = Guid.NewGuid(), OrganizerId = organizer.Id, Name = "Earlier Camp",
            StartDate = DateTime.UtcNow.AddMonths(1), EndDate = DateTime.UtcNow.AddMonths(1).AddDays(14),
            Capacity = 30, Price = 3000m, Currency = "CZK",
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        });
        await _context.SaveChangesAsync();

        // Act
        var (items, _) = await _repository.GetByOrganizerIdAsync(organizer.Id, 1, 10, "startdate");

        // Assert
        Assert.That(items[0].Name, Is.EqualTo("Earlier Camp"));
        Assert.That(items[1].Name, Is.EqualTo("Later Camp"));
    }

    [Test]
    public async Task GetByOrganizerIdAsync_DoesNotReturnCampsOfOtherOrganizer()
    {
        // Arrange
        var (_, organizer) = await SeedOrganizerAsync();
        var otherUser = new User
        {
            Id = Guid.NewGuid(), Email = "other@test.com", PasswordHash = "hash",
            Role = Tabormat.Shared.Enums.UserRole.Organizer,
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        };
        await _context.Users.AddAsync(otherUser);
        var otherOrganizer = new Organizer
        {
            Id = Guid.NewGuid(), UserId = otherUser.Id, OrganizationName = "Other Org",
            ContactEmail = "other@test.com", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        };
        await _context.Organizers.AddAsync(otherOrganizer);

        await _context.Camps.AddAsync(new Camp
        {
            Id = Guid.NewGuid(), OrganizerId = organizer.Id, Name = "My Camp",
            StartDate = DateTime.UtcNow.AddMonths(1), EndDate = DateTime.UtcNow.AddMonths(1).AddDays(14),
            Capacity = 30, Price = 3000m, Currency = "CZK",
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        });
        await _context.Camps.AddAsync(new Camp
        {
            Id = Guid.NewGuid(), OrganizerId = otherOrganizer.Id, Name = "Other Camp",
            StartDate = DateTime.UtcNow.AddMonths(1), EndDate = DateTime.UtcNow.AddMonths(1).AddDays(14),
            Capacity = 30, Price = 3000m, Currency = "CZK",
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        });
        await _context.SaveChangesAsync();

        // Act
        var (items, totalCount) = await _repository.GetByOrganizerIdAsync(organizer.Id, 1, 10, "createdAt");

        // Assert
        Assert.That(items.Count, Is.EqualTo(1));
        Assert.That(totalCount, Is.EqualTo(1));
        Assert.That(items[0].Name, Is.EqualTo("My Camp"));
    }

    // --- CountByOrganizerIdAsync Tests ---

    [Test]
    public async Task CountByOrganizerIdAsync_ReturnsTotalCampsForOrganizer()
    {
        // Arrange
        var (_, organizer) = await SeedOrganizerAsync();
        for (int i = 0; i < 3; i++)
        {
            await _context.Camps.AddAsync(new Camp
            {
                Id = Guid.NewGuid(),
                OrganizerId = organizer.Id,
                Name = $"Camp {i + 1}",
                StartDate = DateTime.UtcNow.AddMonths(i + 1),
                EndDate = DateTime.UtcNow.AddMonths(i + 1).AddDays(14),
                Capacity = 30,
                Price = 3000m,
                Currency = "CZK",
                IsRegistrationOpen = i == 0,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            });
        }
        await _context.SaveChangesAsync();

        // Act
        var count = await _repository.CountByOrganizerIdAsync(organizer.Id);

        // Assert
        Assert.That(count, Is.EqualTo(3));
    }

    [Test]
    public async Task CountByOrganizerIdAsync_NoCamps_ReturnsZero()
    {
        // Arrange
        var (_, organizer) = await SeedOrganizerAsync();

        // Act
        var count = await _repository.CountByOrganizerIdAsync(organizer.Id);

        // Assert
        Assert.That(count, Is.EqualTo(0));
    }

    [Test]
    public async Task CountByOrganizerIdAsync_DoesNotCountOtherOrganizerCamps()
    {
        // Arrange
        var (_, organizer) = await SeedOrganizerAsync();
        var otherUser = new User
        {
            Id = Guid.NewGuid(), Email = "other@test.com", PasswordHash = "hash",
            Role = Tabormat.Shared.Enums.UserRole.Organizer,
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        };
        await _context.Users.AddAsync(otherUser);
        var otherOrganizer = new Organizer
        {
            Id = Guid.NewGuid(), UserId = otherUser.Id, OrganizationName = "Other Org",
            ContactEmail = "other@test.com", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        };
        await _context.Organizers.AddAsync(otherOrganizer);

        await _context.Camps.AddAsync(new Camp
        {
            Id = Guid.NewGuid(), OrganizerId = organizer.Id, Name = "My Camp",
            StartDate = DateTime.UtcNow.AddMonths(1), EndDate = DateTime.UtcNow.AddMonths(1).AddDays(14),
            Capacity = 30, Price = 3000m, Currency = "CZK",
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        });
        await _context.Camps.AddAsync(new Camp
        {
            Id = Guid.NewGuid(), OrganizerId = otherOrganizer.Id, Name = "Other Camp",
            StartDate = DateTime.UtcNow.AddMonths(1), EndDate = DateTime.UtcNow.AddMonths(1).AddDays(14),
            Capacity = 30, Price = 3000m, Currency = "CZK",
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        });
        await _context.SaveChangesAsync();

        // Act
        var count = await _repository.CountByOrganizerIdAsync(organizer.Id);

        // Assert
        Assert.That(count, Is.EqualTo(1));
    }

    // --- CountActiveCampsByOrganizerIdAsync Tests ---

    [Test]
    public async Task CountActiveCampsByOrganizerIdAsync_ReturnsOnlyActiveCamps()
    {
        // Arrange
        var (_, organizer) = await SeedOrganizerAsync();
        await _context.Camps.AddAsync(new Camp
        {
            Id = Guid.NewGuid(), OrganizerId = organizer.Id, Name = "Active Camp 1",
            StartDate = DateTime.UtcNow.AddMonths(1), EndDate = DateTime.UtcNow.AddMonths(1).AddDays(14),
            Capacity = 30, Price = 3000m, Currency = "CZK",
            IsRegistrationOpen = true,
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        });
        await _context.Camps.AddAsync(new Camp
        {
            Id = Guid.NewGuid(), OrganizerId = organizer.Id, Name = "Active Camp 2",
            StartDate = DateTime.UtcNow.AddMonths(2), EndDate = DateTime.UtcNow.AddMonths(2).AddDays(14),
            Capacity = 30, Price = 3000m, Currency = "CZK",
            IsRegistrationOpen = true,
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        });
        await _context.Camps.AddAsync(new Camp
        {
            Id = Guid.NewGuid(), OrganizerId = organizer.Id, Name = "Inactive Camp",
            StartDate = DateTime.UtcNow.AddMonths(3), EndDate = DateTime.UtcNow.AddMonths(3).AddDays(14),
            Capacity = 30, Price = 3000m, Currency = "CZK",
            IsRegistrationOpen = false,
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        });
        await _context.SaveChangesAsync();

        // Act
        var count = await _repository.CountActiveCampsByOrganizerIdAsync(organizer.Id);

        // Assert
        Assert.That(count, Is.EqualTo(2));
    }

    [Test]
    public async Task CountActiveCampsByOrganizerIdAsync_NoActiveCamps_ReturnsZero()
    {
        // Arrange
        var (_, organizer) = await SeedOrganizerAsync();
        await _context.Camps.AddAsync(new Camp
        {
            Id = Guid.NewGuid(), OrganizerId = organizer.Id, Name = "Inactive Camp",
            StartDate = DateTime.UtcNow.AddMonths(1), EndDate = DateTime.UtcNow.AddMonths(1).AddDays(14),
            Capacity = 30, Price = 3000m, Currency = "CZK",
            IsRegistrationOpen = false,
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        });
        await _context.SaveChangesAsync();

        // Act
        var count = await _repository.CountActiveCampsByOrganizerIdAsync(organizer.Id);

        // Assert
        Assert.That(count, Is.EqualTo(0));
    }

    [Test]
    public async Task CountActiveCampsByOrganizerIdAsync_DoesNotCountOtherOrganizerActiveCamps()
    {
        // Arrange
        var (_, organizer) = await SeedOrganizerAsync();
        var otherUser = new User
        {
            Id = Guid.NewGuid(), Email = "other2@test.com", PasswordHash = "hash",
            Role = Tabormat.Shared.Enums.UserRole.Organizer,
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        };
        await _context.Users.AddAsync(otherUser);
        var otherOrganizer = new Organizer
        {
            Id = Guid.NewGuid(), UserId = otherUser.Id, OrganizationName = "Other Org",
            ContactEmail = "other2@test.com", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        };
        await _context.Organizers.AddAsync(otherOrganizer);

        await _context.Camps.AddAsync(new Camp
        {
            Id = Guid.NewGuid(), OrganizerId = organizer.Id, Name = "My Active Camp",
            StartDate = DateTime.UtcNow.AddMonths(1), EndDate = DateTime.UtcNow.AddMonths(1).AddDays(14),
            Capacity = 30, Price = 3000m, Currency = "CZK",
            IsRegistrationOpen = true,
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        });
        await _context.Camps.AddAsync(new Camp
        {
            Id = Guid.NewGuid(), OrganizerId = otherOrganizer.Id, Name = "Other Active Camp",
            StartDate = DateTime.UtcNow.AddMonths(1), EndDate = DateTime.UtcNow.AddMonths(1).AddDays(14),
            Capacity = 30, Price = 3000m, Currency = "CZK",
            IsRegistrationOpen = true,
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        });
        await _context.SaveChangesAsync();

        // Act
        var count = await _repository.CountActiveCampsByOrganizerIdAsync(organizer.Id);

        // Assert
        Assert.That(count, Is.EqualTo(1));
    }

    // --- Soft Delete Filtering Tests ---

    [Test]
    public async Task GetByIdAsync_SoftDeletedCamp_ReturnsNull()
    {
        // Arrange
        var (_, organizer) = await SeedOrganizerAsync();
        var camp = new Camp
        {
            Id = Guid.NewGuid(),
            OrganizerId = organizer.Id,
            Name = "Deleted Camp",
            StartDate = DateTime.UtcNow.AddMonths(1),
            EndDate = DateTime.UtcNow.AddMonths(1).AddDays(14),
            Capacity = 30,
            Price = 3000m,
            Currency = "CZK",
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
            DeletedAt = DateTime.UtcNow
        };
        await _context.Camps.AddAsync(camp);
        await _context.SaveChangesAsync();

        // Act
        var result = await _repository.GetByIdAsync(camp.Id);

        // Assert
        Assert.That(result, Is.Null);
    }

    [Test]
    public async Task GetByIdWithOrganizerAsync_SoftDeletedCamp_ReturnsNull()
    {
        // Arrange
        var (_, organizer) = await SeedOrganizerAsync();
        var camp = new Camp
        {
            Id = Guid.NewGuid(),
            OrganizerId = organizer.Id,
            Name = "Deleted Camp",
            StartDate = DateTime.UtcNow.AddMonths(1),
            EndDate = DateTime.UtcNow.AddMonths(1).AddDays(14),
            Capacity = 30,
            Price = 3000m,
            Currency = "CZK",
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
            DeletedAt = DateTime.UtcNow
        };
        await _context.Camps.AddAsync(camp);
        await _context.SaveChangesAsync();

        // Act
        var result = await _repository.GetByIdWithOrganizerAsync(camp.Id);

        // Assert
        Assert.That(result, Is.Null);
    }

    [Test]
    public async Task GetByOrganizerIdAsync_ExcludesSoftDeletedCamps()
    {
        // Arrange
        var (_, organizer) = await SeedOrganizerAsync();
        await _context.Camps.AddAsync(new Camp
        {
            Id = Guid.NewGuid(), OrganizerId = organizer.Id, Name = "Active Camp",
            StartDate = DateTime.UtcNow.AddMonths(1), EndDate = DateTime.UtcNow.AddMonths(1).AddDays(14),
            Capacity = 30, Price = 3000m, Currency = "CZK",
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        });
        await _context.Camps.AddAsync(new Camp
        {
            Id = Guid.NewGuid(), OrganizerId = organizer.Id, Name = "Deleted Camp",
            StartDate = DateTime.UtcNow.AddMonths(2), EndDate = DateTime.UtcNow.AddMonths(2).AddDays(14),
            Capacity = 30, Price = 3000m, Currency = "CZK",
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
            DeletedAt = DateTime.UtcNow
        });
        await _context.SaveChangesAsync();

        // Act
        var (items, totalCount) = await _repository.GetByOrganizerIdAsync(organizer.Id, 1, 10, "createdAt");

        // Assert
        Assert.That(items.Count, Is.EqualTo(1));
        Assert.That(totalCount, Is.EqualTo(1));
        Assert.That(items[0].Name, Is.EqualTo("Active Camp"));
    }

    [Test]
    public async Task CountByOrganizerIdAsync_ExcludesSoftDeletedCamps()
    {
        // Arrange
        var (_, organizer) = await SeedOrganizerAsync();
        await _context.Camps.AddAsync(new Camp
        {
            Id = Guid.NewGuid(), OrganizerId = organizer.Id, Name = "Active Camp",
            StartDate = DateTime.UtcNow.AddMonths(1), EndDate = DateTime.UtcNow.AddMonths(1).AddDays(14),
            Capacity = 30, Price = 3000m, Currency = "CZK",
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        });
        await _context.Camps.AddAsync(new Camp
        {
            Id = Guid.NewGuid(), OrganizerId = organizer.Id, Name = "Deleted Camp",
            StartDate = DateTime.UtcNow.AddMonths(2), EndDate = DateTime.UtcNow.AddMonths(2).AddDays(14),
            Capacity = 30, Price = 3000m, Currency = "CZK",
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
            DeletedAt = DateTime.UtcNow
        });
        await _context.SaveChangesAsync();

        // Act
        var count = await _repository.CountByOrganizerIdAsync(organizer.Id);

        // Assert
        Assert.That(count, Is.EqualTo(1));
    }

    [Test]
    public async Task CountActiveCampsByOrganizerIdAsync_ExcludesSoftDeletedCamps()
    {
        // Arrange
        var (_, organizer) = await SeedOrganizerAsync();
        await _context.Camps.AddAsync(new Camp
        {
            Id = Guid.NewGuid(), OrganizerId = organizer.Id, Name = "Active Camp",
            StartDate = DateTime.UtcNow.AddMonths(1), EndDate = DateTime.UtcNow.AddMonths(1).AddDays(14),
            Capacity = 30, Price = 3000m, Currency = "CZK",
            IsRegistrationOpen = true,
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        });
        await _context.Camps.AddAsync(new Camp
        {
            Id = Guid.NewGuid(), OrganizerId = organizer.Id, Name = "Deleted Active Camp",
            StartDate = DateTime.UtcNow.AddMonths(2), EndDate = DateTime.UtcNow.AddMonths(2).AddDays(14),
            Capacity = 30, Price = 3000m, Currency = "CZK",
            IsRegistrationOpen = true,
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
            DeletedAt = DateTime.UtcNow
        });
        await _context.SaveChangesAsync();

        // Act
        var count = await _repository.CountActiveCampsByOrganizerIdAsync(organizer.Id);

        // Assert
        Assert.That(count, Is.EqualTo(1));
    }

    // --- CountOccupiedPlacesAsync / HasSubmittedApplicationsAsync Tests ---

    private async Task<(Camp camp, User parent)> SeedCampForApplicationsAsync()
    {
        var (_, organizer) = await SeedOrganizerAsync();
        var camp = new Camp
        {
            Id = Guid.NewGuid(),
            OrganizerId = organizer.Id,
            Name = "Test Camp",
            StartDate = DateTime.UtcNow.AddMonths(1),
            EndDate = DateTime.UtcNow.AddMonths(1).AddDays(14),
            Capacity = 30,
            Price = 3000m,
            Currency = "CZK",
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        await _context.Camps.AddAsync(camp);
        var parent = new User
        {
            Id = Guid.NewGuid(),
            Email = $"parent-{Guid.NewGuid():N}@test.com",
            PasswordHash = "hash",
            Role = UserRole.Parent,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        await _context.Users.AddAsync(parent);
        await _context.SaveChangesAsync();
        return (camp, parent);
    }

    private async Task AddApplicationAsync(Guid campId, Guid parentId, ApplicationStatus status, bool submitted)
    {
        await _context.Applications.AddAsync(new CampApplication
        {
            Id = Guid.NewGuid(),
            CampId = campId,
            ParentId = parentId,
            Status = status,
            SubmittedAt = submitted ? DateTime.UtcNow : null,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        });
        await _context.SaveChangesAsync();
    }

    [Test]
    public async Task CountOccupiedPlacesAsync_CountsOnlySubmittedNewPendingAndApproved()
    {
        // Arrange
        var (camp, parent) = await SeedCampForApplicationsAsync();
        await AddApplicationAsync(camp.Id, parent.Id, ApplicationStatus.New, submitted: true);
        await AddApplicationAsync(camp.Id, parent.Id, ApplicationStatus.PendingCompletion, submitted: true);
        await AddApplicationAsync(camp.Id, parent.Id, ApplicationStatus.Approved, submitted: true);
        await AddApplicationAsync(camp.Id, parent.Id, ApplicationStatus.Rejected, submitted: true);
        await AddApplicationAsync(camp.Id, parent.Id, ApplicationStatus.Cancelled, submitted: true);
        await AddApplicationAsync(camp.Id, parent.Id, ApplicationStatus.New, submitted: false);

        // Act
        var count = await _repository.CountOccupiedPlacesAsync(camp.Id);

        // Assert
        Assert.That(count, Is.EqualTo(3));
    }

    // D-128: a waiting application holds no place, whatever it waits for.
    [Test]
    public async Task CountOccupiedPlacesAsync_AWaitlistedApplicationHoldsNoPlace()
    {
        var (camp, parent) = await SeedCampForApplicationsAsync();
        await AddApplicationAsync(camp.Id, parent.Id, ApplicationStatus.Approved, submitted: true);
        await AddApplicationAsync(camp.Id, parent.Id, ApplicationStatus.Waitlisted, submitted: true);
        await AddApplicationAsync(camp.Id, parent.Id, ApplicationStatus.Waitlisted, submitted: true);

        var count = await _repository.CountOccupiedPlacesAsync(camp.Id);

        Assert.That(count, Is.EqualTo(1));
    }

    private async Task<Guid> AddWaitlistedWithOfferAsync(Guid campId, Guid parentId, WaitlistOfferStatus offerStatus, DateTime expiresAt)
    {
        var application = new CampApplication
        {
            Id = Guid.NewGuid(), CampId = campId, ParentId = parentId, Status = ApplicationStatus.Waitlisted,
            SubmittedAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        };
        await _context.Applications.AddAsync(application);
        await _context.WaitlistOffers.AddAsync(new WaitlistOffer
        {
            Id = Guid.NewGuid(), ApplicationId = application.Id, OfferedAt = expiresAt.AddDays(-3), ExpiresAt = expiresAt, Status = offerStatus
        });
        await _context.SaveChangesAsync();
        return application.Id;
    }

    // D-129: an open offer holds its place until its time, however late the background service closes it; a closed offer holds nothing.
    [Test]
    public async Task CountOccupiedPlacesAsync_AnOpenOfferHoldsAPlaceOnlyUntilItsTime()
    {
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(new DateTimeOffset(DateTime.UtcNow));
        var repository = new CampRepository(_repositoryContext, clock);
        var (camp, parent) = await SeedCampForApplicationsAsync();
        var (otherCamp, _) = await SeedCampForApplicationsAsync();
        await AddApplicationAsync(camp.Id, parent.Id, ApplicationStatus.Approved, submitted: true);
        await AddWaitlistedWithOfferAsync(camp.Id, parent.Id, WaitlistOfferStatus.Pending, clock.GetUtcNow().UtcDateTime.AddHours(1));
        await AddWaitlistedWithOfferAsync(otherCamp.Id, parent.Id, WaitlistOfferStatus.Pending, clock.GetUtcNow().UtcDateTime.AddHours(1));

        var whileOpen = await repository.CountOccupiedPlacesAsync(camp.Id);
        var heldByOffers = await repository.CountPlacesHeldByOffersAsync(camp.Id);
        clock.Advance(TimeSpan.FromHours(2));
        var afterItsTime = await repository.CountOccupiedPlacesAsync(camp.Id);

        Assert.Multiple(() =>
        {
            Assert.That(whileOpen, Is.EqualTo(2), "the approved application and the offered place");
            Assert.That(heldByOffers, Is.EqualTo(1));
            Assert.That(afterItsTime, Is.EqualTo(1), "the offer lapsed by the clock, though nobody closed it");
        });
    }

    [TestCase(WaitlistOfferStatus.Accepted)]
    [TestCase(WaitlistOfferStatus.Declined)]
    [TestCase(WaitlistOfferStatus.Expired)]
    [TestCase(WaitlistOfferStatus.Cancelled)]
    public async Task CountOccupiedPlacesAsync_AClosedOfferHoldsNoPlace(WaitlistOfferStatus closed)
    {
        var (camp, parent) = await SeedCampForApplicationsAsync();
        await AddWaitlistedWithOfferAsync(camp.Id, parent.Id, closed, DateTime.UtcNow.AddDays(2));

        var count = await _repository.CountOccupiedPlacesAsync(camp.Id);

        Assert.That(count, Is.EqualTo(0));
    }

    [Test]
    public async Task GetApplicationStatsAsync_CountsThePlacesHeldByOpenOffersAsTaken()
    {
        var (camp, parent) = await SeedCampForApplicationsAsync();
        var (otherCamp, _) = await SeedCampForApplicationsAsync();
        await AddApplicationAsync(camp.Id, parent.Id, ApplicationStatus.Approved, submitted: true);
        await AddWaitlistedWithOfferAsync(camp.Id, parent.Id, WaitlistOfferStatus.Pending, DateTime.UtcNow.AddDays(1));
        await AddWaitlistedWithOfferAsync(camp.Id, parent.Id, WaitlistOfferStatus.Declined, DateTime.UtcNow.AddDays(1));
        await AddApplicationAsync(camp.Id, parent.Id, ApplicationStatus.Waitlisted, submitted: true);

        var stats = await _repository.GetApplicationStatsAsync([camp.Id, otherCamp.Id]);

        Assert.That(stats[camp.Id].OccupiedPlaces, Is.EqualTo(2));
        Assert.That(stats[otherCamp.Id].OccupiedPlaces, Is.EqualTo(0));
    }

    // D-133: the substitutes a free place could still be offered to: the waiting ones without a live offer. A live offer (Pending and not past its time) already holds a place of its
    // own; an offer past its time holds nothing, so that application counts again, and so does one whose offer was answered or closed.
    [Test]
    public async Task CountWaitingWithoutOfferAsync_CountsTheWaitingOnesThatHaveNoLiveOffer()
    {
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(new DateTimeOffset(DateTime.UtcNow));
        var repository = new CampRepository(_repositoryContext, clock);
        var (camp, parent) = await SeedCampForApplicationsAsync();
        var (otherCamp, _) = await SeedCampForApplicationsAsync();
        var now = clock.GetUtcNow().UtcDateTime;
        await AddApplicationAsync(camp.Id, parent.Id, ApplicationStatus.Waitlisted, submitted: true);                                  // waits, no offer
        await AddWaitlistedWithOfferAsync(camp.Id, parent.Id, WaitlistOfferStatus.Pending, now.AddHours(1));                           // waits, live offer: not counted
        await AddWaitlistedWithOfferAsync(camp.Id, parent.Id, WaitlistOfferStatus.Pending, now.AddHours(-1));                          // waits, the offer lapsed
        await AddWaitlistedWithOfferAsync(camp.Id, parent.Id, WaitlistOfferStatus.Declined, now.AddHours(1));                          // waits, declined
        await AddApplicationAsync(camp.Id, parent.Id, ApplicationStatus.Approved, submitted: true);                                    // not waiting
        await AddApplicationAsync(camp.Id, parent.Id, ApplicationStatus.Waitlisted, submitted: false);                                 // a draft is nobody's turn
        await AddApplicationAsync(otherCamp.Id, parent.Id, ApplicationStatus.Waitlisted, submitted: true);                             // another event

        var whileTheLiveOfferIsOpen = await repository.CountWaitingWithoutOfferAsync(camp.Id);
        clock.Advance(TimeSpan.FromHours(2));
        var afterItLapsed = await repository.CountWaitingWithoutOfferAsync(camp.Id);

        Assert.Multiple(() =>
        {
            Assert.That(whileTheLiveOfferIsOpen, Is.EqualTo(3), "no offer, a lapsed offer, a declined offer");
            Assert.That(afterItLapsed, Is.EqualTo(4), "the offer that was live lapsed by the clock, so its application can be offered a place again");
        });
    }

    [Test]
    public async Task GetApplicationStatsAsync_ReportsHowManySubstitutesWaitWithoutALiveOffer()
    {
        var (camp, parent) = await SeedCampForApplicationsAsync();
        var (otherCamp, _) = await SeedCampForApplicationsAsync();
        await AddApplicationAsync(camp.Id, parent.Id, ApplicationStatus.Waitlisted, submitted: true);
        await AddWaitlistedWithOfferAsync(camp.Id, parent.Id, WaitlistOfferStatus.Pending, DateTime.UtcNow.AddDays(1));

        var stats = await _repository.GetApplicationStatsAsync([camp.Id, otherCamp.Id]);

        Assert.That(stats[camp.Id].WaitingWithoutOffer, Is.EqualTo(1), "the one with a live offer holds a place of its own");
        Assert.That(stats[otherCamp.Id].WaitingWithoutOffer, Is.EqualTo(0));
    }

    [Test]
    public async Task CountOccupiedPlacesAsync_NoApplications_ReturnsZero()
    {
        // Arrange
        var (camp, _) = await SeedCampForApplicationsAsync();

        // Act
        var count = await _repository.CountOccupiedPlacesAsync(camp.Id);

        // Assert
        Assert.That(count, Is.EqualTo(0));
    }

    [Test]
    public async Task GetApplicationStatsAsync_ReturnsOccupiedPendingAndGenderPerCamp()
    {
        // Arrange
        var (camp, parent) = await SeedCampForApplicationsAsync();
        var (otherCamp, _) = await SeedCampForApplicationsAsync();
        var apps = new[]
        {
            (Status: ApplicationStatus.New, Submitted: true, Gender: (Gender?)Gender.Male),
            (Status: ApplicationStatus.Approved, Submitted: true, Gender: (Gender?)Gender.Female),
            (Status: ApplicationStatus.PendingCompletion, Submitted: true, Gender: (Gender?)null),
            (Status: ApplicationStatus.Cancelled, Submitted: true, Gender: (Gender?)Gender.Male),
            (Status: ApplicationStatus.New, Submitted: false, Gender: (Gender?)Gender.Male),
        };
        foreach (var (status, submitted, gender) in apps)
        {
            var app = new CampApplication
            {
                Id = Guid.NewGuid(), CampId = camp.Id, ParentId = parent.Id, Status = status,
                SubmittedAt = submitted ? DateTime.UtcNow : null, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
            };
            await _context.Applications.AddAsync(app);
            if (gender is not null)
            {
                await _context.ChildInfos.AddAsync(new ChildInfo
                {
                    Id = Guid.NewGuid(), ApplicationId = app.Id, FirstName = "Test", LastName = "Child",
                    DateOfBirth = DateTime.UtcNow.AddYears(-10), Gender = gender, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
                });
            }
        }
        await _context.SaveChangesAsync();

        // Act
        var stats = await _repository.GetApplicationStatsAsync(new List<Guid> { camp.Id, otherCamp.Id });

        // Assert
        Assert.That(stats[camp.Id].OccupiedPlaces, Is.EqualTo(3));
        Assert.That(stats[camp.Id].PendingApplications, Is.EqualTo(1));
        Assert.That(stats[camp.Id].GenderBreakdown.MaleCount, Is.EqualTo(1));
        Assert.That(stats[camp.Id].GenderBreakdown.FemaleCount, Is.EqualTo(1));
        Assert.That(stats[otherCamp.Id].OccupiedPlaces, Is.EqualTo(0));
    }

    [Test]
    public async Task HasSubmittedApplicationsAsync_OnlyDrafts_ReturnsFalse()
    {
        // Arrange
        var (camp, parent) = await SeedCampForApplicationsAsync();
        await AddApplicationAsync(camp.Id, parent.Id, ApplicationStatus.New, submitted: false);

        // Act & Assert
        Assert.That(await _repository.HasSubmittedApplicationsAsync(camp.Id), Is.False);
    }

    [Test]
    public async Task HasSubmittedApplicationsAsync_CancelledSubmittedApplication_ReturnsTrue()
    {
        // Arrange
        var (camp, parent) = await SeedCampForApplicationsAsync();
        await AddApplicationAsync(camp.Id, parent.Id, ApplicationStatus.Cancelled, submitted: true);

        // Act & Assert
        Assert.That(await _repository.HasSubmittedApplicationsAsync(camp.Id), Is.True);
    }

    [Test]
    public async Task GetGenderBreakdownByCampIdAsync_IgnoresDraftsAndCancelledApplications()
    {
        // Arrange
        var (camp, parent) = await SeedCampForApplicationsAsync();
        foreach (var (status, submitted) in new[] { (ApplicationStatus.New, false), (ApplicationStatus.Cancelled, true), (ApplicationStatus.Approved, true) })
        {
            var app = new CampApplication
            {
                Id = Guid.NewGuid(),
                CampId = camp.Id,
                ParentId = parent.Id,
                Status = status,
                SubmittedAt = submitted ? DateTime.UtcNow : null,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };
            await _context.Applications.AddAsync(app);
            await _context.ChildInfos.AddAsync(new ChildInfo
            {
                Id = Guid.NewGuid(),
                ApplicationId = app.Id,
                FirstName = "Test",
                LastName = "Child",
                DateOfBirth = DateTime.UtcNow.AddYears(-10),
                Gender = Gender.Male,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            });
        }
        await _context.SaveChangesAsync();

        // Act
        var result = await _repository.GetGenderBreakdownByCampIdAsync(camp.Id);

        // Assert
        Assert.That(result.MaleCount, Is.EqualTo(1));
    }

    // --- CountAllAsync Tests ---

    [Test]
    public async Task CountAllAsync_IgnoresSoftDeletedCamps()
    {
        // Arrange (domain#26): the admin dashboard counted deleted camps
        var (_, organizer) = await SeedOrganizerAsync();
        foreach (var deletedAt in new DateTime?[] { null, DateTime.UtcNow })
        {
            await _context.Camps.AddAsync(new Camp
            {
                Id = Guid.NewGuid(),
                OrganizerId = organizer.Id,
                Name = "Camp",
                StartDate = DateTime.UtcNow.AddMonths(1),
                EndDate = DateTime.UtcNow.AddMonths(1).AddDays(14),
                Capacity = 30,
                Price = 3000m,
                Currency = "CZK",
                DeletedAt = deletedAt,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            });
        }
        await _context.SaveChangesAsync();

        // Act
        var count = await _repository.CountAllAsync();

        // Assert
        Assert.That(count, Is.EqualTo(1));
    }

    [Test]
    public async Task CountAllAsync_EmptyDatabase_ReturnsZero()
    {
        // Act
        var count = await _repository.CountAllAsync();

        // Assert
        Assert.That(count, Is.EqualTo(0));
    }

    // --- GetGenderBreakdownByCampIdAsync Tests ---

    private async Task<(Camp camp, User parentUser)> SeedCampWithParentAsync()
    {
        var (_, organizer) = await SeedOrganizerAsync();
        var camp = new Camp
        {
            Id = Guid.NewGuid(),
            OrganizerId = organizer.Id,
            Name = "Gender Test Camp",
            StartDate = DateTime.UtcNow.AddMonths(1),
            EndDate = DateTime.UtcNow.AddMonths(1).AddDays(14),
            Capacity = 50,
            Price = 3000m,
            Currency = "CZK",
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        await _context.Camps.AddAsync(camp);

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
        await _context.SaveChangesAsync();

        return (camp, parentUser);
    }

    private async Task SeedApplicationWithChildAsync(Guid campId, Guid parentId, Gender? gender)
    {
        var app = new CampApplication
        {
            Id = Guid.NewGuid(),
            CampId = campId,
            ParentId = parentId,
            Status = ApplicationStatus.Approved,
            SubmittedAt = DateTime.UtcNow,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        await _context.Applications.AddAsync(app);

        var childInfo = new ChildInfo
        {
            Id = Guid.NewGuid(),
            ApplicationId = app.Id,
            FirstName = "Test",
            LastName = "Child",
            DateOfBirth = DateTime.UtcNow.AddYears(-10),
            Gender = gender,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        await _context.ChildInfos.AddAsync(childInfo);
        await _context.SaveChangesAsync();
    }

    [Test]
    public async Task GetGenderBreakdownByCampIdAsync_CountsEachGender_IgnoringChildrenWithoutGender()
    {
        // Arrange
        var (camp, parentUser) = await SeedCampWithParentAsync();
        await SeedApplicationWithChildAsync(camp.Id, parentUser.Id, Gender.Male);
        await SeedApplicationWithChildAsync(camp.Id, parentUser.Id, Gender.Male);
        await SeedApplicationWithChildAsync(camp.Id, parentUser.Id, Gender.Female);
        await SeedApplicationWithChildAsync(camp.Id, parentUser.Id, Gender.Female);
        await SeedApplicationWithChildAsync(camp.Id, parentUser.Id, Gender.Female);
        await SeedApplicationWithChildAsync(camp.Id, parentUser.Id, Gender.Other);
        await SeedApplicationWithChildAsync(camp.Id, parentUser.Id, null); // nevyplněné pohlaví se nepočítá nikam

        // Act
        var result = await _repository.GetGenderBreakdownByCampIdAsync(camp.Id);

        // Assert
        Assert.That(result.MaleCount, Is.EqualTo(2));
        Assert.That(result.FemaleCount, Is.EqualTo(3));
        Assert.That(result.OtherCount, Is.EqualTo(1));
    }

    [Test]
    public async Task GetGenderBreakdownByCampIdAsync_NoApplications_ReturnsAllZeros()
    {
        // Arrange
        var (camp, _) = await SeedCampWithParentAsync();

        // Act
        var result = await _repository.GetGenderBreakdownByCampIdAsync(camp.Id);

        // Assert
        Assert.That(result.MaleCount, Is.EqualTo(0));
        Assert.That(result.FemaleCount, Is.EqualTo(0));
        Assert.That(result.OtherCount, Is.EqualTo(0));
    }

    [Test]
    public async Task GetGenderBreakdownByCampIdAsync_OnlyCountsApplicationsForGivenCamp()
    {
        // Arrange
        var (camp, parentUser) = await SeedCampWithParentAsync();
        await SeedApplicationWithChildAsync(camp.Id, parentUser.Id, Gender.Male);

        // Create another camp with a Female application
        var organizer2 = await _context.Organizers.FirstAsync();
        var otherCamp = new Camp
        {
            Id = Guid.NewGuid(),
            OrganizerId = organizer2.Id,
            Name = "Other Camp",
            StartDate = DateTime.UtcNow.AddMonths(2),
            EndDate = DateTime.UtcNow.AddMonths(2).AddDays(14),
            Capacity = 30,
            Price = 3000m,
            Currency = "CZK",
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        await _context.Camps.AddAsync(otherCamp);
        await _context.SaveChangesAsync();
        await SeedApplicationWithChildAsync(otherCamp.Id, parentUser.Id, Gender.Female);

        // Act
        var result = await _repository.GetGenderBreakdownByCampIdAsync(camp.Id);

        // Assert
        Assert.That(result.MaleCount, Is.EqualTo(1));
        Assert.That(result.FemaleCount, Is.EqualTo(0));
        Assert.That(result.OtherCount, Is.EqualTo(0));
    }

    // --- GetPublicCampsAsync: veřejný katalog ---

    /// <summary>
    /// Katalog: Les (6–10 let, 1.–14. 7., Brno, 4 500 Kč), Hory (11–15 let, 1.–10. 8., Praha, 3 900 Kč),
    /// Voda (bez věkového omezení, 15.–20. 7., Praha, 5 200 Kč); smazaný a zavřený tábor se nezobrazí nikdy.
    /// </summary>
    private async Task SeedCatalogAsync()
    {
        var (_, organizer) = await SeedOrganizerAsync();
        _context.Camps.AddRange(
            CatalogCamp(organizer.Id, "Les", 6, 10, "2026-07-01", "2026-07-14", "Brno", 4500m, created: 1, description: "Stopování a táboráky"),
            CatalogCamp(organizer.Id, "Hory", 11, 15, "2026-08-01", "2026-08-10", "Praha", 3900m, created: 2),
            CatalogCamp(organizer.Id, "Voda", null, null, "2026-07-15", "2026-07-20", "Praha", 5200m, created: 3),
            CatalogCamp(organizer.Id, "Smazaný", 6, 15, "2026-07-01", "2026-07-14", "Praha", 1000m, created: 4, deleted: true),
            CatalogCamp(organizer.Id, "Zavřený", 6, 15, "2026-07-01", "2026-07-14", "Praha", 1000m, created: 5, open: false));
        await _context.SaveChangesAsync();
    }

    private static Camp CatalogCamp(Guid organizerId, string name, int? minAge, int? maxAge, string start, string end,
        string location, decimal price, int created, string? description = null, bool deleted = false, bool open = true) => new()
    {
        Id = Guid.NewGuid(),
        OrganizerId = organizerId,
        Name = name,
        Description = description,
        MinAge = minAge,
        MaxAge = maxAge,
        StartDate = DateTime.Parse(start),
        EndDate = DateTime.Parse(end),
        Location = location,
        Capacity = 30,
        Price = price,
        IsRegistrationOpen = open,
        DeletedAt = deleted ? DateTime.UtcNow : null,
        CreatedAt = new DateTime(2026, 1, created, 0, 0, 0, DateTimeKind.Utc),
        UpdatedAt = DateTime.UtcNow
    };

    private static IEnumerable<TestCaseData> CatalogQueries()
    {
        yield return Case("bez filtru, nejnovější první", null, null, null, null, null, null, "", "Voda", "Hory", "Les");
        yield return Case("hledání v názvu i popisu", "TÁBORÁK", null, null, null, null, null, "", "Les");
        // Věk: tábor se zobrazí, když se jeho rozsah překrývá s hledaným (tábor bez omezení vždy).
        yield return Case("od 12 let", null, 12, null, null, null, null, "", "Voda", "Hory");
        yield return Case("do 8 let", null, null, 8, null, null, null, "", "Voda", "Les");
        yield return Case("10–11 let", null, 10, 11, null, null, null, "", "Voda", "Hory", "Les");
        // Termín: tábor se zobrazí, když se jeho termín překrývá s hledaným.
        yield return Case("termín od 15. 7.", null, null, null, "2026-07-15", null, null, "", "Voda", "Hory");
        yield return Case("termín do 14. 7.", null, null, null, null, "2026-07-14", null, "", "Les");
        yield return Case("místo bez ohledu na velikost písmen", null, null, null, null, null, "praha", "", "Voda", "Hory");
        // D-047: hledání ignoruje diakritiku a okrajové mezery (databáze: PostgreSQL unaccent, ověřeno v integračních testech).
        yield return Case("hledání bez diakritiky a s mezerou na konci", "  taborak ", null, null, null, null, null, "", "Les");
        yield return Case("hledání v popisu bez diakritiky", "stopovani", null, null, null, null, null, "", "Les");
        yield return Case("místo s mezerami", null, null, null, null, null, " PRAHA ", "", "Voda", "Hory");
        yield return Case("řazení podle názvu", null, null, null, null, null, null, "name", "Hory", "Les", "Voda");
        yield return Case("řazení podle začátku", null, null, null, null, null, null, "startDate", "Les", "Voda", "Hory");
        yield return Case("řazení podle ceny", null, null, null, null, null, null, "price", "Hory", "Les", "Voda");

        static TestCaseData Case(string name, string? search, int? minAge, int? maxAge, string? from, string? to,
            string? location, string sortBy, params string[] expected) =>
            new TestCaseData(search, minAge, maxAge, from is null ? null : DateTime.Parse(from), to is null ? null : DateTime.Parse(to),
                location, sortBy, expected).SetArgDisplayNames(name);
    }

    [TestCaseSource(nameof(CatalogQueries))]
    public async Task GetPublicCampsAsync_ShowsOnlyOpenNotDeletedCampsMatchingTheQuery(string? search, int? minAge, int? maxAge,
        DateTime? dateFrom, DateTime? dateTo, string? location, string sortBy, string[] expectedCamps)
    {
        await SeedCatalogAsync();

        var (items, total) = await _repository.GetPublicCampsAsync(search, minAge, maxAge, dateFrom, dateTo, location, 1, 20, sortBy, organizerId: null);

        Assert.That(items.Select(c => c.Name), Is.EqualTo(expectedCamps));
        Assert.That(total, Is.EqualTo(expectedCamps.Length));
        Assert.That(items.Select(c => c.Organizer.OrganizationName), Is.All.EqualTo("Test Org"));
    }

    [Test]
    public async Task GetPublicCampsAsync_SecondPage_ReturnsThatPageAndTheTotal()
    {
        await SeedCatalogAsync();

        var (items, total) = await _repository.GetPublicCampsAsync(null, null, null, null, null, null, page: 2, pageSize: 2, sortBy: "name", organizerId: null);

        Assert.That(total, Is.EqualTo(3));
        Assert.That(items.Select(c => c.Name), Is.EqualTo(new[] { "Voda" }));
    }

    [Test]
    public async Task ParentCatalog_FiltersBeforePaging_AndExcludesDraftsExpiredOffersAndOtherParents()
    {
        var (_, organizer) = await SeedOrganizerAsync();
        var parent = Guid.NewGuid();
        var other = Guid.NewGuid();
        var now = DateTime.UtcNow;
        var camps = Enumerable.Range(1, 10).Select(i => CatalogCamp(organizer.Id, $"Camp {i}", null, null,
            "2027-07-01", "2027-07-10", "Praha", 1000m, i, open: i != 1)).ToArray();
        _context.Camps.AddRange(camps);

        CampApplication Add(int camp, Guid owner, ApplicationStatus status, bool submitted = true)
        {
            var application = new CampApplication { Id = Guid.NewGuid(), CampId = camps[camp].Id, ParentId = owner,
                Status = status, SubmittedAt = submitted ? now : null, CreatedAt = now, UpdatedAt = now };
            _context.Applications.Add(application);
            return application;
        }

        Add(0, parent, ApplicationStatus.Approved);
        Add(0, parent, ApplicationStatus.New); // siblings must not duplicate the event
        Add(1, parent, ApplicationStatus.PendingCompletion);
        Add(2, parent, ApplicationStatus.New, submitted: false);
        Add(3, other, ApplicationStatus.New);
        var offered = Add(4, parent, ApplicationStatus.Waitlisted);
        Add(4, parent, ApplicationStatus.New); // another child is already registered for the same event
        var expired = Add(5, parent, ApplicationStatus.Waitlisted);
        var foreign = Add(6, other, ApplicationStatus.Waitlisted);
        var declined = Add(7, parent, ApplicationStatus.Waitlisted);
        Add(8, parent, ApplicationStatus.Rejected);
        var cancelled = Add(9, parent, ApplicationStatus.Cancelled);
        _context.WaitlistOffers.AddRange(
            new WaitlistOffer { Id = Guid.NewGuid(), ApplicationId = offered.Id, OfferedAt = now, ExpiresAt = now.AddDays(1) },
            new WaitlistOffer { Id = Guid.NewGuid(), ApplicationId = expired.Id, OfferedAt = now.AddDays(-2), ExpiresAt = now.AddDays(-1) },
            new WaitlistOffer { Id = Guid.NewGuid(), ApplicationId = foreign.Id, OfferedAt = now, ExpiresAt = now.AddDays(1) },
            new WaitlistOffer { Id = Guid.NewGuid(), ApplicationId = declined.Id, OfferedAt = now, ExpiresAt = now.AddDays(1), Status = WaitlistOfferStatus.Declined },
            new WaitlistOffer { Id = Guid.NewGuid(), ApplicationId = cancelled.Id, OfferedAt = now, ExpiresAt = now.AddDays(1) });
        await _context.SaveChangesAsync();

        var registered = await _repository.GetParentCampsAsync(parent, false, null, null, null, null, null, null, 2, 1, "name");
        var reserved = await _repository.GetParentCampsAsync(parent, true, null, null, null, null, null, null, 1, 10, "name");
        var publicCatalog = await _repository.GetPublicCampsAsync(null, null, null, null, null, null, 1, 20, "name", null);

        Assert.Multiple(() =>
        {
            Assert.That(registered.TotalCount, Is.EqualTo(3));
            Assert.That(registered.Items.Select(c => c.Id), Is.EqualTo(new[] { camps[1].Id }));
            Assert.That(reserved.TotalCount, Is.EqualTo(1));
            Assert.That(reserved.Items.Select(c => c.Id), Is.EqualTo(new[] { camps[4].Id }));
            Assert.That(publicCatalog.Items.Select(c => c.Id), Does.Not.Contain(camps[0].Id));
        });
    }

    // The demo: the catalog of one organizer, the events of the others are not in it and are not counted.
    [Test]
    public async Task ThePublicCatalog_OfOneOrganizer_HasOnlyHisEventsAndTypes()
    {
        var (_, organizer) = await SeedOrganizerAsync();
        var other = await SeedSecondOrganizerAsync();
        await SeedEventAsync(organizer, EventType.Training, open: true);
        await SeedEventAsync(other, EventType.Camp, open: true);

        var (items, total) = await _repository.GetPublicCampsAsync(null, null, null, null, null, null, 1, 20, "name", organizer.Id);
        var types = await _repository.GetPublicEventTypesAsync(organizer.Id);

        Assert.Multiple(() =>
        {
            Assert.That(items.Select(c => c.OrganizerId), Is.EqualTo(new[] { organizer.Id }));
            Assert.That(total, Is.EqualTo(1));
            Assert.That(types, Is.EqualTo(new[] { EventType.Training }));
        });
    }

    private async Task SeedEventAsync(Organizer organizer, EventType eventType, bool open = false, bool deleted = false)
    {
        await _context.Camps.AddAsync(new Camp
        {
            Id = Guid.NewGuid(),
            OrganizerId = organizer.Id,
            Name = $"Event {Guid.NewGuid():N}",
            EventType = eventType,
            StartDate = DateTime.UtcNow.AddMonths(1),
            EndDate = DateTime.UtcNow.AddMonths(1).AddDays(3),
            Capacity = 20,
            Price = 1000m,
            Currency = "CZK",
            IsRegistrationOpen = open,
            DeletedAt = deleted ? DateTime.UtcNow : null,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        });
        await _context.SaveChangesAsync();
    }

    private async Task<Organizer> SeedSecondOrganizerAsync()
    {
        var user = new User
        {
            Id = Guid.NewGuid(), Email = "other@test.com", PasswordHash = "hash", Role = UserRole.Organizer,
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        };
        var organizer = new Organizer
        {
            Id = Guid.NewGuid(), UserId = user.Id, OrganizationName = "Other Org", ContactEmail = "other@test.com",
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        };
        await _context.Users.AddAsync(user);
        await _context.Organizers.AddAsync(organizer);
        await _context.SaveChangesAsync();
        return organizer;
    }

    // D-092: the menu and the summaries of an organizer are named after the types of his own, not deleted events.
    [Test]
    public async Task GetEventTypesAsync_OfOneOrganizer_IsTheDistinctTypesOfHisNotDeletedEvents()
    {
        var (_, organizer) = await SeedOrganizerAsync();
        var other = await SeedSecondOrganizerAsync();
        await SeedEventAsync(organizer, EventType.Training);
        await SeedEventAsync(organizer, EventType.Training, open: true);
        await SeedEventAsync(organizer, EventType.Camp, deleted: true);
        await SeedEventAsync(other, EventType.Other);

        var types = await _repository.GetEventTypesAsync(organizer.Id);

        Assert.That(types, Is.EqualTo(new[] { EventType.Training }));
    }

    [Test]
    public async Task GetEventTypesAsync_WithoutOrganizer_IsTheDistinctTypesOfTheWholePlatform()
    {
        var (_, organizer) = await SeedOrganizerAsync();
        var other = await SeedSecondOrganizerAsync();
        await SeedEventAsync(organizer, EventType.Training);
        await SeedEventAsync(other, EventType.Other);
        await SeedEventAsync(other, EventType.Camp, deleted: true);

        var types = await _repository.GetEventTypesAsync(null);

        Assert.That(types, Is.EquivalentTo(new[] { EventType.Training, EventType.Other }));
    }

    [Test]
    public async Task GetEventTypesAsync_OrganizerWithoutEvents_IsEmpty()
    {
        var (_, organizer) = await SeedOrganizerAsync();

        Assert.That(await _repository.GetEventTypesAsync(organizer.Id), Is.Empty);
        Assert.That(await _repository.GetEventTypesAsync(null), Is.Empty);
    }

    // D-092: the public catalog is named after the events it offers: open registration, not deleted.
    [Test]
    public async Task GetPublicEventTypesAsync_IsTheDistinctTypesOfOpenNotDeletedEvents()
    {
        var (_, organizer) = await SeedOrganizerAsync();
        var other = await SeedSecondOrganizerAsync();
        await SeedEventAsync(organizer, EventType.Training, open: true);
        await SeedEventAsync(other, EventType.Training, open: true);
        await SeedEventAsync(organizer, EventType.Camp, open: false);
        await SeedEventAsync(other, EventType.Other, open: true, deleted: true);

        var types = await _repository.GetPublicEventTypesAsync(organizerId: null);

        Assert.That(types, Is.EqualTo(new[] { EventType.Training }));
    }
}
