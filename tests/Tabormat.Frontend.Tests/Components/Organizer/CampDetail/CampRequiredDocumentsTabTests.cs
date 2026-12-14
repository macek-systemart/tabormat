using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Bunit;
using Fluxor;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.Web.Virtualization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Data;
using Tabormat.Frontend.Components.Organizer.CampDetail;
using Tabormat.Frontend.Components.Special;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Store.CampDetail;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Components.Organizer.CampDetail;

/// <summary>The Dokumenty tab of the camp detail, rendered on its own: it loads the documents itself.</summary>
[TestFixture]
public class CampRequiredDocumentsTabTests : CampDetailTestBase
{
    // ============================================================
    // DOCUMENTS TAB - CRUD
    // ============================================================

    private static readonly Guid TestDocId1 = Guid.NewGuid();
    private static readonly Guid TestDocId2 = Guid.NewGuid();

    private List<RequiredDocumentResponse> CreateTestDocuments()
    {
        return new List<RequiredDocumentResponse>
        {
            new()
            {
                Id = TestDocId1,
                CampId = TestCampId,
                Name = "Zdravotní posudek",
                Description = "Posudek od lékaře",
                DocumentType = DocumentType.ZdravotniPosudek,
                SubmissionRequired = true,
                AllowedFileTypes = new[] { ".pdf", ".jpg" },
                CreatedAt = TestClock.PragueJustAfterMidnight.UtcDateTime
            },
            new()
            {
                Id = TestDocId2,
                CampId = TestCampId,
                Name = "Potvrzení o bezinfekčnosti",
                Description = null,
                DocumentType = DocumentType.Jine,
                SubmissionRequired = false,
                AllowedFileTypes = Array.Empty<string>(),
                CreatedAt = TestClock.PragueJustAfterMidnight.UtcDateTime
            }
        };
    }

    private IRenderedComponent<CampRequiredDocumentsTab> RenderDocumentsTab(List<RequiredDocumentResponse>? documents = null)
    {
        _apiClient.RequiredDocumentsAllResult = documents ?? CreateTestDocuments();
        return _ctx.Render<CampRequiredDocumentsTab>(p => p
            .Add(x => x.CampId, TestCampId)
            .Add(x => x.OrganizerId, TestOrganizerId)
            .Add(x => x.EventType, EventType.Camp));
    }

    // ============================================================
    // DOCUMENTS TO REVIEW (B-032): the queue above the configuration
    // ============================================================

    private static OrganizerPendingDocumentListItemResponse PendingDocument(string firstName, Guid? applicationId = null) => new()
    {
        DocumentId = Guid.NewGuid(), ApplicationId = applicationId ?? Guid.NewGuid(), CampId = TestCampId, CampName = "Letní tábor 2025",
        ChildFirstName = firstName, ChildLastName = "Testová", DocumentName = "Zdravotní posudek",
        UploadedAt = new DateTime(2026, 5, 6, 7, 30, 0, DateTimeKind.Utc), ApplicationStatus = ApplicationStatus.New,
    };

    [Test]
    public void ReviewQueue_AsksForTheCampsDocumentsToReview()
    {
        RenderDocumentsTab();

        Assert.That(_apiClient.LastPendingDocumentsRequest, Is.EqualTo((TestOrganizerId, (Guid?)TestCampId, (int?)1, (int?)20)));
    }

    [Test]
    public void ReviewQueue_ListsWhoUploadedWhatAndWhen_AndOpensTheApplicationsDocumentsTab()
    {
        var applicationId = Guid.NewGuid();
        _apiClient.PendingDocuments = [PendingDocument("Bára", applicationId)];

        var cut = RenderDocumentsTab();

        var item = cut.Find("[data-review-queue-item]");
        Assert.Multiple(() =>
        {
            Assert.That(item.QuerySelector("[data-review-queue-link]")!.TextContent, Is.EqualTo("Bára Testová"));
            Assert.That(item.QuerySelector("[data-review-queue-link]")!.GetAttribute("href"),
                Is.EqualTo($"/organizer/camps/{TestCampId}/participants/{applicationId}?tab=documents"));
            Assert.That(item.TextContent, Does.Contain("Zdravotní posudek"));
            Assert.That(item.TextContent, Does.Contain("Nahráno 06.05.2026 09:30"));
            Assert.That(cut.Find("[data-review-queue-count]").TextContent, Is.EqualTo("1 dokument čeká"));
            Assert.That(cut.FindAll("[data-review-queue-all]"), Is.Empty);
        });
        // The configuration stays below the queue.
        Assert.That(cut.Markup.IndexOf("data-review-queue", StringComparison.Ordinal),
            Is.LessThan(cut.Markup.IndexOf("Požadované dokumenty", StringComparison.Ordinal)));
    }

    [Test]
    public void ReviewQueue_OpeningADocument_HandsTheQueueToTheDetail()
    {
        var bara = PendingDocument("Bára");
        var ondrej = PendingDocument("Ondřej");
        _apiClient.PendingDocuments = [bara, ondrej];
        var cut = RenderDocumentsTab();

        cut.FindAll("[data-review-queue-link]")[1].Click();

        var action = _dispatcher.OfType<Tabormat.Frontend.Store.ApplicationNavigation.SetApplicationNavigationAction>().Single();
        Assert.That(action.Items.Select(i => i.ApplicationId), Is.EqualTo(new[] { bara.ApplicationId, ondrej.ApplicationId }));
        Assert.That(action.SourceUrl, Is.EqualTo($"/organizer/camps/{TestCampId}?tab=documents"));
    }

    [Test]
    public void ReviewQueue_MoreThanShown_LinksToTheListFilteredToTheCamp()
    {
        _apiClient.PendingDocuments = [PendingDocument("Bára"), PendingDocument("Ondřej")];
        _apiClient.PendingDocumentsTotal = 25;

        var cut = RenderDocumentsTab();

        var all = cut.Find("[data-review-queue-all]");
        Assert.That(all.GetAttribute("href"), Is.EqualTo($"/organizer/documents?campId={TestCampId}"));
        Assert.That(all.TextContent, Does.Contain("Zobrazit všechny (25)"));
        Assert.That(cut.Find("[data-review-queue-count]").TextContent, Is.EqualTo("25 dokumentů čeká"));
    }

    [Test]
    public void ReviewQueue_Empty_SaysSo()
    {
        var cut = RenderDocumentsTab();

        Assert.That(cut.Find("[data-review-queue-empty]").TextContent, Is.EqualTo("Žádný nahraný dokument nečeká na kontrolu."));
        Assert.That(cut.FindAll("[data-review-queue-count]"), Is.Empty);
    }

    [Test]
    public void ReviewQueue_LoadFailure_ShowsTheErrorAndKeepsTheConfiguration()
    {
        _apiClient.PendingDocumentsException = new HttpRequestException("down");

        var cut = RenderDocumentsTab();

        Assert.That(cut.Find("[data-review-queue]").TextContent, Does.Contain("Nepodařilo se připojit k serveru."));
        Assert.That(cut.FindAll("[data-documents-table]"), Has.Count.EqualTo(1));
    }

    [Test]
    public void DocumentsTab_ShowsAddButton()
    {
        var cut = RenderDocumentsTab();

        var addBtn = cut.Find("[data-add-document]");
        Assert.That(addBtn, Is.Not.Null);
        Assert.That(addBtn.TextContent, Does.Contain("Přidat dokument"));
    }

    [Test]
    public void DocumentsTab_ShowsHeading()
    {
        var cut = RenderDocumentsTab();

        Assert.That(cut.Markup, Does.Contain("Požadované dokumenty"));
    }

    [Test]
    public void DocumentsTab_LoadsDocumentsFromApi()
    {
        RenderDocumentsTab();

        Assert.That(_apiClient.LastRequiredDocumentsAllCampId, Is.EqualTo(TestCampId));
    }

    [Test]
    public void DocumentsTab_ShowsDocumentsTable()
    {
        var cut = RenderDocumentsTab();

        var table = cut.Find("[data-documents-table]");
        Assert.That(table, Is.Not.Null);
    }

    [Test]
    public void DocumentsTab_ShowsDocumentNames()
    {
        var cut = RenderDocumentsTab();

        Assert.That(cut.Markup, Does.Contain("Zdravotní posudek"));
        Assert.That(cut.Markup, Does.Contain("Potvrzení o bezinfekčnosti"));
    }

    [Test]
    public void DocumentsTab_ShowsDocumentDescription()
    {
        var cut = RenderDocumentsTab();

        Assert.That(cut.Markup, Does.Contain("Posudek od lékaře"));
    }

    [Test]
    public void DocumentsTab_ShowsDocumentTypeBadges()
    {
        var cut = RenderDocumentsTab();

        Assert.That(cut.Markup, Does.Contain("Zdravotní posudek"));
        Assert.That(cut.Markup, Does.Contain("Jiný"));
    }

    [Test]
    public void DocumentsTab_ShowsSubmissionRequiredIcons()
    {
        var cut = RenderDocumentsTab();

        var required = cut.Find("[data-submission-required='true']");
        Assert.That(required, Is.Not.Null);
        Assert.That(required.TextContent, Does.Contain("check_circle"));

        var optional = cut.Find("[data-submission-required='false']");
        Assert.That(optional, Is.Not.Null);
        Assert.That(optional.TextContent, Does.Contain("cancel"));
    }

    // Regression: the required column was only an aria-hidden icon, an empty cell for a screen reader.
    [Test]
    public void DocumentsTab_RequiredColumn_IsReadOut()
    {
        var cut = RenderDocumentsTab();

        var cells = cut.FindAll("[data-submission-required]").Select(i => i.ParentElement!.TextContent).ToList();
        Assert.That(cells[0], Does.Contain("Ano"));
        Assert.That(cells[1], Does.Contain("Ne"));
    }

    // Regression: at 390 px the card clipped the actions column, documents could not be edited or deleted on a phone.
    [Test]
    public void DocumentsTab_OnPhones_TypeAndRequiredFollowTheName_ActionsAre44px()
    {
        var cut = RenderDocumentsTab();

        var headers = cut.FindAll("[data-documents-table] th");
        Assert.That(headers[1].ClassList, Does.Contain("hidden"));
        Assert.That(headers[2].ClassList, Does.Contain("hidden"));
        Assert.That(headers[3].ClassList, Does.Not.Contain("hidden"));
        var meta = cut.FindAll("[data-document-mobile-meta]").Select(m => m.TextContent.Trim()).ToList();
        Assert.That(meta, Is.EqualTo(new[] { "Zdravotní posudek · povinný", "Jiný" }));

        var edit = cut.FindAll("[data-edit-document]")[0];
        Assert.That(edit.ClassList, Does.Contain("h-11").And.Contain("w-11"));
        Assert.That(edit.GetAttribute("aria-label"), Is.EqualTo("Upravit dokument Zdravotní posudek"));
        Assert.That(cut.FindAll("[data-delete-document]")[1].GetAttribute("aria-label"), Is.EqualTo("Smazat dokument Potvrzení o bezinfekčnosti"));
    }

    [Test]
    public void DocumentsTab_ShowsEditButtons()
    {
        var cut = RenderDocumentsTab();

        var editBtns = cut.FindAll("[data-edit-document]");
        Assert.That(editBtns.Count, Is.EqualTo(2));
    }

    [Test]
    public void DocumentsTab_ShowsDeleteButtons()
    {
        var cut = RenderDocumentsTab();

        var deleteBtns = cut.FindAll("[data-delete-document]");
        Assert.That(deleteBtns.Count, Is.EqualTo(2));
    }

    [Test]
    public void DocumentsTab_ShowsTableHeaders()
    {
        var cut = RenderDocumentsTab();

        Assert.That(cut.Markup, Does.Contain("Název"));
        Assert.That(cut.Markup, Does.Contain("Typ"));
        Assert.That(cut.Markup, Does.Contain("Povinný"));
        Assert.That(cut.Markup, Does.Contain("Akce"));
    }

    [Test]
    public void DocumentsTab_ShowsDocumentRows()
    {
        var cut = RenderDocumentsTab();

        var rows = cut.FindAll("[data-document-row]");
        Assert.That(rows.Count, Is.EqualTo(2));
    }

    // ADD MODAL

    [Test]
    public void AddDocumentModal_OpensOnButtonClick()
    {
        var cut = RenderDocumentsTab();

        cut.Find("[data-add-document]").Click();

        var modal = cut.Find("[data-document-modal]");
        Assert.That(modal, Is.Not.Null);
        Assert.That(cut.Markup, Does.Contain("Přidat dokument"));
    }

    [Test]
    public void AddDocumentModal_ShowsFormFields()
    {
        var cut = RenderDocumentsTab();
        cut.Find("[data-add-document]").Click();

        Assert.That(cut.Markup, Does.Contain("Název dokumentu"));
        Assert.That(cut.Markup, Does.Contain("Popis"));
        Assert.That(cut.Markup, Does.Contain("Typ dokumentu"));
        Assert.That(cut.Markup, Does.Contain("Povinný pro odeslání přihlášky"));
        Assert.That(cut.Markup, Does.Contain("Povolené typy souborů"));
    }

    [Test]
    public void AddDocumentModal_ShowsSaveButton()
    {
        var cut = RenderDocumentsTab();
        cut.Find("[data-add-document]").Click();

        var saveBtn = cut.Find("[data-save-document]");
        Assert.That(saveBtn, Is.Not.Null);
        Assert.That(saveBtn.TextContent, Does.Contain("Uložit"));
    }

    [Test]
    public void AddDocumentModal_Validation_EmptyName_ShowsError()
    {
        var cut = RenderDocumentsTab();
        cut.Find("[data-add-document]").Click();

        // Click save without entering name
        cut.Find("[data-save-document]").Click();

        Assert.That(cut.Markup, Does.Contain("Název dokumentu je povinný."));
    }

    // B-094: after a refused save the focus stayed on "Uložit" and the message was not tied to the name field.
    [Test]
    public void AddDocumentModal_RefusedSave_MarksTheName_AndFocusesIt()
    {
        var cut = RenderDocumentsTab();
        cut.Find("[data-add-document]").Click();
        Assert.That(cut.Find("#doc-name").HasAttribute("aria-invalid"), Is.False);

        cut.Find("[data-save-document]").Click();

        var name = cut.Find("#doc-name");
        Assert.Multiple(() =>
        {
            Assert.That(name.GetAttribute("aria-invalid"), Is.EqualTo("true"));
            Assert.That(name.GetAttribute("aria-describedby"), Is.EqualTo("doc-name-error"));
            Assert.That(cut.Find("[data-doc-name-error]").Id, Is.EqualTo("doc-name-error"));
            var call = _ctx.JSInterop.Invocations.Single(i => i.Identifier == "Tabormat.focusFirstInvalid");
            Assert.That(call.Arguments[0], Is.InstanceOf<Microsoft.AspNetCore.Components.ElementReference>());
        });

        // A name typed in clears the mark.
        cut.Find("#doc-name").Input("Posudek");
        Assert.That(cut.Find("#doc-name").HasAttribute("aria-invalid"), Is.False);
    }

    [Test]
    public async Task AddDocumentModal_Save_CallsApiWithCorrectData()
    {
        var createdDoc = new RequiredDocumentResponse
        {
            Id = Guid.NewGuid(),
            CampId = TestCampId,
            Name = "Nový dokument",
            DocumentType = DocumentType.Jine,
            SubmissionRequired = true,
            AllowedFileTypes = Array.Empty<string>(),
            CreatedAt = TestClock.PragueJustAfterMidnight.UtcDateTime
        };
        _apiClient.RequiredDocumentsPOSTResult = createdDoc;

        var cut = RenderDocumentsTab();
        cut.Find("[data-add-document]").Click();

        // Fill in name
        cut.Find("[data-doc-name-input]").Input("Nový dokument");

        // Save
        cut.Find("[data-save-document]").Click();

        Assert.That(_apiClient.LastRequiredDocumentsPOSTCampId, Is.EqualTo(TestCampId));
        Assert.That(_apiClient.LastRequiredDocumentsPOSTRequest, Is.Not.Null);
        Assert.That(_apiClient.LastRequiredDocumentsPOSTRequest!.Name, Is.EqualTo("Nový dokument"));
    }

    [Test]
    public async Task AddDocumentModal_Save_ShowsSuccessToast()
    {
        _apiClient.RequiredDocumentsPOSTResult = new RequiredDocumentResponse
        {
            Id = Guid.NewGuid(),
            CampId = TestCampId,
            Name = "Test",
            AllowedFileTypes = Array.Empty<string>(),
            CreatedAt = TestClock.PragueJustAfterMidnight.UtcDateTime
        };

        var cut = RenderDocumentsTab();
        cut.Find("[data-add-document]").Click();
        cut.Find("[data-doc-name-input]").Input("Test");
        cut.Find("[data-save-document]").Click();

        Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Dokument byl vytvořen."));
    }

    [Test]
    public async Task AddDocumentModal_Save_AddsDocumentToList()
    {
        var createdDoc = new RequiredDocumentResponse
        {
            Id = Guid.NewGuid(),
            CampId = TestCampId,
            Name = "Nový dokument",
            DocumentType = DocumentType.Jine,
            SubmissionRequired = true,
            AllowedFileTypes = Array.Empty<string>(),
            CreatedAt = TestClock.PragueJustAfterMidnight.UtcDateTime
        };
        _apiClient.RequiredDocumentsPOSTResult = createdDoc;

        var cut = RenderDocumentsTab();
        cut.Find("[data-add-document]").Click();
        cut.Find("[data-doc-name-input]").Input("Nový dokument");
        cut.Find("[data-save-document]").Click();

        // Should now have 3 documents
        var rows = cut.FindAll("[data-document-row]");
        Assert.That(rows.Count, Is.EqualTo(3));
    }

    [Test]
    public async Task AddDocumentModal_Save_ClosesModal()
    {
        _apiClient.RequiredDocumentsPOSTResult = new RequiredDocumentResponse
        {
            Id = Guid.NewGuid(),
            CampId = TestCampId,
            Name = "Test",
            AllowedFileTypes = Array.Empty<string>(),
            CreatedAt = TestClock.PragueJustAfterMidnight.UtcDateTime
        };

        var cut = RenderDocumentsTab();
        cut.Find("[data-add-document]").Click();
        cut.Find("[data-doc-name-input]").Input("Test");
        cut.Find("[data-save-document]").Click();

        Assert.That(cut.Markup, Does.Not.Contain("data-document-modal"));
    }

    [Test]
    public void AddDocumentModal_Save_Error_ShowsErrorToast()
    {
        _apiClient.RequiredDocumentsPOSTException = new Exception("API Error");

        var cut = RenderDocumentsTab();
        cut.Find("[data-add-document]").Click();
        cut.Find("[data-doc-name-input]").Input("Test");
        cut.Find("[data-save-document]").Click();

        Assert.That(_notificationService.LastErrorMessage, Is.EqualTo("Uložení dokumentu se nezdařilo."));
    }

    // EDIT MODAL

    [Test]
    public void EditDocumentModal_OpensWithPrefilled()
    {
        var cut = RenderDocumentsTab();

        var editBtn = cut.Find($"[data-edit-document='{TestDocId1}']");
        editBtn.Click();

        var modal = cut.Find("[data-document-modal]");
        Assert.That(modal, Is.Not.Null);
        Assert.That(cut.Markup, Does.Contain("Upravit dokument"));

        var nameInput = cut.Find("[data-doc-name-input]");
        Assert.That(nameInput.GetAttribute("value"), Is.EqualTo("Zdravotní posudek"));
    }

    [Test]
    public async Task EditDocumentModal_Save_CallsApiWithCorrectData()
    {
        var updatedDoc = new RequiredDocumentResponse
        {
            Id = TestDocId1,
            CampId = TestCampId,
            Name = "Aktualizovaný posudek",
            DocumentType = DocumentType.ZdravotniPosudek,
            SubmissionRequired = true,
            AllowedFileTypes = new[] { ".pdf", ".jpg" },
            CreatedAt = TestClock.PragueJustAfterMidnight.UtcDateTime
        };
        _apiClient.RequiredDocumentsPUTResult = updatedDoc;

        var cut = RenderDocumentsTab();
        cut.Find($"[data-edit-document='{TestDocId1}']").Click();

        // Change name
        cut.Find("[data-doc-name-input]").Input("Aktualizovaný posudek");
        cut.Find("[data-save-document]").Click();

        Assert.That(_apiClient.LastRequiredDocumentsPUTCampId, Is.EqualTo(TestCampId));
        Assert.That(_apiClient.LastRequiredDocumentsPUTDocumentId, Is.EqualTo(TestDocId1));
        Assert.That(_apiClient.LastRequiredDocumentsPUTRequest, Is.Not.Null);
        Assert.That(_apiClient.LastRequiredDocumentsPUTRequest!.Name, Is.EqualTo("Aktualizovaný posudek"));
    }

    [Test]
    public async Task EditDocumentModal_Save_ShowsSuccessToast()
    {
        _apiClient.RequiredDocumentsPUTResult = new RequiredDocumentResponse
        {
            Id = TestDocId1,
            CampId = TestCampId,
            Name = "Updated",
            AllowedFileTypes = Array.Empty<string>(),
            CreatedAt = TestClock.PragueJustAfterMidnight.UtcDateTime
        };

        var cut = RenderDocumentsTab();
        cut.Find($"[data-edit-document='{TestDocId1}']").Click();
        cut.Find("[data-save-document]").Click();

        Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Dokument byl aktualizován."));
    }

    [Test]
    public void EditDocumentModal_Save_Error_ShowsErrorToast()
    {
        _apiClient.RequiredDocumentsPUTException = new Exception("API Error");

        var cut = RenderDocumentsTab();
        cut.Find($"[data-edit-document='{TestDocId1}']").Click();
        cut.Find("[data-save-document]").Click();

        Assert.That(_notificationService.LastErrorMessage, Is.EqualTo("Uložení dokumentu se nezdařilo."));
    }

    // DELETE

    [Test]
    public void DeleteDocument_OpensConfirmDialog()
    {
        var cut = RenderDocumentsTab();

        cut.Find($"[data-delete-document='{TestDocId1}']").Click();

        Assert.That(cut.Markup, Does.Contain("Smazat dokument"));
        Assert.That(cut.Markup, Does.Contain("Zdravotní posudek"));
    }

    [Test]
    public async Task DeleteDocument_Confirm_CallsApi()
    {
        var cut = RenderDocumentsTab();

        cut.Find($"[data-delete-document='{TestDocId1}']").Click();

        // Find and click confirm button
        var confirmBtn = cut.FindAll("button").First(b => b.TextContent.Trim() == "Smazat");
        confirmBtn.Click();

        Assert.That(_apiClient.LastRequiredDocumentsDELETECampId, Is.EqualTo(TestCampId));
        Assert.That(_apiClient.LastRequiredDocumentsDELETEDocumentId, Is.EqualTo(TestDocId1));
    }

    [Test]
    public async Task DeleteDocument_Confirm_RemovesFromList()
    {
        var cut = RenderDocumentsTab();

        cut.Find($"[data-delete-document='{TestDocId1}']").Click();

        var confirmBtn = cut.FindAll("button").First(b => b.TextContent.Trim() == "Smazat");
        confirmBtn.Click();

        var rows = cut.FindAll("[data-document-row]");
        Assert.That(rows.Count, Is.EqualTo(1));
    }

    [Test]
    public async Task DeleteDocument_Confirm_ShowsSuccessToast()
    {
        var cut = RenderDocumentsTab();

        cut.Find($"[data-delete-document='{TestDocId1}']").Click();

        var confirmBtn = cut.FindAll("button").First(b => b.TextContent.Trim() == "Smazat");
        confirmBtn.Click();

        Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Dokument byl smazán."));
    }

    [Test]
    public void DeleteDocument_Error_ShowsErrorToast()
    {
        _apiClient.RequiredDocumentsDELETEException = new Exception("API Error");

        var cut = RenderDocumentsTab();
        cut.Find($"[data-delete-document='{TestDocId1}']").Click();

        var confirmBtn = cut.FindAll("button").First(b => b.TextContent.Trim() == "Smazat");
        confirmBtn.Click();

        Assert.That(_notificationService.LastErrorMessage, Is.EqualTo("Smazání dokumentu se nezdařilo."));
    }

    // ERROR STATES

    [Test]
    public void DocumentsTab_ApiError_ShowsErrorState()
    {
        _apiClient.RequiredDocumentsAllException = new ApiException("error", 500, null!, null!, null!);
        var cut = RenderDocumentsTab();

        Assert.That(cut.Markup, Does.Contain("Načtení dokumentů se nezdařilo."));
    }

    [Test]
    public void DocumentsTab_NetworkError_ShowsNetworkError()
    {
        _apiClient.RequiredDocumentsAllException = new HttpRequestException("network error");
        var cut = RenderDocumentsTab();

        Assert.That(cut.Markup, Does.Contain("Nepodařilo se připojit k serveru."));
    }

    // DOCUMENT TYPE SELECT

    [Test]
    public void AddDocumentModal_DocumentTypeSelect_ShowsOptions()
    {
        var cut = RenderDocumentsTab();
        cut.Find("[data-add-document]").Click();

        var select = cut.Find("[data-doc-type-select]");
        Assert.That(select, Is.Not.Null);
        Assert.That(cut.Markup, Does.Contain("Jiný"));
        Assert.That(cut.Markup, Does.Contain("Zdravotní posudek"));
    }

    [Test]
    public void DocumentsTab_CzechLabels()
    {
        var cut = RenderDocumentsTab();

        Assert.That(cut.Markup, Does.Contain("Požadované dokumenty"));
        Assert.That(cut.Markup, Does.Contain("Přidat dokument"));
        Assert.That(cut.Markup, Does.Not.Contain("Required Documents"));
        Assert.That(cut.Markup, Does.Not.Contain("Add Document"));
    }
    // ---- validity and original of a type (D-138, D-141) ----

    private static RequiredDocumentResponse Saved(string name) => new()
    {
        Id = Guid.NewGuid(), CampId = TestCampId, Name = name, AllowedFileTypes = Array.Empty<string>(), CreatedAt = TestClock.PragueJustAfterMidnight.UtcDateTime,
    };

    [Test]
    public void AddDocumentModal_Validity_GoesToTheServerWithTheOriginal_AndAskingForTheValidityRequiresTheDate()
    {
        _apiClient.RequiredDocumentsPOSTResult = Saved("Posudek");
        var cut = RenderDocumentsTab();
        cut.Find("[data-add-document]").Click();
        cut.Find("[data-doc-name-input]").Input("Posudek");

        cut.Find("[data-doc-validity-months-input]").Input("12");
        cut.Find("[data-doc-requires-original-toggle]").Change(true);

        Assert.That(cut.Find("[data-doc-requires-issue-date-toggle]").HasAttribute("disabled"), Is.True, "the months count from the issue date, so the date is not optional");
        cut.Find("[data-save-document]").Click();

        var request = _apiClient.LastRequiredDocumentsPOSTRequest!;
        Assert.Multiple(() =>
        {
            Assert.That(request.ValidityMonths, Is.EqualTo(12));
            Assert.That(request.RequiresOriginal, Is.True);
            Assert.That(request.RequiresIssueDate, Is.True);
        });
    }

    [Test]
    public void AddDocumentModal_WithoutAValidity_SendsNoMonths_AndTheDateAsChosen()
    {
        _apiClient.RequiredDocumentsPOSTResult = Saved("Souhlas");
        var cut = RenderDocumentsTab();
        cut.Find("[data-add-document]").Click();
        cut.Find("[data-doc-name-input]").Input("Souhlas");
        cut.Find("[data-doc-requires-issue-date-toggle]").Change(true);

        cut.Find("[data-save-document]").Click();

        var request = _apiClient.LastRequiredDocumentsPOSTRequest!;
        Assert.Multiple(() =>
        {
            Assert.That(request.ValidityMonths, Is.Null);
            Assert.That(request.RequiresIssueDate, Is.True);
            Assert.That(request.RequiresOriginal, Is.False);
        });
    }

    [TestCase("0")]
    [TestCase("121")]
    [TestCase("abc")]
    [TestCase("1.5")]
    public void AddDocumentModal_AnInvalidValidity_IsRefusedWithAReason_AndNothingIsSent(string text)
    {
        var cut = RenderDocumentsTab();
        cut.Find("[data-add-document]").Click();
        cut.Find("[data-doc-name-input]").Input("Posudek");

        cut.Find("[data-doc-validity-months-input]").Input(text);
        cut.Find("[data-save-document]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-doc-validity-error]").TextContent, Does.Contain("od 1 do 120 měsíců"));
            Assert.That(_apiClient.LastRequiredDocumentsPOSTRequest, Is.Null);
        });
    }

    [Test]
    public void AddDocumentModal_ClearingTheValidity_RemovesTheErrorAndTheRestriction()
    {
        _apiClient.RequiredDocumentsPOSTResult = Saved("Posudek");
        var cut = RenderDocumentsTab();
        cut.Find("[data-add-document]").Click();
        cut.Find("[data-doc-name-input]").Input("Posudek");
        cut.Find("[data-doc-validity-months-input]").Input("0");

        cut.Find("[data-doc-validity-months-input]").Input("");
        cut.Find("[data-save-document]").Click();

        Assert.That(cut.FindAll("[data-doc-validity-error]"), Is.Empty);
        Assert.That(_apiClient.LastRequiredDocumentsPOSTRequest!.ValidityMonths, Is.Null);
    }

    [Test]
    public void EditDocumentModal_ShowsTheValidityAndTheOriginalOfTheType_AndSendsThemBack()
    {
        var documents = CreateTestDocuments();
        documents[0].ValidityMonths = 24;
        documents[0].RequiresIssueDate = true;
        documents[0].RequiresOriginal = true;
        _apiClient.RequiredDocumentsPUTResult = documents[0];
        var cut = RenderDocumentsTab(documents);

        cut.Find($"[data-edit-document='{TestDocId1}']").Click();

        Assert.That(cut.Find("[data-doc-validity-months-input]").GetAttribute("value"), Is.EqualTo("24"));
        Assert.That(cut.Find("[data-doc-requires-original-toggle]").HasAttribute("checked"), Is.True);

        cut.Find("[data-save-document]").Click();

        var request = _apiClient.LastRequiredDocumentsPUTRequest!;
        Assert.Multiple(() =>
        {
            Assert.That(request.ValidityMonths, Is.EqualTo(24));
            Assert.That(request.RequiresOriginal, Is.True);
            Assert.That(request.RequiresIssueDate, Is.True);
        });
    }

    [Test]
    public void DocumentsTab_NamesTheRulesOfEachType_UnderItsName()
    {
        var documents = CreateTestDocuments();
        documents[0].ValidityMonths = 12;
        documents[0].RequiresIssueDate = true;
        documents[0].RequiresOriginal = true;
        var cut = RenderDocumentsTab(documents);

        var rows = cut.FindAll("[data-document-row]");

        Assert.Multiple(() =>
        {
            Assert.That(rows[0].QuerySelector("[data-document-rules]")!.TextContent.Trim(), Is.EqualTo("platnost 12 měsíců od vystavení · originál při nástupu"));
            Assert.That(rows[1].QuerySelector("[data-document-rules]"), Is.Null, "a type without a rule says nothing");
        });
    }
    // ---- the confirmation of a received document (D-139) ----

    [Test]
    public void ReceiptSwitch_IsOnByDefault_AndSaysWhatItDoes()
    {
        var cut = RenderDocumentsTab();

        var toggle = cut.Find("[data-send-document-received-toggle]");
        Assert.Multiple(() =>
        {
            Assert.That(toggle.HasAttribute("checked"), Is.True);
            Assert.That(cut.Find("[data-document-settings]").TextContent, Does.Contain("Potvrzovat rodičům přijetí dokumentu e-mailem"));
            Assert.That(cut.Find("[data-document-settings]").TextContent, Does.Contain("Znění upravíte v Nastavení na záložce E-mailové šablony"));
        });
    }

    [Test]
    public void ReceiptSwitch_ShowsTheStateOfTheEvent()
    {
        _apiClient.DocumentSettingsResult = new CampDocumentSettingsResponse { SendDocumentReceivedEmail = false };

        var cut = RenderDocumentsTab();

        Assert.That(cut.Find("[data-send-document-received-toggle]").HasAttribute("checked"), Is.False);
    }

    [Test]
    public void ReceiptSwitch_SwitchedOff_IsSavedAndAnnounced()
    {
        var cut = RenderDocumentsTab();

        cut.Find("[data-send-document-received-toggle]").Change(false);

        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.LastDocumentSettingsPUTRequest!.SendDocumentReceivedEmail, Is.False);
            Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Potvrzení přijetí dokumentu e-mailem je vypnuté."));
            Assert.That(cut.Find("[data-send-document-received-toggle]").HasAttribute("checked"), Is.False);
        });
    }

    [Test]
    public void ReceiptSwitch_RefusedSave_ShowsTheErrorAndTheOldState()
    {
        _apiClient.DocumentSettingsPUTException = new Exception("API Error");
        var cut = RenderDocumentsTab();

        cut.Find("[data-send-document-received-toggle]").Change(false);

        Assert.Multiple(() =>
        {
            Assert.That(_notificationService.LastErrorMessage, Is.Not.Null);
            Assert.That(cut.Find("[data-send-document-received-toggle]").HasAttribute("checked"), Is.True, "the server still sends it, so the switch says so");
        });
    }
}
