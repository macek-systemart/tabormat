using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Infrastructure.Migrations;
using Tabormat.Infrastructure.Repositories;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

// The history of the schema starts with one migration, Initial (an earlier chain of migrations squashed into one). It builds the whole schema with the seed of the model
// on an empty PostgreSQL, and the rules of the schema that the database keeps, not the code, are held here: the one the model cannot express (an account e-mail in
// any spelling, SQL of Initial) and the ones that guard against two requests at once (one open offer per application, invoice numbers per organizer, one row of
// mail settings per organizer).
public class InitialMigrationTests
{
    private static readonly DateTime Created = new(2026, 5, 1, 8, 0, 0, DateTimeKind.Utc);

    private string _connectionString = null!;

    [SetUp]
    public void SetUp() =>
        _connectionString = new NpgsqlConnectionStringBuilder(PostgresContainer.ConnectionString)
        {
            Database = $"tabormat_mig_{Guid.NewGuid():N}",
        }.ConnectionString;

    [TearDown]
    public async Task TearDown()
    {
        await using var db = CreateContext();
        await db.Database.EnsureDeletedAsync();
    }

    private TabormatDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<TabormatDbContext>().UseNpgsql(_connectionString).Options);

    private async Task<TabormatDbContext> MigratedAsync()
    {
        var db = CreateContext();
        await db.Database.MigrateAsync();
        return db;
    }

    [Test]
    public async Task Initial_OnAnEmptyDatabase_StartsTheHistory_AndLeavesNothingPending()
    {
        await using var db = await MigratedAsync();

        var initial = typeof(Initial).GetCustomAttribute<MigrationAttribute>()!.Id;
        var migrations = db.Database.GetMigrations().ToList();
        Assert.Multiple(async () =>
        {
            Assert.That(migrations.First(), Is.EqualTo(initial), "every migration comes after Initial");
            Assert.That(await db.Database.GetAppliedMigrationsAsync(), Is.EqualTo(migrations));
            Assert.That(await db.Database.GetPendingMigrationsAsync(), Is.Empty);
            Assert.That(db.Database.HasPendingModelChanges(), Is.False);
            // The search without diacritics (D-047) needs the extension the migration creates.
            Assert.That(await db.Database.SqlQuery<string>($"""SELECT unaccent('Příliš žluťoučký kůň') AS "Value" """).SingleAsync(),
                Is.EqualTo("Prilis zlutoucky kun"));
        });
    }

    [Test]
    public async Task UpgradeFrom121_KeepsOwnerApplicationAndMail_AndBackfillsOnlyExistingCovers()
    {
        await using var db = CreateContext();
        await db.GetService<IMigrator>().MigrateAsync("20261220005958_PasskeySignIn");
        var organizer = await InsertOrganizerAsync(db);
        var owner = await db.Organizers.Select(o => o.UserId).SingleAsync();
        var withCover = await InsertApplicationAsync(db, organizer, "Approved");
        var withoutCover = await InsertApplicationAsync(db, organizer, "New");
        var campId = await db.Applications.Where(a => a.Id == withCover).Select(a => a.CampId).SingleAsync();
        var path = $"photos/{campId}/cover.jpg";
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            UPDATE "Camps" SET "PhotoPath" = {path} WHERE "Id" = {campId};
            INSERT INTO "ApplicationEmailLogs" ("Id", "ApplicationId", "Subject", "BodyPreview", "EmailType", "SentAt", "ThreadKey")
            VALUES ({Guid.NewGuid()}, {withCover}, 'Přihláška', 'Potvrzení', 'Custom', {Created}, {Guid.NewGuid()});
            """);

        await db.Database.MigrateAsync();
        var photo = await db.CampPhotos.SingleAsync();
        var camp = await db.Camps.SingleAsync(c => c.Id == campId);
        var mail = await db.ApplicationEmailLogs.SingleAsync();
        Assert.That(await db.Organizers.Select(o => new { o.Id, o.UserId }).SingleAsync(), Is.EqualTo(new { Id = organizer, UserId = owner }));
        Assert.That(await db.OrganizerMembers.AnyAsync(), Is.False);
        Assert.That(await db.ChildProfiles.AnyAsync(), Is.False);
        Assert.That(await db.ParentProfiles.AnyAsync(), Is.False);
        Assert.That(await db.Applications.Select(a => a.Id).ToListAsync(), Is.EquivalentTo(new[] { withCover, withoutCover }));
        Assert.Multiple(() =>
        {
            Assert.That(photo.Id, Is.Not.EqualTo(Guid.Empty));
            Assert.That((photo.CampId, photo.FilePath, photo.SortOrder), Is.EqualTo((campId, path, 0)));
            Assert.That(camp.PhotoPath, Is.EqualTo(path));
            Assert.That(camp.CustomPosterPath, Is.Null);
            Assert.That((mail.ApplicationId, mail.MailTarget), Is.EqualTo((withCover, ParentMailTarget.Account)));
        });
    }

    [Test]
    public async Task Initial_SeedsExactlyTheRowsOfTheModel()
    {
        await using var db = await MigratedAsync();
        var model = db.GetService<IDesignTimeModel>().Model;
        var templates = model.FindEntityType(typeof(EmailTemplate))!.GetSeedData().ToDictionary(row => (string)row["Code"]!);

        var stored = await db.EmailTemplates.AsNoTracking().ToListAsync();

        Assert.That(stored.Select(t => t.Code), Is.EquivalentTo(templates.Keys));
        Assert.Multiple(async () =>
        {
            foreach (var template in stored)
            {
                var seed = templates[template.Code];
                Assert.That(template.Subject, Is.EqualTo(seed["Subject"]), template.Code);
                Assert.That(template.Body, Is.EqualTo(seed["Body"]), template.Code);
                Assert.That(template.TextBody, Is.EqualTo(seed["TextBody"]), template.Code);
                Assert.That(template.AvailableVariables, Is.EqualTo(seed["AvailableVariables"]), template.Code);
            }
            Assert.That(await db.HealthInsuranceCompanies.CountAsync(),
                Is.EqualTo(model.FindEntityType(typeof(HealthInsuranceCompany))!.GetSeedData().Count()));
        });
    }

    // D-044: one account per address however it is written. EF Core maps no index on an expression, so the index is SQL of Initial.
    [Test]
    public async Task Initial_TheDatabaseRejectsAnotherSpellingOfAnAccountEmail()
    {
        await using var db = await MigratedAsync();
        await InsertUserAsync(db, Guid.NewGuid(), "jana.mixed@tabormat.test");

        foreach (var variant in new[] { "JANA.MIXED@tabormat.test", " jana.mixed@tabormat.test " })
        {
            var ex = await Assert.ThrowsAsync<PostgresException>(() => InsertUserAsync(db, Guid.NewGuid(), variant));
            Assert.That(ex!.SqlState, Is.EqualTo(PostgresErrorCodes.UniqueViolation), variant);
            Assert.That(ex.ConstraintName, Is.EqualTo(Initial.UserEmailNormalizedIndex), variant);
        }
    }

    // Two registrations of one address in two spellings at once: the second one is the answer "the account exists", not a server error.
    [Test]
    public async Task Initial_AnotherSpellingSavedThroughTheRepository_IsADuplicateAccount()
    {
        await using var db = await MigratedAsync();
        await InsertUserAsync(db, Guid.NewGuid(), "dup@case.test");
        var repository = new UserRepository(db);

        await repository.AddAsync(new User
        {
            Id = Guid.NewGuid(), Email = "DUP@case.test", PasswordHash = "hash", Role = UserRole.Parent, CreatedAt = Created, UpdatedAt = Created
        });

        await Assert.ThrowsAsync<DuplicateAccountEmailException>(() => repository.SaveChangesAsync());
    }

    // D-128: the database, not the code, keeps "at most one open offer per application": two requests that offer the same place at once cannot both win.
    [Test]
    public async Task Initial_AnApplicationHasOnlyOneOpenOffer_ButAnyNumberOfClosedOnes()
    {
        await using var db = await MigratedAsync();
        var organizerId = await InsertOrganizerAsync(db);
        var applicationId = await InsertApplicationAsync(db, organizerId, "Waitlisted");

        foreach (var closed in new[] { WaitlistOfferStatus.Declined, WaitlistOfferStatus.Expired, WaitlistOfferStatus.Cancelled, WaitlistOfferStatus.Accepted })
        {
            db.WaitlistOffers.Add(new WaitlistOffer
            {
                Id = Guid.NewGuid(), ApplicationId = applicationId, OfferedAt = Created, ExpiresAt = Created.AddDays(3), Status = closed, ClosedAt = Created.AddDays(3)
            });
        }
        db.WaitlistOffers.Add(new WaitlistOffer { Id = Guid.NewGuid(), ApplicationId = applicationId, OfferedAt = Created, ExpiresAt = Created.AddDays(3), Status = WaitlistOfferStatus.Pending });
        await db.SaveChangesAsync();

        db.WaitlistOffers.Add(new WaitlistOffer { Id = Guid.NewGuid(), ApplicationId = applicationId, OfferedAt = Created, ExpiresAt = Created.AddDays(3), Status = WaitlistOfferStatus.Pending });
        var second = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());

        Assert.That(second!.InnerException, Is.InstanceOf<PostgresException>().With.Property("SqlState").EqualTo(PostgresErrorCodes.UniqueViolation));
    }

    // D-054: each organizer numbers its invoices in its own series, so two organizers may issue the same number, one organizer never twice.
    [Test]
    public async Task Initial_InvoiceNumbersAreUniquePerOrganizer_NotAcrossOrganizers()
    {
        await using var db = await MigratedAsync();
        var first = await InsertOrganizerAsync(db);
        var second = await InsertOrganizerAsync(db);
        var firstApplication = await InsertApplicationAsync(db, first, "Approved");
        var secondApplication = await InsertApplicationAsync(db, second, "Approved");

        await InsertInvoiceAsync(db, first, firstApplication, "20260001");
        await InsertInvoiceAsync(db, second, secondApplication, "20260001");

        var duplicate = await Assert.ThrowsAsync<PostgresException>(() => InsertInvoiceAsync(db, first, firstApplication, "20260001"));
        Assert.That(duplicate!.SqlState, Is.EqualTo(PostgresErrorCodes.UniqueViolation));
        Assert.That(duplicate.ConstraintName, Is.EqualTo("IX_Invoices_OrganizerId_InvoiceNumber"));
    }

    // D-097: one row of mail settings per organizer, and it goes with the organizer.
    [Test]
    public async Task Initial_MailSettingsAreOnePerOrganizer_AndGoWithTheOrganizer()
    {
        await using var db = await MigratedAsync();
        var organizerId = await InsertOrganizerAsync(db);
        db.OrganizerMailSettings.Add(new OrganizerMailSettings { Id = Guid.NewGuid(), OrganizerId = organizerId, UpdatedAt = Created });
        await db.SaveChangesAsync();

        db.OrganizerMailSettings.Add(new OrganizerMailSettings { Id = Guid.NewGuid(), OrganizerId = organizerId, UpdatedAt = Created });
        var duplicate = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.That(((PostgresException)duplicate!.InnerException!).SqlState, Is.EqualTo(PostgresErrorCodes.UniqueViolation));
        db.ChangeTracker.Clear();

        await db.Database.ExecuteSqlInterpolatedAsync($"""DELETE FROM "Organizers" WHERE "Id" = {organizerId}""");
        Assert.That(await db.OrganizerMailSettings.AnyAsync(s => s.OrganizerId == organizerId), Is.False);
    }

    private static Task InsertUserAsync(TabormatDbContext db, Guid id, string email, string role = "Parent") =>
        db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Users" ("Id", "Email", "PasswordHash", "Role", "CreatedAt", "UpdatedAt")
            VALUES ({id}, {email}, 'hash', {role}, {Created}, {Created})
            """);

    private static async Task<Guid> InsertOrganizerAsync(TabormatDbContext db)
    {
        var userId = Guid.NewGuid();
        var organizerId = Guid.NewGuid();
        var email = $"org-{organizerId:N}@mig.test";
        await InsertUserAsync(db, userId, email, "Organizer");
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Organizers" ("Id", "UserId", "OrganizationName", "ContactEmail", "CreatedAt", "UpdatedAt")
            VALUES ({organizerId}, {userId}, 'Pořadatel', {email}, {Created}, {Created})
            """);
        return organizerId;
    }

    private static async Task<Guid> InsertApplicationAsync(TabormatDbContext db, Guid organizerId, string status)
    {
        var parentId = Guid.NewGuid();
        var campId = Guid.NewGuid();
        var applicationId = Guid.NewGuid();
        await InsertUserAsync(db, parentId, $"parent-{parentId:N}@mig.test");
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Camps" ("Id", "OrganizerId", "Name", "Capacity", "Price", "StartDate", "EndDate", "CreatedAt", "UpdatedAt")
            VALUES ({campId}, {organizerId}, 'Tábor', 1, 3000, {Created.AddMonths(3)}, {Created.AddMonths(3).AddDays(7)}, {Created}, {Created})
            """);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Applications" ("Id", "CampId", "ParentId", "Status", "SubmittedAt", "CreatedAt", "UpdatedAt")
            VALUES ({applicationId}, {campId}, {parentId}, {status}, {Created}, {Created}, {Created})
            """);
        return applicationId;
    }

    private static Task InsertInvoiceAsync(TabormatDbContext db, Guid organizerId, Guid applicationId, string number) =>
        db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Invoices" ("Id", "ApplicationId", "OrganizerId", "InvoiceNumber", "Amount", "DueDate", "Status", "IsGenerated", "CreatedAt", "UpdatedAt")
            VALUES ({Guid.NewGuid()}, {applicationId}, {organizerId}, {number}, 3000, {Created}, 'Cancelled', TRUE, {Created}, {Created})
            """);
}
