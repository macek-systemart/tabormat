using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Authorization;
using Tabormat.Application.Models;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Infrastructure.Services;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

// Art. 17 GDPR on an instance of one organization: the parent writes to the organizer and asks for the erasure of the account, the organizer does it in the
// settings (POST api/organizers/{id}/parent-erasure) with the e-mail of the account. The ownership is checked in the service: the parent must have a submitted
// application at this organizer, otherwise the answer is the same 404 as for an account that does not exist.
public class OrganizerParentErasureTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory();

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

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
            StartDate = now.AddDays(endsInDays - 7), EndDate = now.AddDays(endsInDays), IsRegistrationOpen = true, CreatedAt = now, UpdatedAt = now,
        };
        db.Camps.Add(camp);
        await db.SaveChangesAsync();
        return camp.Id;
    });

    private Task<Guid> SeedApplicationAsync(Guid campId, Guid parentId, bool submitted, ApplicationStatus status, bool withInvoice = false) => WithDbAsync(async db =>
    {
        var now = DateTime.UtcNow;
        var application = new Tabormat.Domain.Entities.Application
        {
            Id = Guid.NewGuid(), CampId = campId, ParentId = parentId, Status = status,
            SubmittedAt = submitted ? now.AddDays(-30) : null, CreatedAt = now, UpdatedAt = now,
        };
        db.Applications.Add(application);
        db.ChildInfos.Add(new ChildInfo
        {
            Id = Guid.NewGuid(), ApplicationId = application.Id, FirstName = "Anička", LastName = "Nováková",
            DateOfBirth = new DateTime(2016, 4, 1, 0, 0, 0, DateTimeKind.Utc), CreatedAt = now, UpdatedAt = now,
        });
        if (withInvoice)
        {
            db.Invoices.Add(new Invoice
            {
                Id = Guid.NewGuid(), ApplicationId = application.Id, InvoiceNumber = $"IT{Random.Shared.Next(100000, 999999)}",
                OrganizerId = await db.Camps.Where(c => c.Id == campId).Select(c => c.OrganizerId).SingleAsync(),
                Amount = 3490m, DueDate = now.AddDays(14), Status = InvoiceStatus.Sent, CreatedAt = now, UpdatedAt = now,
            });
        }
        await db.SaveChangesAsync();
        return application.Id;
    });

    private static Task<HttpResponseMessage> Erase(ApiSession organizer, string email, Guid? organizerId = null) =>
        organizer.Client.PostAsJsonAsync($"/api/organizers/{organizerId ?? organizer.OrganizerId!.Value}/parent-erasure",
            new EraseParentAccountRequest { ParentEmail = email });

    private async Task AssertParentUntouchedAsync(ApiSession parent)
    {
        var user = await WithDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == parent.UserId));
        Assert.That(user.Email, Is.EqualTo(parent.Email));
        Assert.That(user.DeletedAt, Is.Null);
    }

    // A parent who has been through an event at this organizer: a decided application on an event that has ended, with an invoice, and a draft at an open one.
    private async Task<(ApiSession Organizer, ApiSession Parent, Guid Past, Guid Draft)> SeedErasableParentAsync()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var parent = await _factory.RegisterParentAsync();
        var endedCamp = await SeedCampAsync(organizer.OrganizerId!.Value, endsInDays: -10);
        var openCamp = await SeedCampAsync(organizer.OrganizerId!.Value, endsInDays: 60);
        var past = await SeedApplicationAsync(endedCamp, parent.UserId, submitted: true, ApplicationStatus.Approved, withInvoice: true);
        var draft = await SeedApplicationAsync(openCamp, parent.UserId, submitted: false, ApplicationStatus.New);
        return (organizer, parent, past, draft);
    }

    [Test]
    public async Task Organizer_ErasesTheAccountOfItsParent_Anonymized_DraftsRemoved_SubmittedApplicationsAndInvoicesStay()
    {
        var (organizer, parent, past, draft) = await SeedErasableParentAsync();

        var saved = await parent.Client.PutAsJsonAsync("/api/account/profile", new ParentProfileRequest { FirstName = "Jana", PrefillGuardian = true });
        Assert.That(saved.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        var issued = await parent.Client.PostAsJsonAsync("/api/account/contact-email/code", new { email = Sessions.UniqueEmail("contact") });
        Assert.That(issued.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        var response = await Erase(organizer, parent.Email);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NoContent), await response.Content.ReadAsStringAsync());
        await WithDbAsync<bool>(async db =>
        {
            var user = await db.Users.AsNoTracking().SingleAsync(u => u.Id == parent.UserId);
            Assert.That(user.Email, Is.EqualTo(AnonymizedAccount.EmailFor(parent.UserId)));
            Assert.That(user.DeletedAt, Is.Not.Null);
            Assert.That(await db.ParentProfiles.AnyAsync(p => p.UserId == parent.UserId), Is.False);
            Assert.That(await db.EmailVerificationCodes.AnyAsync(c => c.UserId == parent.UserId), Is.False);
            Assert.That(await db.RefreshTokens.CountAsync(t => t.UserId == parent.UserId), Is.Zero);
            Assert.That(await db.Applications.AnyAsync(a => a.Id == draft), Is.False, "the draft is the parent's own data and goes");
            Assert.That(await db.ChildInfos.AnyAsync(c => c.ApplicationId == draft), Is.False);
            Assert.That(await db.Applications.AnyAsync(a => a.Id == past), Is.True, "the submitted application stays with the organizer");
            Assert.That(await db.ChildInfos.AnyAsync(c => c.ApplicationId == past), Is.True, "the organizer decides about the participant's data");
            Assert.That(await db.Invoices.AnyAsync(i => i.ApplicationId == past), Is.True, "accounting documents are kept");
            return true;
        });

        var relogin = await _factory.CreateClient().PostAsJsonAsync("/api/auth/login", new LoginRequest { Email = parent.Email, Password = Sessions.Password });
        Assert.That(relogin.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        var tokenAfter = await parent.Client.GetAsync("/api/parents/me/applications");
        Assert.That(tokenAfter.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized), "the still unexpired access token is rejected");
    }

    /// <summary>Everything a submitted application holds about the child and its family, with the files on the disk; returns the stored paths of the files.</summary>
    private Task<string[]> SeedApplicationDataAsync(Guid applicationId, Guid campId, Guid parentId) => WithDbAsync(async db =>
    {
        var now = DateTime.UtcNow;
        var child = await db.ChildInfos.SingleAsync(c => c.ApplicationId == applicationId);
        child.BirthNumber = "1604011234";
        child.HealthInsuranceCompanyOther = "Pojišťovna IT";
        child.HealthRestrictions = "Alergie na ořechy";
        child.Gender = Gender.Female;
        var application = await db.Applications.SingleAsync(a => a.Id == applicationId);
        application.CompletionMessage = "Doplňte posudek";
        application.RejectionReason = "Důvod";
        db.PrimaryGuardians.Add(new PrimaryGuardian
        {
            Id = Guid.NewGuid(), ApplicationId = applicationId, FirstName = "Jana", LastName = "Nováková", Relationship = Relationship.Mother,
            Email = "jana@example.cz", Phone = "+420777111222", Address = "Dlouhá 1, Praha", CreatedAt = now, UpdatedAt = now,
        });
        db.SecondaryGuardians.Add(new SecondaryGuardian
        {
            Id = Guid.NewGuid(), ApplicationId = applicationId, FirstName = "Petr", LastName = "Novák", Email = "petr@example.cz", Phone = "+420777333444",
            CreatedAt = now, UpdatedAt = now,
        });
        db.ApplicationConsents.Add(new ApplicationConsents { Id = Guid.NewGuid(), ApplicationId = applicationId, ParentNote = "Bere léky", CreatedAt = now, UpdatedAt = now });

        var required = new CampRequiredDocument { Id = Guid.NewGuid(), CampId = campId, Name = "Posudek", DocumentType = DocumentType.ZdravotniPosudek, CreatedAt = now };
        db.CampRequiredDocuments.Add(required);
        var documentPath = $"documents/{applicationId:N}/posudek.pdf";
        db.ApplicationDocuments.Add(new ApplicationDocument
        {
            Id = Guid.NewGuid(), ApplicationId = applicationId, RequiredDocumentId = required.Id, FileName = "posudek.pdf", StoragePath = documentPath,
            FileSize = 4, ContentType = "application/pdf", UploadedByUserId = parentId, UploadedAt = now, CreatedAt = now, UpdatedAt = now,
        });
        var textField = new CustomField { Id = Guid.NewGuid(), CampId = campId, FieldType = CustomFieldType.ShortText, Label = "Plavec?", CreatedAt = now, UpdatedAt = now };
        var fileField = new CustomField { Id = Guid.NewGuid(), CampId = campId, FieldType = CustomFieldType.File, Label = "Očkování", CreatedAt = now, UpdatedAt = now };
        db.CustomFields.AddRange(textField, fileField);
        var answerPath = $"custom-fields/{applicationId:N}/ockovani.pdf";
        db.CustomFieldValues.AddRange(
            new CustomFieldValue { Id = Guid.NewGuid(), ApplicationId = applicationId, CustomFieldId = textField.Id, StringValue = "Ne", CreatedAt = now, UpdatedAt = now },
            new CustomFieldValue { Id = Guid.NewGuid(), ApplicationId = applicationId, CustomFieldId = fileField.Id, FileValue = answerPath, CreatedAt = now, UpdatedAt = now });
        var filePath = $"application-files/{applicationId:N}/zprava.pdf";
        db.ApplicationFiles.Add(new ApplicationFile
        {
            Id = Guid.NewGuid(), ApplicationId = applicationId, FileName = "zprava.pdf", ContentType = "application/pdf", Size = 4, StoragePath = filePath,
            Source = ApplicationFileSource.Organizer, CreatedAt = now,
        });
        var logistics = new ApplicationLogistics { Id = Guid.NewGuid(), ApplicationId = applicationId, Note = "Vyzvedne babička", CreatedAt = now, UpdatedAt = now };
        logistics.AuthorizedPersons.Add(new AuthorizedPickupPerson { Id = Guid.NewGuid(), Name = "Marie Nováková", Relationship = "babička", Phone = "+420777555666" });
        db.ApplicationLogistics.Add(logistics);
        var changeRequest = new ApplicationChangeRequest
        {
            Id = Guid.NewGuid(), ApplicationId = applicationId, RequestedByUserId = parentId, BirthNumber = "1604011235", BirthNumberRequested = true, CreatedAt = now,
        };
        db.ApplicationChangeRequests.Add(changeRequest);
        db.ApplicationChangeLogs.Add(new ApplicationChangeLog
        {
            Id = Guid.NewGuid(), ApplicationId = applicationId, ChangedAt = now, Actor = ChangeActor.Parent, FieldKey = "child.lastName", FieldLabel = "Příjmení",
            OldValue = "Nováková", NewValue = "Novák", ChangeRequestId = changeRequest.Id,
        });
        db.ApplicationEmailLogs.Add(new ApplicationEmailLog
        {
            Id = Guid.NewGuid(), ApplicationId = applicationId, Subject = "Přihláška Aničky", BodyPreview = "Dobrý den, Anička…", BodyText = $"Dobrý den, Anička je přijatá. {applicationId:N}",
            AttachmentNames = "pokyny.pdf", EmailType = ApplicationEmailType.System, SentAt = now,
        });
        await db.SaveChangesAsync();

        string[] paths = [documentPath, answerPath, filePath];
        foreach (var path in paths)
        {
            var full = Path.Combine(_factory.UploadsPath, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            await File.WriteAllTextAsync(full, "%PDF");
        }

        return paths;
    });

    [Test]
    public async Task Organizer_WithTheApplicationData_ErasesWhatTheSubmittedApplicationsHoldAboutTheChildAndTheFamily_InvoicesStay()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var parent = await _factory.RegisterParentAsync();
        var endedCamp = await SeedCampAsync(organizer.OrganizerId!.Value, endsInDays: -10);
        var past = await SeedApplicationAsync(endedCamp, parent.UserId, submitted: true, ApplicationStatus.Approved, withInvoice: true);
        var files = await SeedApplicationDataAsync(past, endedCamp, parent.UserId);
        // Another family's application at the same event: nothing of it changes.
        var otherParent = await _factory.RegisterParentAsync();
        var other = await SeedApplicationAsync(endedCamp, otherParent.UserId, submitted: true, ApplicationStatus.Approved);
        var otherFiles = await SeedApplicationDataAsync(other, endedCamp, otherParent.UserId);

        var response = await organizer.Client.PostAsJsonAsync($"/api/organizers/{organizer.OrganizerId}/parent-erasure",
            new EraseParentAccountRequest { ParentEmail = parent.Email, EraseApplicationData = true });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NoContent), await response.Content.ReadAsStringAsync());
        await WithDbAsync<bool>(async db =>
        {
            var child = await db.ChildInfos.AsNoTracking().SingleAsync(c => c.ApplicationId == past);
            var guardian = await db.PrimaryGuardians.AsNoTracking().SingleAsync(g => g.ApplicationId == past);
            var application = await db.Applications.AsNoTracking().SingleAsync(a => a.Id == past);
            Assert.Multiple(async () =>
            {
                Assert.That(child.FirstName, Is.EqualTo(AnonymizedAccount.PlaceholderName));
                Assert.That(child.LastName, Is.Empty);
                Assert.That(child.DateOfBirth, Is.Null);
                Assert.That(child.Gender, Is.Null);
                Assert.That(child.BirthNumber, Is.Null);
                Assert.That(child.HealthInsuranceCompanyOther, Is.Null);
                Assert.That(child.HealthRestrictions, Is.Null);
                Assert.That(guardian.FirstName, Is.EqualTo(AnonymizedAccount.PlaceholderName));
                Assert.That(guardian.Email, Is.Empty);
                Assert.That(guardian.Phone, Is.Empty);
                Assert.That(guardian.Address, Is.Null);
                Assert.That(application.CompletionMessage, Is.Null);
                Assert.That(application.RejectionReason, Is.Null);
                Assert.That((await db.ApplicationConsents.AsNoTracking().SingleAsync(c => c.ApplicationId == past)).ParentNote, Is.Null);
                Assert.That(await db.SecondaryGuardians.CountAsync(g => g.ApplicationId == past), Is.Zero);
                Assert.That(await db.ApplicationDocuments.CountAsync(d => d.ApplicationId == past), Is.Zero);
                Assert.That(await db.CustomFieldValues.CountAsync(v => v.ApplicationId == past), Is.Zero);
                Assert.That(await db.ApplicationFiles.CountAsync(f => f.ApplicationId == past), Is.Zero);
                Assert.That(await db.ApplicationLogistics.CountAsync(l => l.ApplicationId == past), Is.Zero);
                Assert.That(await db.AuthorizedPickupPersons.CountAsync(p => p.Name == "Marie Nováková"), Is.EqualTo(1), "only the other family's person stays");
                Assert.That(await db.ApplicationChangeRequests.CountAsync(r => r.ApplicationId == past), Is.Zero);
                Assert.That(await db.ApplicationChangeLogs.CountAsync(l => l.ApplicationId == past), Is.Zero);
                Assert.That(await db.ApplicationEmailLogs.CountAsync(l => l.ApplicationId == past), Is.Zero);
                Assert.That(await db.ApplicationEmailLogs.AnyAsync(l => l.BodyText!.Contains(past.ToString("N"))), Is.False, "the text of the e-mails is gone with them");
                Assert.That(await db.ApplicationEmailLogs.AnyAsync(l => l.BodyText!.Contains(other.ToString("N"))), Is.True, "that of another family stays");
                Assert.That(await db.Applications.AnyAsync(a => a.Id == past), Is.True, "the application stays with the organizer");
                Assert.That(await db.Invoices.AnyAsync(i => i.ApplicationId == past), Is.True, "accounting documents are kept");

                var otherChild = await db.ChildInfos.AsNoTracking().SingleAsync(c => c.ApplicationId == other);
                Assert.That(otherChild.BirthNumber, Is.EqualTo("1604011234"), "another family's application is untouched");
                Assert.That(await db.ApplicationDocuments.CountAsync(d => d.ApplicationId == other), Is.EqualTo(1));
            });
            return true;
        });
        Assert.That(files.Select(f => File.Exists(Path.Combine(_factory.UploadsPath, f))), Is.All.False, "the files of the application are deleted from the disk");
        Assert.That(otherFiles.Select(f => File.Exists(Path.Combine(_factory.UploadsPath, f))), Is.All.True);
    }

    [Test]
    public async Task WithoutTheApplicationData_TheSubmittedApplicationKeepsWhatItHolds()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var parent = await _factory.RegisterParentAsync();
        var endedCamp = await SeedCampAsync(organizer.OrganizerId!.Value, endsInDays: -10);
        var past = await SeedApplicationAsync(endedCamp, parent.UserId, submitted: true, ApplicationStatus.Approved);
        var files = await SeedApplicationDataAsync(past, endedCamp, parent.UserId);

        var response = await Erase(organizer, parent.Email);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NoContent), await response.Content.ReadAsStringAsync());
        var child = await WithDbAsync(db => db.ChildInfos.AsNoTracking().SingleAsync(c => c.ApplicationId == past));
        Assert.That(child.BirthNumber, Is.EqualTo("1604011234"));
        Assert.That(await WithDbAsync(db => db.ApplicationDocuments.CountAsync(d => d.ApplicationId == past)), Is.EqualTo(1));
        Assert.That(files.Select(f => File.Exists(Path.Combine(_factory.UploadsPath, f))), Is.All.True);
    }

    [Test]
    public async Task TheEmail_IsMatchedWithoutRegardToCaseAndSpaces()
    {
        var (organizer, parent, _, _) = await SeedErasableParentAsync();

        var response = await Erase(organizer, $"  {parent.Email.ToUpperInvariant()} ");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NoContent), await response.Content.ReadAsStringAsync());
        Assert.That((await WithDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == parent.UserId))).DeletedAt, Is.Not.Null);
    }

    [Test]
    public async Task ARejectedApplicationOnAnEventThatHasNotEnded_DoesNotStopTheErasure()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var parent = await _factory.RegisterParentAsync();
        var camp = await SeedCampAsync(organizer.OrganizerId!.Value, endsInDays: 30);
        var application = await SeedApplicationAsync(camp, parent.UserId, submitted: true, ApplicationStatus.Rejected);

        var response = await Erase(organizer, parent.Email);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NoContent), await response.Content.ReadAsStringAsync());
        Assert.That(await WithDbAsync(db => db.Applications.AnyAsync(a => a.Id == application)), Is.True);
    }

    [TestCase(ApplicationStatus.New)]
    [TestCase(ApplicationStatus.Approved)]
    [TestCase(ApplicationStatus.PendingCompletion)]
    [TestCase(ApplicationStatus.Waitlisted)]
    public async Task AnActiveApplicationOnAnEventThatHasNotEnded_StopsIt_With409_AndNothingChanges(ApplicationStatus status)
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var parent = await _factory.RegisterParentAsync();
        var camp = await SeedCampAsync(organizer.OrganizerId!.Value, endsInDays: 30);
        var application = await SeedApplicationAsync(camp, parent.UserId, submitted: true, status);

        var response = await Erase(organizer, parent.Email);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That(await response.Content.ReadAsStringAsync(), Does.Contain(AccountDeletionService.ActiveApplicationsOfParentError));
        await AssertParentUntouchedAsync(parent);
        Assert.That(await WithDbAsync(db => db.Applications.AnyAsync(a => a.Id == application)), Is.True);
    }

    // The account is one for every organizer, so one organizer must not erase what another one still works with: any application of the parent at another
    // organizer (a submitted one on a running or an ended event, or a draft) stops the erasure, and nothing at all is changed.
    [TestCase(30, true, ApplicationStatus.Approved)]
    [TestCase(-10, true, ApplicationStatus.Approved)]
    [TestCase(30, false, ApplicationStatus.New)]
    public async Task AnyApplicationAtAnotherOrganizer_Stops_With409_AndNothingIsChanged(int otherCampEndsInDays, bool submitted, ApplicationStatus status)
    {
        var (organizer, parent, past, draft) = await SeedErasableParentAsync();
        var other = await _factory.RegisterOrganizerAsync();
        var otherCamp = await SeedCampAsync(other.OrganizerId!.Value, otherCampEndsInDays);
        var otherApplication = await SeedApplicationAsync(otherCamp, parent.UserId, submitted, status);

        var response = await Erase(organizer, parent.Email);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That(await response.Content.ReadAsStringAsync(), Does.Contain(AccountDeletionService.ParentOfAnotherOrganizerError));
        await AssertParentUntouchedAsync(parent);
        await WithDbAsync(async db =>
        {
            Assert.That(await db.Applications.CountAsync(a => new[] { past, draft, otherApplication }.Contains(a.Id)), Is.EqualTo(3), "no application is removed, drafts included");
            Assert.That(await db.RefreshTokens.CountAsync(t => t.UserId == parent.UserId), Is.GreaterThan(0), "the credentials stay");
            return true;
        });
        var stillSignedIn = await parent.Client.GetAsync("/api/parents/me/applications");
        Assert.That(stillSignedIn.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task AParentWithoutASubmittedApplicationAtThisOrganizer_Is404_TheSameAsAnUnknownAccount()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var other = await _factory.RegisterOrganizerAsync();
        var strangerParent = await _factory.RegisterParentAsync();
        var otherCamp = await SeedCampAsync(other.OrganizerId!.Value, endsInDays: -10);
        await SeedApplicationAsync(otherCamp, strangerParent.UserId, submitted: true, ApplicationStatus.Approved);

        var stranger = await Erase(organizer, strangerParent.Email);
        var unknown = await Erase(organizer, $"nobody-{Guid.NewGuid():N}@tabormat.test");

        Assert.Multiple(() =>
        {
            Assert.That(stranger.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(unknown.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        });
        Assert.That(await stranger.Content.ReadAsStringAsync(), Is.EqualTo(await unknown.Content.ReadAsStringAsync()), "no tell which of the two it is");
        await AssertParentUntouchedAsync(strangerParent);
    }

    // A draft is not known to the organizer, so a parent who only started an application at this organizer cannot be erased by it: the parent deletes
    // the own account with the password (the organizer erases only a parent whose application the organizer knows).
    [Test]
    public async Task AParentWithOnlyADraftAtThisOrganizer_Is404()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var parent = await _factory.RegisterParentAsync();
        var camp = await SeedCampAsync(organizer.OrganizerId!.Value, endsInDays: 60);
        await SeedApplicationAsync(camp, parent.UserId, submitted: false, ApplicationStatus.New);

        var response = await Erase(organizer, parent.Email);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        await AssertParentUntouchedAsync(parent);
    }

    [Test]
    public async Task OnlyAParentAccountIsErased_NotTheOrganizerOrTheAdmin()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var admin = await _factory.LoginAdminAsync();

        var ownAccount = await Erase(organizer, organizer.Email);
        var adminAccount = await Erase(organizer, admin.Email);

        Assert.Multiple(() =>
        {
            Assert.That(ownAccount.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(adminAccount.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        });
        Assert.That((await WithDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == organizer.UserId))).DeletedAt, Is.Null);
    }

    [Test]
    public async Task AnAccountThatWasErased_IsNotErasedTwice()
    {
        var (organizer, parent, _, _) = await SeedErasableParentAsync();
        Assert.That((await Erase(organizer, parent.Email)).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

        var again = await Erase(organizer, parent.Email);

        Assert.That(again.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task AnotherOrganizer_CannotEraseTheParent_ThroughItsOwnOrThroughAForeignId()
    {
        var (organizer, parent, _, _) = await SeedErasableParentAsync();
        var other = await _factory.RegisterOrganizerAsync();

        var ownId = await Erase(other, parent.Email);
        var foreignId = await Erase(other, parent.Email, organizer.OrganizerId);

        Assert.Multiple(() =>
        {
            Assert.That(ownId.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), "the parent has no application at the other organizer");
            Assert.That(foreignId.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden), "the id of an organizer that is not the caller");
        });
        await AssertParentUntouchedAsync(parent);
    }

    [Test]
    public async Task TheAdmin_DoesNotActForTheOrganizer()
    {
        var (organizer, parent, _, _) = await SeedErasableParentAsync();
        var admin = await _factory.LoginAdminAsync();

        var response = await Erase(admin, parent.Email, organizer.OrganizerId);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That(await response.Content.ReadAsStringAsync(), Does.Contain(ResourceAccess.AdminCannotAct));
        await AssertParentUntouchedAsync(parent);
    }

    [Test]
    public async Task AParent_AndAnonymous_AreRefusedByThePolicy()
    {
        var (organizer, parent, _, _) = await SeedErasableParentAsync();
        var url = $"/api/organizers/{organizer.OrganizerId}/parent-erasure";
        var body = new EraseParentAccountRequest { ParentEmail = parent.Email };

        var asParent = await parent.Client.PostAsJsonAsync(url, body);
        var anonymous = await _factory.CreateClient().PostAsJsonAsync(url, body);

        Assert.Multiple(() =>
        {
            Assert.That(asParent.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(anonymous.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        });
        await AssertParentUntouchedAsync(parent);
    }

    [Test]
    public async Task AnEmptyEmail_Is400()
    {
        var organizer = await _factory.RegisterOrganizerAsync();

        var response = await Erase(organizer, "");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }
}
