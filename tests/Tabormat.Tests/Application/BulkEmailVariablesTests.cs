using Moq;
using Tabormat.Application.Services;
using Tabormat.Application.Models;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Tests.Application;

/// <summary>The variables of a bulk e-mail (D-125): each address gets its own text, a text without a variable is rendered once, the siblings of one parent get one message.</summary>
[TestFixture]
public class BulkEmailVariablesTests
{
    private readonly Guid _organizerUserId = Guid.NewGuid();
    private readonly Guid _campId = Guid.NewGuid();
    private BulkEmailFixture _fixture = null!;
    private List<EmailMessage> _sent = null!;
    private Camp _camp = null!;

    [SetUp]
    public void SetUp()
    {
        _fixture = new BulkEmailFixture();
        _sent = [];
        _fixture.EmailQueue.Setup(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback((EmailMessage message, CancellationToken _) => _sent.Add(message)).ReturnsAsync(true);
        _fixture.EmailTemplateRenderer.Setup(x => x.GetSignatureHtmlAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(string.Empty);
        _camp = TestEntities.Camp(_campId, TestEntities.Organizer(_organizerUserId), name: "Letní tábor", startDate: new DateTime(2027, 7, 4, 0, 0, 0, DateTimeKind.Utc));
        _camp.EndDate = new DateTime(2027, 7, 11, 0, 0, 0, DateTimeKind.Utc);
        _fixture.CampRepository.Setup(x => x.GetByIdWithOrganizerAsync(_campId, It.IsAny<CancellationToken>())).ReturnsAsync(_camp);
    }

    private CampApplication Application(string parentEmail, string childFirst, string? childLast = "Testová", string? guardian = "Jana Testová", Guid? parentId = null)
    {
        var application = TestEntities.Application(Guid.NewGuid(), _camp, parentId ?? Guid.NewGuid(), ApplicationStatus.Approved, withParent: true);
        application.Parent.Email = parentEmail;
        application.SubmittedAt = new DateTime(2027, 5, 1, 0, 0, 0, DateTimeKind.Utc);
        _fixture.ChildInfos[application.Id] = new ChildInfo { Id = Guid.NewGuid(), ApplicationId = application.Id, FirstName = childFirst, LastName = childLast ?? string.Empty };
        if (guardian is not null)
        {
            var parts = guardian.Split(' ', 2);
            _fixture.Guardians[application.Id] = new PrimaryGuardian { Id = Guid.NewGuid(), ApplicationId = application.Id, FirstName = parts[0], LastName = parts.Length > 1 ? parts[1] : string.Empty };
        }

        return application;
    }

    private async Task<(BulkEmailResponse? Response, string? Error, int StatusCode)> SendAsync(string subject, string body, params CampApplication[] applications)
    {
        var ids = applications.Select(a => a.Id).ToList();
        _fixture.ApplicationRepository.Setup(x => x.GetByIdsAndCampIdAsync(It.IsAny<List<Guid>>(), _campId, It.IsAny<CancellationToken>())).ReturnsAsync([.. applications]);
        return await _fixture.Service.BulkSendEmailAsync(_campId, _organizerUserId, false, new BulkEmailRequest { ApplicationIds = ids, Subject = subject, Body = body });
    }

    [Test]
    public async Task ATextWithoutVariables_IsRenderedOnce_AndNothingIsReadForTheVariables()
    {
        var applications = new[] { Application("a@example.com", "Eliška"), Application("b@example.com", "Tomáš") };

        var (response, _, status) = await SendAsync("Pozvánka", "Dobrý den, těšíme se.", applications);

        Assert.That(status, Is.EqualTo(202));
        Assert.That(response!.RecipientCount, Is.EqualTo(2));
        Assert.That(_sent.Select(m => m.Body).Distinct().Count(), Is.EqualTo(1), "the same text for everybody");
        _fixture.EmailTemplateRenderer.Verify(x => x.RenderAsync("bulk_email", _campId, It.IsAny<Dictionary<string, string>>(), It.IsAny<CancellationToken>()), Times.Once);
        _fixture.Readiness.Verify(x => x.GetItemsAsync(It.IsAny<Camp>(), It.IsAny<IReadOnlyList<CampApplication>>(), It.IsAny<ReadinessAudience>(), It.IsAny<CancellationToken>()), Times.Never);
        _fixture.ChildInfoRepository.Verify(x => x.GetByApplicationIdsAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task Variables_AreFilledInForEachAddress()
    {
        var applications = new[] { Application("a@example.com", "Eliška", guardian: "Jana Testová"), Application("b@example.com", "Tomáš", "Novák", "Petr Novák") };

        await SendAsync("{{childName}} na {{campName}}", "Dobrý den, {{guardianName}}, {{childName}} jede {{campTerm}}. Přihláška: {{applicationUrl}}", applications);

        var first = _sent.Single(m => m.To == "a@example.com");
        var second = _sent.Single(m => m.To == "b@example.com");
        Assert.Multiple(() =>
        {
            Assert.That(first.Subject, Is.EqualTo("Eliška Testová na Letní tábor"));
            Assert.That(first.Body, Does.Contain("Dobrý den, Jana Testová, Eliška Testová jede"));
            Assert.That(first.Body, Does.Contain($"/parent/applications/{applications[0].Id}"));
            Assert.That(second.Subject, Is.EqualTo("Tomáš Novák na Letní tábor"));
            Assert.That(second.Body, Does.Contain("Dobrý den, Petr Novák, Tomáš Novák jede"));
            Assert.That(second.Body, Does.Contain($"/parent/applications/{applications[1].Id}"));
            Assert.That(second.Body, Does.Not.Contain("Eliška"));
            Assert.That(first.Body + second.Body, Does.Not.Contain("{{"));
            Assert.That(first.Body, Does.Contain("04.07.2027 – 11.07.2027"), "the term of the event");
        });
    }

    [Test]
    public async Task SameContactMailbox_NeverCombinesTwoAccountsOrTheirVariables()
    {
        var first = Application("a@example.com", "Eliška");
        var second = Application("b@example.com", "Tomáš");
        _fixture.ApplicationRepository.Setup(x => x.GetParentMailPreferencesAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, Tabormat.Application.Interfaces.ParentMailPreference>
            {
                [first.ParentId] = new("contact@example.com", false),
                [second.ParentId] = new("contact@example.com", false),
            });

        var (response, _, _) = await SendAsync("{{childName}}", "{{applicationUrl}}", first, second);

        Assert.That(response!.RecipientCount, Is.EqualTo(2));
        Assert.That(_sent.Select(m => m.To), Is.All.EqualTo("contact@example.com"));
        Assert.That(_sent.Select(m => m.Subject), Is.EquivalentTo(new[] { "Eliška Testová", "Tomáš Testová" }));
        Assert.That(_sent.Select(m => m.MessageId).Distinct().Count(), Is.EqualTo(2));
    }

    [TestCase("{{applicationUrl}}")]
    [TestCase("missingItems")]
    [TestCase("{{missingItemsOther}}")]
    public async Task OtherVariables_KeepTheContactAndAccountCopy(string body)
    {
        var application = Application("account@example.com", "Eliška");
        _fixture.ApplicationRepository.Setup(x => x.GetParentMailPreferencesAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, Tabormat.Application.Interfaces.ParentMailPreference> { [application.ParentId] = new("contact@example.com", true) });

        var (response, _, status) = await SendAsync("{{childName}}", body, application);

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(202));
            Assert.That(response!.RecipientCount, Is.EqualTo(1));
            Assert.That(_sent.Select(m => m.To), Is.EqualTo(new[] { "contact@example.com", "account@example.com" }));
            Assert.That(_sent.All(m => m.Subject == "Eliška Testová"), Is.True);
        });
    }

    [Test]
    public async Task TheSiblingsOfOneParent_GetOneMessage_WithBothNamesAndTheListOfApplications()
    {
        var first = Application("rodic@example.com", "Eliška");
        var second = Application("rodic@example.com", "Tomáš");

        var (response, _, _) = await SendAsync("Vzkaz", "Za {{childName}}: {{applicationUrl}}", first, second);

        var message = _sent.Single();
        Assert.Multiple(() =>
        {
            Assert.That(response!.RecipientCount, Is.EqualTo(1));
            Assert.That(message.Body, Does.Contain("Eliška Testová a Tomáš Testová"));
            Assert.That(message.Body, Does.Contain("https://app.test/parent/applications"));
            Assert.That(message.Body, Does.Not.Contain($"/parent/applications/{first.Id}"), "a message that covers two applications leads to the list, not to one of them");
        });
    }

    [Test]
    public async Task MissingItems_OfAnApplicationNothingIsCompletedAt_DoNotSayThatNothingIsMissing()
    {
        var rejected = Application("a@example.com", "Eliška");
        rejected.Status = ApplicationStatus.Rejected;

        await SendAsync("Informace", "Dobrý den,\n{{missingItems}}", rejected);

        Assert.That(_sent.Single().Body, Does.Contain(ReplyVariableValues.NothingToComplete).And.Not.Contain(ReplyVariableValues.NothingMissing));
    }

    [Test]
    public async Task ASubjectWithAListOfSeveralLines_GoesOutAsOneLine_CutToTheLimitOfTheForm()
    {
        var lacking = Application("a@example.com", "Eliška");
        _fixture.Items[lacking.Id] =
        [
            new ReadinessItemResponse { Kind = ReadinessItemKind.DocumentMissing, Severity = ReadinessSeverity.Missing, Label = new string('A', 120) },
            new ReadinessItemResponse { Kind = ReadinessItemKind.DocumentMissing, Severity = ReadinessSeverity.Missing, Label = new string('B', 120) },
        ];

        await SendAsync("Chybí: {{missingItems}}", "Dobrý den.", lacking);

        var subject = _sent.Single().Subject;
        Assert.Multiple(() =>
        {
            Assert.That(subject, Does.Not.Contain('\n').And.Not.Contain('\r'));
            Assert.That(subject, Has.Length.EqualTo(ReplyVariables.SubjectMaxLength));
            Assert.That(subject, Does.StartWith("Chybí: - AAAA"));
        });
    }

    [TestCase("Chybí: {{missingItems}}", "Dobrý den.", false)]
    [TestCase("Informace", "Dobrý den, {{ missingItems }}", false)]
    [TestCase("Chybí: {{ missingItems }}", "Dobrý den.", true)]
    [TestCase("Informace", "Dobrý den, {{missingItems}}", true)]
    public async Task MissingItems_AreSentOnlyToTheAccount(string subject, string body, bool copy)
    {
        var application = Application("account@example.com", "Eliška");
        _fixture.Items[application.Id] =
        [
            new ReadinessItemResponse { Kind = ReadinessItemKind.InvoiceUnpaid, Severity = ReadinessSeverity.Missing, Label = "Faktura čeká na úhradu", Detail = "Zbývá uhradit 2 500 Kč" },
        ];
        _fixture.ApplicationRepository.Setup(x => x.GetParentMailPreferencesAsync(It.IsAny<List<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, Tabormat.Application.Interfaces.ParentMailPreference> { [application.ParentId] = new("contact@example.com", copy) });
        var logs = new List<ApplicationEmailLog>();
        _fixture.ApplicationEmailLogRepository.Setup(x => x.AddAsync(It.IsAny<ApplicationEmailLog>(), It.IsAny<CancellationToken>()))
            .Callback<ApplicationEmailLog, CancellationToken>((log, _) => logs.Add(log));

        var (response, _, status) = await SendAsync(subject, body, application);

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(202));
            Assert.That(response!.RecipientCount, Is.EqualTo(1));
            Assert.That(_sent, Has.Count.EqualTo(1));
            Assert.That(_sent[0].To, Is.EqualTo("account@example.com"));
            Assert.That(_sent[0].Subject + _sent[0].Body, Does.Contain("Zbývá uhradit 2 500 Kč"));
            Assert.That(logs, Has.Count.EqualTo(1));
            Assert.That(logs[0].MailTarget, Is.EqualTo(ParentMailTarget.Account));
        });
    }

    [Test]
    public async Task MissingItems_AreTheOwnOfEachRecipient()
    {
        var lacking = Application("a@example.com", "Eliška");
        var complete = Application("b@example.com", "Tomáš");
        _fixture.Items[lacking.Id] =
        [
            new ReadinessItemResponse { Kind = ReadinessItemKind.DocumentMissing, Severity = ReadinessSeverity.Missing, Label = "Chybí dokument „Posudek“" },
            new ReadinessItemResponse { Kind = ReadinessItemKind.InvoiceUnpaid, Severity = ReadinessSeverity.Missing, Label = "Faktura čeká na úhradu", Detail = "Zbývá uhradit 2 500 Kč" },
            new ReadinessItemResponse { Kind = ReadinessItemKind.DocumentPendingReview, Severity = ReadinessSeverity.Waiting, Label = "Dokument „Souhlas“ čeká na kontrolu pořadatelem" },
        ];
        _fixture.Items[complete.Id] = [new ReadinessItemResponse { Kind = ReadinessItemKind.InvoicePaid, Severity = ReadinessSeverity.Done, Label = "Faktura je uhrazená" }];

        await SendAsync("Co chybí", "Dobrý den,\n{{missingItems}}\nDěkujeme", lacking, complete);

        var toLacking = _sent.Single(m => m.To == "a@example.com");
        var toComplete = _sent.Single(m => m.To == "b@example.com");
        Assert.Multiple(() =>
        {
            Assert.That(toLacking.Body, Does.Contain("- Chybí dokument „Posudek“"));
            Assert.That(toLacking.Body, Does.Contain("- Faktura čeká na úhradu (Zbývá uhradit 2 500 Kč)"));
            Assert.That(toLacking.Body, Does.Not.Contain("čeká na kontrolu"), "what waits for the organizer is not asked of the parent");
            Assert.That(toComplete.Body, Does.Contain(ReplyVariableValues.NothingMissing));
            Assert.That(toComplete.Body, Does.Not.Contain("Posudek"));
        });
        _fixture.Readiness.Verify(x => x.GetItemsAsync(It.IsAny<Camp>(), It.IsAny<IReadOnlyList<CampApplication>>(), ReadinessAudience.Parent, It.IsAny<CancellationToken>()), Times.Once,
            "one read of the items for all the recipients");
    }

    [Test]
    public async Task WhatAParentWroteIntoAName_IsEscapedLikeTheRestOfTheText()
    {
        var application = Application("a@example.com", "<b>Eliška</b>", "<script>x</script>");

        await SendAsync("Vzkaz", "Za {{childName}}", application);

        var body = _sent.Single().Body;
        Assert.That(body, Does.Not.Contain("<b>Eliška</b>").And.Not.Contain("<script>"));
        Assert.That(body, Does.Contain("&lt;b&gt;Eliška&lt;/b&gt;"));
    }

    [Test]
    public async Task AnUnknownVariable_IsLeftAsItIs_AndAKnownOneWithoutAValueIsEmpty()
    {
        var application = Application("a@example.com", "Eliška", guardian: null);

        await SendAsync("Vzkaz", "[{{guardianName}}] [{{neznama}}]", application);

        Assert.That(_sent.Single().Body, Does.Contain("[] [{{neznama}}]"));
    }

    [Test]
    public async Task ThePreview_ShowsWhatOneApplicationWouldGet_AndNamesTheUnknownVariables()
    {
        var application = Application("a@example.com", "Eliška");
        _fixture.Items[application.Id] = [new ReadinessItemResponse { Kind = ReadinessItemKind.DocumentMissing, Severity = ReadinessSeverity.Missing, Label = "Chybí dokument „Posudek“" }];
        _fixture.ApplicationRepository.Setup(x => x.GetByIdsAndCampIdAsync(It.Is<List<Guid>>(l => l.SequenceEqual(new[] { application.Id })), _campId, It.IsAny<CancellationToken>())).ReturnsAsync([application]);

        var (response, error, status) = await _fixture.Service.PreviewAsync(_campId, _organizerUserId, false,
            new BulkEmailPreviewRequest { ApplicationId = application.Id, Subject = "Pro {{childName}}", Body = "{{missingItems}} {{nic}}" });

        Assert.Multiple(() =>
        {
            Assert.That(error, Is.Null);
            Assert.That(status, Is.EqualTo(200));
            Assert.That(response!.Subject, Is.EqualTo("Pro Eliška Testová"));
            Assert.That(response.Body, Is.EqualTo("- Chybí dokument „Posudek“ {{nic}}"));
            Assert.That(response.ChildName, Is.EqualTo("Eliška Testová"));
            Assert.That(response.UnknownVariables, Is.EqualTo(new[] { "nic" }));
        });
        _fixture.EmailQueue.Verify(x => x.PublishEmailAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()), Times.Never, "a preview sends nothing");
        _fixture.EmailSendLogRepository.Verify(x => x.AddAsync(It.IsAny<EmailSendLog>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task ThePreview_IsRefused_ForAnotherOrganizer_AndForAnApplicationOfAnotherEvent()
    {
        var application = Application("a@example.com", "Eliška");
        _fixture.ApplicationRepository.Setup(x => x.GetByIdsAndCampIdAsync(It.IsAny<List<Guid>>(), _campId, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        var request = new BulkEmailPreviewRequest { ApplicationId = application.Id, Subject = "S", Body = "B" };

        var stranger = await _fixture.Service.PreviewAsync(_campId, Guid.NewGuid(), false, request);
        var elsewhere = await _fixture.Service.PreviewAsync(_campId, _organizerUserId, false, request);

        Assert.Multiple(() =>
        {
            Assert.That(stranger.Response, Is.Null);
            Assert.That(stranger.StatusCode, Is.EqualTo(403));
            Assert.That(elsewhere.Response, Is.Null);
            Assert.That(elsewhere.StatusCode, Is.EqualTo(404));
        });
    }
}
