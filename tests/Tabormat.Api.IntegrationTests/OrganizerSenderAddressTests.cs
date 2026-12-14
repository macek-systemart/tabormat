using System.Net;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Models;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

/// <summary>
/// The sender side of the e-mails an organizer's event sends (D-097) end to end, through the real status change and the recording queue: they go
/// for the organizer (the dispatcher takes its own SMTP server when it has one, otherwise the one of the instance) with the contact e-mail of the
/// organizer as Reply-To, and the e-mail history keeps the id of the queued message (a reply points to it, D-090).
/// </summary>
public class OrganizerSenderAddressTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory();

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private sealed record Flow(
        ApiSession Organizer, ApiSession Parent, Guid CampId, string CampName, Guid ApplicationId, EmailMessage Confirmed, EmailMessage Approved);

    private async Task<Flow> ApproveAnApplicationAsync()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campName = $"Letní tábor {Guid.NewGuid():N}"[..24];
        var campId = await organizer.CreateOpenCampAsync(c => c.Name = campName);
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.SubmitNewApplicationAsync(campId);
        var approve = await organizer.SetStatusResponseAsync(applicationId, ApplicationStatus.Approved);
        Assert.That(approve.StatusCode, Is.EqualTo(HttpStatusCode.OK), await approve.Content.ReadAsStringAsync());

        var emails = _factory.EmailQueue.EmailsTo(parent.Email).ToList();
        return new Flow(organizer, parent, campId, campName, applicationId,
            emails.Single(e => e.TemplateCode == "application_confirmed"),
            emails.Single(e => e.TemplateCode == "application_approved"));
    }

    private Task<List<Guid?>> LoggedMessageIdsAsync(Guid applicationId) =>
        _factory.WithDbAsync(db => db.ApplicationEmailLogs.AsNoTracking()
            .Where(l => l.ApplicationId == applicationId).Select(l => l.EmailMessageId).ToListAsync());

    [Test]
    public async Task EmailsOfAnEvent_GoForTheOrganizer_WithTheContactEmailAsReplyTo()
    {
        var flow = await ApproveAnApplicationAsync();

        Assert.Multiple(() =>
        {
            foreach (var email in new[] { flow.Confirmed, flow.Approved })
            {
                Assert.That(email.OrganizerId, Is.EqualTo(flow.Organizer.OrganizerId), email.TemplateCode);
                Assert.That(email.ReplyTo, Is.EqualTo(flow.Organizer.Email), "the organizer's contact e-mail");
                Assert.That(email.ReplyToName, Is.EqualTo("IT Tábory z.s."));
                Assert.That(email.To, Is.EqualTo(flow.Parent.Email));
            }
        });
    }

    [Test]
    public async Task TheEmailHistoryKeepsTheIdOfEveryQueuedMessage()
    {
        var flow = await ApproveAnApplicationAsync();

        var logged = await LoggedMessageIdsAsync(flow.ApplicationId);

        Assert.That(logged, Does.Contain((Guid?)flow.Confirmed.MessageId));
        Assert.That(logged, Does.Contain((Guid?)flow.Approved.MessageId));
        Assert.That(logged, Has.All.Not.Null);
    }

    [Test]
    public async Task BulkEmail_RepliesToTheContactEmail_AndIsInTheHistory()
    {
        var flow = await ApproveAnApplicationAsync();
        var subject = $"Pokyny {Guid.NewGuid():N}";
        using var form = new MultipartFormDataContent
        {
            { new StringContent(flow.ApplicationId.ToString()), "ApplicationIds" },
            { new StringContent(subject), "Subject" },
            { new StringContent("Sraz v osm hodin."), "Body" },
        };

        var response = await flow.Organizer.Client.PostAsync($"/api/camps/{flow.CampId}/participants/bulk-email", form);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Accepted), await response.Content.ReadAsStringAsync());

        // The bulk e-mails are sent in the background: wait for this one and for its row in the history.
        var deadline = DateTime.UtcNow.AddSeconds(15);
        EmailMessage? bulk = null;
        var logged = new List<Guid?>();
        while (DateTime.UtcNow < deadline && (bulk is null || !logged.Contains(bulk.MessageId)))
        {
            bulk = _factory.EmailQueue.EmailsTo(flow.Parent.Email).FirstOrDefault(e => e.Subject.Contains(subject));
            logged = await LoggedMessageIdsAsync(flow.ApplicationId);
            await Task.Delay(25);
        }

        Assert.That(bulk, Is.Not.Null, "the bulk e-mail was queued");
        Assert.Multiple(() =>
        {
            Assert.That(bulk!.OrganizerId, Is.EqualTo(flow.Organizer.OrganizerId));
            Assert.That(bulk.ReplyTo, Is.EqualTo(flow.Organizer.Email));
            Assert.That(logged, Does.Contain((Guid?)bulk.MessageId));
        });
    }
}
