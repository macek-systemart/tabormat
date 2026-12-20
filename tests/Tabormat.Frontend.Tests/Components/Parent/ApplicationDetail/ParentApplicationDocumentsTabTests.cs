using System.Net;
using System.Net.Http.Headers;
using Bunit;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Forms;
using Tabormat.Frontend.Components.Parent;
using Tabormat.Frontend.Components.Parent.ApplicationDetail;
using Tabormat.Frontend.Pages.Parent;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.Components.Parent.ApplicationDetail;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using ApplicationDetailPage = Tabormat.Frontend.Pages.Parent.ApplicationDetail;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Components.Parent.ApplicationDetail;

/// <summary>Dokumenty (ParentApplicationDocumentsTab): states, upload, download.</summary>
[TestFixture]
public class ParentApplicationDocumentsTabTests : ParentApplicationDetailTestBase
{
    [Test]
    public void DocumentsTab_ShowsUploadForMissingDocument_WhenPendingCompletion()
    {
        _apiClient.ApplicationResult = CreateApplication(status: ApplicationStatus.PendingCompletion);
        _apiClient.DocumentsResult = [];
        var cut = Render();

        cut.FindAll("button[role='tab']").First(tab => tab.TextContent.Contains("Dokumenty")).Click();

        cut.WaitForAssertion(() =>
        {
            Assert.That(cut.FindAll("[data-upload-required-document-id]").Count, Is.EqualTo(1));
            Assert.That(cut.Markup, Does.Contain("Nahrát dokument"));
        });
    }

    [Test]
    public void DocumentsTab_OffersCameraOnlyForImagesAndUploadsToTheNamedDocument()
    {
        var pdf = CreateRequiredDocument(Guid.NewGuid(), "Podepsané PDF");
        pdf.AllowedFileTypes = ["pdf"];
        _apiClient.RequiredDocumentsResult = [pdf, CreateRequiredDocument()];
        var cut = RenderDocumentsTabForUpload();

        Assert.That(cut.FindAll("input[capture]"), Has.Count.EqualTo(1));
        Assert.That(cut.Find("input[capture]").GetAttribute("aria-label"), Is.EqualTo("Vyfotit dokument: Potvrzení lékaře"));
        Assert.That(cut.Find($"[data-required-document-id='{pdf.Id}'] [data-dropzone-input]").GetAttribute("aria-label"), Is.EqualTo("Vybrat soubor: Podepsané PDF"));
        BrowserFiles.SelectInto(cut, "input[capture]", new FakeBrowserFile("snimek.jpg", "image/jpeg", 100));
        Assert.That(_apiClient.LastRequiredDocumentId, Is.EqualTo(RequiredDocumentId));
        Assert.That(cut.FindAll("input[capture]"), Is.Empty, "the latest document now awaits review");
    }

    [Test]
    public void DocumentsTab_ShowsReuploadForRejectedDocument_WhenPendingCompletion()
    {
        _apiClient.ApplicationResult = CreateApplication(status: ApplicationStatus.PendingCompletion);
        _apiClient.DocumentsResult = [CreateDocument(status: ApplicationDocumentStatus.Rejected)];
        var cut = Render();

        cut.FindAll("button[role='tab']").First(tab => tab.TextContent.Contains("Dokumenty")).Click();

        cut.WaitForAssertion(() =>
        {
            Assert.That(cut.FindAll("[data-upload-required-document-id]").Count, Is.EqualTo(1));
            Assert.That(cut.Markup, Does.Contain("Nahrát znovu"));
            Assert.That(cut.Markup, Does.Contain("Prosím nahrajte čitelnější verzi."));
        });
        // One state per document: a rejected upload is "Zamítnuto" (and counts as not uploaded), never also "Nenahrán".
        var article = cut.Find("[data-tab-content='documents'] article");
        Assert.That(article.QuerySelector("[data-doc-not-uploaded]")!.TextContent.Trim(), Is.EqualTo("Zamítnuto"));
        Assert.That(article.TextContent, Does.Not.Contain("Nenahrán"));
        Assert.That(System.Text.RegularExpressions.Regex.Matches(article.TextContent, "Zamítnuto").Count, Is.EqualTo(1));
    }

    [Test]
    public void DocumentsTab_RequiredDocumentsComeFirst()
    {
        var optionalId = Guid.NewGuid();
        var optional = CreateRequiredDocument(id: optionalId, name: "A – volitelná kopie");
        optional.SubmissionRequired = false;
        _apiClient.RequiredDocumentsResult = [optional, CreateRequiredDocument(name: "Z – povinné potvrzení")];
        _apiClient.DocumentsResult = [];
        var cut = Render();

        cut.FindAll("button[role='tab']").First(tab => tab.TextContent.Contains("Dokumenty")).Click();

        var order = cut.FindAll("[data-tab-content='documents'] article").Select(a => a.GetAttribute("data-required-document-id")).ToList();
        Assert.That(order, Is.EqualTo(new[] { RequiredDocumentId.ToString(), optionalId.ToString() }));
    }

    [TestCase(ApplicationStatus.Rejected)]
    [TestCase(ApplicationStatus.Cancelled)]
    public void DocumentsTab_HidesUpload_WhenStatusIsNotUploadable(ApplicationStatus status)
    {
        _apiClient.ApplicationResult = CreateApplication(status: status);
        _apiClient.DocumentsResult = [];
        var cut = Render();

        cut.FindAll("button[role='tab']").First(tab => tab.TextContent.Contains("Dokumenty")).Click();

        cut.WaitForAssertion(() =>
        {
            Assert.That(cut.FindAll("[data-upload-required-document-id]").Count, Is.EqualTo(0));
        });
    }

    [Test]
    public void DocumentsTab_ShowsLoadError()
    {
        _apiClient.DocumentsException = new ApiException("Error", 500, "", null!, null!);
        var cut = Render();

        cut.FindAll("button[role='tab']").First(tab => tab.TextContent.Contains("Dokumenty")).Click();

        cut.WaitForAssertion(() =>
        {
            Assert.That(cut.Markup, Does.Contain("Nepodařilo se načíst dokumenty přihlášky."));
        });
    }

    [Test]
    public void DocumentsTab_DownloadButton_RendersForUploadedDocument()
    {
        var cut = Render();

        cut.FindAll("button[role='tab']").First(tab => tab.TextContent.Contains("Dokumenty")).Click();

        cut.WaitForAssertion(() =>
        {
            var downloadBtn = cut.Find("[data-download-document]");
            Assert.That(downloadBtn.TagName, Is.EqualTo("BUTTON").IgnoreCase);
            Assert.That(downloadBtn.TextContent, Does.Contain("Stáhnout"));
        });
    }

    [Test]
    public async Task DocumentsTab_DownloadButton_CallsFileDownloadService()
    {
        var cut = Render();

        cut.FindAll("button[role='tab']").First(tab => tab.TextContent.Contains("Dokumenty")).Click();

        cut.WaitForAssertion(() => cut.Find("[data-download-document]"));

        await cut.Find("[data-download-document]").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        cut.WaitForAssertion(() =>
        {
            Assert.That(_fileDownloadService.LastUrl, Is.EqualTo($"api/Applications/{TestApplicationId}/documents/{UploadedDocumentId}/file"));
            Assert.That(_fileDownloadService.LastFallbackFileName, Is.EqualTo("potvrzeni.pdf"));
        });
    }

    [Test]
    public async Task DocumentsTab_DownloadButton_ShowsErrorOnFailure()
    {
        _fileDownloadService.ShouldThrow = new HttpRequestException("Connection refused");
        var cut = Render();

        cut.FindAll("button[role='tab']").First(tab => tab.TextContent.Contains("Dokumenty")).Click();

        cut.WaitForAssertion(() => cut.Find("[data-download-document]"));

        await cut.Find("[data-download-document]").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        cut.WaitForAssertion(() =>
        {
            Assert.That(_notificationService.LastErrorMessage, Is.EqualTo("Nepodařilo se připojit k serveru."));
        });
    }

    [TestCase(true)]
    [TestCase(false)]
    public void DraftDocuments_UseTheLinkedProfileForBothActions(bool linked)
    {
        var profile = Guid.NewGuid();
        var application = CreateApplication(status: ApplicationStatus.New);
        application.SubmittedAt = null;
        application.DraftProfileId = linked ? profile : null;
        _apiClient.ApplicationResult = application;
        _apiClient.DocumentsResult = [];
        _apiClient.ReusableResult = [CreateOffer()];
        var cut = Render();
        cut.FindAll("button[role='tab']").First(tab => tab.TextContent.Contains("Dokumenty")).Click();
        cut.Find("[data-use-reusable-document]").Click();
        Assert.That(_apiClient.LastReuseDraftProfileId, Is.EqualTo(linked ? profile : null));
        Assert.That(_apiClient.LastReuseDraftOnly, Is.True);

        _apiClient.DocumentsResult = [];
        var upload = Render();
        upload.FindAll("button[role='tab']").First(tab => tab.TextContent.Contains("Dokumenty")).Click();
        BrowserFiles.Select(upload, $"[data-upload-required-document-id='{RequiredDocumentId}']", new FakeBrowserFile("potvrzeni.pdf", "application/pdf", 1024));
        Assert.That(_apiClient.LastUploadDraftProfileId, Is.EqualTo(linked ? profile : null));
        Assert.That(_apiClient.LastUploadDraftOnly, Is.True);
    }

    [Test]
    public void SubmittedDocuments_DoNotUseDraftOnly()
    {
        _apiClient.ReusableResult = [CreateOffer()];
        var reuse = RenderDocumentsTabForUpload();
        reuse.Find("[data-use-reusable-document]").Click();
        Assert.That(_apiClient.LastReuseDraftOnly, Is.False);

        var upload = RenderDocumentsTabForUpload();
        BrowserFiles.Select(upload, $"[data-upload-required-document-id='{RequiredDocumentId}']", new FakeBrowserFile("potvrzeni.pdf", "application/pdf", 1024));
        Assert.That(_apiClient.LastUploadDraftOnly, Is.False);
    }

    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public async Task Transfers_AreSerializedAcrossDocuments(bool firstReuse, bool secondReuse)
    {
        var secondId = Guid.NewGuid();
        var required = new[] { CreateRequiredDocument(name: "A"), CreateRequiredDocument(secondId, "B") };
        _apiClient.ReusableResult = [CreateOffer(), CreateOffer(secondId)];
        _apiClient.DocumentTransferGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cut = _ctx.Render<ParentApplicationDocumentsTab>(p => p
            .Add(x => x.ApplicationId, TestApplicationId)
            .Add(x => x.Application, CreateApplication())
            .Add(x => x.RequiredDocuments, required));
        var uploads = cut.FindComponents<FileUpload>().ToArray();
        var offers = cut.FindComponents<ReusableDocumentOffer>().ToArray();

        var secondFile = new FakeBrowserFile("druhy.pdf", "application/pdf", 1024);
        Task Transfer(int index, bool reuse) => cut.InvokeAsync(() => reuse
            ? offers[index].Instance.OnUse.InvokeAsync(offers[index].Instance.Offer)
            : uploads[index].Instance.OnFilesSelected.InvokeAsync([index == 0 ? new FakeBrowserFile("prvni.pdf", "application/pdf", 1024) : secondFile]));

        var first = Transfer(0, firstReuse);
        cut.WaitForAssertion(() => Assert.That(_apiClient.DocumentTransfers, Has.Count.EqualTo(1)));
        var second = Transfer(1, secondReuse);
        await cut.InvokeAsync(() => Task.CompletedTask);
        Assert.That(_apiClient.DocumentTransfers, Has.Count.EqualTo(1), "the next transfer waits for the first");
        secondFile.Detached = true;
        _apiClient.DocumentTransferGate.SetResult();
        await Task.WhenAll(first, second);
        Assert.That(_apiClient.DocumentTransfers, Is.EqualTo(new[]
        {
            (firstReuse ? "reuse" : "upload", TestApplicationId, RequiredDocumentId),
            (secondReuse ? "reuse" : "upload", TestApplicationId, secondId)
        }));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task QueuedTransfer_DoesNotTargetAnotherApplicationAfterNavigation(bool reuse)
    {
        var secondId = Guid.NewGuid();
        var required = new[] { CreateRequiredDocument(name: "A"), CreateRequiredDocument(secondId, "B") };
        _apiClient.ReusableResult = [CreateOffer(), CreateOffer(secondId)];
        _apiClient.DocumentTransferGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cut = _ctx.Render<ParentApplicationDocumentsTab>(p => p
            .Add(x => x.ApplicationId, TestApplicationId)
            .Add(x => x.Application, CreateApplication())
            .Add(x => x.RequiredDocuments, required));
        var uploads = cut.FindComponents<FileUpload>().ToArray();
        var offer = cut.FindComponents<ReusableDocumentOffer>()[1].Instance;
        var first = cut.InvokeAsync(() => uploads[0].Instance.OnFilesSelected.InvokeAsync([new FakeBrowserFile("prvni.pdf", "application/pdf", 1024)]));
        cut.WaitForAssertion(() => Assert.That(_apiClient.DocumentTransfers, Has.Count.EqualTo(1)));
        var second = cut.InvokeAsync(() => reuse
            ? offer.OnUse.InvokeAsync(offer.Offer)
            : uploads[1].Instance.OnFilesSelected.InvokeAsync([new FakeBrowserFile("druhy.pdf", "application/pdf", 1024)]));
        await cut.InvokeAsync(() => Task.CompletedTask);
        var otherId = Guid.NewGuid();
        var other = CreateApplication();
        other.ApplicationId = otherId;
        cut.Render(p => p.Add(x => x.ApplicationId, otherId).Add(x => x.Application, other));
        _apiClient.DocumentTransferGate.SetResult();
        await Task.WhenAll(first, second);
        Assert.That(_apiClient.DocumentTransfers.Select(t => t.ApplicationId), Does.Not.Contain(otherId));
    }

    [Test]
    public void DocumentUpload_CallsApiAndReloadsDocuments()
    {
        var cut = RenderDocumentsTabForUpload();
        var callsBefore = _apiClient.DocumentsCallCount;

        BrowserFiles.Select(cut, $"[data-upload-required-document-id='{RequiredDocumentId}']",
            new FakeBrowserFile("potvrzeni.pdf", "application/pdf", 1024));

        Assert.That(_apiClient.DocumentUploadCalled, Is.True);
        Assert.That(_apiClient.LastRequiredDocumentId, Is.EqualTo(RequiredDocumentId));
        Assert.That(_apiClient.DocumentsCallCount, Is.EqualTo(callsBefore + 1));
        Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Dokument byl úspěšně nahrán."));
    }

    // The page owns the documents (the header's next step and the history read them): after an upload from this tab
    // the page renders with the reloaded list, so the header stops asking for the document.
    [Test]
    public void DocumentUpload_RefreshesTheNextStepInTheHeader()
    {
        var cut = RenderDocumentsTabForUpload();
        Assert.That(cut.Find("[data-next-step]").TextContent, Does.Contain("„Potvrzení lékaře“"));

        _apiClient.DocumentsResult = [CreateDocument(status: ApplicationDocumentStatus.PendingReview)];
        BrowserFiles.Select(cut, $"[data-upload-required-document-id='{RequiredDocumentId}']",
            new FakeBrowserFile("potvrzeni.pdf", "application/pdf", 1024));

        // B-056: still "completion" (the parent resubmits the application), but it no longer asks for the document.
        Assert.That(cut.Find("[data-next-step]").GetAttribute("data-next-step"), Is.EqualTo("completion"));
        Assert.That(cut.Find("[data-next-step]").TextContent, Does.Not.Contain("„Potvrzení lékaře“"));
        Assert.That(cut.Find($"[data-required-document-id='{RequiredDocumentId}'] [data-doc-uploaded]"), Is.Not.Null);
    }

    // ---- "Použít dokument z {akce}" (D-140) ----

    [Test]
    public void Offer_IsShownOnTheCardOfAMissingDocument_WithTheEventItCameFromAndItsDates()
    {
        _apiClient.ReusableResult = [CreateOffer()];
        var cut = RenderDocumentsTabForUpload();

        var offer = cut.Find($"[data-required-document-id='{RequiredDocumentId}'] [data-reusable-document-offer]");
        Assert.Multiple(() =>
        {
            Assert.That(offer.QuerySelector("[data-use-reusable-document]")!.TextContent.Trim(), Does.Contain("Použít dokument z Zimní tábor"));
            Assert.That(offer.QuerySelector("[data-reusable-file-name]")!.TextContent, Is.EqualTo("posudek-2025.pdf"));
            Assert.That(offer.QuerySelector("[data-reusable-issued-on]")!.TextContent, Does.Contain("Vystaveno 20.11.2025").And.Contain("platí do 20.11.2027"));
            Assert.That(offer.TextContent, Does.Contain("pořadatel ho zkontroluje"));
        });
    }

    [Test]
    public void Offer_IsShownForARejectedDocument_ButNotForOneThatIsUploaded()
    {
        _apiClient.ReusableResult = [CreateOffer()];
        _apiClient.ApplicationResult = CreateApplication(status: ApplicationStatus.PendingCompletion);
        _apiClient.DocumentsResult = [CreateDocument(ApplicationDocumentStatus.Rejected)];
        var cut = Render();
        cut.FindAll("button[role='tab']").First(tab => tab.TextContent.Contains("Dokumenty")).Click();
        Assert.That(cut.FindAll("[data-reusable-document-offer]"), Has.Count.EqualTo(1), "a rejected document counts as missing");

        _apiClient.DocumentsResult = [CreateDocument(ApplicationDocumentStatus.PendingReview)];
        var other = Render();
        other.FindAll("button[role='tab']").First(tab => tab.TextContent.Contains("Dokumenty")).Click();
        Assert.That(other.FindAll("[data-reusable-document-offer]"), Is.Empty, "a document that waits for the review is not offered a replacement");
    }

    [Test]
    public void Using_CopiesTheDocument_ReloadsTheList_AndSaysTheOrganizerWillCheckIt()
    {
        _apiClient.ReusableResult = [CreateOffer()];
        var cut = RenderDocumentsTabForUpload();
        var callsBefore = _apiClient.DocumentsCallCount;

        cut.Find("[data-use-reusable-document]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.Reuses, Is.EqualTo(new[] { (TestApplicationId, RequiredDocumentId, CreateOffer().SourceDocumentId) }));
            Assert.That(_apiClient.DocumentsCallCount, Is.EqualTo(callsBefore + 1));
            Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Dokument byl použit a čeká na kontrolu pořadatelem."));
            Assert.That(cut.FindAll("[data-reusable-document-offer]"), Is.Empty, "the card now has a document");
            Assert.That(cut.Find($"[data-required-document-id='{RequiredDocumentId}'] [data-doc-uploaded]"), Is.Not.Null);
        });
    }

    [Test]
    public void Using_WhenTheServerRefuses_SaysWhyOnTheCard_AndKeepsTheOffer()
    {
        _apiClient.ReusableResult = [CreateOffer()];
        _apiClient.ReuseException = ApiErrorResponses.ServiceError(400, "Dokument patří k jinému dítěti.");
        var cut = RenderDocumentsTabForUpload();

        cut.Find("[data-use-reusable-document]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-reusable-error]").TextContent, Is.EqualTo("Dokument patří k jinému dítěti."));
            Assert.That(cut.FindAll("[data-use-reusable-document]"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll($"[data-upload-required-document-id='{RequiredDocumentId}']"), Has.Count.EqualTo(1), "the upload is still there");
        });
    }

    [Test]
    public void Offers_ThatCannotBeLoaded_LeaveTheUploadWorking()
    {
        _apiClient.ReusableException = new HttpRequestException("down");
        var cut = RenderDocumentsTabForUpload();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-reusable-document-offer]"), Is.Empty);
            Assert.That(cut.FindAll($"[data-upload-required-document-id='{RequiredDocumentId}']"), Has.Count.EqualTo(1));
        });
    }

    [Test]
    public void Offers_AreNotAskedFor_WhenTheApplicationCannotTakeADocument()
    {
        _apiClient.ApplicationResult = CreateApplication(status: ApplicationStatus.Cancelled);
        _apiClient.DocumentsResult = [];
        var cut = Render();
        cut.FindAll("button[role='tab']").First(tab => tab.TextContent.Contains("Dokumenty")).Click();

        Assert.That(_apiClient.ReusableCallCount, Is.Zero);
    }

    // UX review w2: the allowed types and the limit are said once, in the drop zone ("PDF, JPG (max. 20 MB)"), not
    // also as "Typy: pdf, jpg · max. 20 MB" above it.
    [Test]
    public void DocumentCard_SaysTheAllowedTypesOnlyInTheDropZone()
    {
        var cut = RenderDocumentsTabForUpload();

        var card = cut.Find($"[data-required-document-id='{RequiredDocumentId}']");
        Assert.That(card.QuerySelector("[data-upload-hint]")!.TextContent, Does.Contain("PDF, JPG (max. 20 MB)"));
        Assert.That(card.TextContent, Does.Not.Contain("Typy:"));
    }

    // The file picker refuses a type the organizer did not allow (pdf, jpg) and files over 20 MB; nothing is sent.
    [TestCase("program.exe", "application/octet-stream", 1024, "Soubor 'program.exe' má nepodporovaný typ. Povolené: PDF, JPG.")]
    [TestCase("sken.pdf", "application/pdf", 21L * 1024 * 1024, "Soubor 'sken.pdf' překračuje maximální velikost 20 MB.")]
    public void DocumentUpload_InvalidFile_IsRefusedWithoutCallingTheApi(string fileName, string contentType, long size, string expectedError)
    {
        var cut = RenderDocumentsTabForUpload();

        BrowserFiles.Select(cut, $"[data-upload-required-document-id='{RequiredDocumentId}']",
            new FakeBrowserFile(fileName, contentType, size));

        Assert.That(cut.Find($"[data-upload-required-document-id='{RequiredDocumentId}']").TextContent, Does.Contain(expectedError));
        Assert.That(_apiClient.DocumentUploadCalled, Is.False);
    }

    [TestCaseSource(nameof(UploadErrors))]
    public void DocumentUpload_ApiFailure_ShowsErrorAtTheDocument(Exception error, string expectedError)
    {
        _apiClient.DocumentUploadException = error;
        var cut = RenderDocumentsTabForUpload();

        BrowserFiles.Select(cut, $"[data-upload-required-document-id='{RequiredDocumentId}']",
            new FakeBrowserFile("potvrzeni.pdf", "application/pdf", 1024));

        Assert.That(cut.Find($"[data-upload-required-document-id='{RequiredDocumentId}']").TextContent, Does.Contain(expectedError));
        Assert.That(_notificationService.SuccessMessages, Is.Empty);
    }
    // ---- validity of a document (D-138) and where its original is (D-141) ----

    private static RequiredDocumentResponse PosudekWithAValidity()
    {
        var posudek = CreateRequiredDocument();
        posudek.ValidityMonths = 12;
        posudek.RequiresIssueDate = true;
        return posudek;
    }

    private IRenderedComponent<ApplicationDetailPage> RenderDocumentsTab(
        RequiredDocumentResponse? required = null, ApplicationDocumentListItemResponse? document = null, ApplicationStatus status = ApplicationStatus.PendingCompletion)
    {
        _apiClient.ApplicationResult = CreateApplication(status: status);
        _apiClient.RequiredDocumentsResult = [required ?? CreateRequiredDocument()];
        _apiClient.DocumentsResult = document is null ? [] : [document];
        var cut = Render();
        cut.FindAll("button[role='tab']").First(tab => tab.TextContent.Contains("Dokumenty")).Click();
        return cut;
    }

    [Test]
    public void ATypeWithAValidity_AsksForTheDateFirst_AndOffersTheFileOnlyAfterIt()
    {
        var cut = RenderDocumentsTab(PosudekWithAValidity());

        Assert.That(cut.FindAll($"[data-issue-date-required-document-id='{RequiredDocumentId}']").Count, Is.EqualTo(1));
        Assert.That(cut.FindAll("[data-upload-required-document-id]").Count, Is.EqualTo(0), "the date decides whether the document is valid, so it comes before the file");
        Assert.That(cut.Markup, Does.Contain("Platnost počítáme 12 měsíců od data vystavení."));

        cut.Find($"[data-issue-date-required-document-id='{RequiredDocumentId}'] input[type='date']").Change("2026-02-01");

        Assert.That(cut.FindAll($"[data-upload-required-document-id='{RequiredDocumentId}']").Count, Is.EqualTo(1));
    }

    [Test]
    public void TheIssueDate_GoesWithTheUpload_AsThePlainDay_AndIsAskedAgainForTheNextDocument()
    {
        var cut = RenderDocumentsTab(PosudekWithAValidity());
        cut.Find($"[data-issue-date-required-document-id='{RequiredDocumentId}'] input[type='date']").Change("2026-02-01");

        BrowserFiles.Select(cut, $"[data-upload-required-document-id='{RequiredDocumentId}']",
            new FakeBrowserFile("potvrzeni.pdf", "application/pdf", 1024));

        Assert.That(_apiClient.DocumentUploadCalled, Is.True);
        Assert.That(_apiClient.LastIssuedOn, Is.EqualTo(new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero)));
        Assert.That(_apiClient.LastIssuedOn!.Value.ToString("s"), Is.EqualTo("2026-02-01T00:00:00"));
    }

    [Test]
    public void ATypeWithoutAValidity_AsksForNoDate_AndSendsNone()
    {
        var cut = RenderDocumentsTab();

        Assert.That(cut.FindAll("[data-issue-date-required-document-id]").Count, Is.EqualTo(0));
        BrowserFiles.Select(cut, $"[data-upload-required-document-id='{RequiredDocumentId}']",
            new FakeBrowserFile("potvrzeni.pdf", "application/pdf", 1024));

        Assert.That(_apiClient.LastIssuedOn, Is.Null);
    }

    [Test]
    public void AnExpiredDocument_IsInvalid_SaysWhy_AndTheParentUploadsANewerOne()
    {
        var document = CreateDocument(status: ApplicationDocumentStatus.PendingReview);
        document.Validity = DocumentValidityState.Expired;
        document.IssuedOn = new DateTime(2025, 4, 1);
        document.ValidUntil = new DateTime(2026, 4, 1);
        document.ValidityDetail = "Platnost končí 1. 4. 2026, před koncem akce (20. 4. 2026).";
        var cut = RenderDocumentsTab(PosudekWithAValidity(), document);

        var card = cut.Find($"[data-required-document-id='{RequiredDocumentId}']");
        Assert.Multiple(() =>
        {
            Assert.That(card.QuerySelector("[data-doc-invalid]")!.TextContent.Trim(), Is.EqualTo("Neplatný"));
            Assert.That(card.QuerySelector("[data-doc-uploaded]"), Is.Null, "it counts as not uploaded, like a rejected one");
            Assert.That(card.QuerySelector("[data-document-invalid-reason]")!.TextContent, Does.Contain("Platnost končí 1. 4. 2026, před koncem akce (20. 4. 2026)."));
            Assert.That(card.QuerySelector("[data-document-invalid-reason]")!.TextContent, Does.Contain("Nahrajte novější dokument."));
        });
        Assert.That(cut.FindAll("[data-issue-date-required-document-id]").Count, Is.EqualTo(1), "the newer document needs its own date");
    }

    [Test]
    public void AnExpiredDocumentAcceptedAnyway_IsNotUploadedAgain_AndSaysSo()
    {
        var document = CreateDocument(status: ApplicationDocumentStatus.Approved);
        document.Validity = DocumentValidityState.Expired;
        document.ValidityAcceptedAnyway = true;
        document.IssuedOn = new DateTime(2025, 4, 1);
        document.ValidUntil = new DateTime(2026, 4, 1);
        document.ValidityDetail = "Platnost končí 1. 4. 2026, před koncem akce (20. 4. 2026).";
        var cut = RenderDocumentsTab(PosudekWithAValidity(), document);

        var card = cut.Find($"[data-required-document-id='{RequiredDocumentId}']");
        Assert.Multiple(() =>
        {
            Assert.That(card.QuerySelector("[data-doc-invalid]"), Is.Null);
            Assert.That(card.QuerySelector("[data-document-accepted-anyway]")!.TextContent, Does.Contain("Pořadatel dokument přijal i přes platnost"));
            Assert.That(cut.FindAll("[data-upload-required-document-id]").Count, Is.EqualTo(0));
        });
    }

    [Test]
    public void AValidDocument_ShowsItsDateAndWhereItIsValidUntil()
    {
        var document = CreateDocument(status: ApplicationDocumentStatus.Approved);
        document.Validity = DocumentValidityState.Valid;
        document.IssuedOn = new DateTime(2026, 2, 1);
        document.ValidUntil = new DateTime(2027, 2, 1);
        var cut = RenderDocumentsTab(PosudekWithAValidity(), document);

        Assert.That(cut.Find("[data-document-issued-on]").TextContent.Trim(), Is.EqualTo("Vystaveno 01.02.2026, platí do 01.02.2027"));
    }

    [Test]
    public void ADocumentWithoutTheDate_SaysThatTheOrganizerFillsItIn()
    {
        var document = CreateDocument(status: ApplicationDocumentStatus.PendingReview);
        document.Validity = DocumentValidityState.DateMissing;
        var cut = RenderDocumentsTab(PosudekWithAValidity(), document);

        Assert.That(cut.Find("[data-document-date-missing]").TextContent, Does.Contain("doplní pořadatel"));
    }

    [TestCase(false, false, "Pořadatel vyžaduje i originál, předloží se při nástupu.")]
    [TestCase(true, false, "Originál předložen 01.07.2026, vrátí se po akci.")]
    [TestCase(true, true, "Originál vrácen 20.07.2026.")]
    public void AnOriginal_SaysWhereItIs(bool presented, bool returned, string expected)
    {
        var posudek = CreateRequiredDocument();
        posudek.RequiresOriginal = true;
        var document = CreateDocument(status: ApplicationDocumentStatus.Approved);
        document.RequiresOriginal = true;
        document.OriginalPresentedAt = presented ? new DateTime(2026, 7, 1, 8, 0, 0, DateTimeKind.Utc) : null;
        document.OriginalReturnedAt = returned ? new DateTime(2026, 7, 20, 8, 0, 0, DateTimeKind.Utc) : null;

        var cut = RenderDocumentsTab(posudek, document);

        Assert.That(cut.Find("[data-document-original]").TextContent.Trim(), Is.EqualTo(expected));
    }

    [Test]
    public void ANotYetUploadedDocumentWithAnOriginal_TellsTheParentToBringIt()
    {
        var posudek = CreateRequiredDocument();
        posudek.RequiresOriginal = true;

        var cut = RenderDocumentsTab(posudek);

        Assert.That(cut.Find("[data-document-original]").TextContent, Does.Contain("vyžaduje i originál"));
    }

    [Test]
    public void TheNextStep_AsksForAnExpiredDocumentToo()
    {
        var document = CreateDocument(status: ApplicationDocumentStatus.PendingReview);
        document.Validity = DocumentValidityState.Expired;
        document.ValidityDetail = "Platnost končí 1. 4. 2026, před koncem akce (20. 4. 2026).";
        _apiClient.ApplicationResult = CreateApplication(status: ApplicationStatus.PendingCompletion);
        _apiClient.RequiredDocumentsResult = [PosudekWithAValidity()];
        _apiClient.DocumentsResult = [document];

        var cut = Render();

        Assert.That(cut.Find("[data-next-step]").TextContent, Does.Contain("„Potvrzení lékaře“"));
    }
}
