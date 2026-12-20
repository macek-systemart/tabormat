using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

// gdpr-email#13: zásady slibují výmaz. Rodič si může smazat účet sám. Účetní doklady (faktury, platby) zůstávají, osobní údaje mizí.
public class AccountErasureTests
{
    private TabormatApiFactory _factory = null!;

    // The storage path: the invoice tests of the erasure generate invoices, whose PDFs are stored and read back.
    [OneTimeSetUp]
    public void SetUp() =>
        _factory = new TabormatApiFactory(new Dictionary<string, string?>
        {
            ["FileStorage:BasePath"] = Path.Combine(Path.GetTempPath(), "tabormat-it-uploads"),
        });

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private async Task WithDbAsync(Func<TabormatDbContext, Task> action)
    {
        using var scope = _factory.Services.CreateScope();
        await action(scope.ServiceProvider.GetRequiredService<TabormatDbContext>());
    }

    private async Task<T> WithDbAsync<T>(Func<TabormatDbContext, Task<T>> action)
    {
        using var scope = _factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<TabormatDbContext>());
    }

    private Task<Guid> SeedCampAsync(Guid organizerId, int endsInDays) => WithDbAsync(async db =>
    {
        var now = DateTime.UtcNow;
        var camp = new Camp
        {
            Id = Guid.NewGuid(), OrganizerId = organizerId, Name = "IT tábor", Capacity = 30, Price = 3490m,
            StartDate = now.AddDays(endsInDays - 7), EndDate = now.AddDays(endsInDays), IsRegistrationOpen = true,
            CreatedAt = now, UpdatedAt = now
        };
        db.Camps.Add(camp);
        await db.SaveChangesAsync();
        return camp.Id;
    });

    /// <summary>Přihláška s dítětem, zástupci, souhlasy, e-mailovou historií a volitelně fakturou.</summary>
    private Task<Guid> SeedApplicationAsync(Guid campId, Guid parentId, bool submitted, ApplicationStatus status, bool withInvoice = false) =>
        WithDbAsync(async db =>
        {
            var now = DateTime.UtcNow;
            var application = new Tabormat.Domain.Entities.Application
            {
                Id = Guid.NewGuid(), CampId = campId, ParentId = parentId, Status = status,
                SubmittedAt = submitted ? now.AddDays(-30) : null, CreatedAt = now, UpdatedAt = now
            };
            db.Applications.Add(application);
            db.ChildInfos.Add(new ChildInfo
            {
                Id = Guid.NewGuid(), ApplicationId = application.Id, FirstName = "Anička", LastName = "Nováková",
                DateOfBirth = new DateTime(2016, 4, 1, 0, 0, 0, DateTimeKind.Utc), BirthNumber = "160401/1234",
                HealthRestrictions = "alergie na ořechy", CreatedAt = now, UpdatedAt = now
            });
            db.PrimaryGuardians.Add(new PrimaryGuardian
            {
                Id = Guid.NewGuid(), ApplicationId = application.Id, FirstName = "Jana", LastName = "Nováková",
                Email = "jana@example.com", Phone = "+420777000111", Address = "Dlouhá 1, Praha", CreatedAt = now, UpdatedAt = now
            });
            db.SecondaryGuardians.Add(new SecondaryGuardian
            {
                Id = Guid.NewGuid(), ApplicationId = application.Id, FirstName = "Petr", LastName = "Novák",
                Email = "petr@example.com", CreatedAt = now, UpdatedAt = now
            });
            db.ApplicationConsents.Add(new ApplicationConsents
            {
                Id = Guid.NewGuid(), ApplicationId = application.Id, DataProcessingConsent = true,
                ParentNote = "Anička špatně spí", CreatedAt = now, UpdatedAt = now
            });
            db.ApplicationEmailLogs.Add(new ApplicationEmailLog
            {
                Id = Guid.NewGuid(), ApplicationId = application.Id, Subject = "Přihláška Aničky Novákové",
                BodyPreview = "Přihláška Aničky Novákové", EmailType = ApplicationEmailType.System, SentAt = now
            });
            if (withInvoice)
            {
                db.Invoices.Add(new Invoice
                {
                    Id = Guid.NewGuid(), ApplicationId = application.Id, InvoiceNumber = $"IT{Random.Shared.Next(100000, 999999)}",
                    OrganizerId = await db.Camps.Where(c => c.Id == campId).Select(c => c.OrganizerId).SingleAsync(),
                    Amount = 3490m, DueDate = now.AddDays(14), Status = InvoiceStatus.Sent, CreatedAt = now, UpdatedAt = now
                });
            }
            await db.SaveChangesAsync();
            return application.Id;
        });

    private static HttpRequestMessage DeleteAccount(string password) =>
        new(HttpMethod.Delete, "/api/account") { Content = JsonContent.Create(new DeleteAccountRequest { Password = password }) };

    // ===== Rodič =====

    [Test]
    public async Task Parent_DeletesOwnAccount_IsAnonymized_DraftsRemoved_SubmittedApplicationsStayWithOrganizer()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var parent = await _factory.RegisterParentAsync();
        var endedCamp = await SeedCampAsync(organizer.OrganizerId!.Value, endsInDays: -10);
        var openCamp = await SeedCampAsync(organizer.OrganizerId!.Value, endsInDays: 60);
        var draft = await SeedApplicationAsync(openCamp, parent.UserId, submitted: false, ApplicationStatus.New);
        var past = await SeedApplicationAsync(endedCamp, parent.UserId, submitted: true, ApplicationStatus.Approved, withInvoice: true);

        var saved = await parent.Client.PutAsJsonAsync("/api/account/profile", new ParentProfileRequest { FirstName = "Jana", PrefillGuardian = true });
        Assert.That(saved.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        var issued = await parent.Client.PostAsJsonAsync("/api/account/contact-email/code", new { email = Sessions.UniqueEmail("contact") });
        Assert.That(issued.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        var response = await parent.Client.SendAsync(DeleteAccount(Sessions.Password));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        await WithDbAsync(async db =>
        {
            var user = await db.Users.AsNoTracking().SingleAsync(u => u.Id == parent.UserId);
            Assert.That(user.Email, Is.EqualTo(AnonymizedAccount.EmailFor(parent.UserId)));
            Assert.That(user.DeletedAt, Is.Not.Null);
            Assert.That(await db.ParentProfiles.AnyAsync(p => p.UserId == parent.UserId), Is.False);
            Assert.That(await db.EmailVerificationCodes.AnyAsync(c => c.UserId == parent.UserId), Is.False);
            Assert.That(await db.RefreshTokens.CountAsync(t => t.UserId == parent.UserId), Is.Zero);
            Assert.That(await db.Applications.AnyAsync(a => a.Id == draft), Is.False, "draft is deleted");
            Assert.That(await db.ChildInfos.AnyAsync(c => c.ApplicationId == draft), Is.False, "draft child data is deleted");
            Assert.That(await db.Applications.AnyAsync(a => a.Id == past), Is.True, "submitted application stays with the organizer");
            Assert.That(await db.Invoices.AnyAsync(i => i.ApplicationId == past), Is.True, "accounting documents are kept");
        });

        var relogin = await _factory.CreateClient().PostAsJsonAsync("/api/auth/login",
            new LoginRequest { Email = parent.Email, Password = Sessions.Password });
        Assert.That(relogin.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    [Test]
    public async Task Parent_AfterDeletion_TheStillUnexpiredAccessTokenIsRejected()
    {
        // The access token lives up to 60 minutes. Another tab must not keep adding a child's data to an account
        // that cannot be signed in to (and so never deleted) any more.
        var organizer = await _factory.RegisterOrganizerAsync();
        var parent = await _factory.RegisterParentAsync();
        var camp = await SeedCampAsync(organizer.OrganizerId!.Value, endsInDays: 60);
        var before = await parent.Client.PostAsync($"/api/camps/{camp}/applications", null);
        Assert.That(before.StatusCode, Is.EqualTo(HttpStatusCode.Created), await before.Content.ReadAsStringAsync());

        var deletion = await parent.Client.SendAsync(DeleteAccount(Sessions.Password));
        Assert.That(deletion.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

        var after = await parent.Client.PostAsync($"/api/camps/{camp}/applications", null);
        Assert.That(after.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That(await WithDbAsync(db => db.Applications.CountAsync(a => a.ParentId == parent.UserId)), Is.Zero);
    }

    [Test]
    public async Task Parent_WrongPassword_Returns400_AndNothingChanges()
    {
        var parent = await _factory.RegisterParentAsync();

        var response = await parent.Client.SendAsync(DeleteAccount("Spatne-heslo-1"));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await response.Content.ReadAsStringAsync(), Does.Contain("Nesprávné heslo."));
        var user = await WithDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == parent.UserId));
        Assert.That(user.Email, Is.EqualTo(parent.Email));
        Assert.That(user.DeletedAt, Is.Null);
    }

    // The account of the organizer belongs to the installation: the answer says it cannot be erased here and sends nobody to an operator of a platform.
    [Test]
    public async Task Organizer_DeletesOwnAccount_Returns400_WithTheTextOfTheInstallation_AndNothingChanges()
    {
        var organizer = await _factory.RegisterOrganizerAsync();

        var response = await organizer.Client.SendAsync(DeleteAccount(Sessions.Password));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await response.Content.ReadAsStringAsync(), Does.Contain(Tabormat.Infrastructure.Services.AccountDeletionService.OnlyParentAccountError));
        var user = await WithDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == organizer.UserId));
        Assert.That(user.DeletedAt, Is.Null);
    }

    [Test]
    public async Task Parent_WithSubmittedApplicationForUpcomingCamp_Returns409()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var parent = await _factory.RegisterParentAsync();
        var camp = await SeedCampAsync(organizer.OrganizerId!.Value, endsInDays: 30);
        await SeedApplicationAsync(camp, parent.UserId, submitted: true, ApplicationStatus.Approved);

        var response = await parent.Client.SendAsync(DeleteAccount(Sessions.Password));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That(await response.Content.ReadAsStringAsync(), Does.Contain("Účet nelze smazat"));
        var user = await WithDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == parent.UserId));
        Assert.That(user.DeletedAt, Is.Null);
    }

    // D-128: a waiting application is a submitted one the organizer reads and offers a place to; it is no draft, and with the parent's address gone the offer would go nowhere.
    [Test]
    public async Task Parent_WithAWaitlistedApplicationForUpcomingCamp_Returns409_AndTheApplicationStays()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var parent = await _factory.RegisterParentAsync();
        var camp = await SeedCampAsync(organizer.OrganizerId!.Value, endsInDays: 30);
        var application = await SeedApplicationAsync(camp, parent.UserId, submitted: true, ApplicationStatus.Waitlisted);

        var response = await parent.Client.SendAsync(DeleteAccount(Sessions.Password));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        await WithDbAsync(async db =>
        {
            Assert.That(await db.Applications.AnyAsync(a => a.Id == application), Is.True);
            Assert.That((await db.Users.AsNoTracking().SingleAsync(u => u.Id == parent.UserId)).DeletedAt, Is.Null);
        });
    }

    // Legacy data: organizers used to process applications that were never submitted (approve, reject, return them).
    // The organizer can no longer act on an unsubmitted application and the M0_P3_applications_BackfillSubmittedAt
    // migration gives such rows a SubmittedAt, but erasure must still treat them as the organizer's records, not as
    // the parent's drafts — only Status tells them apart. The tests therefore seed the decided status directly.
    [Test]
    public async Task Parent_UnsubmittedApplicationApprovedByOrganizer_UpcomingCamp_Returns409_AndApplicationStays()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var parent = await _factory.RegisterParentAsync();
        var camp = await SeedCampAsync(organizer.OrganizerId!.Value, endsInDays: 30);
        var application = await SeedApplicationAsync(camp, parent.UserId, submitted: false, ApplicationStatus.Approved);

        var response = await parent.Client.SendAsync(DeleteAccount(Sessions.Password));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        await WithDbAsync(async db =>
        {
            Assert.That(await db.Applications.AnyAsync(a => a.Id == application), Is.True, "the organizer's approved application is kept");
            Assert.That(await db.ChildInfos.AnyAsync(c => c.ApplicationId == application), Is.True);
            Assert.That((await db.Users.AsNoTracking().SingleAsync(u => u.Id == parent.UserId)).DeletedAt, Is.Null);
        });
    }

    [Test]
    public async Task Parent_UnsubmittedApplicationRejectedByOrganizer_IsNotDeletedAsDraft()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var parent = await _factory.RegisterParentAsync();
        var camp = await SeedCampAsync(organizer.OrganizerId!.Value, endsInDays: 30);
        var application = await SeedApplicationAsync(camp, parent.UserId, submitted: false, ApplicationStatus.Rejected);

        var response = await parent.Client.SendAsync(DeleteAccount(Sessions.Password));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        await WithDbAsync(async db =>
        {
            Assert.That(await db.Applications.AnyAsync(a => a.Id == application), Is.True, "a decided application stays with the organizer");
            Assert.That(await db.ChildInfos.AnyAsync(c => c.ApplicationId == application), Is.True);
            Assert.That((await db.Users.AsNoTracking().SingleAsync(u => u.Id == parent.UserId)).DeletedAt, Is.Not.Null);
        });
    }

    [Test]
    public async Task Parent_DraftSubmittedInAnotherTabDuringDeletion_Returns409_AndApplicationStays()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var parent = await _factory.RegisterParentAsync();
        var camp = await SeedCampAsync(organizer.OrganizerId!.Value, endsInDays: 30);
        var draft = await SeedApplicationAsync(camp, parent.UserId, submitted: false, ApplicationStatus.New);

        // Another tab submits the draft: its transaction holds the row lock until it commits.
        using var submitScope = _factory.Services.CreateScope();
        var submitDb = submitScope.ServiceProvider.GetRequiredService<TabormatDbContext>();
        await using var submit = await submitDb.Database.BeginTransactionAsync();
        await submitDb.Applications.Where(a => a.Id == draft)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.SubmittedAt, DateTime.UtcNow));

        var deletion = parent.Client.SendAsync(DeleteAccount(Sessions.Password));
        await WaitUntilAStatementWaitsForARowLockAsync(deletion);
        await submit.CommitAsync();
        var response = await deletion;

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Conflict), await response.Content.ReadAsStringAsync());
        await WithDbAsync(async db =>
        {
            Assert.That(await db.Applications.AnyAsync(a => a.Id == draft), Is.True, "the application submitted meanwhile is kept");
            Assert.That(await db.ChildInfos.AnyAsync(c => c.ApplicationId == draft), Is.True);
            Assert.That((await db.Users.AsNoTracking().SingleAsync(u => u.Id == parent.UserId)).DeletedAt, Is.Null);
        });
    }

    /// <summary>Čeká, až deletion narazí na zámek řádku drženého souběžnou transakcí (nebo skončí dřív).</summary>
    private async Task WaitUntilAStatementWaitsForARowLockAsync(Task deletion)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (DateTime.UtcNow < deadline && !deletion.IsCompleted)
        {
            var waiting = await WithDbAsync(db => db.Database.SqlQuery<int>(
                $"SELECT count(*)::int AS \"Value\" FROM pg_stat_activity WHERE wait_event_type = 'Lock' AND datname = current_database()")
                .SingleAsync());
            if (waiting > 0)
                return;
            await Task.Delay(50);
        }
        Assert.That(deletion.IsCompleted, Is.False, "the deletion finished without waiting for the concurrent submit");
        Assert.Fail("the deletion did not reach the locked application within 15 s");
    }

    [Test]
    public async Task SelfService_IsOnlyForParents_AndRequiresLogin()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var admin = await _factory.LoginAdminAsync();

        var byOrganizer = await organizer.Client.SendAsync(DeleteAccount(Sessions.Password));
        var byAdmin = await admin.Client.SendAsync(DeleteAccount(TabormatApiFactory.AdminPassword));
        var anonymous = await _factory.CreateClient().SendAsync(DeleteAccount("x"));

        Assert.That(byOrganizer.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(byAdmin.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(anonymous.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        // The instance has no operator above the organization to turn to: the answer says what can be deleted, nothing more.
        Assert.That(await byOrganizer.ErrorAsync(), Is.EqualTo("Samoobslužně lze smazat jen účet rodiče."));
        Assert.That(await byAdmin.ErrorAsync(), Is.EqualTo("Samoobslužně lze smazat jen účet rodiče."));
        var organizerUser = await WithDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == organizer.UserId));
        Assert.That(organizerUser.DeletedAt, Is.Null);
    }

    // ===== Retence provozních záznamů =====

    [Test]
    public async Task Retention_RemovesTokensExpiredLongerThanNinetyDaysAgo_KeepsRecentOnes()
    {
        var parent = await _factory.RegisterParentAsync();
        var now = DateTime.UtcNow;
        var oldReset = Guid.NewGuid();
        var recentReset = Guid.NewGuid();
        var oldRefresh = Guid.NewGuid();
        var recentRefresh = Guid.NewGuid();
        await WithDbAsync(async db =>
        {
            db.PasswordResetTokens.AddRange(
                new PasswordResetToken { Id = oldReset, UserId = parent.UserId, Token = Guid.NewGuid().ToString("N"), ExpiresAt = now.AddDays(-91), CreatedAt = now.AddDays(-92) },
                new PasswordResetToken { Id = recentReset, UserId = parent.UserId, Token = Guid.NewGuid().ToString("N"), ExpiresAt = now.AddDays(-10), CreatedAt = now.AddDays(-11) });
            db.RefreshTokens.AddRange(
                new RefreshToken { Id = oldRefresh, UserId = parent.UserId, TokenHash = Guid.NewGuid().ToString("N"), ExpiresAt = now.AddDays(-95), CreatedAt = now.AddDays(-102), RevokedAt = now.AddDays(-100) },
                new RefreshToken { Id = recentRefresh, UserId = parent.UserId, TokenHash = Guid.NewGuid().ToString("N"), ExpiresAt = now.AddDays(-1), CreatedAt = now.AddDays(-8) });
            await db.SaveChangesAsync();
        });

        using (var scope = _factory.Services.CreateScope())
        {
            var removed = await scope.ServiceProvider.GetRequiredService<IDataRetentionService>().PurgeExpiredAsync();
            Assert.That(removed, Is.GreaterThanOrEqualTo(2));
        }

        await WithDbAsync(async db =>
        {
            Assert.That(await db.PasswordResetTokens.AnyAsync(t => t.Id == oldReset), Is.False);
            Assert.That(await db.PasswordResetTokens.AnyAsync(t => t.Id == recentReset), Is.True);
            Assert.That(await db.RefreshTokens.AnyAsync(t => t.Id == oldRefresh), Is.False);
            Assert.That(await db.RefreshTokens.AnyAsync(t => t.Id == recentRefresh), Is.True);
            Assert.That(await db.RefreshTokens.AnyAsync(t => t.UserId == parent.UserId && t.ExpiresAt > now), Is.True, "active login stays");
        });
    }

    [Test]
    public async Task Retention_RemovesDeadOutboxEmailsAfterNinetyDays_AndTheOnesThatNeverGotOut_WithTheirAttachments()
    {
        // gdpr-email#2: an e-mail the dispatcher gave up on (personal data, attachments) must not stay forever, nor must one that waited for the mail to be set up.
        var now = DateTime.UtcNow;
        var oldSet = new EmailOutboxAttachmentSet { Id = Guid.NewGuid(), Payload = "[]", CreatedAt = now.AddDays(-95) };
        var recentSet = new EmailOutboxAttachmentSet { Id = Guid.NewGuid(), Payload = "[]", CreatedAt = now.AddDays(-95) };
        EmailOutboxMessage Row(DateTime? deadAt, Guid? setId) => new()
        {
            Id = Guid.NewGuid(), MessageId = Guid.NewGuid(), Payload = "{}", AttachmentSetId = setId, AttemptCount = 300,
            NextAttemptAt = now.AddDays(-95), CreatedAt = now.AddDays(-96), DeadAt = deadAt
        };
        var oldDead = Row(now.AddDays(-91), oldSet.Id);
        var recentDead = Row(now.AddDays(-10), recentSet.Id);
        var pending = Row(null, null);
        pending.CreatedAt = now.AddMinutes(-5);
        var waitedForever = Row(null, null);
        waitedForever.AwaitsMailSetup = true;
        var waitingForAWhile = Row(null, null);
        waitingForAWhile.AwaitsMailSetup = true;
        waitingForAWhile.CreatedAt = now.AddDays(-30);
        await WithDbAsync(async db =>
        {
            db.EmailOutboxAttachmentSets.AddRange(oldSet, recentSet);
            db.EmailOutboxMessages.AddRange(oldDead, recentDead, pending, waitedForever, waitingForAWhile);
            await db.SaveChangesAsync();
        });

        using (var scope = _factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IDataRetentionService>().PurgeExpiredAsync();
        }

        await WithDbAsync(async db =>
        {
            Assert.That(await db.EmailOutboxMessages.AnyAsync(m => m.Id == oldDead.Id), Is.False, "dead for more than 90 days");
            Assert.That(await db.EmailOutboxAttachmentSets.AnyAsync(s => s.Id == oldSet.Id), Is.False, "its attachments go too");
            Assert.That(await db.EmailOutboxMessages.AnyAsync(m => m.Id == recentDead.Id), Is.True);
            Assert.That(await db.EmailOutboxAttachmentSets.AnyAsync(s => s.Id == recentSet.Id), Is.True, "still needed by a kept row");
            Assert.That(await db.EmailOutboxMessages.AnyAsync(m => m.Id == pending.Id), Is.True, "not dead: still to be sent");
            Assert.That(await db.EmailOutboxMessages.AnyAsync(m => m.Id == waitingForAWhile.Id), Is.True, "waits for the mail to be set up, for a month only");
            Assert.That(await db.EmailOutboxMessages.AnyAsync(m => m.Id == waitedForever.Id), Is.False, "never got out in 90 days: it is not kept for good");
        });
    }
}
