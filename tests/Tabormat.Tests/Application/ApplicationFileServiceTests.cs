using Microsoft.Extensions.Time.Testing;
using Moq;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Tests.Application;

/// <summary>The "Další soubory" of an application (D-098): what is kept, who reads it and who deletes it.</summary>
[TestFixture]
public class ApplicationFileServiceTests
{
    private static readonly byte[] Pdf = "%PDF-1.7 obsah souboru"u8.ToArray();

    private InboxFixture _fixture = null!;
    private ApplicationFileService _service = null!;
    private CampApplication _application = null!;
    private Guid _sourceEmailId;

    private Guid OrganizerUserId => _fixture.OwnerUserId;

    private Guid ParentUserId => _application.ParentId;

    [SetUp]
    public async Task SetUp()
    {
        _fixture = new InboxFixture();
        await _fixture.InitializeAsync();
        _application = await _fixture.AddApplicationAsync("rodic@example.test");
        _sourceEmailId = Guid.NewGuid();
        _service = _fixture.CreateFileService();
    }

    [TearDown]
    public void TearDown() => _fixture.Dispose();

    private Task<(Tabormat.Shared.DTOs.ApplicationFileResponse? Response, string? Error, int StatusCode)> AddAsync(
        string fileName = "potvrzeni.pdf", byte[]? content = null, string? note = null) =>
        _service.AddFromInboxAsync(_application.Id, OrganizerUserId, _sourceEmailId, fileName, content ?? Pdf, note);

    private async Task<ApplicationFile> SeedFileAsync(string note = "Poznámka pořadatele", byte[]? content = null)
    {
        var path = $"application-files/{_application.Id}/{Guid.NewGuid()}.pdf";
        _fixture.Files[path] = content ?? Pdf;
        var file = new ApplicationFile
        {
            Id = Guid.NewGuid(), ApplicationId = _application.Id, FileName = "potvrzeni.pdf", ContentType = "application/pdf", Size = Pdf.Length,
            StoragePath = path, Source = ApplicationFileSource.InboundEmail, Note = note, UploadedByUserId = OrganizerUserId, CreatedAt = InboxFixture.Now
        };
        await _fixture.Db.SeedAsync(file);
        return file;
    }

    private void AssertNothingStored() => Assert.That(_fixture.Files, Is.Empty);

    // ---------- AddFromInboxAsync ----------

    [Test]
    public async Task Add_KeepsTheFileAsACopyOfItsOwn_WithTypeSizeSourceAndWho()
    {
        var (response, error, status) = await AddAsync(note: "  od maminky  ");

        Assert.That(error, Is.Null);
        Assert.That(status, Is.EqualTo(201));
        var row = await _fixture.Db.ReadAsync(db => Task.FromResult(db.ApplicationFiles.Single()));
        Assert.Multiple(() =>
        {
            Assert.That(response!.Id, Is.EqualTo(row.Id));
            Assert.That(row.ApplicationId, Is.EqualTo(_application.Id));
            Assert.That(row.FileName, Is.EqualTo("potvrzeni.pdf"));
            Assert.That(row.ContentType, Is.EqualTo("application/pdf"));
            Assert.That(row.Size, Is.EqualTo(Pdf.Length));
            Assert.That(row.Source, Is.EqualTo(ApplicationFileSource.InboundEmail));
            Assert.That(row.SourceInboundEmailId, Is.EqualTo(_sourceEmailId));
            Assert.That(row.UploadedByUserId, Is.EqualTo(OrganizerUserId));
            Assert.That(row.Note, Is.EqualTo("od maminky"));
            Assert.That(row.CreatedAt, Is.EqualTo(InboxFixture.Now));
            Assert.That(row.StoragePath, Does.StartWith($"application-files/{_application.Id}/").And.EndsWith(".pdf"));
            Assert.That(_fixture.Files[row.StoragePath], Is.EqualTo(Pdf));
            Assert.That(response!.Note, Is.EqualTo("od maminky"));
        });
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public async Task Add_WithoutANote_StoresNone(string? note)
    {
        var (response, _, status) = await AddAsync(note: note);

        Assert.That(status, Is.EqualTo(201));
        Assert.That(response!.Note, Is.Null);
    }

    [Test]
    public async Task Add_EmptyFile_IsRefused()
    {
        var (response, error, status) = await AddAsync(content: []);

        Assert.That(response, Is.Null);
        Assert.That(status, Is.EqualTo(400));
        Assert.That(error, Does.Contain("prázdný"));
        AssertNothingStored();
    }

    [TestCase("program.exe")]
    [TestCase("stranka.html")]
    [TestCase("obrazek.svg")]
    [TestCase("archiv.zip")]
    public async Task Add_TypeOutsideTheWhitelist_IsRefused(string fileName)
    {
        var (_, error, status) = await AddAsync(fileName, content: "MZ binary"u8.ToArray());

        Assert.That(status, Is.EqualTo(400));
        Assert.That(error, Does.Contain("není povolen"));
        AssertNothingStored();
    }

    [Test]
    public async Task Add_FileWithoutAnExtension_IsRefused()
    {
        var (_, error, status) = await AddAsync("potvrzeni");

        Assert.That(status, Is.EqualTo(400));
        Assert.That(error, Does.Contain("nemá příponu"));
        AssertNothingStored();
    }

    [Test]
    public async Task Add_ContentThatIsNotTheTypeTheNameClaims_IsRefused()
    {
        var (_, error, status) = await AddAsync("potvrzeni.pdf", "<html><script>alert(1)</script></html>"u8.ToArray());

        Assert.That(status, Is.EqualTo(400));
        Assert.That(error, Does.Contain("neodpovídá"));
        AssertNothingStored();
    }

    [Test]
    public async Task Add_FileOver20MB_IsRefused_ExactlyTheLimitPasses()
    {
        var atTheLimit = new byte[ApplicationFileTypes.MaxSizeBytes];
        Array.Fill(atTheLimit, (byte)'a');
        var (_, _, okStatus) = await AddAsync("text.txt", atTheLimit);
        _fixture.Files.Clear();

        var over = new byte[ApplicationFileTypes.MaxSizeBytes + 1];
        Array.Fill(over, (byte)'a');
        var (_, error, status) = await AddAsync("text.txt", over);

        Assert.That(okStatus, Is.EqualTo(201));
        Assert.That(status, Is.EqualTo(400));
        Assert.That(error, Does.Contain("20 MB"));
        AssertNothingStored();
    }

    [Test]
    public async Task Add_WhenTheStorageRefuses_ReturnsItsErrorAndSavesNoRow()
    {
        _fixture.Storage
            .Setup(s => s.UploadApplicationFileAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<long>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(((string?)null, "Disk je plný.", 507));

        var (response, error, status) = await AddAsync();

        Assert.That(response, Is.Null);
        Assert.That(status, Is.EqualTo(507));
        Assert.That(error, Is.EqualTo("Disk je plný."));
        Assert.That(await _fixture.Db.ReadAsync(db => Task.FromResult(db.ApplicationFiles.Count())), Is.Zero);
    }

    [Test]
    public void Add_WhenTheRowCannotBeSaved_TheStoredFileIsDeleted()
    {
        var files = new Mock<IApplicationFileRepository>();
        files.Setup(f => f.SaveChangesAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("db down"));
        var service = new ApplicationFileService(new Mock<IApplicationRepository>().Object, files.Object, _fixture.Storage.Object, _fixture.Time);

        Assert.That(async () => await service.AddFromInboxAsync(_application.Id, OrganizerUserId, _sourceEmailId, "potvrzeni.pdf", Pdf, null),
            Throws.TypeOf<InvalidOperationException>());

        AssertNothingStored();
    }

    // ---------- GetFilesAsync ----------

    [Test]
    public async Task GetFiles_ParentSeesHisApplicationsFilesWithoutTheNote()
    {
        await SeedFileAsync();

        var (response, error, status) = await _service.GetFilesAsync(_application.Id, ParentUserId, "Parent", false);

        Assert.That(error, Is.Null);
        Assert.That(status, Is.EqualTo(200));
        Assert.That(response!.Select(f => f.FileName), Is.EqualTo(new[] { "potvrzeni.pdf" }));
        Assert.That(response!.Single().Note, Is.Null);
    }

    [Test]
    public async Task GetFiles_OrganizerSeesTheNote_AdminSeesTheFilesButNotTheNote()
    {
        await SeedFileAsync();

        var (asOrganizer, _, organizerStatus) = await _service.GetFilesAsync(_application.Id, OrganizerUserId, "Organizer", false);
        var (asAdmin, _, adminStatus) = await _service.GetFilesAsync(_application.Id, Guid.NewGuid(), "Admin", true);

        Assert.That(organizerStatus, Is.EqualTo(200));
        Assert.That(asOrganizer!.Single().Note, Is.EqualTo("Poznámka pořadatele"));
        Assert.That(adminStatus, Is.EqualTo(200));
        Assert.That(asAdmin!.Single().Note, Is.Null);
    }

    [Test]
    public async Task GetFiles_ListsTheOldestFirst()
    {
        var first = await SeedFileAsync();
        var second = new ApplicationFile
        {
            Id = Guid.NewGuid(), ApplicationId = _application.Id, FileName = "novejsi.pdf", ContentType = "application/pdf", Size = 1,
            StoragePath = "application-files/x/novejsi.pdf", Source = ApplicationFileSource.InboundEmail, CreatedAt = InboxFixture.Now.AddHours(1)
        };
        await _fixture.Db.SeedAsync(second);

        var (response, _, _) = await _service.GetFilesAsync(_application.Id, ParentUserId, "Parent", false);

        Assert.That(response!.Select(f => f.Id), Is.EqualTo(new[] { first.Id, second.Id }));
    }

    [Test]
    public async Task GetFiles_AnotherParentAndAnotherOrganizer_AreRefused()
    {
        await SeedFileAsync();
        var (foreign, _) = await _fixture.AddForeignOrganizerAsync();

        var (_, _, anotherParent) = await _service.GetFilesAsync(_application.Id, Guid.NewGuid(), "Parent", false);
        var (_, _, anotherOrganizer) = await _service.GetFilesAsync(_application.Id, foreign.UserId, "Organizer", false);
        // The parent of the application reading as an organizer is no organizer of its camp.
        var (_, _, parentAsOrganizer) = await _service.GetFilesAsync(_application.Id, ParentUserId, "Organizer", false);

        Assert.That(anotherParent, Is.EqualTo(403));
        Assert.That(anotherOrganizer, Is.EqualTo(403));
        Assert.That(parentAsOrganizer, Is.EqualTo(403));
    }

    [Test]
    public async Task GetFiles_UnknownApplication_IsNotFound()
    {
        var (_, error, status) = await _service.GetFilesAsync(Guid.NewGuid(), OrganizerUserId, "Organizer", false);

        Assert.That(status, Is.EqualTo(404));
        Assert.That(error, Is.EqualTo(ResourceAccess.ApplicationNotFound));
    }

    // ---------- GetFileAsync ----------

    [TestCase("Parent")]
    [TestCase("Organizer")]
    public async Task GetFile_ParentAndOrganizerDownloadTheBytes(string role)
    {
        var file = await SeedFileAsync();
        var userId = role == "Parent" ? ParentUserId : OrganizerUserId;

        var (bytes, fileName, contentType, error, status) = await _service.GetFileAsync(_application.Id, file.Id, userId, role, false);

        Assert.That(error, Is.Null);
        Assert.That(status, Is.EqualTo(200));
        Assert.That(bytes, Is.EqualTo(Pdf));
        Assert.That(fileName, Is.EqualTo("potvrzeni.pdf"));
        Assert.That(contentType, Is.EqualTo("application/pdf"));
    }

    [Test]
    public async Task GetFile_ForeignCallersAreRefused_AndAFileOfAnotherApplicationIsNotFound()
    {
        var file = await SeedFileAsync();
        var other = await _fixture.AddApplicationAsync("jiny@example.test");

        var (_, _, _, _, foreign) = await _service.GetFileAsync(_application.Id, file.Id, Guid.NewGuid(), "Parent", false);
        var (_, _, _, _, otherParent) = await _service.GetFileAsync(other.Id, file.Id, other.ParentId, "Parent", false);
        var (_, _, _, _, unknown) = await _service.GetFileAsync(_application.Id, Guid.NewGuid(), ParentUserId, "Parent", false);

        Assert.That(foreign, Is.EqualTo(403));
        Assert.That(otherParent, Is.EqualTo(404), "the file belongs to the application of the URL, not to the one the caller owns");
        Assert.That(unknown, Is.EqualTo(404));
    }

    [Test]
    public async Task GetFile_WhenTheFileIsGoneFromTheDisk_IsNotFound()
    {
        var file = await SeedFileAsync();
        _fixture.Files.Remove(file.StoragePath);

        var (bytes, _, _, _, status) = await _service.GetFileAsync(_application.Id, file.Id, ParentUserId, "Parent", false);

        Assert.That(bytes, Is.Null);
        Assert.That(status, Is.EqualTo(404));
    }

    // ---------- DeleteFileAsync ----------

    [Test]
    public async Task Delete_OrganizerRemovesTheRowAndTheFileOnTheDisk()
    {
        var file = await SeedFileAsync();

        var (error, status) = await _service.DeleteFileAsync(_application.Id, file.Id, OrganizerUserId, false);

        Assert.That(error, Is.Null);
        Assert.That(status, Is.EqualTo(204));
        Assert.That(await _fixture.Db.ReadAsync(db => Task.FromResult(db.ApplicationFiles.Count())), Is.Zero);
        Assert.That(_fixture.Files.ContainsKey(file.StoragePath), Is.False);
    }

    [Test]
    public async Task Delete_ParentAndAdminAreRefused_AndNothingIsRemoved()
    {
        var file = await SeedFileAsync();

        var (_, parent) = await _service.DeleteFileAsync(_application.Id, file.Id, ParentUserId, false);
        var (adminError, admin) = await _service.DeleteFileAsync(_application.Id, file.Id, Guid.NewGuid(), true);

        Assert.That(parent, Is.EqualTo(403));
        Assert.That(admin, Is.EqualTo(403));
        Assert.That(adminError, Is.EqualTo(ResourceAccess.AdminCannotAct));
        Assert.That(await _fixture.Db.ReadAsync(db => Task.FromResult(db.ApplicationFiles.Count())), Is.EqualTo(1));
        Assert.That(_fixture.Files.ContainsKey(file.StoragePath), Is.True);
    }

    [Test]
    public async Task Delete_UnknownFileOrFileOfAnotherApplication_IsNotFound()
    {
        var file = await SeedFileAsync();
        var other = await _fixture.AddApplicationAsync("jiny@example.test");

        var (_, unknown) = await _service.DeleteFileAsync(_application.Id, Guid.NewGuid(), OrganizerUserId, false);
        var (_, otherApplication) = await _service.DeleteFileAsync(other.Id, file.Id, OrganizerUserId, false);

        Assert.That(unknown, Is.EqualTo(404));
        Assert.That(otherApplication, Is.EqualTo(404));
        Assert.That(await _fixture.Db.ReadAsync(db => Task.FromResult(db.ApplicationFiles.Count())), Is.EqualTo(1));
    }

    // ---------- AddByOrganizerAsync (B-291) ----------

    private static MemoryStream Bytes(byte[]? content = null) => new(content ?? Pdf);

    private async Task SeedParentFilesAsync(CampApplication application, int count, Guid? uploadedBy = null)
    {
        for (var i = 0; i < count; i++)
        {
            var path = $"application-files/{application.Id}/{Guid.NewGuid()}.pdf";
            _fixture.Files[path] = Pdf;
            await _fixture.Db.SeedAsync(new ApplicationFile
            {
                Id = Guid.NewGuid(), ApplicationId = application.Id, FileName = $"soubor-{i}.pdf", ContentType = "application/pdf", Size = Pdf.Length,
                StoragePath = path, Source = ApplicationFileSource.Parent, UploadedByUserId = uploadedBy ?? application.ParentId, CreatedAt = InboxFixture.Now
            });
        }
    }

    [Test]
    public async Task AddByOrganizer_KeepsTheFileAsOrganizersOwn_WithTheTrimmedNote_AndNoEmail()
    {
        var (response, error, status) = await _service.AddByOrganizerAsync(_application.Id, OrganizerUserId, false, "rozvrh.pdf", Bytes(), "  z jarního srazu  ");

        Assert.That(error, Is.Null);
        Assert.That(status, Is.EqualTo(201));
        var row = await _fixture.Db.ReadAsync(db => Task.FromResult(db.ApplicationFiles.Single()));
        Assert.Multiple(() =>
        {
            Assert.That(response!.Source, Is.EqualTo(ApplicationFileSource.Organizer));
            Assert.That(response.Note, Is.EqualTo("z jarního srazu"), "the organizer reads his own note");
            Assert.That(row.Source, Is.EqualTo(ApplicationFileSource.Organizer));
            Assert.That(row.SourceInboundEmailId, Is.Null);
            Assert.That(row.UploadedByUserId, Is.EqualTo(OrganizerUserId));
            Assert.That(row.Note, Is.EqualTo("z jarního srazu"));
            Assert.That(_fixture.Files[row.StoragePath], Is.EqualTo(Pdf));
        });
    }

    [Test]
    public async Task AddByOrganizer_WithoutANote_StoresNone()
    {
        var (_, _, status) = await _service.AddByOrganizerAsync(_application.Id, OrganizerUserId, false, "rozvrh.pdf", Bytes(), "   ");

        Assert.That(status, Is.EqualTo(201));
        Assert.That((await _fixture.Db.ReadAsync(db => Task.FromResult(db.ApplicationFiles.Single()))).Note, Is.Null);
    }

    [Test]
    public async Task AddByOrganizer_AdminAndAForeignOrganizerAreRefused_AndNothingIsStored()
    {
        var (adminError, _, admin) = await Run(() => _service.AddByOrganizerAsync(_application.Id, Guid.NewGuid(), true, "rozvrh.pdf", Bytes(), null));
        var (_, _, foreign) = await Run(() => _service.AddByOrganizerAsync(_application.Id, Guid.NewGuid(), false, "rozvrh.pdf", Bytes(), null));
        var (_, _, parent) = await Run(() => _service.AddByOrganizerAsync(_application.Id, ParentUserId, false, "rozvrh.pdf", Bytes(), null));

        Assert.That(admin, Is.EqualTo(403));
        Assert.That(adminError, Is.EqualTo(ResourceAccess.AdminCannotAct));
        Assert.That(foreign, Is.EqualTo(403));
        Assert.That(parent, Is.EqualTo(403));
        AssertNothingStored();
    }

    [Test]
    public async Task AddByOrganizer_ADraftOfAParent_IsNotFound()
    {
        var draft = await _fixture.AddApplicationAsync("koncept@example.test", submitted: false);

        var (_, _, status) = await _service.AddByOrganizerAsync(draft.Id, OrganizerUserId, false, "rozvrh.pdf", Bytes(), null);

        Assert.That(status, Is.EqualTo(404), "a draft does not exist for the organizer");
        AssertNothingStored();
    }

    [Test]
    public async Task AddByOrganizer_ANoteOverTheLimit_IsRefused_AndNothingIsStored()
    {
        var note = new string('x', ApplicationFileService.NoteMaxLength + 1);

        var (_, error, status) = await _service.AddByOrganizerAsync(_application.Id, OrganizerUserId, false, "rozvrh.pdf", Bytes(), note);

        Assert.That(status, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(ApplicationFileService.NoteTooLongError));
        AssertNothingStored();
    }

    [TestCase("rozvrh.exe", "MZ binární obsah")]
    [TestCase("rozvrh.pdf", "<html>to není pdf</html>")]
    [TestCase("rozvrh.pdf", "")]
    public async Task AddByOrganizer_ARefusedFile_IsNeverStored(string fileName, string content)
    {
        var (response, _, status) = await _service.AddByOrganizerAsync(_application.Id, OrganizerUserId, false, fileName, Bytes(System.Text.Encoding.UTF8.GetBytes(content)), null);

        Assert.That(response, Is.Null);
        Assert.That(status, Is.EqualTo(400));
        AssertNothingStored();
        Assert.That(await _fixture.Db.ReadAsync(db => Task.FromResult(db.ApplicationFiles.Count())), Is.Zero);
    }

    // ---------- AddByParentAsync (B-290) ----------

    [Test]
    public async Task AddByParent_KeepsTheFileAsTheParents_WithoutANote_AndNotifiesNobody()
    {
        var (response, error, status) = await _service.AddByParentAsync(_application.Id, ParentUserId, false, "potvrzeni.pdf", Bytes());

        Assert.That(error, Is.Null);
        Assert.That(status, Is.EqualTo(201));
        var row = await _fixture.Db.ReadAsync(db => Task.FromResult(db.ApplicationFiles.Single()));
        Assert.Multiple(() =>
        {
            Assert.That(response!.Source, Is.EqualTo(ApplicationFileSource.Parent));
            Assert.That(response.Note, Is.Null);
            Assert.That(row.Source, Is.EqualTo(ApplicationFileSource.Parent));
            Assert.That(row.UploadedByUserId, Is.EqualTo(ParentUserId));
            Assert.That(row.ApplicationId, Is.EqualTo(_application.Id));
            Assert.That(row.Note, Is.Null);
            Assert.That(_fixture.Files[row.StoragePath], Is.EqualTo(Pdf));
        });
    }

    [Test]
    public async Task AddByParent_AdminAndAForeignParentAndTheOrganizerAreRefused_AndNothingIsStored()
    {
        var (adminError, _, admin) = await Run(() => _service.AddByParentAsync(_application.Id, Guid.NewGuid(), true, "potvrzeni.pdf", Bytes()));
        var (_, _, foreign) = await Run(() => _service.AddByParentAsync(_application.Id, Guid.NewGuid(), false, "potvrzeni.pdf", Bytes()));
        var (_, _, organizer) = await Run(() => _service.AddByParentAsync(_application.Id, OrganizerUserId, false, "potvrzeni.pdf", Bytes()));

        Assert.That(admin, Is.EqualTo(403));
        Assert.That(adminError, Is.EqualTo(ResourceAccess.AdminCannotAct));
        Assert.That(foreign, Is.EqualTo(403));
        Assert.That(organizer, Is.EqualTo(403));
        AssertNothingStored();
    }

    [Test]
    public async Task AddByParent_UnknownApplication_IsNotFound()
    {
        var (_, error, status) = await _service.AddByParentAsync(Guid.NewGuid(), ParentUserId, false, "potvrzeni.pdf", Bytes());

        Assert.That(status, Is.EqualTo(404));
        Assert.That(error, Is.EqualTo(ResourceAccess.ApplicationNotFound));
    }

    [Test]
    public async Task AddByParent_ADraft_IsRefused_BecauseNoOrganizerReadsIt()
    {
        var draft = await _fixture.AddApplicationAsync("koncept@example.test", submitted: false);

        var (_, error, status) = await _service.AddByParentAsync(draft.Id, draft.ParentId, false, "potvrzeni.pdf", Bytes());

        Assert.That(status, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(ApplicationFileService.ParentDraftError));
        AssertNothingStored();
    }

    [TestCase(ApplicationStatus.Cancelled)]
    [TestCase(ApplicationStatus.Rejected)]
    public async Task AddByParent_AClosedApplication_IsRefused(ApplicationStatus status)
    {
        var closed = await _fixture.AddApplicationAsync("uzavrena@example.test", status: status);

        var (_, error, code) = await _service.AddByParentAsync(closed.Id, closed.ParentId, false, "potvrzeni.pdf", Bytes());

        Assert.That(code, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(ApplicationFileService.ParentClosedApplicationError));
        AssertNothingStored();
    }

    [TestCase(ApplicationStatus.New)]
    [TestCase(ApplicationStatus.PendingCompletion)]
    [TestCase(ApplicationStatus.Approved)]
    public async Task AddByParent_EveryOpenState_IsAccepted(ApplicationStatus status)
    {
        var open = await _fixture.AddApplicationAsync("otevrena@example.test", status: status);

        var (_, _, code) = await _service.AddByParentAsync(open.Id, open.ParentId, false, "potvrzeni.pdf", Bytes());

        Assert.That(code, Is.EqualTo(201));
    }

    [Test]
    public async Task AddByParent_AtTheCap_IsRefused_ButTheLastFreeSlotIsAccepted()
    {
        await SeedParentFilesAsync(_application, ApplicationFileService.MaxParentFilesPerApplication - 1);

        var (_, _, last) = await _service.AddByParentAsync(_application.Id, ParentUserId, false, "posledni.pdf", Bytes());
        var (_, error, over) = await _service.AddByParentAsync(_application.Id, ParentUserId, false, "navic.pdf", Bytes());

        Assert.That(last, Is.EqualTo(201));
        Assert.That(over, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(ApplicationFileService.ParentFileLimitReached));
        Assert.That(await _fixture.Db.ReadAsync(db => Task.FromResult(db.ApplicationFiles.Count())), Is.EqualTo(ApplicationFileService.MaxParentFilesPerApplication));
    }

    [Test]
    public async Task AddByParent_TheCapCountsOnlyTheFilesTheParentAdded()
    {
        await SeedFileAsync();
        var other = await _fixture.AddApplicationAsync("jiny@example.test");
        await SeedParentFilesAsync(other, ApplicationFileService.MaxParentFilesPerApplication);

        var (_, _, status) = await _service.AddByParentAsync(_application.Id, ParentUserId, false, "potvrzeni.pdf", Bytes());

        Assert.That(status, Is.EqualTo(201), "the files of the organizer and of another application do not count");
    }

    [TestCase("program.exe", "MZ binární obsah")]
    [TestCase("potvrzeni.pdf", "<html>to není pdf</html>")]
    [TestCase("potvrzeni.pdf", "")]
    public async Task AddByParent_ARefusedFile_IsNeverStored(string fileName, string content)
    {
        var (response, _, status) = await _service.AddByParentAsync(_application.Id, ParentUserId, false, fileName, Bytes(System.Text.Encoding.UTF8.GetBytes(content)));

        Assert.That(response, Is.Null);
        Assert.That(status, Is.EqualTo(400));
        AssertNothingStored();
    }

    // ---------- DeleteByParentAsync (B-290) ----------

    [Test]
    public async Task DeleteByParent_TakesBackWhatHeAdded_RowAndFileOnTheDisk()
    {
        await SeedParentFilesAsync(_application, 1);
        var file = await _fixture.Db.ReadAsync(db => Task.FromResult(db.ApplicationFiles.Single()));

        var (error, status) = await _service.DeleteByParentAsync(_application.Id, file.Id, ParentUserId, false);

        Assert.That(error, Is.Null);
        Assert.That(status, Is.EqualTo(204));
        Assert.That(await _fixture.Db.ReadAsync(db => Task.FromResult(db.ApplicationFiles.Count())), Is.Zero);
        Assert.That(_fixture.Files.ContainsKey(file.StoragePath), Is.False);
    }

    [Test]
    public async Task DeleteByParent_WhatTheOrganizerSaved_IsRefused()
    {
        var file = await SeedFileAsync();

        var (error, status) = await _service.DeleteByParentAsync(_application.Id, file.Id, ParentUserId, false);

        Assert.That(status, Is.EqualTo(403));
        Assert.That(error, Is.EqualTo(ApplicationFileService.ParentCannotDeleteError));
        Assert.That(await _fixture.Db.ReadAsync(db => Task.FromResult(db.ApplicationFiles.Count())), Is.EqualTo(1));
        Assert.That(_fixture.Files.ContainsKey(file.StoragePath), Is.True);
    }

    [Test]
    public async Task DeleteByParent_AParentSourceFileOfAnotherUser_IsRefused()
    {
        await SeedParentFilesAsync(_application, 1, uploadedBy: Guid.NewGuid());
        var file = await _fixture.Db.ReadAsync(db => Task.FromResult(db.ApplicationFiles.Single()));

        var (_, status) = await _service.DeleteByParentAsync(_application.Id, file.Id, ParentUserId, false);

        Assert.That(status, Is.EqualTo(403), "only the user who added it takes it back");
        Assert.That(_fixture.Files.ContainsKey(file.StoragePath), Is.True);
    }

    [Test]
    public async Task DeleteByParent_AdminAndAForeignParentAndTheOrganizerAreRefused_AndNothingIsRemoved()
    {
        await SeedParentFilesAsync(_application, 1);
        var file = await _fixture.Db.ReadAsync(db => Task.FromResult(db.ApplicationFiles.Single()));

        var (adminError, admin) = await _service.DeleteByParentAsync(_application.Id, file.Id, Guid.NewGuid(), true);
        var (_, foreign) = await _service.DeleteByParentAsync(_application.Id, file.Id, Guid.NewGuid(), false);
        var (_, organizer) = await _service.DeleteByParentAsync(_application.Id, file.Id, OrganizerUserId, false);

        Assert.That(admin, Is.EqualTo(403));
        Assert.That(adminError, Is.EqualTo(ResourceAccess.AdminCannotAct));
        Assert.That(foreign, Is.EqualTo(403));
        Assert.That(organizer, Is.EqualTo(403));
        Assert.That(await _fixture.Db.ReadAsync(db => Task.FromResult(db.ApplicationFiles.Count())), Is.EqualTo(1));
    }

    [Test]
    public async Task DeleteByParent_UnknownFileOrFileOfAnotherApplication_IsNotFound()
    {
        await SeedParentFilesAsync(_application, 1);
        var file = await _fixture.Db.ReadAsync(db => Task.FromResult(db.ApplicationFiles.Single()));
        var other = await _fixture.AddApplicationAsync("jiny@example.test");

        var (_, unknown) = await _service.DeleteByParentAsync(_application.Id, Guid.NewGuid(), ParentUserId, false);
        var (_, otherApplication) = await _service.DeleteByParentAsync(other.Id, file.Id, other.ParentId, false);

        Assert.That(unknown, Is.EqualTo(404));
        Assert.That(otherApplication, Is.EqualTo(404), "the file belongs to the application of the URL");
        Assert.That(await _fixture.Db.ReadAsync(db => Task.FromResult(db.ApplicationFiles.Count())), Is.EqualTo(1));
    }

    [Test]
    public async Task DeleteByParent_OfAClosedApplication_IsStillPossible()
    {
        var closed = await _fixture.AddApplicationAsync("uzavrena@example.test", status: ApplicationStatus.Cancelled);
        await SeedParentFilesAsync(closed, 1);
        var file = await _fixture.Db.ReadAsync(db => Task.FromResult(db.ApplicationFiles.Single()));

        var (_, status) = await _service.DeleteByParentAsync(closed.Id, file.Id, closed.ParentId, false);

        Assert.That(status, Is.EqualTo(204), "the parent takes back what he added whatever became of the application");
    }

    private static async Task<(string? Error, TResponse? Response, int StatusCode)> Run<TResponse>(
        Func<Task<(TResponse? Response, string? Error, int StatusCode)>> call)
    {
        var (response, error, status) = await call();
        return (error, response, status);
    }
}
