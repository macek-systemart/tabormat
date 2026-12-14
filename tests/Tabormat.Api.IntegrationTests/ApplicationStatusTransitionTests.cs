using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

// Regrese (domain#15, domain#17): zamítnutou přihlášku nešlo znovu otevřít, schválenou pořadatel nezrušil, rodič rušil
// i zamítnuté přihlášky, dokumenty šly nahrát ke zrušené přihlášce a souběžné změny stavu se tiše přepisovaly.
public class ApplicationStatusTransitionTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory(new Dictionary<string, string?>
    {
        ["FileStorage:BasePath"] = Path.Combine(Path.GetTempPath(), "tabormat-it-uploads"),
    });

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private Task<ApplicationStatus> StatusOfAsync(Guid applicationId) =>
        _factory.WithDbAsync(db => db.Applications.Where(a => a.Id == applicationId).Select(a => a.Status).SingleAsync());

    [Test]
    public async Task RejectedApplication_CanBeReopened_OnlyWhileThereIsAFreePlace()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync(c => c.Capacity = 1);
        var rejectedParent = await _factory.RegisterParentAsync();
        var rejectedId = await rejectedParent.SubmitNewApplicationAsync(campId);
        Assert.That((await organizer.SetStatusResponseAsync(rejectedId, ApplicationStatus.Rejected, "Omyl")).StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var other = await _factory.RegisterParentAsync();
        var otherId = await other.SubmitNewApplicationAsync(campId);

        var reopenWhenFull = await organizer.SetStatusResponseAsync(rejectedId, ApplicationStatus.Approved);
        Assert.That(reopenWhenFull.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await reopenWhenFull.ErrorAsync(), Does.Contain("Kapacita"));

        Assert.That((await other.Client.PostAsync($"/api/applications/{otherId}/cancel", null)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var reopen = await organizer.SetStatusResponseAsync(rejectedId, ApplicationStatus.Approved);

        Assert.That(reopen.StatusCode, Is.EqualTo(HttpStatusCode.OK), await reopen.Content.ReadAsStringAsync());
        Assert.That(await StatusOfAsync(rejectedId), Is.EqualTo(ApplicationStatus.Approved));
    }

    [Test]
    public async Task Organizer_CanCancelApprovedApplication_AndParentIsNotified()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.SubmitNewApplicationAsync(campId);
        Assert.That((await organizer.SetStatusResponseAsync(applicationId, ApplicationStatus.Approved)).StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var cancel = await organizer.SetStatusResponseAsync(applicationId, ApplicationStatus.Cancelled);

        Assert.That(cancel.StatusCode, Is.EqualTo(HttpStatusCode.OK), await cancel.Content.ReadAsStringAsync());
        Assert.That(await StatusOfAsync(applicationId), Is.EqualTo(ApplicationStatus.Cancelled));
        Assert.That(_factory.EmailQueue.EmailsTo(parent.Email).Count(e => e.TemplateCode == "application_cancelled"), Is.EqualTo(1));
    }

    [Test]
    public async Task Parent_CannotCancelRejectedApplication_NorUploadDocumentsToIt()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var documentId = await organizer.CreateRequiredDocumentAsync(campId, submissionRequired: false);
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.SubmitNewApplicationAsync(campId);
        Assert.That((await organizer.SetStatusResponseAsync(applicationId, ApplicationStatus.Rejected, "Plno")).StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var cancel = await parent.Client.PostAsync($"/api/applications/{applicationId}/cancel", null);
        var upload = await parent.UploadDocumentAsync(applicationId, documentId);

        Assert.That(cancel.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(upload.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await StatusOfAsync(applicationId), Is.EqualTo(ApplicationStatus.Rejected));
    }

    [Test]
    public async Task ConcurrentStatusChanges_SecondStaleWriteIsRejected()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.SubmitNewApplicationAsync(campId);

        // Two requests read the same row (New); the first write wins, the stale second write must not overwrite it
        using var firstScope = _factory.Services.CreateScope();
        using var secondScope = _factory.Services.CreateScope();
        var firstDb = firstScope.ServiceProvider.GetRequiredService<TabormatDbContext>();
        var secondDb = secondScope.ServiceProvider.GetRequiredService<TabormatDbContext>();
        var cancelledByParent = await firstDb.Applications.SingleAsync(a => a.Id == applicationId);
        var approvedByOrganizer = await secondDb.Applications.SingleAsync(a => a.Id == applicationId);

        cancelledByParent.Status = ApplicationStatus.Cancelled;
        await firstDb.SaveChangesAsync();
        approvedByOrganizer.Status = ApplicationStatus.Approved;

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(async () => await secondDb.SaveChangesAsync());
        Assert.That(await StatusOfAsync(applicationId), Is.EqualTo(ApplicationStatus.Cancelled));
    }
}
