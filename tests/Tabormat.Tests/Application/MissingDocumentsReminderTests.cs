using Moq;
using Tabormat.Application.Services;
using Tabormat.Application.Models;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Tests.Application;

/// <summary>
/// The urge of a missing document (W1, D-142): the recipients are the applications that have no document of the type, a rejected one or an invalid one (never the ones that only wait for the
/// organizer), each parent address gets one e-mail with the list of his own gaps, and the organizer's own event, never somebody else's, is the one that can send it.
/// </summary>
[TestFixture]
public class MissingDocumentsReminderTests
{
    private readonly Guid _organizerUserId = Guid.NewGuid();
    private readonly Guid _campId = Guid.NewGuid();
    private BulkEmailFixture _fixture = null!;
    private List<EmailMessage> _sent = null!;
    private List<ApplicationEmailLog> _history = null!;
    private List<EmailSendLog> _sendLogs = null!;
    private List<Dictionary<string, string>> _rendered = null!;
    private Camp _camp = null!;
    private CampRequiredDocument _posudek = null!;
    private CampRequiredDocument _souhlas = null!;
    private List<CampApplication> _applications = null!;

    [SetUp]
    public void SetUp()
    {
        _fixture = new BulkEmailFixture();
        _sent = [];
        _history = [];
        _sendLogs = [];
        _rendered = [];
        _applications = [];
        _fixture.EmailQueue.Setup(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback((EmailMessage message, CancellationToken _) => _sent.Add(message)).ReturnsAsync(true);
        _fixture.ApplicationEmailLogRepository.Setup(x => x.AddAsync(It.IsAny<ApplicationEmailLog>(), It.IsAny<CancellationToken>()))
            .Callback((ApplicationEmailLog log, CancellationToken _) => _history.Add(log)).ReturnsAsync((ApplicationEmailLog log, CancellationToken _) => log);
        _fixture.EmailSendLogRepository.Setup(x => x.AddAsync(It.IsAny<EmailSendLog>(), It.IsAny<CancellationToken>()))
            .Callback((EmailSendLog log, CancellationToken _) => _sendLogs.Add(log)).ReturnsAsync((EmailSendLog log, CancellationToken _) => log);
        _fixture.EmailTemplateRenderer.Setup(x => x.GetSignatureHtmlAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync("<p>Podpis</p>");
        _fixture.EmailTemplateRenderer
            .Setup(x => x.RenderAsync("document_missing_reminder", _campId, It.IsAny<Dictionary<string, string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, Guid _, Dictionary<string, string> variables, CancellationToken _) =>
            {
                _rendered.Add(new Dictionary<string, string>(variables));
                return (new RenderedEmailResponse { Subject = $"Chybí dokumenty – {variables["campName"]}", Body = $"{variables["childName"]}|{variables["missingItems"]}|{variables["parentApplicationUrl"]}" }, null, 200);
            });

        _camp = TestEntities.Camp(_campId, TestEntities.Organizer(_organizerUserId), name: "Letní tábor", startDate: new DateTime(2027, 7, 4, 0, 0, 0, DateTimeKind.Utc));
        _camp.EndDate = new DateTime(2027, 7, 11, 0, 0, 0, DateTimeKind.Utc);
        _fixture.CampRepository.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(_camp);

        _posudek = new CampRequiredDocument { Id = Guid.NewGuid(), CampId = _campId, Name = "Posudek", SubmissionRequired = true };
        _souhlas = new CampRequiredDocument { Id = Guid.NewGuid(), CampId = _campId, Name = "Souhlas", SubmissionRequired = true };
        _fixture.RequiredDocumentRepository.Setup(x => x.GetByCampIdAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync([_posudek, _souhlas]);
        _fixture.ApplicationRepository.Setup(x => x.GetAllByCampIdAsync(_campId, null, null, null, "createdAt", It.IsAny<CancellationToken>())).ReturnsAsync(() => [.. _applications]);
    }

    private CampApplication Application(string? parentEmail, string childFirst, params ReadinessItemResponse[] items) =>
        ApplicationOf(parentEmail, childFirst, ApplicationStatus.Approved, true, items);

    private CampApplication ApplicationOf(string? parentEmail, string childFirst, ApplicationStatus status, bool submitted, params ReadinessItemResponse[] items)
    {
        var application = TestEntities.Application(Guid.NewGuid(), _camp, Guid.NewGuid(), status, withParent: true);
        application.Parent.Email = parentEmail!;
        application.SubmittedAt = submitted ? new DateTime(2027, 5, 1, 0, 0, 0, DateTimeKind.Utc) : null;
        _fixture.ChildInfos[application.Id] = new ChildInfo { Id = Guid.NewGuid(), ApplicationId = application.Id, FirstName = childFirst, LastName = "Testová" };
        _fixture.Guardians[application.Id] = new PrimaryGuardian { Id = Guid.NewGuid(), ApplicationId = application.Id, FirstName = "Jana", LastName = "Testová" };
        _fixture.Items[application.Id] = items;
        _applications.Add(application);
        return application;
    }

    private static ReadinessItemResponse Missing(CampRequiredDocument document) => Gap(ReadinessItemKind.DocumentMissing, $"Chybí dokument „{document.Name}“", document);

    private static ReadinessItemResponse Rejected(CampRequiredDocument document, string? reason = null) =>
        Gap(ReadinessItemKind.DocumentRejected, $"Dokument „{document.Name}“ pořadatel zamítl, nahrajte nový", document, reason);

    private static ReadinessItemResponse Invalid(CampRequiredDocument document) =>
        Gap(ReadinessItemKind.DocumentInvalid, $"Platnost dokumentu „{document.Name}“ končí před koncem akce, nahrajte novější", document, "Vystaveno 1. 1. 2025, platí 24 měsíců.");

    private static ReadinessItemResponse Gap(ReadinessItemKind kind, string label, CampRequiredDocument document, string? detail = null) =>
        new() { Kind = kind, Severity = ReadinessSeverity.Missing, Label = label, Detail = detail, RequiredDocumentId = document.Id };

    private static ReadinessItemResponse Waiting(CampRequiredDocument document) => new()
    {
        Kind = ReadinessItemKind.DocumentPendingReview,
        Severity = ReadinessSeverity.Waiting,
        Label = $"Dokument „{document.Name}“ čeká na kontrolu pořadatelem",
        RequiredDocumentId = document.Id,
    };

    private static ReadinessItemResponse Unpaid() => new() { Kind = ReadinessItemKind.InvoiceUnpaid, Severity = ReadinessSeverity.Missing, Label = "Faktura není uhrazená" };

    private Task<(MissingDocumentsReminderPreviewResponse? Response, string? Error, int StatusCode)> PreviewAsync(Guid? documentId = null, Guid? userId = null) =>
        _fixture.Service.PreviewMissingDocumentsReminderAsync(_campId, userId ?? _organizerUserId, false, documentId);

    private Task<(BulkEmailResponse? Response, string? Error, int StatusCode)> SendAsync(Guid? documentId = null, Guid? userId = null) =>
        _fixture.Service.SendMissingDocumentsReminderAsync(_campId, userId ?? _organizerUserId, false, documentId);

    // ===== Who is urged =====

    [Test]
    public async Task Preview_ListsTheApplicationsWithAGap_AndLeavesOutTheOnesThatOnlyWaitOrAreReady()
    {
        var missing = Application("a@example.com", "Eliška", Missing(_posudek));
        var rejected = Application("b@example.com", "Tomáš", Rejected(_souhlas, "Nečitelné"));
        var invalid = Application("c@example.com", "Anna", Invalid(_posudek));
        Application("d@example.com", "Petr", Waiting(_posudek));
        Application("e@example.com", "Marie");
        Application("f@example.com", "Jan", Unpaid());

        var (response, error, status) = await PreviewAsync();

        Assert.That(status, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(response!.Recipients.Select(r => r.ApplicationId), Is.EquivalentTo(new[] { missing.Id, rejected.Id, invalid.Id }),
                "a document that waits for the organizer and an unpaid invoice are no document the parent has to upload");
            Assert.That(response.ApplicationCount, Is.EqualTo(3));
            Assert.That(response.ParentCount, Is.EqualTo(3));
            Assert.That(response.WithoutEmailCount, Is.Zero);
        });
    }

    [Test]
    public async Task Preview_OfOneDocument_ListsOnlyTheApplicationsThatLackIt_WithOnlyItsSentences()
    {
        var both = Application("a@example.com", "Eliška", Missing(_posudek), Missing(_souhlas));
        var onlySouhlas = Application("b@example.com", "Tomáš", Missing(_souhlas));

        var (response, _, _) = await PreviewAsync(_posudek.Id);

        Assert.Multiple(() =>
        {
            Assert.That(response!.Recipients.Select(r => r.ApplicationId), Is.EqualTo(new[] { both.Id }));
            Assert.That(response.Recipients.Single().Items, Is.EqualTo(new[] { "Chybí dokument „Posudek“" }), "the urge of a document is about this document");
            Assert.That(response.RequiredDocumentId, Is.EqualTo(_posudek.Id));
            Assert.That(response.Recipients.Select(r => r.ApplicationId), Does.Not.Contain(onlySouhlas.Id));
        });
    }

    [Test]
    public async Task Preview_OfAllDocuments_ListsEveryGapOfAnApplication()
    {
        Application("a@example.com", "Eliška", Missing(_posudek), Invalid(_souhlas));

        var (response, _, _) = await PreviewAsync();

        Assert.That(response!.Recipients.Single().Items, Has.Count.EqualTo(2));
    }

    [Test]
    public async Task Preview_CountsPerDocument_ForTheChoiceOfTheForm()
    {
        Application("a@example.com", "Eliška", Missing(_posudek), Missing(_souhlas));
        Application("b@example.com", "Tomáš", Rejected(_posudek));

        var (response, _, _) = await PreviewAsync();

        Assert.That(response!.Documents.Select(d => (d.Name, d.ApplicationCount)), Is.EqualTo(new[] { ("Posudek", 2), ("Souhlas", 1) }));
    }

    [TestCase(ApplicationStatus.Rejected)]
    [TestCase(ApplicationStatus.Cancelled)]
    public async Task Preview_LeavesOutTheApplicationsTheReadinessDoesNotApplyTo(ApplicationStatus status)
    {
        ApplicationOf("a@example.com", "Eliška", status, true, Missing(_posudek));

        var (response, _, _) = await PreviewAsync();

        Assert.That(response!.Recipients, Is.Empty);
    }

    [Test]
    public async Task AnUnsubmittedApplication_IsNeverUrged()
    {
        ApplicationOf("a@example.com", "Eliška", ApplicationStatus.New, false, Missing(_posudek));

        var (response, _, _) = await PreviewAsync();

        Assert.That(response!.Recipients, Is.Empty);
    }

    [Test]
    public async Task Preview_OfADocumentOfAnotherEvent_Is404()
    {
        var (response, _, status) = await PreviewAsync(Guid.NewGuid());

        Assert.That(status, Is.EqualTo(404));
        Assert.That(response, Is.Null);
    }

    // ===== The addresses =====

    [Test]
    public async Task TransactionalReminder_NeverLooksUpOrdinaryMailOverrides()
    {
        Application("rodic@example.com", "Eliška", Missing(_posudek));
        await SendAsync();
        Assert.That(_sent.Single().To, Is.EqualTo("rodic@example.com"));
        Assert.That(_history.Single().MailTarget, Is.EqualTo(ParentMailTarget.Account));
        _fixture.ApplicationRepository.Verify(x => x.GetParentMailPreferencesAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task SiblingsOfOneParent_GetOneMessage_WithTheListByChild()
    {
        Application("rodic@example.com", "Eliška", Missing(_posudek));
        Application("RODIC@example.com", "Tomáš", Rejected(_posudek));

        var (response, _, status) = await SendAsync();

        Assert.That(status, Is.EqualTo(202));
        Assert.Multiple(() =>
        {
            Assert.That(response!.RecipientCount, Is.EqualTo(1));
            Assert.That(_sent, Has.Count.EqualTo(1));
            Assert.That(_rendered.Single()["childName"], Is.EqualTo("Eliška Testová a Tomáš Testová"));
            Assert.That(_rendered.Single()["missingItems"], Does.Contain("Eliška Testová:").And.Contain("Tomáš Testová:"));
            Assert.That(_history, Has.Count.EqualTo(2), "both applications get the entry in their history");
        });
    }

    [Test]
    public async Task AParentWithoutAnAddress_IsCountedAndLeftOut()
    {
        Application("a@example.com", "Eliška", Missing(_posudek));
        Application(null, "Tomáš", Missing(_posudek));

        var (preview, _, _) = await PreviewAsync();
        var (response, _, _) = await SendAsync();

        Assert.Multiple(() =>
        {
            Assert.That(preview!.ApplicationCount, Is.EqualTo(1));
            Assert.That(preview.WithoutEmailCount, Is.EqualTo(1));
            Assert.That(preview.Recipients.Single(r => !r.HasParentEmail).ChildName, Is.EqualTo("Tomáš Testová"));
            Assert.That(response!.RecipientCount, Is.EqualTo(1));
            Assert.That(_sent.Select(m => m.To), Is.EqualTo(new[] { "a@example.com" }));
        });
    }

    // ===== What is sent =====

    [Test]
    public async Task Send_QueuesTheTemplateOfTheEvent_ForEveryParent_WithHisOwnList()
    {
        var first = Application("a@example.com", "Eliška", Missing(_posudek));
        Application("b@example.com", "Tomáš", Invalid(_souhlas));

        var (response, error, status) = await SendAsync();

        Assert.That(status, Is.EqualTo(202), error);
        Assert.Multiple(() =>
        {
            Assert.That(response!.RecipientCount, Is.EqualTo(2));
            Assert.That(_sent.Select(m => m.TemplateCode), Is.All.EqualTo("document_missing_reminder"));
            var forFirst = _rendered.Single(r => r["childName"] == "Eliška Testová");
            Assert.That(forFirst["missingItems"], Is.EqualTo("- Chybí dokument „Posudek“"));
            Assert.That(forFirst["parentApplicationUrl"], Does.Contain($"/parent/applications/{first.Id}"));
            Assert.That(forFirst["campName"], Is.EqualTo("Letní tábor"));
            Assert.That(forFirst["guardianName"], Is.EqualTo("Jana Testová"));
            var forSecond = _rendered.Single(r => r["childName"] == "Tomáš Testová");
            Assert.That(forSecond["missingItems"], Does.Contain("Platnost dokumentu „Souhlas“").And.Contain("24 měsíců"));
            Assert.That(forSecond["missingItems"], Does.Not.Contain("Posudek"), "each parent reads his own list");
            Assert.That(_sent.Single(m => m.To == "a@example.com").Subject, Is.EqualTo("Chybí dokumenty – Letní tábor"));
        });
    }

    [Test]
    public async Task Send_TheListIsHtml_AndWhatAParentOrAnOrganizerWroteIsEscaped()
    {
        Application("a@example.com", "Eliška", Rejected(_posudek, "<script>alert(1)</script> & špatný scan"));

        await SendAsync();

        var list = _rendered.Single()["missingItems"];
        Assert.Multiple(() =>
        {
            Assert.That(list, Does.Not.Contain("<script>"));
            Assert.That(list, Does.Contain("&lt;script&gt;").And.Contain("&amp;"));
        });
    }

    [Test]
    public async Task Send_PutsEveryLineOfTheListOnItsOwnLine()
    {
        Application("a@example.com", "Eliška", Missing(_posudek), Missing(_souhlas));

        await SendAsync();

        Assert.That(_rendered.Single()["missingItems"], Is.EqualTo("- Chybí dokument „Posudek“<br>\n- Chybí dokument „Souhlas“"));
    }

    [Test]
    public async Task Send_WritesTheHistoryOfTheApplicationsAndTheLogOfTheSend()
    {
        var first = Application("a@example.com", "Eliška", Missing(_posudek));
        Application("b@example.com", "Tomáš", Missing(_posudek));

        var (response, _, _) = await SendAsync(_posudek.Id);

        Assert.Multiple(() =>
        {
            Assert.That(_history.Select(h => h.TemplateCode), Is.All.EqualTo("document_missing_reminder"));
            Assert.That(_history.Single(h => h.ApplicationId == first.Id).SentByUserId, Is.EqualTo(_organizerUserId));
            Assert.That(_sendLogs.Single().RecipientCount, Is.EqualTo(2));
            Assert.That(_sendLogs.Single().SentByUserId, Is.EqualTo(_organizerUserId));
            Assert.That(_sendLogs.Single().Body, Does.Contain("Posudek"));
            Assert.That(response!.EmailSendLogId, Is.EqualTo(_sendLogs.Single().Id));
        });
    }

    [Test]
    public async Task Send_RepliesGoToTheOrganizer_LikeTheBulkEmail()
    {
        Application("a@example.com", "Eliška", Missing(_posudek));

        await SendAsync();

        var message = _sent.Single();
        var identity = await MailIdentityDefaults.ContactEmail().GetAsync(_camp);
        Assert.Multiple(() =>
        {
            Assert.That(identity.ReplyTo, Is.Not.Null, "the organizer has a contact e-mail that the replies go to");
            Assert.That(message.ReplyTo, Is.EqualTo(identity.ReplyTo));
            Assert.That(message.OrganizerId, Is.EqualTo(identity.OrganizerId));
        });
    }

    [Test]
    public async Task Send_WithoutAnyGap_SendsNothing_AndSaysSo()
    {
        Application("a@example.com", "Eliška", Waiting(_posudek));

        var (response, error, status) = await SendAsync();

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(400));
            Assert.That(error, Does.Contain("nechybí"));
            Assert.That(response, Is.Null);
            Assert.That(_sent, Is.Empty);
            Assert.That(_sendLogs, Is.Empty);
        });
    }

    // The MCP tool sends what its preview showed (D-142): an application that lacks a document only since the preview is not mailed, and an id the server would not have chosen adds nobody.
    [Test]
    public async Task Send_RestrictedToTheApplicationsOfAPreview_MailsOnlyThose_AndNeverAnotherOne()
    {
        var shown = Application("a@example.com", "Eliška", Missing(_posudek));
        var later = Application("b@example.com", "Tomáš", Missing(_posudek));
        var ready = Application("c@example.com", "Anna");

        var (response, _, status) = await _fixture.Service.SendMissingDocumentsReminderAsync(_campId, _organizerUserId, false, null, [shown.Id, ready.Id, Guid.NewGuid()]);

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(202));
            Assert.That(response!.RecipientCount, Is.EqualTo(1));
            Assert.That(_sent.Select(m => m.To), Is.EqualTo(new[] { "a@example.com" }));
            Assert.That(_history.Select(h => h.ApplicationId), Is.EqualTo(new[] { shown.Id }));
            Assert.That(_sent.Select(m => m.To), Does.Not.Contain(later.Parent.Email));
        });
    }

    [Test]
    public async Task Send_ToParentsWithoutAnAddress_SendsNothing_AndSaysSo()
    {
        Application(null, "Eliška", Missing(_posudek));

        var (_, error, status) = await SendAsync();

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(400));
            Assert.That(error, Does.Contain("nemají e-mail"));
            Assert.That(_sent, Is.Empty);
        });
    }

    [Test]
    public async Task Send_WhenTheTemplateCannotBeRendered_SendsThePlainTextWithTheListAndTheSignature()
    {
        _fixture.EmailTemplateRenderer
            .Setup(x => x.RenderAsync("document_missing_reminder", _campId, It.IsAny<Dictionary<string, string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((null as RenderedEmailResponse, "Chybějící proměnné: {{x}}", 400));
        Application("a@example.com", "Eliška", Missing(_posudek));

        var (_, _, status) = await SendAsync();

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(202));
            Assert.That(_sent.Single().Subject, Is.EqualTo("Chybí dokumenty k přihlášce – Letní tábor"));
            Assert.That(_sent.Single().Body, Does.Contain("Chybí dokument „Posudek“").And.Contain("Podpis"));
        });
    }

    // ===== Who may =====

    [Test]
    public async Task AnotherOrganizer_CannotSeeOrSend_TheUrgeOfAnEvent()
    {
        Application("a@example.com", "Eliška", Missing(_posudek));
        var stranger = Guid.NewGuid();

        var (preview, _, previewStatus) = await PreviewAsync(userId: stranger);
        var (sent, _, sendStatus) = await SendAsync(userId: stranger);

        Assert.Multiple(() =>
        {
            Assert.That(previewStatus, Is.EqualTo(403));
            Assert.That(sendStatus, Is.EqualTo(403));
            Assert.That(preview, Is.Null);
            Assert.That(sent, Is.Null);
            Assert.That(_sent, Is.Empty);
        });
    }

    [Test]
    public async Task AnUnknownEvent_Is404()
    {
        _fixture.CampRepository.Setup(x => x.GetByIdWithOrganizerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync((Camp?)null);

        var (_, _, status) = await _fixture.Service.SendMissingDocumentsReminderAsync(Guid.NewGuid(), _organizerUserId, false, null);

        Assert.That(status, Is.EqualTo(404));
    }
}
