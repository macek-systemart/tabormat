using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.IntegrationTests;

// D-142: the organizer urges the parents of the applications that lack a document. The recipients are found by the server, the text is the template of the event with each parent's own list, and the
// mail goes through the real outbox in the name of the organizer. The wording and the grouping are in MissingDocumentsReminderTests; here the wiring over HTTP. Who may call the two endpoints:
// Authz/AuthzMatrix.
public class MissingDocumentsReminderApiTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory(new Dictionary<string, string?>
    {
        ["FileStorage:BasePath"] = Path.Combine(Path.GetTempPath(), "tabormat-it-uploads-reminder"),
    });

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private sealed record Scenario(ApiSession Organizer, ApiSession Lacking, ApiSession Uploaded, Guid CampId, Guid LackingApplicationId, Guid UploadedApplicationId, Guid RequiredDocumentId);

    // Two applications are submitted, then the organizer asks for a document: both lack it, and one parent uploads it.
    private async Task<Scenario> ScenarioAsync()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var lacking = await _factory.RegisterParentAsync();
        var uploaded = await _factory.RegisterParentAsync();
        var lackingApplication = await lacking.SubmitNewApplicationAsync(campId);
        var uploadedApplication = await uploaded.SubmitNewApplicationAsync(campId);
        var requiredDocumentId = await organizer.CreateRequiredDocumentAsync(campId, submissionRequired: true, name: "Posudek lékaře");
        var upload = await uploaded.UploadDocumentAsync(uploadedApplication, requiredDocumentId);
        Assert.That(upload.StatusCode, Is.EqualTo(HttpStatusCode.Created), await upload.Content.ReadAsStringAsync());
        return new Scenario(organizer, lacking, uploaded, campId, lackingApplication, uploadedApplication, requiredDocumentId);
    }

    private static string Url(Scenario s) => $"/api/camps/{s.CampId}/participants/missing-documents-reminder";

    private static Task<HttpResponseMessage> SendAsync(Scenario s, Guid? documentId = null) =>
        s.Organizer.Client.PostAsJsonAsync(Url(s), new MissingDocumentsReminderRequest { RequiredDocumentId = documentId });

    [Test]
    public async Task Preview_NamesTheApplicationThatLacksTheDocument_AndCountsTheParents()
    {
        var s = await ScenarioAsync();

        var response = await s.Organizer.Client.GetAsync($"{Url(s)}?requiredDocumentId={s.RequiredDocumentId}");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        var preview = (await response.Content.ReadFromJsonAsync<MissingDocumentsReminderPreviewResponse>())!;
        Assert.Multiple(() =>
        {
            Assert.That(preview.Recipients.Select(r => r.ApplicationId), Is.EqualTo(new[] { s.LackingApplicationId }), "the parent who uploaded is not urged");
            Assert.That(preview.ApplicationCount, Is.EqualTo(1));
            Assert.That(preview.ParentCount, Is.EqualTo(1));
            Assert.That(preview.Recipients.Single().Items, Is.EqualTo(new[] { "Chybí dokument „Posudek lékaře“" }));
            Assert.That(preview.Documents.Single(d => d.RequiredDocumentId == s.RequiredDocumentId).ApplicationCount, Is.EqualTo(1));
            Assert.That(preview.Subject, Does.Contain("Chybí dokumenty"));
            Assert.That(preview.Body, Does.Contain("Posudek lékaře").And.Not.Contain("{{"));
        });
    }

    [Test]
    public async Task Send_QueuesTheTemplate_ForTheParentWhoLacksTheDocument_AndForNobodyElse()
    {
        var s = await ScenarioAsync();

        var response = await SendAsync(s, s.RequiredDocumentId);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Accepted), await response.Content.ReadAsStringAsync());
        var sent = (await response.Content.ReadFromJsonAsync<BulkEmailResponse>())!;
        var mails = _factory.EmailQueue.Emails.Where(e => e.TemplateCode == "document_missing_reminder" && e.CorrelationId == s.LackingApplicationId).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(sent.RecipientCount, Is.EqualTo(1));
            Assert.That(mails, Has.Count.EqualTo(1));
            Assert.That(mails.Single().To, Is.EqualTo(s.Lacking.Email));
            Assert.That(mails.Single().Body, Does.Contain("Posudek lékaře").And.Not.Contain("{{"), "the list is filled in, the signature too");
            Assert.That(_factory.EmailQueue.Emails.Where(e => e.TemplateCode == "document_missing_reminder").Select(e => e.To), Does.Not.Contain(s.Uploaded.Email));
        });
        var history = await _factory.WithDbAsync(db => db.ApplicationEmailLogs.AsNoTracking()
            .Where(l => l.TemplateCode == "document_missing_reminder" && l.ApplicationId == s.LackingApplicationId).ToListAsync());
        var log = await _factory.WithDbAsync(db => db.EmailSendLogs.AsNoTracking().SingleAsync(l => l.Id == sent.EmailSendLogId));
        Assert.Multiple(() =>
        {
            Assert.That(history, Has.Count.EqualTo(1));
            Assert.That(log.CampId, Is.EqualTo(s.CampId));
            Assert.That(log.RecipientCount, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task Send_OfAllDocuments_ReachesTheSameParent()
    {
        var s = await ScenarioAsync();

        var response = await SendAsync(s);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Accepted), await response.Content.ReadAsStringAsync());
        Assert.That((await response.Content.ReadFromJsonAsync<BulkEmailResponse>())!.RecipientCount, Is.EqualTo(1));
    }

    [Test]
    public async Task WhenNobodyLacksTheDocument_TheSendIsRefused_AndNothingIsQueued()
    {
        var s = await ScenarioAsync();
        var upload = await s.Lacking.UploadDocumentAsync(s.LackingApplicationId, s.RequiredDocumentId);
        Assert.That(upload.StatusCode, Is.EqualTo(HttpStatusCode.Created), await upload.Content.ReadAsStringAsync());
        var before = _factory.EmailQueue.Emails.Count(e => e.TemplateCode == "document_missing_reminder");

        var response = await SendAsync(s, s.RequiredDocumentId);

        Assert.Multiple(async () =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await response.Content.ReadAsStringAsync(), Does.Contain("nechybí"));
            Assert.That(_factory.EmailQueue.Emails.Count(e => e.TemplateCode == "document_missing_reminder"), Is.EqualTo(before));
        });
    }

    [Test]
    public async Task ADocumentOfAnotherEvent_Is404_ForThePreviewAndTheSend()
    {
        var s = await ScenarioAsync();
        var otherCamp = await s.Organizer.CreateOpenCampAsync();
        var foreignDocument = await s.Organizer.CreateRequiredDocumentAsync(otherCamp, submissionRequired: true, name: "Cizí");

        var preview = await s.Organizer.Client.GetAsync($"{Url(s)}?requiredDocumentId={foreignDocument}");
        var send = await SendAsync(s, foreignDocument);

        Assert.Multiple(() =>
        {
            Assert.That(preview.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(send.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        });
    }

    [Test]
    public async Task TheOrganizersOwnWording_IsUsedInPlaceOfTheSystemOne_WithTheListFilledIn()
    {
        var s = await ScenarioAsync();
        var save = await s.Organizer.Client.PutAsJsonAsync($"/api/camps/{s.CampId}/email-templates/document_missing_reminder",
            new UpsertCampEmailTemplateRequest { Subject = "Doplňte to – {{campName}}", Body = "Ahoj, {{childName}} nemá:\n{{missingItems}}\n{{signature}}" });
        Assert.That(save.StatusCode, Is.EqualTo(HttpStatusCode.OK), await save.Content.ReadAsStringAsync());

        var response = await SendAsync(s);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Accepted), await response.Content.ReadAsStringAsync());
        var mail = _factory.EmailQueue.Emails.Single(e => e.TemplateCode == "document_missing_reminder" && e.CorrelationId == s.LackingApplicationId);
        Assert.Multiple(() =>
        {
            Assert.That(mail.Subject, Does.StartWith("Doplňte to – "));
            Assert.That(mail.Body, Does.Contain("Ahoj,").And.Contain("Chybí dokument „Posudek lékaře“"));
            Assert.That(mail.Body, Does.Not.Contain("{{"));
        });
    }

    [Test]
    public async Task TheSystemTemplate_IsSeededWithTheListOfWhatIsMissing_AndTheSignature()
    {
        var template = await _factory.WithDbAsync(db => db.EmailTemplates.AsNoTracking().SingleAsync(t => t.Code == "document_missing_reminder"));

        Assert.Multiple(() =>
        {
            Assert.That(template.IsSystem, Is.True);
            Assert.That(template.TextBody, Does.Contain("{{signature}}").And.Contain("{{missingItems}}"));
            Assert.That(template.AvailableVariables, Does.Contain("missingItems").And.Contain("signature").And.Contain("childName").And.Contain("parentApplicationUrl"));
        });
    }
}
