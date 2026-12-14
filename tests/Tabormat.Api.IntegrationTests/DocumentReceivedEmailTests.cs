using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.IntegrationTests;

// D-139: the parent is told that a document of his arrived. The template is seeded with the signature, the event has a switch (on by default), and nothing is sent for an unsent draft.
// The wording of the unit cases is in ApplicationDocumentServiceTests; here the wiring over HTTP and the real outbox. Who may read and change the switch: Authz/AuthzMatrix.
public class DocumentReceivedEmailTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory(new Dictionary<string, string?>
    {
        ["FileStorage:BasePath"] = Path.Combine(Path.GetTempPath(), "tabormat-it-uploads-received"),
    });

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private async Task<(ApiSession Organizer, ApiSession Parent, Guid CampId, Guid ApplicationId, Guid RequiredDocumentId)> ScenarioAsync(bool submit = true)
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var requiredDocumentId = await organizer.CreateRequiredDocumentAsync(campId, submissionRequired: false, name: "Potvrzení od lékaře");
        var parent = await _factory.RegisterParentAsync();
        var applicationId = submit ? await parent.SubmitNewApplicationAsync(campId) : await parent.CreateDraftAsync(campId);
        return (organizer, parent, campId, applicationId, requiredDocumentId);
    }

    private Task<int> ReceiptsAsync(Guid applicationId) =>
        _factory.WithDbAsync(db => db.ApplicationEmailLogs.CountAsync(l => l.ApplicationId == applicationId && l.TemplateCode == "document_received"));

    [Test]
    public async Task AParentsUpload_ToASubmittedApplication_QueuesTheReceipt_WithTheSignatureAndTheNameOfTheDocument()
    {
        var s = await ScenarioAsync();

        var upload = await s.Parent.UploadDocumentAsync(s.ApplicationId, s.RequiredDocumentId);
        Assert.That(upload.StatusCode, Is.EqualTo(HttpStatusCode.Created), await upload.Content.ReadAsStringAsync());

        var documentId = (await upload.Content.ReadFromJsonAsync<UploadApplicationDocumentResponse>())!.DocumentId;
        var mail = _factory.EmailQueue.Emails.Single(e => e.TemplateCode == "document_received" && e.CorrelationId == documentId);
        Assert.Multiple(() =>
        {
            Assert.That(mail.To, Is.EqualTo(s.Parent.Email));
            Assert.That(mail.Subject, Does.Contain("Potvrzení od lékaře"));
            Assert.That(mail.Body, Does.Contain("Potvrzení od lékaře"));
            Assert.That(mail.Body, Does.Not.Contain("{{"), "every placeholder is filled in, the signature included");
        });
        Assert.That(await ReceiptsAsync(s.ApplicationId), Is.EqualTo(1));
    }

    [Test]
    public async Task AnUploadToAnUnsentDraft_QueuesNothing()
    {
        var s = await ScenarioAsync(submit: false);

        var upload = await s.Parent.UploadDocumentAsync(s.ApplicationId, s.RequiredDocumentId);

        Assert.That(upload.StatusCode, Is.EqualTo(HttpStatusCode.Created), await upload.Content.ReadAsStringAsync());
        Assert.That(await ReceiptsAsync(s.ApplicationId), Is.Zero);
    }

    [Test]
    public async Task TheSwitchIsOnForANewEvent_AndTheOrganizerSwitchesItOffAndOn()
    {
        var s = await ScenarioAsync();
        var url = $"/api/camps/{s.CampId}/document-settings";

        var initial = await s.Organizer.Client.GetFromJsonAsync<CampDocumentSettingsResponse>(url);
        var off = await s.Organizer.Client.PutAsJsonAsync(url, new UpdateCampDocumentSettingsRequest { SendDocumentReceivedEmail = false });
        var afterOff = await s.Organizer.Client.GetFromJsonAsync<CampDocumentSettingsResponse>(url);
        var on = await s.Organizer.Client.PutAsJsonAsync(url, new UpdateCampDocumentSettingsRequest { SendDocumentReceivedEmail = true });

        Assert.Multiple(() =>
        {
            Assert.That(initial!.SendDocumentReceivedEmail, Is.True, "on by default");
            Assert.That(off.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(afterOff!.SendDocumentReceivedEmail, Is.False);
            Assert.That(on.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        });
    }

    [Test]
    public async Task WithTheSwitchOff_AnUploadQueuesNothing()
    {
        var s = await ScenarioAsync();
        var off = await s.Organizer.Client.PutAsJsonAsync($"/api/camps/{s.CampId}/document-settings", new UpdateCampDocumentSettingsRequest { SendDocumentReceivedEmail = false });
        Assert.That(off.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var upload = await s.Parent.UploadDocumentAsync(s.ApplicationId, s.RequiredDocumentId);

        Assert.That(upload.StatusCode, Is.EqualTo(HttpStatusCode.Created), await upload.Content.ReadAsStringAsync());
        Assert.That(await ReceiptsAsync(s.ApplicationId), Is.Zero);
    }

    [Test]
    public async Task TheOrganizersOwnWording_IsUsedInPlaceOfTheSystemOne()
    {
        var s = await ScenarioAsync();
        var save = await s.Organizer.Client.PutAsJsonAsync($"/api/camps/{s.CampId}/email-templates/document_received",
            new UpsertCampEmailTemplateRequest { Subject = "Máme to – {{documentName}}", Body = "Dobrý den, {{documentName}} nám dorazil. {{signature}}" });
        Assert.That(save.StatusCode, Is.EqualTo(HttpStatusCode.OK), await save.Content.ReadAsStringAsync());

        var upload = await s.Parent.UploadDocumentAsync(s.ApplicationId, s.RequiredDocumentId);
        Assert.That(upload.StatusCode, Is.EqualTo(HttpStatusCode.Created), await upload.Content.ReadAsStringAsync());

        var subject = await _factory.WithDbAsync(db => db.ApplicationEmailLogs.AsNoTracking()
            .Where(l => l.ApplicationId == s.ApplicationId && l.TemplateCode == "document_received").Select(l => l.Subject).SingleAsync());
        Assert.That(subject, Is.EqualTo("Máme to – Potvrzení od lékaře"));
    }

    [Test]
    public async Task TheSystemTemplate_IsSeededWithTheSignature()
    {
        var template = await _factory.WithDbAsync(db => db.EmailTemplates.AsNoTracking().SingleAsync(t => t.Code == "document_received"));

        Assert.Multiple(() =>
        {
            Assert.That(template.IsSystem, Is.True);
            Assert.That(template.TextBody, Does.Contain("{{signature}}"));
            Assert.That(template.AvailableVariables, Does.Contain("signature").And.Contain("documentName").And.Contain("parentApplicationUrl"));
        });
    }
}
