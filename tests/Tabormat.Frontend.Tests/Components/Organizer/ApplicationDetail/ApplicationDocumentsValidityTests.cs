using AngleSharp.Dom;
using Bunit;
using NUnit.Framework;
using Tabormat.Frontend.Tests.Components.Organizer.ApplicationDetail;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using ApplicationDetailPage = Tabormat.Frontend.Pages.Organizer.ApplicationDetail;

namespace Tabormat.Frontend.Tests.Components.Organizer.ApplicationDetail;

/// <summary>
/// What the organizer sees and does with the validity of an uploaded document in the documents tab (D-138): the badge, the date he fills in, and the approval of an invalid
/// document that is an explicit, labelled act ("Přijmout i tak") and never a side effect of the plain "Schválit".
/// </summary>
[TestFixture]
public class ApplicationDocumentsValidityTests : ApplicationDetailTestBase
{
    private Guid _documentId;

    private static ApplicationDocumentListItemResponse Document(
        Guid id, ApplicationDocumentStatus status = ApplicationDocumentStatus.PendingReview, DocumentValidityState validity = DocumentValidityState.NotApplicable,
        bool requiresIssueDate = false, DateTime? issuedOn = null, bool acceptedAnyway = false) => new()
    {
        Id = id,
        RequiredDocumentId = Guid.NewGuid(),
        RequiredDocumentName = "Potvrzení od lékaře",
        FileName = "lekar.pdf",
        FileSize = 1024,
        ContentType = "application/pdf",
        Status = status,
        UploadedAt = new DateTime(2025, 6, 15),
        Validity = validity,
        RequiresIssueDate = requiresIssueDate,
        IssuedOn = issuedOn,
        ValidUntil = issuedOn?.AddYears(1),
        ValidityDetail = validity == DocumentValidityState.Expired ? "Platnost končí 1. 4. 2026, před koncem akce (20. 4. 2026)." : null,
        ValidityAcceptedAnyway = acceptedAnyway,
    };

    private IRenderedComponent<ApplicationDetailPage> OpenTab(ApplicationDocumentListItemResponse document)
    {
        _documentId = document.Id;
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse> { document };
        var cut = Render();
        cut.FindAll("button").First(b => b.TextContent.Contains("Dokumenty")).Click();
        return cut;
    }

    private static IElement Modal(IRenderedComponent<ApplicationDetailPage> cut) => cut.Find("[data-approve-document-dialog]");

    [Test]
    public void AnExpiredDocument_ShowsTheInvalidBadge_AndTheReasonWhy()
    {
        var cut = OpenTab(Document(Guid.NewGuid(), validity: DocumentValidityState.Expired, requiresIssueDate: true, issuedOn: new DateTime(2025, 4, 1)));

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-document-validity='expired']").TextContent.Trim(), Is.EqualTo("Neplatný"));
            Assert.That(cut.Find("[data-document-validity-detail]").TextContent, Does.Contain("Platnost končí 1. 4. 2026, před koncem akce (20. 4. 2026)."));
            Assert.That(cut.Find("[data-document-issued-on]").TextContent.Trim(), Is.EqualTo("Vystaveno 01.04.2025, platí do 01.04.2026"));
        });
    }

    [Test]
    public void ADocumentWithoutTheDateTheTypeAsksFor_SaysSo_AndOffersToEnterIt()
    {
        var cut = OpenTab(Document(Guid.NewGuid(), validity: DocumentValidityState.DateMissing, requiresIssueDate: true));

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-document-validity='date-missing']").TextContent.Trim(), Is.EqualTo("Chybí datum vystavení"));
            Assert.That(cut.Find("[data-edit-issue-date]").TextContent, Does.Contain("Zadat datum"));
        });
    }

    [Test]
    public void ADocumentAcceptedAnyway_KeepsTheLabel_ForeverAfter()
    {
        var cut = OpenTab(Document(
            Guid.NewGuid(), ApplicationDocumentStatus.Approved, DocumentValidityState.Expired, requiresIssueDate: true, issuedOn: new DateTime(2025, 4, 1), acceptedAnyway: true));

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-document-validity='accepted-anyway']").TextContent.Trim(), Is.EqualTo("Přijato i přes platnost"));
            Assert.That(cut.FindAll("[data-document-validity='expired']"), Is.Empty, "it is not shown as invalid once the organizer accepted it");
        });
    }

    [Test]
    public void ADocumentOfATypeWithoutAnyValidity_ShowsNoBadgeAndNoDateButton()
    {
        var cut = OpenTab(Document(Guid.NewGuid()));

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-document-validity]"), Is.Empty);
            Assert.That(cut.FindAll("[data-edit-issue-date]"), Is.Empty);
            Assert.That(cut.FindAll("[data-document-issued-on]"), Is.Empty);
        });
    }

    [Test]
    public void APlainApproval_OfAValidDocument_SendsNoAcceptInvalid_AndOpensNoDialog()
    {
        var cut = OpenTab(Document(Guid.NewGuid(), validity: DocumentValidityState.Valid, requiresIssueDate: true, issuedOn: new DateTime(2026, 4, 1)));

        cut.Find("button[title='Schválit']").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-approve-document-dialog]"), Is.Empty);
            Assert.That(_apiClient.LastReviewRequest?.NewStatus, Is.EqualTo(ApplicationDocumentStatus.Approved));
            Assert.That(_apiClient.LastReviewRequest?.AcceptInvalid, Is.False);
        });
    }

    [Test]
    public void ApprovingAnExpiredDocument_AsksFirst_AndNothingIsSentUntilTheOrganizerAcceptsItAnyway()
    {
        var cut = OpenTab(Document(Guid.NewGuid(), validity: DocumentValidityState.Expired, requiresIssueDate: true, issuedOn: new DateTime(2025, 4, 1)));

        cut.Find("button[title='Schválit']").Click();

        Assert.Multiple(() =>
        {
            Assert.That(Modal(cut).TextContent, Does.Contain("Dokument je neplatný."));
            Assert.That(Modal(cut).TextContent, Does.Contain("Platnost končí 1. 4. 2026, před koncem akce (20. 4. 2026)."));
            Assert.That(_apiClient.LastReviewRequest, Is.Null, "opening the dialog is not an approval");
        });

        cut.Find("[data-approve-anyway]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.LastReviewDocumentId, Is.EqualTo(_documentId));
            Assert.That(_apiClient.LastReviewRequest?.NewStatus, Is.EqualTo(ApplicationDocumentStatus.Approved));
            Assert.That(_apiClient.LastReviewRequest?.AcceptInvalid, Is.True, "the explicit act is what the server records");
            Assert.That(cut.FindAll("[data-approve-document-dialog]"), Is.Empty);
        });
    }

    [Test]
    public void CancellingTheDialog_ApprovesNothing()
    {
        var cut = OpenTab(Document(Guid.NewGuid(), validity: DocumentValidityState.Expired, requiresIssueDate: true, issuedOn: new DateTime(2025, 4, 1)));
        cut.Find("button[title='Schválit']").Click();

        cut.FindAll("button").First(b => b.TextContent.Trim() == "Zrušit").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-approve-document-dialog]"), Is.Empty);
            Assert.That(_apiClient.LastReviewRequest, Is.Null);
        });
    }

    [Test]
    public void ApprovingADocumentWithoutTheDate_AsksForTheDateFirst_AndAValidDateContinuesToAPlainApproval()
    {
        var id = Guid.NewGuid();
        _apiClient.IssuedOnResult = d =>
        {
            d.IssuedOn = new DateTime(2026, 2, 1);
            d.Validity = DocumentValidityState.Valid;
            d.ValidUntil = new DateTime(2027, 2, 1);
            return d;
        };
        var cut = OpenTab(Document(id, validity: DocumentValidityState.DateMissing, requiresIssueDate: true));

        cut.Find("button[title='Schválit']").Click();
        Assert.That(cut.Find("[data-approve-save-date]").GetAttribute("disabled"), Is.Not.Null, "no date, nothing to save");
        Assert.That(_apiClient.LastReviewRequest, Is.Null);

        cut.Find("[data-approve-document-dialog] input[type='date']").Change("2026-02-01");
        cut.Find("[data-approve-save-date]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.LastIssuedOnRequest!.IssuedOn, Is.EqualTo(new DateTime(2026, 2, 1)));
            Assert.That(_apiClient.LastIssuedOnRequest.IssuedOn!.Value.Kind, Is.EqualTo(DateTimeKind.Unspecified), "a calendar day, not an instant");
            Assert.That(_apiClient.LastReviewRequest?.NewStatus, Is.EqualTo(ApplicationDocumentStatus.Approved));
            Assert.That(_apiClient.LastReviewRequest?.AcceptInvalid, Is.False, "a valid document needs no explicit acceptance");
            Assert.That(cut.FindAll("[data-approve-document-dialog]"), Is.Empty);
        });
    }

    [Test]
    public void ADateThatMakesTheDocumentExpired_DoesNotApproveIt_ItAsksForTheExplicitAcceptanceInstead()
    {
        _apiClient.IssuedOnResult = d =>
        {
            d.IssuedOn = new DateTime(2025, 4, 1);
            d.Validity = DocumentValidityState.Expired;
            d.ValidUntil = new DateTime(2026, 4, 1);
            d.ValidityDetail = "Platnost končí 1. 4. 2026, před koncem akce (20. 4. 2026).";
            return d;
        };
        var cut = OpenTab(Document(Guid.NewGuid(), validity: DocumentValidityState.DateMissing, requiresIssueDate: true));
        cut.Find("button[title='Schválit']").Click();
        cut.Find("[data-approve-document-dialog] input[type='date']").Change("2025-04-01");

        cut.Find("[data-approve-save-date]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.LastReviewRequest, Is.Null, "entering the date never approves an invalid document by itself");
            Assert.That(Modal(cut).TextContent, Does.Contain("Dokument je neplatný."));
            Assert.That(cut.FindAll("[data-approve-anyway]"), Has.Count.EqualTo(1));
        });
    }

    [Test]
    public void EditingTheDateOfAnUploadedDocument_OnlySavesIt_WithoutApproving()
    {
        var cut = OpenTab(Document(Guid.NewGuid(), validity: DocumentValidityState.DateMissing, requiresIssueDate: true));

        cut.Find("[data-edit-issue-date]").Click();
        cut.Find("[data-approve-document-dialog] input[type='date']").Change("2026-02-01");
        cut.Find("[data-approve-save-date]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.LastIssuedOnRequest!.IssuedOn, Is.EqualTo(new DateTime(2026, 2, 1)));
            Assert.That(_apiClient.LastReviewRequest, Is.Null);
            Assert.That(cut.FindAll("[data-approve-document-dialog]"), Is.Empty);
            Assert.That(cut.Find("[data-document-issued-on]").TextContent, Does.Contain("Vystaveno 01.02.2026"));
        });
    }

    [Test]
    public void ARefusedDate_IsShownInTheDialog_AndTheDialogStaysOpen()
    {
        _apiClient.IssuedOnException = new InvalidOperationException("Datum vystavení nemůže být v budoucnu.");
        var cut = OpenTab(Document(Guid.NewGuid(), validity: DocumentValidityState.DateMissing, requiresIssueDate: true));
        cut.Find("[data-edit-issue-date]").Click();
        cut.Find("[data-approve-document-dialog] input[type='date']").Change("2026-02-01");

        cut.Find("[data-approve-save-date]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-approve-document-dialog]"), Has.Count.EqualTo(1));
            Assert.That(_apiClient.LastReviewRequest, Is.Null);
        });
    }

    [Test]
    public void ARejectedDocument_OffersNoDateButton()
    {
        var cut = OpenTab(Document(Guid.NewGuid(), ApplicationDocumentStatus.Rejected, requiresIssueDate: true));

        Assert.That(cut.FindAll("[data-edit-issue-date]"), Is.Empty, "a rejected document is not edited, the parent uploads a new one");
    }
}
