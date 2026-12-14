using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

/// <summary>
/// Pravidla, která drží až databáze (unikátní a filtrované indexy, ON DELETE, řazení textově uložených enumů).
/// EF InMemory v unit testech nevynucuje nic z toho, proto se ověřují tady nad PostgreSQL. Mazání jde přes
/// <c>ExecuteDeleteAsync</c>, aby rozhodla databáze, ne klientský cascade change trackeru.
/// </summary>
public class DatabaseConstraintTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory();

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    [Test]
    public async Task DeletingCamp_RemovesItsApplicationsWithChildAndGuardian()
    {
        var s = await _factory.SeedInvoiceScenarioAsync();

        await _factory.WithDbAsync(db => db.Camps.Where(c => c.Id == s.CampId).ExecuteDeleteAsync());

        var remaining = await _factory.WithDbAsync(async db => new[]
        {
            await db.Applications.CountAsync(a => a.Id == s.ApplicationId),
            await db.ChildInfos.CountAsync(c => c.ApplicationId == s.ApplicationId),
            await db.PrimaryGuardians.CountAsync(g => g.ApplicationId == s.ApplicationId),
        });
        Assert.That(remaining, Is.EqualTo(new[] { 0, 0, 0 }));
    }

    [Test]
    public async Task CustomFieldValue_SecondAnswerToTheSameFieldOfAnApplication_IsRejected()
    {
        var s = await _factory.SeedInvoiceScenarioAsync();
        var fieldId = await SeedCustomFieldAsync(s.CampId);
        await _factory.WithDbAsync(async db =>
        {
            db.CustomFieldValues.Add(Answer(s.ApplicationId, fieldId, "první"));
            await db.SaveChangesAsync();
        });

        var error = await SqlStateOfAsync(async db =>
        {
            db.CustomFieldValues.Add(Answer(s.ApplicationId, fieldId, "druhá"));
            await db.SaveChangesAsync();
        });

        Assert.That(error, Is.EqualTo(PostgresErrorCodes.UniqueViolation));
    }

    // Odpovědi rodičů se nesmí ztratit tím, že pořadatel smaže pole formuláře.
    [Test]
    public async Task DeletingCustomField_WithParentAnswers_IsRestricted()
    {
        var s = await _factory.SeedInvoiceScenarioAsync();
        var fieldId = await SeedCustomFieldAsync(s.CampId);
        await _factory.WithDbAsync(async db =>
        {
            db.CustomFieldValues.Add(Answer(s.ApplicationId, fieldId, "odpověď"));
            await db.SaveChangesAsync();
        });

        var error = await SqlStateOfAsync(db => db.CustomFields.Where(f => f.Id == fieldId).ExecuteDeleteAsync());

        Assert.That(error, Is.EqualTo(PostgresErrorCodes.ForeignKeyViolation));
        Assert.That(await _factory.WithDbAsync(db => db.CustomFieldValues.CountAsync(v => v.CustomFieldId == fieldId)), Is.EqualTo(1));
    }

    // Pole bez odpovědí lze smazat a jeho možnosti (výběrové pole) zmizí s ním; možnosti jiného pole zůstanou.
    [Test]
    public async Task DeletingCustomField_RemovesOnlyItsOwnOptions()
    {
        var s = await _factory.SeedInvoiceScenarioAsync();
        var deletedFieldId = await SeedCustomFieldAsync(s.CampId);
        var keptFieldId = await SeedCustomFieldAsync(s.CampId);
        await _factory.WithDbAsync(async db =>
        {
            db.CustomFieldOptions.AddRange(Option(deletedFieldId, "S"), Option(deletedFieldId, "M"), Option(keptFieldId, "L"));
            await db.SaveChangesAsync();
        });

        await _factory.WithDbAsync(db => db.CustomFields.Where(f => f.Id == deletedFieldId).ExecuteDeleteAsync());

        var remaining = await _factory.WithDbAsync(db => db.CustomFieldOptions
            .Where(o => o.CustomFieldId == deletedFieldId || o.CustomFieldId == keptFieldId)
            .Select(o => o.Value).ToListAsync());
        Assert.That(remaining, Is.EqualTo(new[] { "L" }));
    }

    // Registrace kontroluje existenci e-mailu a pak vkládá; souběžné registrace stejného e-mailu zastaví až index.
    [Test]
    public async Task User_SecondAccountWithTheSameEmail_IsRejected()
    {
        var registered = await _factory.RegisterOrganizerAsync();

        var error = await SqlStateOfAsync(async db =>
        {
            db.Users.Add(new User
            {
                Id = Guid.NewGuid(), Email = registered.Email, PasswordHash = "hash", Role = UserRole.Parent,
                CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
            });
            await db.SaveChangesAsync();
        });

        Assert.That(error, Is.EqualTo(PostgresErrorCodes.UniqueViolation));
    }

    // Smazáním účtu, který dokument posoudil, dokument nezmizí; jen ztratí odkaz na posuzovatele.
    [Test]
    public async Task DeletingReviewer_KeepsTheReviewedDocument_WithoutReviewer()
    {
        var s = await _factory.SeedInvoiceScenarioAsync();
        var reviewerId = Guid.NewGuid();
        var documentId = Guid.NewGuid();
        await _factory.WithDbAsync(async db =>
        {
            var requiredDocument = new CampRequiredDocument
            {
                Id = Guid.NewGuid(), CampId = s.CampId, Name = "Potvrzení od lékaře", CreatedAt = DateTime.UtcNow,
            };
            db.Users.Add(new User
            {
                Id = reviewerId, Email = $"posuzovatel-{reviewerId:N}@tabor.cz", PasswordHash = "hash",
                Role = UserRole.Organizer, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
            });
            db.CampRequiredDocuments.Add(requiredDocument);
            db.ApplicationDocuments.Add(new ApplicationDocument
            {
                Id = documentId, ApplicationId = s.ApplicationId, RequiredDocumentId = requiredDocument.Id,
                FileName = "potvrzeni.pdf", StoragePath = "documents/potvrzeni.pdf", FileSize = 1024,
                ContentType = "application/pdf", Status = ApplicationDocumentStatus.Approved,
                ReviewedByUserId = reviewerId, ReviewedAt = DateTime.UtcNow,
                UploadedAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
            });
            await db.SaveChangesAsync();
        });

        await _factory.WithDbAsync(db => db.Users.Where(u => u.Id == reviewerId).ExecuteDeleteAsync());

        var document = await _factory.WithDbAsync(db => db.ApplicationDocuments.AsNoTracking().SingleAsync(d => d.Id == documentId));
        Assert.That(document.ReviewedByUserId, Is.Null);
        Assert.That(document.Status, Is.EqualTo(ApplicationDocumentStatus.Approved));
    }

    // Stav se ukládá jako text, takže PostgreSQL řadí podle názvu stavu, ne podle hodnoty enumu (InMemory řadí podle
    // čísla). Zamýšlené pořadí stavů není rozhodnuté; test drží jen to, co musí platit pro každé pořadí: stejné stavy
    // jsou u sebe a sestupné řazení je přesný opak vzestupného.
    [Test]
    public async Task ApplicationsSortedByStatus_GroupEqualStatuses_AndDescendingReversesTheGroups()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var campId = await _factory.SeedCampAsync(organizer);
        foreach (var status in new[] { ApplicationStatus.New, ApplicationStatus.Approved, ApplicationStatus.New,
                     ApplicationStatus.Rejected, ApplicationStatus.Approved, ApplicationStatus.PendingCompletion })
        {
            await _factory.SeedApprovedApplicationAsync(campId, await _factory.RegisterParentAsync(), status);
        }

        var ascending = await StatusGroupsAsync(campId, "status");
        var descending = await StatusGroupsAsync(campId, "status_desc");

        Assert.That(ascending, Is.Unique, "stejné stavy jsou u sebe");
        Assert.That(ascending, Is.EquivalentTo(new[]
        {
            ApplicationStatus.New, ApplicationStatus.Approved, ApplicationStatus.Rejected, ApplicationStatus.PendingCompletion
        }));
        Assert.That(descending, Is.EqualTo(ascending.AsEnumerable().Reverse()));
    }

    // Pohlaví je také textový sloupec: PostgreSQL řadí podle názvu (Female, Male, Other).
    [Test]
    public async Task ApplicationsSortedByGender_FollowTheStoredNames()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var campId = await _factory.SeedCampAsync(organizer);
        foreach (var gender in new[] { Gender.Male, Gender.Other, Gender.Female })
        {
            var applicationId = await _factory.SeedApprovedApplicationAsync(campId, await _factory.RegisterParentAsync());
            await _factory.WithDbAsync(async db =>
            {
                var child = await db.ChildInfos.SingleAsync(c => c.ApplicationId == applicationId);
                child.Gender = gender;
                await db.SaveChangesAsync();
            });
        }

        var ascending = await GendersAsync(campId, "gender");
        var descending = await GendersAsync(campId, "gender_desc");

        Assert.That(ascending, Is.EqualTo(new Gender?[] { Gender.Female, Gender.Male, Gender.Other }));
        Assert.That(descending, Is.EqualTo(new Gender?[] { Gender.Other, Gender.Male, Gender.Female }));
    }

    private async Task<List<Gender?>> GendersAsync(Guid campId, string sortBy)
    {
        using var scope = _factory.Services.CreateScope();
        var (items, _) = await scope.ServiceProvider.GetRequiredService<IApplicationRepository>()
            .GetByCampIdAsync(campId, null, null, null, 1, 50, sortBy);
        var ids = items.Select(a => a.Id).ToList();
        var children = await scope.ServiceProvider.GetRequiredService<TabormatDbContext>().ChildInfos
            .Where(c => ids.Contains(c.ApplicationId)).ToListAsync();
        return ids.Select(id => children.Single(c => c.ApplicationId == id).Gender).ToList();
    }

    private async Task<List<ApplicationStatus>> StatusGroupsAsync(Guid campId, string sortBy)
    {
        using var scope = _factory.Services.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IApplicationRepository>();
        var (items, _) = await repository.GetByCampIdAsync(campId, null, null, null, 1, 50, sortBy);
        var groups = new List<ApplicationStatus>();
        foreach (var status in items.Select(a => a.Status).Where(status => groups.Count == 0 || groups[^1] != status))
        {
            groups.Add(status);
        }
        return groups;
    }

    private async Task<string?> SqlStateOfAsync(Func<TabormatDbContext, Task> action)
    {
        try
        {
            await _factory.WithDbAsync(action);
            return null;
        }
        catch (Exception ex) when (ex is DbUpdateException { InnerException: PostgresException } or PostgresException)
        {
            return ((ex as PostgresException) ?? (PostgresException)ex.InnerException!).SqlState;
        }
    }

    private Task<Guid> SeedCustomFieldAsync(Guid campId) =>
        _factory.WithDbAsync(async db =>
        {
            var field = new CustomField
            {
                Id = Guid.NewGuid(), CampId = campId, FieldType = CustomFieldType.ShortText, Label = "Plavec",
                CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
            };
            db.CustomFields.Add(field);
            await db.SaveChangesAsync();
            return field.Id;
        });

    private static CustomFieldValue Answer(Guid applicationId, Guid fieldId, string value) => new()
    {
        Id = Guid.NewGuid(), ApplicationId = applicationId, CustomFieldId = fieldId, StringValue = value,
        CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
    };

    private static CustomFieldOption Option(Guid fieldId, string value) => new()
    {
        Id = Guid.NewGuid(), CustomFieldId = fieldId, Value = value, Label = value, CreatedAt = DateTime.UtcNow,
    };
}
