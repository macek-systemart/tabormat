using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Organizer.Inbox;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Components.Organizer.Inbox;

/// <summary>The attachments of an e-mail: listing, downloading, and opening the two "Uložit ..." dialogs (D-101, D-098).</summary>
[TestFixture]
public class InboxAttachmentListTests
{
    private BunitContext _ctx = null!;
    private InboxDetailApiClient _api = null!;
    private FakeNotificationService _notifications = null!;
    private FakeFileDownloadService _downloads = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _api = new InboxDetailApiClient();
        _notifications = new FakeNotificationService();
        _downloads = new FakeFileDownloadService();
        _ctx.Services.AddSingleton<ITabormatApiClient>(_api);
        _ctx.Services.AddSingleton<INotificationService>(_notifications);
        _ctx.Services.AddSingleton<IFileDownloadService>(_downloads);
        _ctx.Services.AddSingleton<TimeProvider>(TimeProvider.System);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<InboxAttachmentList> Render(params InboxAttachmentResponse[] attachments) =>
        _ctx.Render<InboxAttachmentList>(p => p
            .Add(x => x.OrganizerId, InboxDetail.OrganizerId)
            .Add(x => x.Message, InboxDetail.Message(m => m.Attachments = attachments.ToList())));

    [Test]
    public void ListsTheAttachments_WithTheirSizeAndType()
    {
        var cut = Render(InboxDetail.Attachment(name: "potvrzeni.pdf", size: 2048), InboxDetail.Attachment(Guid.NewGuid(), "foto.jpg", 3 * 1024 * 1024));

        var items = cut.FindAll("[data-inbox-attachment]");
        Assert.Multiple(() =>
        {
            Assert.That(items, Has.Count.EqualTo(2));
            Assert.That(items[0].QuerySelector("[data-inbox-attachment-name]")!.TextContent, Is.EqualTo("potvrzeni.pdf"));
            Assert.That(items[0].TextContent, Does.Contain("2,0 KB"));
            Assert.That(items[0].TextContent, Does.Contain("application/pdf"));
            Assert.That(items[1].TextContent, Does.Contain("3,0 MB"));
            Assert.That(cut.Find("[data-inbox-attachment-count]").TextContent, Is.EqualTo("(2)"));
        });
    }

    [Test]
    public void WithoutAttachments_ShowsNothing()
    {
        var cut = Render();

        Assert.That(cut.FindAll("[data-inbox-attachments]"), Is.Empty);
    }

    // The images of the body are not documents of the sender: listed apart, and only to download.
    [Test]
    public void InlineParts_AreListedApart_WithTheDownloadOnly()
    {
        var cut = Render(InboxDetail.Attachment(), InboxDetail.Attachment(InboxDetail.InlineId, "logo.png", 900, inline: true));

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-inbox-attachment]"), Has.Count.EqualTo(1));
            var inline = cut.Find("[data-inbox-inline-part]");
            Assert.That(inline.TextContent, Does.Contain("logo.png"));
            Assert.That(inline.QuerySelectorAll("[data-inbox-attachment-save-document], [data-inbox-attachment-save-file]"), Is.Empty);
            Assert.That(inline.QuerySelectorAll("[data-inbox-attachment-download]"), Has.Count.EqualTo(1));
        });
    }

    [Test]
    public void Download_AsksTheEndpointOfTheAttachment_UnderItsName()
    {
        var cut = Render(InboxDetail.Attachment(name: "potvrzeni.pdf"));

        cut.Find("[data-inbox-attachment-download]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_downloads.LastUrl, Is.EqualTo(
                $"api/organizers/{InboxDetail.OrganizerId}/inbox/{InboxDetail.EmailId}/attachments/{InboxDetail.AttachmentId}"));
            Assert.That(_downloads.LastFallbackFileName, Is.EqualTo("potvrzeni.pdf"));
            Assert.That(_notifications.History, Is.Empty);
        });
    }

    [Test]
    public void Download_WhenItFails_ToastsTheServersMessage()
    {
        var cut = Render(InboxDetail.Attachment());
        _downloads.ShouldThrow = new FileDownloadException(404, "{\"error\":\"Příloha už není k dispozici.\"}");

        cut.Find("[data-inbox-attachment-download]").Click();

        Assert.That(_notifications.LastErrorMessage, Is.EqualTo("Příloha už není k dispozici."));
    }

    [Test]
    public void Download_InProgress_DisablesItsButton()
    {
        var cut = Render(InboxDetail.Attachment());
        _downloads.PendingDownload = new TaskCompletionSource<bool>();

        cut.Find("[data-inbox-attachment-download]").Click();

        Assert.That(cut.Find("[data-inbox-attachment-download]").HasAttribute("disabled"), Is.True);

        _downloads.PendingDownload.SetResult(true);
        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-inbox-attachment-download]").HasAttribute("disabled"), Is.False));
    }

    [Test]
    public void TheButtons_NameTheirAttachmentToAScreenReader()
    {
        var cut = Render(InboxDetail.Attachment(name: "potvrzeni.pdf"));

        // Three buttons with the same words per attachment: the file name is the hidden part of each name. The download is an icon at
        // the file (as in the documents of an application), so its whole name is hidden and the icon tells it by its title.
        Assert.Multiple(() =>
        {
            foreach (var selector in new[] { "save-document", "save-file" })
            {
                Assert.That(cut.Find($"[data-inbox-attachment-{selector}] .sr-only").TextContent.Trim(), Is.EqualTo("potvrzeni.pdf"), selector);
            }

            var download = cut.Find("[data-inbox-attachment-download]");
            Assert.That(download.QuerySelector(".sr-only")!.TextContent.Trim(), Is.EqualTo("Stáhnout potvrzeni.pdf"));
            Assert.That(download.GetAttribute("title"), Is.EqualTo("Stáhnout"));
            Assert.That(cut.Find("[data-inbox-attachment-save-document]").TextContent, Does.Contain("Uložit k dokumentu…"));
            Assert.That(cut.Find("[data-inbox-attachment-save-file]").TextContent, Does.Contain("Uložit do Dalších souborů…"));
        });
    }

    [Test]
    public void SaveToDocument_OpensItsDialog_ForThatAttachment_AndCancelClosesIt()
    {
        var cut = Render(InboxDetail.Attachment(name: "potvrzeni.pdf"));

        cut.Find("[data-inbox-attachment-save-document]").Click();

        Assert.That(cut.Find("[data-inbox-save-document]").TextContent, Does.Contain("potvrzeni.pdf"));
        cut.Find("[data-inbox-dialog-cancel]").Click();
        Assert.That(cut.FindAll("[data-inbox-save-document]"), Is.Empty);
    }

    [Test]
    public void SaveToFiles_OpensItsDialog_AndSavingClosesIt()
    {
        var cut = Render(InboxDetail.Attachment(name: "potvrzeni.pdf"));

        cut.Find("[data-inbox-attachment-save-file]").Click();
        Assert.That(cut.Find("[data-inbox-save-file]").TextContent, Does.Contain("potvrzeni.pdf"));
        cut.Find("[data-inbox-dialog-save]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_api.FileSaves.Single().AttachmentId, Is.EqualTo(InboxDetail.AttachmentId));
            Assert.That(cut.FindAll("[data-inbox-save-file]"), Is.Empty);
        });
    }
}

/// <summary>"Uložit k dokumentu...": an attachment becomes the file of a required document, in the name of the parent (D-098, D-101).</summary>
[TestFixture]
public class InboxSaveDocumentDialogTests
{
    private BunitContext _ctx = null!;
    private InboxDetailApiClient _api = null!;
    private FakeNotificationService _notifications = null!;
    private int _closed;
    private int _saved;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _api = new InboxDetailApiClient();
        _notifications = new FakeNotificationService();
        _closed = 0;
        _saved = 0;
        _ctx.Services.AddSingleton<ITabormatApiClient>(_api);
        _ctx.Services.AddSingleton<INotificationService>(_notifications);
        _ctx.Services.AddSingleton<TimeProvider>(TimeProvider.System);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<InboxSaveDocumentDialog> Render(InboxMessageDetailResponse? message = null, InboxAttachmentResponse? attachment = null) =>
        _ctx.Render<InboxSaveDocumentDialog>(p => p
            .Add(x => x.OrganizerId, InboxDetail.OrganizerId)
            .Add(x => x.Message, message ?? InboxDetail.Message())
            .Add(x => x.Attachment, attachment ?? InboxDetail.Attachment())
            .Add(x => x.OnClose, EventCallback.Factory.Create(this, () => _closed++))
            .Add(x => x.OnSaved, EventCallback.Factory.Create(this, () => _saved++)));

    private static void PickDocument(IRenderedComponent<InboxSaveDocumentDialog> cut, Guid documentId) =>
        cut.Find("[data-inbox-document-select]").Change(documentId.ToString());

    private static void Save(IRenderedComponent<InboxSaveDocumentDialog> cut) => cut.Find("[data-inbox-dialog-save]").Click();

    private static InboxMessageDetailResponse Unassigned(Action<InboxMessageDetailResponse>? customize = null) =>
        InboxDetail.Message(m =>
        {
            m.ApplicationId = null;
            m.CampId = null;
            m.CampName = null;
            m.ApplicationChildName = null;
            m.AssignmentSource = InboundAssignmentSource.None;
            customize?.Invoke(m);
        });

    [Test]
    public void Opens_WithTheApplicationTheMessageIsAssignedTo_AndLoadsItsDocuments()
    {
        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-picker-option] input").HasAttribute("checked"), Is.True);
            Assert.That(_api.RequiredDocumentRequests, Is.EqualTo(new[] { InboxDetail.CampId }));
            Assert.That(_api.UploadedDocumentRequests, Is.EqualTo(new[] { InboxDetail.ApplicationId }));
            Assert.That(cut.FindAll("[data-inbox-document-select] option").Select(o => o.TextContent.Trim()),
                Is.EqualTo(new[] { "Vyberte dokument…", "Potvrzení od lékaře", "Kopie pojistné karty" }));
        });
    }

    private static readonly Action<InboxMessageDetailResponse> TwoApplicationsOfTheSender = m =>
        m.Suggestions = [InboxDetail.Candidate(), InboxDetail.Candidate(InboxDetail.OtherApplicationId, "Eva Druhá")];

    // B-294 (D-103): with two applications of the sender the organizer chooses, so nothing is chosen for him.
    [Test]
    public void Opens_ForAnUnassignedMessage_WithoutAChoice_UntilAnApplicationIsPicked()
    {
        var cut = Render(Unassigned(TwoApplicationsOfTheSender));
        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-inbox-document-field]"), Is.Empty);
            Assert.That(_api.RequiredDocumentRequests, Is.Empty);
        });

        cut.Find("[data-inbox-picker-option] input").Change(true);

        Assert.Multiple(() =>
        {
            Assert.That(_api.RequiredDocumentRequests, Is.EqualTo(new[] { InboxDetail.CampId }));
            Assert.That(cut.FindAll("[data-inbox-document-select]"), Has.Count.EqualTo(1));
        });
    }

    // The server takes a file only for a missing or a rejected document: the others are offered as off, with the reason.
    [Test]
    public void DocumentsThatCannotTakeAFile_AreOff_WithTheReason()
    {
        _api.UploadedDocuments =
        [
            new() { Id = Guid.NewGuid(), RequiredDocumentId = InboxDetail.MedicalDocumentId, Status = ApplicationDocumentStatus.PendingReview },
            new() { Id = Guid.NewGuid(), RequiredDocumentId = InboxDetail.InsuranceDocumentId, Status = ApplicationDocumentStatus.Approved },
        ];

        var cut = Render();

        var options = cut.FindAll("[data-inbox-document-select] option").Skip(1).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(options.Select(o => o.TextContent.Trim()), Is.EqualTo(new[]
            {
                "Potvrzení od lékaře (již nahráno, čeká na kontrolu)", "Kopie pojistné karty (již schváleno)",
            }));
            Assert.That(options.All(o => o.HasAttribute("disabled")), Is.True);
        });
    }

    [Test]
    public void ARejectedDocument_TakesANewFile()
    {
        _api.UploadedDocuments =
        [
            new() { Id = Guid.NewGuid(), RequiredDocumentId = InboxDetail.MedicalDocumentId, Status = ApplicationDocumentStatus.Rejected },
        ];

        var cut = Render();

        var option = cut.FindAll("[data-inbox-document-select] option").Single(o => o.TextContent.Trim() == "Potvrzení od lékaře");
        Assert.That(option.HasAttribute("disabled"), Is.False);
    }

    [Test]
    public void CampWithoutRequiredDocuments_SaysSo()
    {
        _api.RequiredDocuments = new();

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-documents-none]").TextContent, Does.Contain("nemá žádné požadované dokumenty"));
            Assert.That(cut.FindAll("[data-inbox-document-select]"), Is.Empty);
        });
    }

    [Test]
    public void DocumentsThatCannotBeLoaded_SayWhy()
    {
        _api.DocumentsError = new HttpRequestException("offline");

        var cut = Render();

        Assert.That(cut.Find("[data-inbox-documents-error]").TextContent, Does.Contain("Nepodařilo se připojit k serveru."));
    }

    // ===== What the dialog starts with (B-294, D-103) =====

    [Test]
    public void Opens_ForAnUnassignedMessage_WithTheOnlyApplicationOfTheSender_ChosenAndItsDocumentsLoaded()
    {
        var cut = Render(Unassigned());

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-picker-option] input").HasAttribute("checked"), Is.True);
            Assert.That(_api.RequiredDocumentRequests, Is.EqualTo(new[] { InboxDetail.CampId }));
            Assert.That(cut.FindAll("[data-inbox-document-select]"), Has.Count.EqualTo(1));
        });
    }

    // The preselected application is only a start: "Schválit rovnou" is the organizer's own decision and is never ticked for him.
    [Test]
    public void Opens_WithAPreselectedApplication_ButWithoutApprovingAtOnce()
    {
        var cut = Render(Unassigned());

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-approve] input[type=checkbox]").HasAttribute("checked"), Is.False);
            Assert.That(cut.Find("[data-inbox-dialog-save]").TextContent.Trim(), Is.EqualTo("Uložit dokument"));
        });
    }

    [Test]
    public void Opens_ForAnUnassignedMessage_WithTwoApplicationsOfTheSender_ChoosingNone()
    {
        var cut = Render(Unassigned(TwoApplicationsOfTheSender));

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-inbox-picker-option]"), Has.Count.EqualTo(2));
            Assert.That(cut.FindAll("[data-inbox-picker-option] input").Any(i => i.HasAttribute("checked")), Is.False);
            Assert.That(_api.RequiredDocumentRequests, Is.Empty);
        });
    }

    [Test]
    public void Opens_ForAnUnassignedMessage_WhenTheOnlySuggestionIsNotOfTheSender_ChoosingNone()
    {
        var cut = Render(Unassigned(m => m.Suggestions = [InboxDetail.Candidate(match: InboxSenderMatch.None)]));

        Assert.That(cut.FindAll("[data-inbox-picker-option] input").Any(i => i.HasAttribute("checked")), Is.False);
    }

    [Test]
    public void Opens_ForAnUnassignedMessage_WithoutSuggestions_ChoosingNone()
    {
        var cut = Render(Unassigned(m => m.Suggestions = []));

        Assert.That(cut.FindAll("[data-inbox-picker-option] input").Any(i => i.HasAttribute("checked")), Is.False);
    }

    // ===== Approving at once =====

    [Test]
    public void ApproveAtOnce_IsPossible_ForAParentOrAGuardianWhoPassedTheCheck()
    {
        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-approve] input[type=checkbox]").HasAttribute("disabled"), Is.False);
            Assert.That(cut.FindAll("[data-inbox-approve-blocked]"), Is.Empty);
        });
    }

    [Test]
    public void ApproveAtOnce_IsOff_WhenTheSenderIsNotTheAccountOfTheParent()
    {
        var message = InboxDetail.Message(m => m.Suggestions = [InboxDetail.Candidate(match: InboxSenderMatch.None)]);

        var cut = Render(message);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-approve] input[type=checkbox]").HasAttribute("disabled"), Is.True);
            Assert.That(cut.Find("[data-inbox-approve-blocked]").TextContent, Does.Contain("Adresa odesílatele není e-mail rodiče této přihlášky"));
        });
    }

    // D-121: the address of a guardian is a text the parent wrote and nobody verified, so "Schválit rovnou" is not offered for it.
    [TestCase(InboxSenderMatch.PrimaryGuardian)]
    [TestCase(InboxSenderMatch.SecondaryGuardian)]
    public void ApproveAtOnce_IsOff_WhenTheAddressOnlyIsOneOfAGuardian(InboxSenderMatch match)
    {
        var message = InboxDetail.Message(m => m.Suggestions = [InboxDetail.Candidate(match: match)]);

        var cut = Render(message);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-approve] input[type=checkbox]").HasAttribute("disabled"), Is.True);
            Assert.That(cut.Find("[data-inbox-approve-blocked]").TextContent, Does.Contain("Adresa odesílatele není e-mail rodiče této přihlášky"));
        });
    }

    [Test]
    public void ApproveAtOnce_IsOff_WhenTheCheckOfTheSenderFailed_EvenForTheParentsAddress()
    {
        var message = InboxDetail.Message(m => m.SenderVerification = SenderVerificationStatus.Failed);

        var cut = Render(message);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-approve] input[type=checkbox]").HasAttribute("disabled"), Is.True);
            Assert.That(cut.Find("[data-inbox-approve-blocked]").TextContent, Does.Contain("neprošel ověřením"));
        });
    }

    [Test]
    public void ApproveAtOnce_IsDescribedByItsExplanation()
    {
        var message = InboxDetail.Message(m => m.Suggestions = [InboxDetail.Candidate(match: InboxSenderMatch.None)]);

        var cut = Render(message);

        var hintId = cut.Find("[data-inbox-approve-blocked]").Id;
        Assert.That(cut.Find("[data-inbox-approve] input[type=checkbox]").GetAttribute("aria-describedby"), Is.EqualTo(hintId));
    }

    [Test]
    public void ChoosingAnApplicationTheSenderIsNobodyOf_TakesBackATickedApproval()
    {
        var message = InboxDetail.Message(m => m.Suggestions =
        [
            InboxDetail.Candidate(match: InboxSenderMatch.Parent),
            InboxDetail.Candidate(InboxDetail.OtherApplicationId, "Marie Testová", match: InboxSenderMatch.None),
        ]);
        var cut = Render(message);
        PickDocument(cut, InboxDetail.MedicalDocumentId);
        cut.Find("[data-inbox-approve] input[type=checkbox]").Change(true);
        Assert.That(cut.Find("[data-inbox-dialog-save]").TextContent, Does.Contain("Uložit a schválit"));

        cut.FindAll("[data-inbox-picker-option] input")[1].Change(true);
        PickDocument(cut, InboxDetail.MedicalDocumentId);
        Save(cut);

        Assert.That(_api.DocumentSaves.Single().Request.Approve, Is.False, "what the server would refuse is not sent");
    }

    // ===== Saving =====

    [Test]
    public void Save_SendsTheApplicationTheDocumentAndTheAttachment_AndSaysTheDocumentWaitsForReview()
    {
        var cut = Render();
        PickDocument(cut, InboxDetail.InsuranceDocumentId);

        Save(cut);

        var save = _api.DocumentSaves.Single();
        Assert.Multiple(() =>
        {
            Assert.That(save.AttachmentId, Is.EqualTo(InboxDetail.AttachmentId));
            Assert.That(save.Request.ApplicationId, Is.EqualTo(InboxDetail.ApplicationId));
            Assert.That(save.Request.RequiredDocumentId, Is.EqualTo(InboxDetail.InsuranceDocumentId));
            Assert.That(save.Request.Approve, Is.False);
            Assert.That(_notifications.LastSuccessMessage, Is.EqualTo("Příloha byla uložena, dokument čeká na kontrolu."));
            Assert.That(_saved, Is.EqualTo(1));
        });
    }

    [Test]
    public void Save_WithApproval_SendsIt_AndSaysTheDocumentIsApproved()
    {
        _api.DocumentSaveResult = new SaveInboxAttachmentAsDocumentResponse
        {
            DocumentId = Guid.NewGuid(), ApplicationId = InboxDetail.ApplicationId, Status = ApplicationDocumentStatus.Approved, SenderMatchesApplication = true,
        };
        var cut = Render();
        PickDocument(cut, InboxDetail.MedicalDocumentId);
        cut.Find("[data-inbox-approve] input[type=checkbox]").Change(true);

        Save(cut);

        Assert.Multiple(() =>
        {
            Assert.That(_api.DocumentSaves.Single().Request.Approve, Is.True);
            Assert.That(_notifications.LastSuccessMessage, Is.EqualTo("Příloha byla uložena a dokument schválen."));
        });
    }

    [Test]
    public void Save_PassesOnTheWarningOfTheServer()
    {
        _api.DocumentSaveResult = new SaveInboxAttachmentAsDocumentResponse
        {
            DocumentId = Guid.NewGuid(), ApplicationId = InboxDetail.ApplicationId, Status = ApplicationDocumentStatus.PendingReview,
            Warning = "Adresa odesílatele není e-mail rodiče této přihlášky. Dokument je uložený ke kontrole, zkontrolujte, že patří k dítěti.",
        };
        var cut = Render();
        PickDocument(cut, InboxDetail.MedicalDocumentId);

        Save(cut);

        Assert.That(_notifications.LastWarningMessage, Is.EqualTo("Adresa odesílatele není e-mail rodiče této přihlášky. Dokument je uložený ke kontrole, zkontrolujte, že patří k dítěti."));
    }

    [Test]
    public void Save_WithoutAnApplication_AsksForOne_AndCallsNothing()
    {
        var cut = Render(Unassigned(TwoApplicationsOfTheSender));

        Save(cut);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-picker-required]").TextContent, Is.EqualTo("Vyberte přihlášku."));
            Assert.That(_api.DocumentSaves, Is.Empty);
            Assert.That(_saved, Is.EqualTo(0));
        });
    }

    [Test]
    public void Save_WithoutADocument_AsksForOneAtTheField()
    {
        var cut = Render();

        Save(cut);

        var field = cut.Find("[data-inbox-document-select]");
        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-document-error]").TextContent, Is.EqualTo("Vyberte dokument."));
            Assert.That(field.GetAttribute("aria-invalid"), Is.EqualTo("true"));
            Assert.That(field.GetAttribute("aria-describedby"), Is.EqualTo(cut.Find("[data-inbox-document-error]").Id));
            Assert.That(_api.DocumentSaves, Is.Empty);
        });
    }

    [Test]
    public void Save_RefusedWith400_ShowsTheServersReasonAtTheDocumentField()
    {
        _api.DocumentSaveError = ApiErrorResponses.ServiceError(400, "Soubor tohoto typu dokument nepřijímá.");
        var cut = Render();
        PickDocument(cut, InboxDetail.MedicalDocumentId);

        Save(cut);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-document-error]").TextContent, Is.EqualTo("Soubor tohoto typu dokument nepřijímá."));
            Assert.That(cut.Find("[data-inbox-document-select]").GetAttribute("aria-invalid"), Is.EqualTo("true"));
            Assert.That(cut.FindAll("[data-inbox-save-error]"), Is.Empty);
            Assert.That(_saved, Is.EqualTo(0));
        });
    }

    // 409 is not declared in the contract, so the client throws the plain exception: its message is in the body.
    [Test]
    public void Save_RefusedWith409_ShowsTheServersReasonAtTheDocumentField()
    {
        _api.DocumentSaveError = InboxDetail.Plain(409, "Dokument už je schválený.");
        var cut = Render();
        PickDocument(cut, InboxDetail.MedicalDocumentId);

        Save(cut);

        Assert.That(cut.Find("[data-inbox-document-error]").TextContent, Is.EqualTo("Dokument už je schválený."));
    }

    [Test]
    public void Save_ThatFailsOtherwise_ShowsAnAlertInTheDialog_AndTheDocumentFieldStaysClean()
    {
        _api.DocumentSaveError = new HttpRequestException("offline");
        var cut = Render();
        PickDocument(cut, InboxDetail.MedicalDocumentId);

        Save(cut);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-save-error]").TextContent, Does.Contain("Nepodařilo se připojit k serveru."));
            Assert.That(cut.FindAll("[data-inbox-document-error]"), Is.Empty);
            Assert.That(cut.Find("[data-inbox-dialog-save]").HasAttribute("disabled"), Is.False, "the organizer can try again");
        });
    }

    [Test]
    public void ChangingTheApplication_LoadsItsDocuments_AndForgetsTheChosenOne()
    {
        var message = InboxDetail.Message(m => m.Suggestions =
        [
            InboxDetail.Candidate(match: InboxSenderMatch.Parent),
            InboxDetail.Candidate(InboxDetail.OtherApplicationId, "Marie Testová", match: InboxSenderMatch.Parent),
        ]);
        var cut = Render(message);
        PickDocument(cut, InboxDetail.MedicalDocumentId);

        cut.FindAll("[data-inbox-picker-option] input")[1].Change(true);

        Assert.Multiple(() =>
        {
            Assert.That(_api.UploadedDocumentRequests, Is.EqualTo(new[] { InboxDetail.ApplicationId, InboxDetail.OtherApplicationId }));
            Assert.That(cut.Find("[data-inbox-document-select]").GetAttribute("value"), Is.Empty, "a document of the other application is to be chosen again");
        });
    }

    [Test]
    public void Cancel_AsksTheOwnerToClose()
    {
        var cut = Render();

        cut.Find("[data-inbox-dialog-cancel]").Click();

        Assert.That(_closed, Is.EqualTo(1));
    }

    [Test]
    public void AnotherAttachment_StartsTheDialogOver()
    {
        var cut = Render();
        PickDocument(cut, InboxDetail.MedicalDocumentId);
        Save(cut);
        Assert.That(_api.DocumentSaves, Has.Count.EqualTo(1));

        var other = InboxDetail.Attachment(Guid.NewGuid(), "pojistka.pdf");
        cut.Render(p => p.Add(x => x.Attachment, other));

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-save-document]").TextContent, Does.Contain("pojistka.pdf"));
            Assert.That(cut.Find("[data-inbox-document-select]").GetAttribute("value"), Is.Empty);
        });
    }

    [Test]
    public void WithoutAnAttachment_TheDialogIsClosed()
    {
        var cut = _ctx.Render<InboxSaveDocumentDialog>(p => p
            .Add(x => x.OrganizerId, InboxDetail.OrganizerId)
            .Add(x => x.Message, InboxDetail.Message()));

        Assert.That(cut.FindAll("[data-inbox-save-document]"), Is.Empty);
    }

    // ---- the issue date of a type that asks for it (D-138) ----

    private void MedicalNeedsAnIssueDate() => _api.RequiredDocuments =
    [
        new() { Id = InboxDetail.MedicalDocumentId, CampId = InboxDetail.CampId, Name = "Potvrzení od lékaře", RequiresIssueDate = true, ValidityMonths = 12 },
        new() { Id = InboxDetail.InsuranceDocumentId, CampId = InboxDetail.CampId, Name = "Kopie pojistné karty" },
    ];

    [Test]
    public void ATypeThatAsksForTheDate_ShowsTheDateField_AndOnlyForThatType()
    {
        MedicalNeedsAnIssueDate();
        var cut = Render();

        PickDocument(cut, InboxDetail.InsuranceDocumentId);
        Assert.That(cut.FindAll("[data-inbox-issue-date]"), Is.Empty);

        PickDocument(cut, InboxDetail.MedicalDocumentId);
        Assert.That(cut.FindAll("[data-inbox-issue-date]"), Has.Count.EqualTo(1));
    }

    [Test]
    public void Save_WithTheDate_SendsItAsThePlainDay()
    {
        MedicalNeedsAnIssueDate();
        var cut = Render();
        PickDocument(cut, InboxDetail.MedicalDocumentId);
        cut.Find("[data-inbox-issue-date] input[type='date']").Change("2026-02-01");

        Save(cut);

        var request = _api.DocumentSaves.Single().Request;
        Assert.Multiple(() =>
        {
            Assert.That(request.IssuedOn, Is.EqualTo(new DateTime(2026, 2, 1)));
            Assert.That(request.IssuedOn!.Value.Kind, Is.EqualTo(DateTimeKind.Unspecified), "a calendar day, not an instant");
        });
    }

    [Test]
    public void Save_WithoutTheDate_GoesToTheReview_WhereTheOrganizerFillsItIn()
    {
        MedicalNeedsAnIssueDate();
        var cut = Render();
        PickDocument(cut, InboxDetail.MedicalDocumentId);

        Save(cut);

        Assert.That(_api.DocumentSaves.Single().Request.IssuedOn, Is.Null);
        Assert.That(_saved, Is.EqualTo(1));
    }

    [Test]
    public void ApprovingAtOnce_WithoutTheDate_IsRefusedInTheDialog_AndNothingIsSaved()
    {
        MedicalNeedsAnIssueDate();
        var cut = Render();
        PickDocument(cut, InboxDetail.MedicalDocumentId);
        cut.Find("[data-inbox-approve] input[type=checkbox]").Change(true);

        Save(cut);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-issue-date]").TextContent, Does.Contain("Pro schválení rovnou zadejte datum vystavení."));
            Assert.That(_api.DocumentSaves, Is.Empty);
            Assert.That(_saved, Is.EqualTo(0));
        });
    }

    [Test]
    public void ADocumentWhoseValidityEndsBeforeTheEvent_TakesANewFile_LikeARejectedOne()
    {
        MedicalNeedsAnIssueDate();
        _api.UploadedDocuments =
        [
            new() { Id = Guid.NewGuid(), RequiredDocumentId = InboxDetail.MedicalDocumentId, Status = ApplicationDocumentStatus.PendingReview, Validity = DocumentValidityState.Expired },
        ];

        var cut = Render();

        var option = cut.FindAll("[data-inbox-document-select] option").Single(o => o.TextContent.Contains("Potvrzení od lékaře"));
        Assert.That(option.HasAttribute("disabled"), Is.False);
    }

    [Test]
    public void AnExpiredDocumentAcceptedAnyway_DoesNotTakeANewFile()
    {
        MedicalNeedsAnIssueDate();
        _api.UploadedDocuments =
        [
            new()
            {
                Id = Guid.NewGuid(), RequiredDocumentId = InboxDetail.MedicalDocumentId, Status = ApplicationDocumentStatus.Approved,
                Validity = DocumentValidityState.Expired, ValidityAcceptedAnyway = true,
            },
        ];

        var cut = Render();

        var option = cut.FindAll("[data-inbox-document-select] option").Single(o => o.TextContent.Contains("Potvrzení od lékaře"));
        Assert.That(option.HasAttribute("disabled"), Is.True);
    }

}

/// <summary>"Uložit do Dalších souborů...": an attachment goes among the other files of an application, with a note (D-098, D-101).</summary>
[TestFixture]
public class InboxSaveFileDialogTests
{
    private BunitContext _ctx = null!;
    private InboxDetailApiClient _api = null!;
    private FakeNotificationService _notifications = null!;
    private int _closed;
    private int _saved;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _api = new InboxDetailApiClient();
        _notifications = new FakeNotificationService();
        _closed = 0;
        _saved = 0;
        _ctx.Services.AddSingleton<ITabormatApiClient>(_api);
        _ctx.Services.AddSingleton<INotificationService>(_notifications);
        _ctx.Services.AddSingleton<TimeProvider>(TimeProvider.System);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<InboxSaveFileDialog> Render(InboxMessageDetailResponse? message = null) =>
        _ctx.Render<InboxSaveFileDialog>(p => p
            .Add(x => x.OrganizerId, InboxDetail.OrganizerId)
            .Add(x => x.Message, message ?? InboxDetail.Message())
            .Add(x => x.Attachment, InboxDetail.Attachment())
            .Add(x => x.OnClose, EventCallback.Factory.Create(this, () => _closed++))
            .Add(x => x.OnSaved, EventCallback.Factory.Create(this, () => _saved++)));

    private static void Save(IRenderedComponent<InboxSaveFileDialog> cut) => cut.Find("[data-inbox-dialog-save]").Click();

    [Test]
    public void Opens_WithTheApplicationTheMessageIsAssignedTo()
    {
        var cut = Render();

        Assert.That(cut.Find("[data-inbox-picker-option] input").HasAttribute("checked"), Is.True);
    }

    [Test]
    public void Save_SendsTheApplicationAndTheNote_ThenToastsAndTellsTheOwner()
    {
        var cut = Render();
        cut.Find("textarea").Input("  Potvrzení z 1. 12.  ");

        Save(cut);

        var save = _api.FileSaves.Single();
        Assert.Multiple(() =>
        {
            Assert.That(save.AttachmentId, Is.EqualTo(InboxDetail.AttachmentId));
            Assert.That(save.Request.ApplicationId, Is.EqualTo(InboxDetail.ApplicationId));
            Assert.That(save.Request.Note, Is.EqualTo("Potvrzení z 1. 12."));
            Assert.That(_notifications.LastSuccessMessage, Is.EqualTo("Příloha byla uložena mezi další soubory přihlášky."));
            Assert.That(_saved, Is.EqualTo(1));
        });
    }

    [Test]
    public void Save_WithoutANote_SendsNone()
    {
        var cut = Render();

        Save(cut);

        Assert.That(_api.FileSaves.Single().Request.Note, Is.Null);
    }

    [Test]
    public void TheNote_IsLimitedToWhatTheServerTakes()
    {
        var cut = Render();

        Assert.That(cut.Find("textarea").GetAttribute("maxlength"), Is.EqualTo("500"));
    }

    // B-294 (D-103): the only application of the sender is the start of an unassigned message; with two the organizer chooses.
    [Test]
    public void Opens_ForAnUnassignedMessage_WithTheOnlyApplicationOfTheSender_Chosen()
    {
        var cut = Render(InboxDetail.Message(m =>
        {
            m.ApplicationId = null;
            m.CampId = null;
        }));

        Assert.That(cut.Find("[data-inbox-picker-option] input").HasAttribute("checked"), Is.True);
    }

    [Test]
    public void Opens_ForAnUnassignedMessage_WithTwoApplicationsOfTheSender_ChoosingNone()
    {
        var cut = Render(InboxDetail.Message(m =>
        {
            m.ApplicationId = null;
            m.CampId = null;
            m.Suggestions = [InboxDetail.Candidate(), InboxDetail.Candidate(InboxDetail.OtherApplicationId, "Eva Druhá")];
        }));

        Assert.That(cut.FindAll("[data-inbox-picker-option] input").Any(i => i.HasAttribute("checked")), Is.False);
    }

    [Test]
    public void Save_WithoutAnApplication_AsksForOne_AndCallsNothing()
    {
        var cut = Render(InboxDetail.Message(m =>
        {
            m.ApplicationId = null;
            m.CampId = null;
            m.Suggestions = [InboxDetail.Candidate(), InboxDetail.Candidate(InboxDetail.OtherApplicationId, "Eva Druhá")];
        }));

        Save(cut);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-picker-required]").TextContent, Is.EqualTo("Vyberte přihlášku."));
            Assert.That(_api.FileSaves, Is.Empty);
        });
    }

    [Test]
    public void Save_RefusedByTheServer_ShowsItsReasonInTheDialog()
    {
        _api.FileSaveError = ApiErrorResponses.ServiceError(422, "Obsah souboru neodpovídá jeho typu.");
        var cut = Render();

        Save(cut);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-inbox-save-error]").TextContent, Does.Contain("Obsah souboru neodpovídá jeho typu."));
            Assert.That(_saved, Is.EqualTo(0));
            Assert.That(_notifications.SuccessMessages, Is.Empty);
        });
    }

    [Test]
    public void Cancel_AsksTheOwnerToClose()
    {
        var cut = Render();

        cut.Find("[data-inbox-dialog-cancel]").Click();

        Assert.That(_closed, Is.EqualTo(1));
    }
}
