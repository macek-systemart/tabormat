using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

// D-144: the daily digest of the changes of sent applications, against the real database: who gets an e-mail, what it names, and that a row is told about once.
public class ChangeDigestTests
{
    private const string OldPhone = "777123456";
    private const string NewPhone = "777999888";

    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() =>
        _factory = new TabormatApiFactory(new Dictionary<string, string?>
        {
            ["FileStorage:BasePath"] = Path.Combine(Path.GetTempPath(), "tabormat-it-uploads"),
            // The rows of the test are a moment old; without a grace period the digest takes them at once.
            ["ChangeDigest:GracePeriodMinutes"] = "0",
        });

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private async Task<(ApiSession Organizer, ApiSession Parent, Guid ApplicationId)> ApprovedApplicationAsync()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.SubmitNewApplicationAsync(campId);
        await CampFlow.EnsureAsync(await organizer.SetStatusResponseAsync(applicationId, ApplicationStatus.Approved), HttpStatusCode.OK, "approve");
        return (organizer, parent, applicationId);
    }

    private static async Task ChangePhoneAsync(ApiSession parent, Guid applicationId, string phone) =>
        await CampFlow.EnsureAsync(await parent.Client.PutAsJsonAsync($"/api/applications/{applicationId}/guardians", new UpsertGuardiansRequest
        {
            PrimaryGuardian = new PrimaryGuardianRequest
            {
                FirstName = "Jana",
                LastName = "Testovací",
                Relationship = Relationship.Mother,
                Email = parent.Email,
                Phone = phone,
                Address = "Testovací 1, Praha",
            },
        }), HttpStatusCode.OK, "guardian");

    private async Task<int> RunDigestAsync()
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IApplicationChangeDigestService>().SendDigestsAsync();
    }

    private async Task SetModeAsync(ApiSession organizer, ChangeNotificationMode mode)
    {
        var url = $"/api/organizers/{organizer.OrganizerId}/mail-settings";
        var current = (await organizer.Client.GetFromJsonAsync<MailSettingsResponse>(url))!;
        await CampFlow.EnsureAsync(await organizer.Client.PutAsJsonAsync(url, new UpdateMailSettingsRequest
        {
            Security = current.Security,
            ReplyMode = current.ReplyMode,
            ChangeNotification = mode,
        }), HttpStatusCode.OK, "mail settings");
    }

    private Task<int> UnnotifiedAsync(Guid applicationId) =>
        _factory.WithDbAsync(db => db.ApplicationChangeLogs.CountAsync(l => l.ApplicationId == applicationId && l.NotifiedAt == null));

    [Test]
    public async Task TheDefaultDigest_NamesTheChild_AndTheFieldButNotTheValue_AndTellsAboutARowOnce()
    {
        var (organizer, parent, applicationId) = await ApprovedApplicationAsync();
        await ChangePhoneAsync(parent, applicationId, NewPhone);
        var immediate = _factory.EmailQueue.EmailsTo(organizer.Email).Count(e => e.TemplateCode == ApplicationChangeMessages.ImmediateTemplateCode);

        var first = await RunDigestAsync();
        var digests = _factory.EmailQueue.EmailsTo(organizer.Email).Where(e => e.TemplateCode == ApplicationChangeMessages.DigestTemplateCode).ToList();
        await RunDigestAsync();

        Assert.Multiple(() =>
        {
            Assert.That(immediate, Is.Zero, "the default is the digest, nothing goes at once");
            Assert.That(first, Is.GreaterThanOrEqualTo(1));
            Assert.That(digests, Has.Count.EqualTo(1));
            Assert.That(digests[0].Body, Does.Contain("Telefon zástupce").And.Contain(applicationId.ToString()));
            Assert.That(digests[0].Body, Does.Not.Contain(OldPhone).And.Not.Contain(NewPhone));
            Assert.That(_factory.EmailQueue.EmailsTo(organizer.Email).Count(e => e.TemplateCode == ApplicationChangeMessages.DigestTemplateCode), Is.EqualTo(1),
                "the second run finds nothing to tell");
        });
        Assert.That(await UnnotifiedAsync(applicationId), Is.Zero);
    }

    [Test]
    public async Task AnOrganizerWhoChoseOff_GetsNoDigest_AndNothingWaits()
    {
        var (organizer, parent, applicationId) = await ApprovedApplicationAsync();
        await SetModeAsync(organizer, ChangeNotificationMode.Off);
        await ChangePhoneAsync(parent, applicationId, NewPhone);

        await RunDigestAsync();

        Assert.That(_factory.EmailQueue.EmailsTo(organizer.Email).Where(e => e.TemplateCode == ApplicationChangeMessages.DigestTemplateCode), Is.Empty);
        Assert.That(await UnnotifiedAsync(applicationId), Is.Zero);
    }

    [Test]
    public async Task AnOrganizerWhoChoseImmediate_GetsTheNoticeAtOnce_AndTheDigestHasNothingLeft()
    {
        var (organizer, parent, applicationId) = await ApprovedApplicationAsync();
        await SetModeAsync(organizer, ChangeNotificationMode.Immediate);

        await ChangePhoneAsync(parent, applicationId, NewPhone);
        await RunDigestAsync();

        var mails = _factory.EmailQueue.EmailsTo(organizer.Email).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(mails.Count(e => e.TemplateCode == ApplicationChangeMessages.ImmediateTemplateCode), Is.EqualTo(1));
            Assert.That(mails.Count(e => e.TemplateCode == ApplicationChangeMessages.DigestTemplateCode), Is.Zero, "the immediate notice marked the row, so the digest has none");
            Assert.That(mails.Single(e => e.TemplateCode == ApplicationChangeMessages.ImmediateTemplateCode).Body, Does.Not.Contain(NewPhone));
        });
    }

    // The claim of the rows and the e-mail stand or fall together, against the real database: a refused e-mail must not leave the rows marked as told.
    [Test]
    public async Task ARefusedEmail_LeavesTheRowsWaiting_AtOnceAndInTheDigest_UntilTheQueueTakesIt()
    {
        var (organizer, parent, applicationId) = await ApprovedApplicationAsync();
        await SetModeAsync(organizer, ChangeNotificationMode.Immediate);

        _factory.EmailQueue.Refusing = true;
        try
        {
            await ChangePhoneAsync(parent, applicationId, NewPhone);
            var unnotifiedAfterTheImmediateNotice = await UnnotifiedAsync(applicationId);
            var sentWhileRefused = await RunDigestAsync();

            Assert.Multiple(() =>
            {
                Assert.That(unnotifiedAfterTheImmediateNotice, Is.GreaterThanOrEqualTo(1), "the notice was refused, so the claim of the rows was rolled back");
                Assert.That(sentWhileRefused, Is.Zero);
            });
            Assert.That(await UnnotifiedAsync(applicationId), Is.GreaterThanOrEqualTo(1), "the refused digest rolled its claim back too");
        }
        finally
        {
            _factory.EmailQueue.Refusing = false;
        }

        var sent = await RunDigestAsync();

        var mails = _factory.EmailQueue.EmailsTo(organizer.Email).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(sent, Is.GreaterThanOrEqualTo(1), "the organizer is told once the queue takes the e-mail");
            Assert.That(mails.Count(e => e.TemplateCode == ApplicationChangeMessages.DigestTemplateCode), Is.EqualTo(1));
            Assert.That(mails.Single(e => e.TemplateCode == ApplicationChangeMessages.DigestTemplateCode).Body, Does.Not.Contain(NewPhone));
        });
        Assert.That(await UnnotifiedAsync(applicationId), Is.Zero);
    }

    [Test]
    public async Task TheChangesOfAnOrganizersApplicationsOnly_GoToThatOrganizer()
    {
        var (organizer, parent, applicationId) = await ApprovedApplicationAsync();
        var (other, _, _) = await ApprovedApplicationAsync();
        await ChangePhoneAsync(parent, applicationId, NewPhone);

        await RunDigestAsync();

        Assert.That(_factory.EmailQueue.EmailsTo(organizer.Email).Count(e => e.TemplateCode == ApplicationChangeMessages.DigestTemplateCode), Is.EqualTo(1));
        Assert.That(_factory.EmailQueue.EmailsTo(other.Email).Where(e => e.TemplateCode == ApplicationChangeMessages.DigestTemplateCode), Is.Empty);
    }
}
