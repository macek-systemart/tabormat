using Bunit;
using Microsoft.AspNetCore.Components;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using ApplicationDetailPage = Tabormat.Frontend.Pages.Organizer.ApplicationDetail;

namespace Tabormat.Frontend.Tests.Components.Organizer.ApplicationDetail;

/// <summary>
/// Dokumenty, the "Další soubory" (ApplicationFilesSection, D-098): the files saved to the application from an e-mail, added by the organizer
/// by hand (B-291, D-103) or added by the parent (B-290), with download and a confirmed delete; and the removal of a document the organizer
/// uploaded for the parent.
/// </summary>
[TestFixture]
public class ApplicationFilesSectionTests : ApplicationDetailTestBase
{
    private IRenderedComponent<ApplicationDetailPage> RenderDocumentsTab()
    {
        var cut = Render();
        cut.FindAll("button").First(b => b.TextContent.Contains("Dokumenty")).Click();
        return cut;
    }

    private static ApplicationFileResponse CreateFile(
        string name = "alergie.pdf",
        long size = 1024 * 300,
        ApplicationFileSource source = ApplicationFileSource.InboundEmail,
        string? note = null,
        DateTime? createdAt = null) => new()
    {
        Id = Guid.NewGuid(),
        ApplicationId = TestApplicationId,
        FileName = name,
        ContentType = "application/pdf",
        Size = size,
        CreatedAt = createdAt ?? new DateTime(2025, 6, 16, 8, 0, 0, DateTimeKind.Utc),
        Source = source,
        Note = note,
    };

    private static ApplicationDocumentListItemResponse CreateDocument(string name = "lekar.pdf", bool byOrganizer = false) => new()
    {
        Id = Guid.NewGuid(),
        RequiredDocumentId = Guid.NewGuid(),
        RequiredDocumentName = "Potvrzení od lékaře",
        FileName = name,
        FileSize = 1024 * 500,
        ContentType = "application/pdf",
        Status = ApplicationDocumentStatus.PendingReview,
        UploadedAt = new DateTime(2025, 6, 15),
        UploadedByOrganizer = byOrganizer,
    };

    private static IReadOnlyList<string> FileNames(IRenderedComponent<ApplicationDetailPage> cut) =>
        cut.FindAll("[data-application-files] [data-file-id] p.font-medium").Select(p => p.TextContent.Trim()).ToList();

    // ============================================================
    // THE LIST: EMPTY, LOADING, ERROR, FILES
    // ============================================================

    [Test]
    public void FilesSection_Empty_SaysWhereAFileComesFrom()
    {
        var cut = RenderDocumentsTab();

        var section = cut.Find("[data-application-files]");
        Assert.That(section.TextContent, Does.Contain("Další soubory"));
        Assert.That(section.TextContent, Does.Contain("Žádné další soubory"));
        Assert.That(section.TextContent, Does.Contain("Soubor sem přidáte tlačítkem Přidat soubor, nebo ho uložíte z přílohy e-mailu v Poště"));
        Assert.That(cut.FindAll("[data-file-id]"), Is.Empty);
    }

    [Test]
    public void FilesSection_ShowsTheAddButton_WithAndWithoutFiles()
    {
        var empty = RenderDocumentsTab();
        Assert.That(empty.Find("[data-application-files] [data-add-file]").TextContent.Trim(), Does.Contain("Přidat soubor"));

        _apiClient.FilesResult = new List<ApplicationFileResponse> { CreateFile() };
        var withFiles = RenderDocumentsTab();
        Assert.That(withFiles.Find("[data-application-files] [data-add-file]"), Is.Not.Null);
    }

    [Test]
    public void FilesSection_ShowsLoadingSkeleton_UntilTheListArrives_AndDoesNotHideTheDocuments()
    {
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse> { CreateDocument() };
        _apiClient.FilesGate = new TaskCompletionSource();
        var cut = RenderDocumentsTab();

        Assert.That(cut.Find("[data-files-loading]").QuerySelectorAll("[role='status'][aria-busy='true']"), Has.Length.EqualTo(1));
        Assert.That(cut.Find("[data-application-files]").TextContent, Does.Not.Contain("Žádné další soubory"));
        Assert.That(cut.Markup, Does.Contain("lekar.pdf"), "the documents do not wait for the files");

        _apiClient.FilesGate.SetResult();
        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-application-files]").TextContent, Does.Contain("Žádné další soubory")));
        Assert.That(cut.FindAll("[data-files-loading]"), Is.Empty);
    }

    [Test]
    public void FilesSection_LoadsOnlyWhenTheTabIsShown()
    {
        var cut = Render();
        Assert.That(_apiClient.FilesCallCount, Is.Zero);

        cut.FindAll("button").First(b => b.TextContent.Contains("Dokumenty")).Click();

        Assert.That(_apiClient.FilesCallCount, Is.EqualTo(1));
    }

    [Test]
    public void FilesSection_ShowsNameSizeSourceDateAndNote()
    {
        _apiClient.FilesResult = new List<ApplicationFileResponse>
        {
            CreateFile("alergie.pdf", 1024 * 300, ApplicationFileSource.InboundEmail, "Posláno rodičem z e-mailu 16. 6.", new DateTime(2025, 6, 16, 8, 0, 0, DateTimeKind.Utc)),
            CreateFile("rozvrh.docx", 2 * 1024 * 1024, ApplicationFileSource.Organizer),
        };
        var cut = RenderDocumentsTab();

        Assert.That(FileNames(cut), Is.EqualTo(new[] { "alergie.pdf", "rozvrh.docx" }));
        var rows = cut.FindAll("[data-application-files] [data-file-id]");
        // One file size format with the decimal comma (D-070); the time is a UTC instant shown in Prague time (summer: UTC+2).
        Assert.That(rows[0].TextContent, Does.Contain("300,0 KB"));
        Assert.That(rows[0].TextContent, Does.Contain("Z e-mailu"));
        Assert.That(rows[0].TextContent, Does.Contain("16.06.2025 10:00"));
        Assert.That(rows[0].QuerySelector("[data-file-note]")!.TextContent.Trim(), Is.EqualTo("Poznámka (vidíte jen vy): Posláno rodičem z e-mailu 16. 6."));
        Assert.That(rows[1].TextContent, Does.Contain("2,0 MB"));
        Assert.That(rows[1].TextContent, Does.Contain("Přidáno ručně"));
        Assert.That(rows[1].QuerySelector("[data-file-note]"), Is.Null, "no note, no line for it");
        Assert.That(cut.FindAll("[data-application-files] ul > li"), Has.Count.EqualTo(2));
    }

    [Test]
    public void FilesSection_LabelsAFileTheParentAdded()
    {
        _apiClient.FilesResult = new List<ApplicationFileResponse>
        {
            CreateFile("od-rodice.pdf", source: ApplicationFileSource.Parent),
        };
        var cut = RenderDocumentsTab();

        var row = cut.Find("[data-application-files] [data-file-id]");
        Assert.That(row.TextContent, Does.Contain("Přidal rodič"));
        Assert.That(row.TextContent, Does.Not.Contain("Přidáno ručně"));
        Assert.That(row.QuerySelector("[data-file-note]"), Is.Null, "the parent adds no note");
        Assert.That(row.QuerySelector("[data-delete-file]"), Is.Not.Null, "the organizer may delete a file of the parent");
    }

    [Test]
    public void FilesSection_LoadFailure_ShowsAnErrorWithRetry_AndTheDocumentsStay()
    {
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse> { CreateDocument() };
        _apiClient.FilesFailure = new ApiException("boom", 500, string.Empty, null!, null!);
        var cut = RenderDocumentsTab();

        var section = cut.Find("[data-application-files]");
        Assert.That(section.TextContent, Does.Not.Contain("Žádné další soubory"), "a failed load must not look like an empty list");
        Assert.That(section.QuerySelector("[data-inline-error]")!.TextContent, Does.Contain("Další soubory se nepodařilo načíst."));
        Assert.That(cut.Markup, Does.Contain("lekar.pdf"));
        Assert.That(cut.FindAll("[data-error-state]"), Is.Empty, "the documents loaded");

        _apiClient.FilesFailure = null;
        _apiClient.FilesResult = new List<ApplicationFileResponse> { CreateFile("alergie.pdf") };
        cut.Find("[data-inline-retry]").Click();

        cut.WaitForAssertion(() => Assert.That(FileNames(cut), Is.EqualTo(new[] { "alergie.pdf" })));
        Assert.That(cut.FindAll("[data-inline-error]"), Is.Empty);
    }

    [Test]
    public void FilesSection_NetworkFailure_SaysTheConnection()
    {
        _apiClient.FilesFailure = new HttpRequestException("offline");
        var cut = RenderDocumentsTab();

        Assert.That(cut.Find("[data-inline-error]").TextContent, Does.Contain("Nepodařilo se připojit k serveru."));
    }

    [Test]
    public void DocumentsFailure_DoesNotHideTheFiles()
    {
        _apiClient.DocumentsAllException = new ApiException("boom", 500, string.Empty, null!, null!);
        _apiClient.FilesResult = new List<ApplicationFileResponse> { CreateFile("alergie.pdf") };
        var cut = RenderDocumentsTab();

        Assert.That(cut.FindAll("[data-error-state]"), Has.Count.EqualTo(1));
        Assert.That(FileNames(cut), Is.EqualTo(new[] { "alergie.pdf" }));
    }

    // ============================================================
    // DOWNLOAD
    // ============================================================

    [Test]
    public void FilesSection_Download_CallsTheFileAddressOfTheApplication()
    {
        var file = CreateFile("alergie.pdf");
        _apiClient.FilesResult = new List<ApplicationFileResponse> { file };
        var cut = RenderDocumentsTab();

        var button = cut.Find("[data-application-files] [data-download-file]");
        Assert.That(button.GetAttribute("aria-label"), Is.EqualTo("Stáhnout soubor alergie.pdf"));
        button.Click();

        Assert.That(_fileDownloadService.LastUrl, Is.EqualTo($"api/applications/{TestApplicationId}/files/{file.Id}/file"));
        Assert.That(_fileDownloadService.LastFallbackFileName, Is.EqualTo("alergie.pdf"));
        Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Soubor byl stažen."));
    }

    [Test]
    public void FilesSection_DownloadFailure_ShowsTheError()
    {
        _fileDownloadService.ShouldThrow = new HttpRequestException("offline");
        _apiClient.FilesResult = new List<ApplicationFileResponse> { CreateFile() };
        var cut = RenderDocumentsTab();

        cut.Find("[data-application-files] [data-download-file]").Click();

        Assert.That(_notificationService.LastErrorMessage, Is.EqualTo("Nepodařilo se připojit k serveru."));
        Assert.That(_notificationService.SuccessMessages, Is.Empty);
    }

    // ============================================================
    // DELETE, CONFIRMED
    // ============================================================

    [Test]
    public void FilesSection_Delete_AsksFirst_AndNothingIsDeletedUntilConfirmed()
    {
        _apiClient.FilesResult = new List<ApplicationFileResponse> { CreateFile("alergie.pdf") };
        var cut = RenderDocumentsTab();

        var button = cut.Find("[data-application-files] [data-delete-file]");
        Assert.That(button.GetAttribute("aria-label"), Is.EqualTo("Smazat soubor alergie.pdf"));
        button.Click();

        var dialog = cut.Find("[role='dialog']");
        Assert.That(dialog.TextContent, Does.Contain("Smazat soubor"));
        Assert.That(dialog.TextContent, Does.Contain("Opravdu chcete smazat soubor „alergie.pdf“?"));
        Assert.That(dialog.TextContent, Does.Contain("Soubor zmizí z přihlášky i rodiči a nelze ho vrátit zpět."));
        Assert.That(dialog.TextContent, Does.Contain("Původní e-mail v Poště zůstane."));
        Assert.That(_apiClient.DeletedFileIds, Is.Empty);
        Assert.That(FileNames(cut), Is.EqualTo(new[] { "alergie.pdf" }));
    }

    [Test]
    public void FilesSection_Delete_OfAManuallyAddedFile_DoesNotPromiseAnEmail()
    {
        _apiClient.FilesResult = new List<ApplicationFileResponse> { CreateFile("rozvrh.docx", source: ApplicationFileSource.Organizer) };
        var cut = RenderDocumentsTab();

        cut.Find("[data-delete-file]").Click();

        Assert.That(cut.Find("[role='dialog']").TextContent, Does.Not.Contain("Původní e-mail"));
    }

    [Test]
    public void FilesSection_Delete_OfAFileTheParentAdded_SaysTheParentIsNotToldAndNoEmailRemains()
    {
        _apiClient.FilesResult = new List<ApplicationFileResponse> { CreateFile("od-rodice.pdf", source: ApplicationFileSource.Parent) };
        var cut = RenderDocumentsTab();

        cut.Find("[data-delete-file]").Click();

        var text = cut.Find("[role='dialog']").TextContent;
        Assert.That(text, Does.Contain("Soubor přidal rodič; o smazání se nedozví."));
        Assert.That(text, Does.Not.Contain("Původní e-mail"));
    }

    [Test]
    public void FilesSection_Delete_Confirmed_DeletesTheFile_AndTheOthersStay()
    {
        var first = CreateFile("alergie.pdf");
        var second = CreateFile("rozvrh.docx");
        _apiClient.FilesResult = new List<ApplicationFileResponse> { first, second };
        var cut = RenderDocumentsTab();

        cut.FindAll("[data-delete-file]")[0].Click();
        cut.Find("[role='dialog'] [data-confirm]").Click();

        Assert.That(_apiClient.DeletedFileIds, Is.EqualTo(new[] { first.Id }));
        Assert.That(FileNames(cut), Is.EqualTo(new[] { "rozvrh.docx" }));
        Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Soubor byl smazán."));
        Assert.That(cut.FindAll("[role='dialog']"), Is.Empty);
    }

    // The deleted file's button is gone with it, so the focus would drop to the top of the page: it goes to "Přidat soubor".
    [Test]
    public void FilesSection_Delete_Confirmed_GivesTheFocusToTheAddButton()
    {
        _apiClient.FilesResult = new List<ApplicationFileResponse> { CreateFile("alergie.pdf"), CreateFile("rozvrh.docx") };
        var cut = RenderDocumentsTab();
        var addButton = cut.Find("[data-application-files] [data-add-file]").GetAttribute("blazor:elementReference");
        Assert.That(addButton, Is.Not.Null.And.Not.Empty, "the id is printed in the render that created the button");

        cut.FindAll("[data-delete-file]")[0].Click();
        cut.Find("[role='dialog'] [data-confirm]").Click();

        cut.WaitForAssertion(() => Assert.That(FocusCalls(), Has.Count.EqualTo(1)));
        Assert.That(((ElementReference)FocusCalls()[0].Arguments[0]!).Id, Is.EqualTo(addButton));
    }

    [Test]
    public void FilesSection_Delete_Failure_DoesNotMoveTheFocus()
    {
        _apiClient.FilesResult = new List<ApplicationFileResponse> { CreateFile() };
        _apiClient.FileDeleteFailure = ApiErrorResponses.ServiceError(404, "Soubor nenalezen.");
        var cut = RenderDocumentsTab();

        cut.Find("[data-delete-file]").Click();
        cut.Find("[role='dialog'] [data-confirm]").Click();

        Assert.That(FocusCalls(), Is.Empty, "the file and its button stay");
    }

    private IReadOnlyList<JSRuntimeInvocation> FocusCalls() =>
        _ctx.JSInterop.Invocations.Where(i => i.Identifier == "Tabormat.focusIfLost").ToList();

    [Test]
    public void FilesSection_Delete_OfTheLastFile_ShowsTheEmptyState()
    {
        _apiClient.FilesResult = new List<ApplicationFileResponse> { CreateFile() };
        var cut = RenderDocumentsTab();

        cut.Find("[data-delete-file]").Click();
        cut.Find("[role='dialog'] [data-confirm]").Click();

        Assert.That(cut.Find("[data-application-files]").TextContent, Does.Contain("Žádné další soubory"));
    }

    [Test]
    public void FilesSection_Delete_Cancelled_KeepsTheFile()
    {
        _apiClient.FilesResult = new List<ApplicationFileResponse> { CreateFile("alergie.pdf") };
        var cut = RenderDocumentsTab();

        cut.Find("[data-delete-file]").Click();
        cut.Find("[role='dialog'] [data-cancel]").Click();

        Assert.That(_apiClient.DeletedFileIds, Is.Empty);
        Assert.That(FileNames(cut), Is.EqualTo(new[] { "alergie.pdf" }));
        Assert.That(cut.FindAll("[role='dialog']"), Is.Empty);
        Assert.That(_notificationService.History, Is.Empty);
    }

    [Test]
    public void FilesSection_Delete_Failure_KeepsTheFile_AndShowsTheServersReason()
    {
        _apiClient.FilesResult = new List<ApplicationFileResponse> { CreateFile("alergie.pdf") };
        _apiClient.FileDeleteFailure = ApiErrorResponses.ServiceError(404, "Soubor nenalezen.");
        var cut = RenderDocumentsTab();

        cut.Find("[data-delete-file]").Click();
        cut.Find("[role='dialog'] [data-confirm]").Click();

        Assert.That(_notificationService.LastErrorMessage, Is.EqualTo("Soubor nenalezen."));
        Assert.That(_notificationService.SuccessMessages, Is.Empty);
        Assert.That(FileNames(cut), Is.EqualTo(new[] { "alergie.pdf" }), "what the server did not delete stays in the list");
    }

    [Test]
    public void FilesSection_Delete_Failure_WithoutAMessage_UsesTheFallbackOfTheAction()
    {
        _apiClient.FilesResult = new List<ApplicationFileResponse> { CreateFile() };
        _apiClient.FileDeleteFailure = new ApiException("boom", 500, string.Empty, null!, null!);
        var cut = RenderDocumentsTab();

        cut.Find("[data-delete-file]").Click();
        cut.Find("[role='dialog'] [data-confirm]").Click();

        Assert.That(_notificationService.LastErrorMessage, Is.EqualTo("Soubor se nepodařilo smazat."));
    }

    // ============================================================
    // ADD BY HAND (B-291)
    // ============================================================

    private static void SelectFile(IRenderedComponent<ApplicationDetailPage> cut, string name = "rozvrh.docx", string contentType = "application/octet-stream", long size = 2048) =>
        BrowserFiles.Select(cut, "[data-application-file-add]", new FakeBrowserFile(name, contentType, size));

    private IRenderedComponent<ApplicationDetailPage> OpenAddDialog()
    {
        var cut = RenderDocumentsTab();
        cut.Find("[data-application-files] [data-add-file]").Click();
        return cut;
    }

    [Test]
    public void Add_Click_OpensTheDialog_WithTheTypesTheNoteAndTheNoNotificationSentence()
    {
        var cut = OpenAddDialog();

        var dialog = cut.Find("[role='dialog']");
        Assert.That(dialog.TextContent, Does.Contain("Přidat další soubor"));
        Assert.That(dialog.TextContent, Does.Contain("Rodič ho uvidí a může stáhnout, e-mail o tom ale nedostane."));
        Assert.That(dialog.QuerySelector("[data-upload-hint]")!.TextContent, Does.Contain("PDF, JPG, JPEG, PNG, HEIC, DOC, DOCX, ODT, XLS, XLSX, TXT (max. 20 MB)"));
        Assert.That(dialog.QuerySelector("textarea")!.GetAttribute("maxlength"), Is.EqualTo("500"));
        Assert.That(dialog.QuerySelector("[data-application-file-add-selected]"), Is.Null);
        Assert.That(_apiClient.UploadedFiles, Is.Empty);
    }

    [Test]
    public void Add_WithoutAFile_AsksForOne_AndSendsNothing()
    {
        var cut = OpenAddDialog();

        cut.Find("[data-application-file-add-save]").Click();

        Assert.That(cut.Find("[data-application-file-add-error]").TextContent, Does.Contain("Vyberte soubor, který chcete přidat."));
        Assert.That(_apiClient.UploadedFiles, Is.Empty);
        Assert.That(cut.Find("[role='dialog']"), Is.Not.Null);
    }

    [Test]
    public void Add_FileAndNote_AreSent_TheFileIsListedByHand_AndTheDialogCloses()
    {
        var cut = OpenAddDialog();
        SelectFile(cut, "rozvrh.docx", size: 2048);
        Assert.That(cut.Find("[data-application-file-add-selected]").TextContent, Does.Contain("rozvrh.docx"));
        Assert.That(cut.Find("[data-application-file-add-selected]").TextContent, Does.Contain("2,0 KB"));
        cut.Find("[role='dialog'] textarea").Input("  Rozvrh z jarního srazu  ");

        cut.Find("[data-application-file-add-save]").Click();

        Assert.That(_apiClient.UploadedFiles, Is.EqualTo(new[] { ("rozvrh.docx", (string?)"Rozvrh z jarního srazu", 2048L) }));
        Assert.That(cut.FindAll("[role='dialog']"), Is.Empty);
        Assert.That(FileNames(cut), Is.EqualTo(new[] { "rozvrh.docx" }));
        var row = cut.Find("[data-application-files] [data-file-id]");
        Assert.That(row.TextContent, Does.Contain("Přidáno ručně"));
        Assert.That(row.QuerySelector("[data-file-note]")!.TextContent.Trim(), Is.EqualTo("Poznámka (vidíte jen vy): Rozvrh z jarního srazu"));
        Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Soubor byl přidán."));
        Assert.That(cut.Find("[data-application-files]").TextContent, Does.Not.Contain("Žádné další soubory"));
    }

    [Test]
    public void Add_WithoutANote_SendsAnEmptyOne()
    {
        // The generated client refuses a null form field.
        var cut = OpenAddDialog();
        SelectFile(cut);

        cut.Find("[data-application-file-add-save]").Click();

        Assert.That(_apiClient.UploadedFiles.Single().Note, Is.EqualTo(string.Empty));
        Assert.That(cut.Find("[data-application-files] [data-file-id]").QuerySelector("[data-file-note]"), Is.Null);
    }

    [Test]
    public void Add_ToExistingFiles_AppendsTheNewOne()
    {
        _apiClient.FilesResult = new List<ApplicationFileResponse> { CreateFile("alergie.pdf") };
        var cut = OpenAddDialog();
        SelectFile(cut, "rozvrh.docx");

        cut.Find("[data-application-file-add-save]").Click();

        Assert.That(FileNames(cut), Is.EqualTo(new[] { "alergie.pdf", "rozvrh.docx" }));
    }

    [TestCase("program.exe", 1024, "Soubor 'program.exe' má nepodporovaný typ.")]
    [TestCase("sken.pdf", 21 * 1024 * 1024, "Soubor 'sken.pdf' překračuje maximální velikost 20 MB.")]
    public void Add_InvalidFile_IsRefusedAtThePicker_AndNothingIsSent(string fileName, int size, string expectedError)
    {
        var cut = OpenAddDialog();

        SelectFile(cut, fileName, "application/octet-stream", size);

        Assert.That(cut.Find("[role='dialog'] [data-upload-error]").TextContent, Does.Contain(expectedError));
        Assert.That(cut.FindAll("[data-application-file-add-selected]"), Is.Empty);
        cut.Find("[data-application-file-add-save]").Click();
        Assert.That(cut.Find("[data-application-file-add-error]").TextContent, Does.Contain("Vyberte soubor"));
        Assert.That(_apiClient.UploadedFiles, Is.Empty);
    }

    // The refused pick replaces the earlier one: "Přidat soubor" must not send a file the dialog no longer shows as chosen.
    [TestCase("program.exe", 1024, "Soubor 'program.exe' má nepodporovaný typ.")]
    [TestCase("sken.pdf", 21 * 1024 * 1024, "Soubor 'sken.pdf' překračuje maximální velikost 20 MB.")]
    public void Add_AValidPick_ThenARefusedOne_DropsTheFirst_AndNothingIsSent(string fileName, int size, string expectedError)
    {
        var cut = OpenAddDialog();
        SelectFile(cut, "rozvrh.docx");
        Assert.That(cut.Find("[data-application-file-add-selected]").TextContent, Does.Contain("rozvrh.docx"));

        SelectFile(cut, fileName, "application/octet-stream", size);

        Assert.That(cut.Find("[role='dialog'] [data-upload-error]").TextContent, Does.Contain(expectedError));
        Assert.That(cut.FindAll("[data-application-file-add-selected]"), Is.Empty);
        cut.Find("[data-application-file-add-save]").Click();
        Assert.That(cut.Find("[data-application-file-add-error]").TextContent, Does.Contain("Vyberte soubor"));
        Assert.That(_apiClient.UploadedFiles, Is.Empty);
    }

    [Test]
    public void Add_Failure_ShowsTheServersReason_KeepsTheDialogAndTheFile_AndAddsNothing()
    {
        _apiClient.FileUploadFailure = ApiErrorResponses.ServiceError(400, "Obsah souboru neodpovídá jeho typu.");
        var cut = OpenAddDialog();
        SelectFile(cut, "rozvrh.docx");

        cut.Find("[data-application-file-add-save]").Click();

        Assert.That(cut.Find("[data-application-file-add-error]").TextContent, Does.Contain("Obsah souboru neodpovídá jeho typu."));
        Assert.That(cut.Find("[data-application-file-add-selected]").TextContent, Does.Contain("rozvrh.docx"), "a retry needs no new pick");
        Assert.That(FileNames(cut), Is.Empty);
        Assert.That(_notificationService.SuccessMessages, Is.Empty);
        Assert.That(cut.Find("[data-application-file-add-save]").HasAttribute("disabled"), Is.False);
    }

    [Test]
    public void Add_Failure_ThenRetry_Succeeds()
    {
        _apiClient.FileUploadFailure = new HttpRequestException("offline");
        var cut = OpenAddDialog();
        SelectFile(cut, "rozvrh.docx");
        cut.Find("[data-application-file-add-save]").Click();
        Assert.That(cut.Find("[data-application-file-add-error]").TextContent, Does.Contain("Nepodařilo se připojit k serveru."));

        _apiClient.FileUploadFailure = null;
        cut.Find("[data-application-file-add-save]").Click();

        Assert.That(cut.FindAll("[role='dialog']"), Is.Empty);
        Assert.That(FileNames(cut), Is.EqualTo(new[] { "rozvrh.docx" }));
    }

    [Test]
    public void Add_Failure_WithoutAMessage_UsesTheFallback()
    {
        _apiClient.FileUploadFailure = new ApiException("boom", 500, string.Empty, null!, null!);
        var cut = OpenAddDialog();
        SelectFile(cut);

        cut.Find("[data-application-file-add-save]").Click();

        Assert.That(cut.Find("[data-application-file-add-error]").TextContent, Does.Contain("Soubor se nepodařilo přidat."));
    }

    [Test]
    public void Add_RateLimit_ShowsTheServersMessage()
    {
        _apiClient.FileUploadFailure = new ApiException("Too many", 429, "{\"error\":\"Příliš mnoho nahrávání. Zkuste to později.\"}", null!, null!);
        var cut = OpenAddDialog();
        SelectFile(cut);

        cut.Find("[data-application-file-add-save]").Click();

        Assert.That(cut.Find("[data-application-file-add-error]").TextContent, Does.Contain("Příliš mnoho nahrávání. Zkuste to později."));
    }

    [Test]
    public void Add_Cancel_ClosesTheDialog_AndTheNextOpeningStartsEmpty()
    {
        var cut = OpenAddDialog();
        SelectFile(cut, "rozvrh.docx");
        cut.Find("[role='dialog'] textarea").Input("Poznámka");

        cut.Find("[data-application-file-add-cancel]").Click();

        Assert.That(cut.FindAll("[role='dialog']"), Is.Empty);
        Assert.That(_apiClient.UploadedFiles, Is.Empty);

        cut.Find("[data-application-files] [data-add-file]").Click();
        Assert.That(cut.FindAll("[data-application-file-add-selected]"), Is.Empty);
        Assert.That(cut.Find("[role='dialog'] textarea").TextContent, Is.Empty);
    }

    [Test]
    public void Add_TheCloseButton_ClosesTheDialog()
    {
        var cut = OpenAddDialog();

        cut.Find("[role='dialog'] [data-dialog-dismiss]").Click();

        Assert.That(cut.FindAll("[role='dialog']"), Is.Empty);
        Assert.That(_apiClient.UploadedFiles, Is.Empty);
    }

    // ============================================================
    // THE DOCUMENT THE ORGANIZER UPLOADED FOR THE PARENT
    // ============================================================

    [Test]
    public void DocumentsTab_DocumentSavedByTheOrganizer_IsLabelledAndCanBeRemoved()
    {
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse>
        {
            CreateDocument("od-rodice.pdf", byOrganizer: false),
            CreateDocument("z-emailu.pdf", byOrganizer: true),
        };
        var cut = RenderDocumentsTab();

        var rows = cut.FindAll("[data-document-id]");
        Assert.That(rows[0].QuerySelector("[data-uploaded-by-organizer]"), Is.Null);
        Assert.That(rows[0].QuerySelector("[data-remove-document]"), Is.Null, "a document the parent uploaded is not the organizer's to remove (409)");
        Assert.That(rows[1].QuerySelector("[data-uploaded-by-organizer]")!.TextContent.Trim(), Is.EqualTo("Nahrál pořadatel"));
        Assert.That(rows[1].QuerySelector("[data-remove-document]")!.GetAttribute("aria-label"), Is.EqualTo("Odebrat dokument z-emailu.pdf"));
    }

    [Test]
    public void DocumentsTab_Remove_AsksFirst_AndSaysTheParentGetsNoEmail()
    {
        var doc = CreateDocument("z-emailu.pdf", byOrganizer: true);
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse> { doc };
        var cut = RenderDocumentsTab();

        cut.Find("[data-remove-document]").Click();

        var dialog = cut.Find("[role='dialog']");
        Assert.That(dialog.TextContent, Does.Contain("Odebrat dokument"));
        Assert.That(dialog.TextContent, Does.Contain("Dokument „Potvrzení od lékaře“ (z-emailu.pdf) jste uložili za rodiče."));
        Assert.That(dialog.TextContent, Does.Contain("rodič o tom nedostane e-mail"));
        Assert.That(dialog.TextContent, Does.Contain("Požadovaný dokument pak bude znovu chybět"));
        Assert.That(_apiClient.RemovedDocumentIds, Is.Empty);
        Assert.That(cut.Find("[data-document-id]"), Is.Not.Null);
    }

    [Test]
    public void DocumentsTab_Remove_Confirmed_RemovesTheDocument_AndTheOthersStay()
    {
        var mine = CreateDocument("z-emailu.pdf", byOrganizer: true);
        var parents = CreateDocument("od-rodice.pdf", byOrganizer: false);
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse> { mine, parents };
        var cut = RenderDocumentsTab();

        cut.Find("[data-remove-document]").Click();
        cut.Find("[role='dialog'] [data-confirm]").Click();

        Assert.That(_apiClient.RemovedDocumentIds, Is.EqualTo(new[] { mine.Id }));
        Assert.That(cut.FindAll("[data-document-id]").Select(r => r.GetAttribute("data-document-id")), Is.EqualTo(new[] { parents.Id.ToString() }));
        Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Dokument byl odebrán."));
        Assert.That(cut.FindAll("[role='dialog']"), Is.Empty);
    }

    [Test]
    public void DocumentsTab_Remove_OfTheLastDocument_ShowsTheEmptyState()
    {
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse> { CreateDocument(byOrganizer: true) };
        var cut = RenderDocumentsTab();

        cut.Find("[data-remove-document]").Click();
        cut.Find("[role='dialog'] [data-confirm]").Click();

        Assert.That(cut.Markup, Does.Contain("Žádné dokumenty"));
    }

    [Test]
    public void DocumentsTab_Remove_Cancelled_KeepsTheDocument()
    {
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse> { CreateDocument(byOrganizer: true) };
        var cut = RenderDocumentsTab();

        cut.Find("[data-remove-document]").Click();
        cut.Find("[role='dialog'] [data-cancel]").Click();

        Assert.That(_apiClient.RemovedDocumentIds, Is.Empty);
        Assert.That(cut.FindAll("[data-document-id]"), Has.Count.EqualTo(1));
        Assert.That(_notificationService.History, Is.Empty);
    }

    [Test]
    public void DocumentsTab_Remove_Failure_KeepsTheDocument_AndShowsTheServersReason()
    {
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse> { CreateDocument(byOrganizer: true) };
        _apiClient.DocumentRemoveFailure = ApiErrorResponses.ServiceError(409, "Dokument nahrál rodič, pořadatel ho odebrat nesmí.");
        var cut = RenderDocumentsTab();

        cut.Find("[data-remove-document]").Click();
        cut.Find("[role='dialog'] [data-confirm]").Click();

        Assert.That(_notificationService.LastErrorMessage, Is.EqualTo("Dokument nahrál rodič, pořadatel ho odebrat nesmí."));
        Assert.That(_notificationService.SuccessMessages, Is.Empty);
        Assert.That(cut.FindAll("[data-document-id]"), Has.Count.EqualTo(1));
    }

    [Test]
    public void DocumentsTab_Remove_NetworkFailure_SaysTheConnection()
    {
        _apiClient.DocumentsAllResult = new List<ApplicationDocumentListItemResponse> { CreateDocument(byOrganizer: true) };
        _apiClient.DocumentRemoveFailure = new HttpRequestException("offline");
        var cut = RenderDocumentsTab();

        cut.Find("[data-remove-document]").Click();
        cut.Find("[role='dialog'] [data-confirm]").Click();

        Assert.That(_notificationService.LastErrorMessage, Is.EqualTo("Nepodařilo se připojit k serveru."));
    }
}
