using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Authorization;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

/// <summary>
/// What the parent and the organizer add to the "Další soubory" of an application by hand (B-290, B-291, D-103) through the real API: the same checks of the
/// type, the size and the content as for a file saved from the mailbox, the states and the cap of what a parent adds, who deletes what, what the organizer sees
/// (the source, the note), that nobody is told, and the budget of the uploads. The files are real files of a storage of the test.
/// </summary>
public class ApplicationFileUploadTests
{
    private static readonly byte[] Pdf = "%PDF-1.4 soubor rodice"u8.ToArray();

    private string _root = null!;
    private TabormatApiFactory _factory = null!;
    private TabormatApiFactory _limited = null!;
    private ApiSession _organizer = null!;
    private ApiSession _admin = null!;
    private Guid _campId;

    private string Uploads => Path.Combine(_root, "uploads");

    [OneTimeSetUp]
    public async Task SetUp()
    {
        _root = InboundMailTestDelivery.NewRoot();
        _factory = new TabormatApiFactory(new Dictionary<string, string?> { ["FileStorage:BasePath"] = Uploads });
        _limited = new TabormatApiFactory(new Dictionary<string, string?>
        {
            ["FileStorage:BasePath"] = Uploads,
            ["RateLimiting:ApplicationFileUploadPermitLimit"] = "2"
        });
        _organizer = await _factory.RegisterReadyOrganizerAsync();
        _campId = await _organizer.CreateOpenCampAsync(c => c.Capacity = 1000);
        _admin = await _factory.LoginAdminAsync();
    }

    [OneTimeTearDown]
    public void TearDown()
    {
        _limited.Dispose();
        _factory.Dispose();
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    // ---------- helpers ----------

    private static string FilesUrl(Guid applicationId) => $"/api/applications/{applicationId}/files";

    private static MultipartFormDataContent Form(string fileName, byte[] bytes, string? note = null, string contentType = "application/pdf")
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        form.Add(file, "file", fileName);
        if (note is not null)
        {
            form.Add(new StringContent(note), "note");
        }

        return form;
    }

    private static Task<HttpResponseMessage> ParentAddAsync(ApiSession parent, Guid applicationId, string fileName = "potvrzeni.pdf", byte[]? bytes = null) =>
        parent.Client.PostAsync($"{FilesUrl(applicationId)}/by-parent", Form(fileName, bytes ?? Pdf));

    private static Task<HttpResponseMessage> OrganizerAddAsync(ApiSession organizer, Guid applicationId, string fileName = "smlouva.pdf", string? note = null, byte[]? bytes = null) =>
        organizer.Client.PostAsync(FilesUrl(applicationId), Form(fileName, bytes ?? Pdf, note));

    private static async Task<ApplicationFileResponse> CreatedAsync(HttpResponseMessage response)
    {
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created), await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<ApplicationFileResponse>())!;
    }

    private async Task<(ApiSession Parent, Guid ApplicationId)> SubmittedAsync()
    {
        var parent = await _factory.RegisterParentAsync();
        return (parent, await parent.SubmitNewApplicationAsync(_campId));
    }

    private async Task<Guid> DraftAsync(ApiSession parent)
    {
        var id = Guid.NewGuid();
        await _factory.WithDbAsync(async db =>
        {
            db.Applications.Add(new Tabormat.Domain.Entities.Application
            {
                Id = id, CampId = _campId, ParentId = parent.UserId, Status = ApplicationStatus.New, SubmittedAt = null,
                CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        });
        return id;
    }

    private Task SetStatusAsync(Guid applicationId, ApplicationStatus status) =>
        _factory.WithDbAsync(db => db.Applications.Where(a => a.Id == applicationId).ExecuteUpdateAsync(set => set.SetProperty(a => a.Status, status)));

    private Task<List<ApplicationFile>> StoredAsync(Guid applicationId) =>
        _factory.WithDbAsync(db => db.ApplicationFiles.AsNoTracking().Where(f => f.ApplicationId == applicationId).OrderBy(f => f.CreatedAt).ToListAsync());

    private bool Exists(string relativePath) => File.Exists(Path.Combine(Uploads, relativePath));

    private async Task<List<ApplicationFileResponse>> ListAsync(ApiSession who, Guid applicationId) =>
        (await who.Client.GetFromJsonAsync<List<ApplicationFileResponse>>(FilesUrl(applicationId)))!;

    private async Task SeedParentFilesAsync(Guid applicationId, Guid parentUserId, int count) =>
        await _factory.WithDbAsync(async db =>
        {
            for (var i = 0; i < count; i++)
            {
                db.ApplicationFiles.Add(new ApplicationFile
                {
                    Id = Guid.NewGuid(), ApplicationId = applicationId, FileName = $"soubor-{i}.pdf", ContentType = "application/pdf", Size = Pdf.Length,
                    StoragePath = $"application-files/{applicationId}/seed-{i}.pdf", Source = ApplicationFileSource.Parent, UploadedByUserId = parentUserId,
                    CreatedAt = DateTime.UtcNow.AddSeconds(-count + i)
                });
            }

            await db.SaveChangesAsync();
        });

    // ---------- the parent adds ----------

    [Test]
    public async Task TheParent_AddsAFileToHisSubmittedApplication_TheOrganizerSeesItAsAddedByTheParent_AndNobodyIsToldAboutIt()
    {
        var (parent, applicationId) = await SubmittedAsync();
        await _factory.EmailQueue.WaitForEmailAsync(parent.Email);
        var emailsBefore = _factory.EmailQueue.Emails.Count;

        var added = await CreatedAsync(await ParentAddAsync(parent, applicationId));

        var stored = (await StoredAsync(applicationId)).Single();
        var organizerSees = (await ListAsync(_organizer, applicationId)).Single();
        var parentSees = (await ListAsync(parent, applicationId)).Single();
        var adminSees = (await ListAsync(_admin, applicationId)).Single();
        using var organizerDownload = await _organizer.Client.GetAsync($"{FilesUrl(applicationId)}/{added.Id}/file");
        Assert.Multiple(async () =>
        {
            Assert.That(added.Source, Is.EqualTo(ApplicationFileSource.Parent));
            Assert.That(added.FileName, Is.EqualTo("potvrzeni.pdf"));
            Assert.That(added.ContentType, Is.EqualTo("application/pdf"));
            Assert.That(added.Size, Is.EqualTo(Pdf.Length));
            Assert.That(added.Note, Is.Null);
            Assert.That(stored.UploadedByUserId, Is.EqualTo(parent.UserId));
            Assert.That(stored.StoragePath, Does.StartWith($"application-files/{applicationId}/"));
            Assert.That(Exists(stored.StoragePath), Is.True);
            Assert.That(organizerSees.Source, Is.EqualTo(ApplicationFileSource.Parent), "the organizer sees where it came from");
            Assert.That(parentSees.Id, Is.EqualTo(added.Id));
            Assert.That(adminSees.Id, Is.EqualTo(added.Id), "the admin reads like the documents");
            Assert.That(organizerDownload.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(await organizerDownload.Content.ReadAsByteArrayAsync(), Is.EqualTo(Pdf));
            Assert.That(_factory.EmailQueue.Emails.Count, Is.EqualTo(emailsBefore), "no notice to the organizer or to anybody (D-103)");
        });
    }

    [Test]
    public async Task TheParent_AddsAFileToAnApprovedApplication_TooAndKeepsTheNameWithoutAPath()
    {
        var (parent, applicationId) = await SubmittedAsync();
        await SetStatusAsync(applicationId, ApplicationStatus.Approved);

        var added = await CreatedAsync(await ParentAddAsync(parent, applicationId, fileName: @"C:\Users\Jana\Dokumenty\..\potvrzeni zdraví.pdf"));

        Assert.That(added.FileName, Is.EqualTo("potvrzeni zdraví.pdf"), "only the last segment of what the browser sent");
        var stored = (await StoredAsync(applicationId)).Single();
        Assert.That(stored.StoragePath, Does.StartWith($"application-files/{applicationId}/").And.Not.Contain(".."), "the file lands in the folder of the application");
    }

    [Test]
    public async Task TheParent_CannotAddToADraft_ToACancelledOrToARejectedApplication()
    {
        var (parent, applicationId) = await SubmittedAsync();
        var draft = await DraftAsync(parent);
        var cancelled = await parent.SubmitNewApplicationAsync(_campId);
        await SetStatusAsync(cancelled, ApplicationStatus.Cancelled);
        var rejected = await parent.SubmitNewApplicationAsync(_campId);
        await SetStatusAsync(rejected, ApplicationStatus.Rejected);

        var onDraft = await ParentAddAsync(parent, draft);
        var onCancelled = await ParentAddAsync(parent, cancelled);
        var onRejected = await ParentAddAsync(parent, rejected);

        Assert.Multiple(async () =>
        {
            Assert.That(onDraft.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await onDraft.ErrorAsync(), Is.EqualTo(ApplicationFileService.ParentDraftError));
            Assert.That(onCancelled.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await onCancelled.ErrorAsync(), Is.EqualTo(ApplicationFileService.ParentClosedApplicationError));
            Assert.That(onRejected.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await onRejected.ErrorAsync(), Is.EqualTo(ApplicationFileService.ParentClosedApplicationError));
            Assert.That(await StoredAsync(draft), Is.Empty);
            Assert.That(await StoredAsync(cancelled), Is.Empty);
            Assert.That(await StoredAsync(rejected), Is.Empty);
            Assert.That(await StoredAsync(applicationId), Is.Empty);
        });
    }

    [Test]
    public async Task TheParent_CannotAddToTheApplicationOfAnotherParent_AndTheAdminIsRefused()
    {
        var (_, applicationId) = await SubmittedAsync();
        var stranger = await _factory.RegisterParentAsync();

        var asStranger = await ParentAddAsync(stranger, applicationId);
        var asAdmin = await _admin.Client.PostAsync($"{FilesUrl(applicationId)}/by-parent", Form("potvrzeni.pdf", Pdf));
        var asOrganizer = await _organizer.Client.PostAsync($"{FilesUrl(applicationId)}/by-parent", Form("potvrzeni.pdf", Pdf));

        Assert.Multiple(async () =>
        {
            Assert.That(asStranger.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(asAdmin.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(await asAdmin.ErrorAsync(), Is.EqualTo(ResourceAccess.AdminCannotAct));
            Assert.That(asOrganizer.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden), "the endpoint is the parent's");
            Assert.That(await StoredAsync(applicationId), Is.Empty);
        });
    }

    [Test]
    public async Task TheParent_IsHeldToTheTypesTheSizeAndTheContentOfTheOrganizer()
    {
        var (parent, applicationId) = await SubmittedAsync();
        var tooBig = new byte[(int)ApplicationFileTypes.MaxSizeBytes + 1];
        Pdf.CopyTo(tooBig, 0);

        var executable = await ParentAddAsync(parent, applicationId, "program.exe", [0x4D, 0x5A, 0x90, 0x00]);
        var renamedHtml = await ParentAddAsync(parent, applicationId, "potvrzeni.pdf", "<html><script>alert(1)</script></html>"u8.ToArray());
        var noExtension = await ParentAddAsync(parent, applicationId, "potvrzeni");
        var oversized = await ParentAddAsync(parent, applicationId, "velky.pdf", tooBig);
        var empty = await parent.Client.PostAsync($"{FilesUrl(applicationId)}/by-parent", Form("prazdny.pdf", []));

        Assert.Multiple(async () =>
        {
            Assert.That(executable.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await executable.ErrorAsync(), Does.Contain("není povolen"));
            Assert.That(renamedHtml.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await renamedHtml.ErrorAsync(), Does.Contain("neodpovídá"));
            Assert.That(noExtension.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await noExtension.ErrorAsync(), Does.Contain("nemá příponu"));
            Assert.That(oversized.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await oversized.ErrorAsync(), Does.Contain("20 MB"));
            Assert.That(empty.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await StoredAsync(applicationId), Is.Empty, "a refused file leaves nothing behind");
            Assert.That(Directory.Exists(Path.Combine(Uploads, "application-files", applicationId.ToString())), Is.False, "nor on the disk");
        });
    }

    [Test]
    public async Task TheParent_AddsAtMostTwentyFiles_TheOrganizersOwnDoNotCount_AndDeletingOneMakesRoom()
    {
        var (parent, applicationId) = await SubmittedAsync();
        await SeedParentFilesAsync(applicationId, parent.UserId, ApplicationFileService.MaxParentFilesPerApplication);

        var refused = await ParentAddAsync(parent, applicationId);
        var organizerAdds = await OrganizerAddAsync(_organizer, applicationId);
        var seeded = (await StoredAsync(applicationId)).First(f => f.Source == ApplicationFileSource.Parent);
        using var deleted = await parent.Client.DeleteAsync($"{FilesUrl(applicationId)}/{seeded.Id}/by-parent");
        var again = await ParentAddAsync(parent, applicationId);

        Assert.Multiple(async () =>
        {
            Assert.That(refused.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await refused.ErrorAsync(), Is.EqualTo(ApplicationFileService.ParentFileLimitReached));
            Assert.That(organizerAdds.StatusCode, Is.EqualTo(HttpStatusCode.Created), "the cap is the parent's, not the application's");
            Assert.That(deleted.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            Assert.That(again.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        });
    }

    // ---------- who deletes what ----------

    [Test]
    public async Task TheParent_DeletesOnlyTheFileHeAdded_RowAndFileOnTheDisk()
    {
        var (parent, applicationId) = await SubmittedAsync();
        var own = await CreatedAsync(await ParentAddAsync(parent, applicationId));
        var organizersFile = await CreatedAsync(await OrganizerAddAsync(_organizer, applicationId));
        var stored = await StoredAsync(applicationId);
        var ownPath = stored.Single(f => f.Id == own.Id).StoragePath;
        var organizersPath = stored.Single(f => f.Id == organizersFile.Id).StoragePath;

        using var deletesTheOrganizers = await parent.Client.DeleteAsync($"{FilesUrl(applicationId)}/{organizersFile.Id}/by-parent");
        using var deletesOwn = await parent.Client.DeleteAsync($"{FilesUrl(applicationId)}/{own.Id}/by-parent");
        using var deletesAgain = await parent.Client.DeleteAsync($"{FilesUrl(applicationId)}/{own.Id}/by-parent");

        Assert.Multiple(async () =>
        {
            Assert.That(deletesTheOrganizers.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(await deletesTheOrganizers.ErrorAsync(), Is.EqualTo(ApplicationFileService.ParentCannotDeleteError));
            Assert.That(Exists(organizersPath), Is.True);
            Assert.That(deletesOwn.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            Assert.That(Exists(ownPath), Is.False);
            Assert.That(deletesAgain.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That((await StoredAsync(applicationId)).Select(f => f.Id), Is.EqualTo(new[] { organizersFile.Id }));
        });
    }

    [Test]
    public async Task TheFileOfAParent_IsDeletedByNobodyButHimAndTheOrganizer()
    {
        var (parent, applicationId) = await SubmittedAsync();
        var (otherParent, otherApplication) = await SubmittedAsync();
        var own = await CreatedAsync(await ParentAddAsync(parent, applicationId));

        using var asStranger = await otherParent.Client.DeleteAsync($"{FilesUrl(applicationId)}/{own.Id}/by-parent");
        using var throughOwnApplication = await otherParent.Client.DeleteAsync($"{FilesUrl(otherApplication)}/{own.Id}/by-parent");
        using var asAdmin = await _admin.Client.DeleteAsync($"{FilesUrl(applicationId)}/{own.Id}/by-parent");
        using var asAdminAsOrganizer = await _admin.Client.DeleteAsync($"{FilesUrl(applicationId)}/{own.Id}");
        var path = (await StoredAsync(applicationId)).Single().StoragePath;
        Assert.Multiple(async () =>
        {
            Assert.That(asStranger.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(throughOwnApplication.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), "the file is not in that application");
            Assert.That(asAdmin.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(await asAdmin.ErrorAsync(), Is.EqualTo(ResourceAccess.AdminCannotAct));
            Assert.That(asAdminAsOrganizer.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(Exists(path), Is.True);
        });

        using var asOrganizer = await _organizer.Client.DeleteAsync($"{FilesUrl(applicationId)}/{own.Id}");
        Assert.Multiple(() =>
        {
            Assert.That(asOrganizer.StatusCode, Is.EqualTo(HttpStatusCode.NoContent), "what is in the application of his camp is his to remove");
            Assert.That(Exists(path), Is.False);
        });
    }

    // ---------- the organizer adds ----------

    [Test]
    public async Task TheOrganizer_AddsAFileByHand_WithANoteOnlyHeSees()
    {
        var (parent, applicationId) = await SubmittedAsync();

        var added = await CreatedAsync(await OrganizerAddAsync(_organizer, applicationId, "smlouva.pdf", note: "  Podepsaná smlouva, vyřízeno telefonicky.  "));

        var organizerSees = (await ListAsync(_organizer, applicationId)).Single();
        var parentSees = (await ListAsync(parent, applicationId)).Single();
        var stored = (await StoredAsync(applicationId)).Single();
        Assert.Multiple(() =>
        {
            Assert.That(added.Source, Is.EqualTo(ApplicationFileSource.Organizer));
            Assert.That(added.Note, Is.EqualTo("Podepsaná smlouva, vyřízeno telefonicky."));
            Assert.That(organizerSees.Note, Is.EqualTo(added.Note));
            Assert.That(parentSees.Note, Is.Null, "the note is for the organizer side");
            Assert.That(stored.UploadedByUserId, Is.EqualTo(_organizer.UserId));
            Assert.That(stored.SourceInboundEmailId, Is.Null);
            Assert.That(Exists(stored.StoragePath), Is.True);
        });
    }

    [Test]
    public async Task TheOrganizer_IsHeldToTheSameChecks_AndANoteOfAtMost500Characters()
    {
        var (_, applicationId) = await SubmittedAsync();

        var executable = await OrganizerAddAsync(_organizer, applicationId, "program.exe", bytes: [0x4D, 0x5A, 0x90, 0x00]);
        var renamedHtml = await OrganizerAddAsync(_organizer, applicationId, "smlouva.pdf", bytes: "<html></html>"u8.ToArray());
        var longNote = await OrganizerAddAsync(_organizer, applicationId, note: new string('x', 501));
        var maxNote = await OrganizerAddAsync(_organizer, applicationId, note: new string('x', 500));

        Assert.Multiple(async () =>
        {
            Assert.That(executable.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await executable.ErrorAsync(), Does.Contain("není povolen"));
            Assert.That(renamedHtml.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await renamedHtml.ErrorAsync(), Does.Contain("neodpovídá"));
            Assert.That(longNote.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(maxNote.StatusCode, Is.EqualTo(HttpStatusCode.Created));
            Assert.That(await StoredAsync(applicationId), Has.Count.EqualTo(1), "only the file that was accepted is kept");
        });
    }

    [Test]
    public async Task TheOrganizer_CannotAddToADraftOrToTheApplicationOfAnotherOrganizer_AndTheAdminIsRefused()
    {
        var (parent, applicationId) = await SubmittedAsync();
        var draft = await DraftAsync(parent);
        var stranger = await _factory.RegisterReadyOrganizerAsync();

        var onDraft = await OrganizerAddAsync(_organizer, draft);
        var asStranger = await OrganizerAddAsync(stranger, applicationId);
        var asAdmin = await _admin.Client.PostAsync(FilesUrl(applicationId), Form("smlouva.pdf", Pdf));
        var asParent = await parent.Client.PostAsync(FilesUrl(applicationId), Form("smlouva.pdf", Pdf));

        Assert.Multiple(async () =>
        {
            Assert.That(onDraft.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), "a draft does not exist for the organizer");
            Assert.That(asStranger.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(asAdmin.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(await asAdmin.ErrorAsync(), Is.EqualTo(ResourceAccess.AdminCannotAct));
            Assert.That(asParent.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden), "the parent adds through his own endpoint");
            Assert.That(await StoredAsync(draft), Is.Empty);
            Assert.That(await StoredAsync(applicationId), Is.Empty);
        });
    }

    // ---------- the budget ----------

    [Test]
    public async Task TheUploads_AreLimitedPerUser_With429AndACzechError()
    {
        var limitedOrganizer = await _limited.RegisterReadyOrganizerAsync();
        var camp = await limitedOrganizer.CreateOpenCampAsync(c => c.Capacity = 1000);
        var parent = await _limited.RegisterParentAsync();
        var otherParent = await _limited.RegisterParentAsync();
        var application = await parent.SubmitNewApplicationAsync(camp);
        var otherApplication = await otherParent.SubmitNewApplicationAsync(camp);

        var first = await ParentAddAsync(parent, application);
        var second = await ParentAddAsync(parent, application);
        var third = await ParentAddAsync(parent, application);
        var otherParentFirst = await ParentAddAsync(otherParent, otherApplication);

        Assert.Multiple(async () =>
        {
            Assert.That(first.StatusCode, Is.EqualTo(HttpStatusCode.Created));
            Assert.That(second.StatusCode, Is.EqualTo(HttpStatusCode.Created));
            Assert.That(third.StatusCode, Is.EqualTo((HttpStatusCode)429));
            Assert.That(await third.ErrorAsync(), Is.EqualTo(Tabormat.Api.RateLimiting.ApplicationFileRateLimits.UploadError));
            Assert.That(otherParentFirst.StatusCode, Is.EqualTo(HttpStatusCode.Created), "the budget belongs to the account, not to the server");
        });
    }
}
