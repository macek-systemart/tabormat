using Moq;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Tests.Application;

/// <summary>B-023: "Začít znovu" in the wizard deletes the parent's unsent draft with its rows and files.</summary>
[TestFixture]
public class ApplicationDraftServiceTests
{
    private static readonly DateTime Now = new(2026, 7, 1, 8, 0, 0, DateTimeKind.Utc);

    private Mock<IApplicationRepository> _applications = null!;
    private Mock<IApplicationDocumentRepository> _documents = null!;
    private Mock<ICustomFieldValueRepository> _answers = null!;
    private Mock<IFileStorageService> _files = null!;
    private ApplicationDraftService _service = null!;

    private readonly Guid _parentUserId = Guid.NewGuid();
    private CampApplication _draft = null!;

    [SetUp]
    public void SetUp()
    {
        _applications = new Mock<IApplicationRepository>();
        _documents = new Mock<IApplicationDocumentRepository>();
        _answers = new Mock<ICustomFieldValueRepository>();
        _files = new Mock<IFileStorageService>();
        _service = new ApplicationDraftService(_applications.Object, _documents.Object, _answers.Object, _files.Object);

        _draft = TestEntities.Application(Guid.NewGuid(), TestEntities.Camp(Guid.NewGuid()), _parentUserId);
        _applications.Setup(r => r.GetByIdAsync(_draft.Id, It.IsAny<CancellationToken>())).ReturnsAsync(_draft);
        _documents.Setup(r => r.GetByApplicationIdAsync(_draft.Id, It.IsAny<CancellationToken>())).ReturnsAsync(
        [
            new ApplicationDocument { Id = Guid.NewGuid(), ApplicationId = _draft.Id, StoragePath = "application-documents/a/posudek.pdf" },
        ]);
        _answers.Setup(r => r.GetByApplicationIdAsync(_draft.Id, It.IsAny<CancellationToken>())).ReturnsAsync(
        [
            new CustomFieldValue { Id = Guid.NewGuid(), ApplicationId = _draft.Id, StringValue = "M" },
            new CustomFieldValue { Id = Guid.NewGuid(), ApplicationId = _draft.Id, FileValue = "custom-fields/a/prukaz.pdf" },
        ]);
    }

    private void VerifyNothingDeleted()
    {
        _applications.Verify(r => r.Remove(It.IsAny<CampApplication>()), Times.Never);
        _applications.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        _files.Verify(f => f.DeleteFileAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task OwnerOfAnUnsentDraft_DeletesItThenItsFiles()
    {
        var calls = new List<string>();
        _applications.Setup(r => r.Remove(_draft)).Callback(() => calls.Add("remove"));
        _applications.Setup(r => r.SaveChangesAsync(It.IsAny<CancellationToken>())).Callback(() => calls.Add("save"));
        _files.Setup(f => f.DeleteFileAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback((string path, CancellationToken _) => calls.Add(path)).ReturnsAsync(true);

        var (error, statusCode) = await _service.DeleteDraftAsync(_draft.Id, _parentUserId);

        Assert.That(error, Is.Null);
        Assert.That(statusCode, Is.EqualTo(204));
        Assert.That(calls, Is.EqualTo(new[] { "remove", "save", "application-documents/a/posudek.pdf", "custom-fields/a/prukaz.pdf" }),
            "the files go only once the rows are gone");
    }

    [Test]
    public async Task SubmittedApplication_Returns409AndStays()
    {
        _draft.SubmittedAt = Now;

        var (error, statusCode) = await _service.DeleteDraftAsync(_draft.Id, _parentUserId);

        Assert.That(statusCode, Is.EqualTo(409));
        Assert.That(error, Is.EqualTo("Odeslanou přihlášku nelze smazat, můžete ji jen zrušit."));
        VerifyNothingDeleted();
    }

    [Test]
    public async Task AnotherParent_Returns403()
    {
        var (error, statusCode) = await _service.DeleteDraftAsync(_draft.Id, Guid.NewGuid());

        Assert.That(statusCode, Is.EqualTo(403));
        Assert.That(error, Is.EqualTo("Nemáte oprávnění smazat tuto přihlášku."));
        VerifyNothingDeleted();
    }

    // D-050: the admin never writes for a parent; ownership is checked before the state, so also on a submitted one.
    [TestCase(false)]
    [TestCase(true)]
    public async Task Admin_Returns403WithTheAdminMessage(bool submitted)
    {
        if (submitted)
            _draft.SubmittedAt = Now;

        var (error, statusCode) = await _service.DeleteDraftAsync(_draft.Id, _parentUserId, isAdmin: true);

        Assert.That(statusCode, Is.EqualTo(403));
        Assert.That(error, Is.EqualTo(ResourceAccess.AdminCannotAct));
        VerifyNothingDeleted();
    }

    [Test]
    public async Task MissingApplication_Returns404()
    {
        var (error, statusCode) = await _service.DeleteDraftAsync(Guid.NewGuid(), _parentUserId);

        Assert.That(statusCode, Is.EqualTo(404));
        Assert.That(error, Is.EqualTo(ResourceAccess.ApplicationNotFound));
        VerifyNothingDeleted();
    }

    // A cancelled draft was never sent either: deleting it removes its leftovers (and files) too.
    [Test]
    public async Task CancelledUnsentDraft_CanBeDeleted()
    {
        _draft.Status = ApplicationStatus.Cancelled;

        var (_, statusCode) = await _service.DeleteDraftAsync(_draft.Id, _parentUserId);

        Assert.That(statusCode, Is.EqualTo(204));
        _applications.Verify(r => r.Remove(_draft), Times.Once);
    }
}
