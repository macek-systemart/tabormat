using Bunit;
using Microsoft.AspNetCore.Components;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using ApplicationDetailPage = Tabormat.Frontend.Pages.Parent.ApplicationDetail;

namespace Tabormat.Frontend.Tests.Components.Parent.ApplicationDetail;

/// <summary>
/// Dokumenty, the "Další soubory" of the application (ParentApplicationFilesSection): what the organizer saved (D-098) can be downloaded,
/// what the parent added himself (B-290, D-103) can be taken back, and a submitted application offers to add one more. Nothing at all when
/// there are no files and none can be added (a cancelled or rejected application).
/// </summary>
[TestFixture]
public class ParentApplicationFilesSectionTests : ParentApplicationDetailTestBase
{
    private IRenderedComponent<ApplicationDetailPage> RenderDocumentsTab()
    {
        var cut = Render();
        cut.FindAll("button[role='tab']").First(tab => tab.TextContent.Contains("Dokumenty")).Click();
        return cut;
    }

    private static ApplicationFileResponse CreateFile(
        string name = "alergie.pdf", long size = 1024 * 300, string? note = null, ApplicationFileSource source = ApplicationFileSource.InboundEmail) => new()
    {
        Id = Guid.NewGuid(),
        ApplicationId = TestApplicationId,
        FileName = name,
        ContentType = "application/pdf",
        Size = size,
        CreatedAt = new DateTime(2026, 2, 16, 8, 0, 0, DateTimeKind.Utc),
        Source = source,
        Note = note,
    };

    private static IReadOnlyList<string> FileNames(IRenderedComponent<ApplicationDetailPage> cut) =>
        cut.FindAll("[data-application-files] [data-file-id] p.font-medium").Select(p => p.TextContent.Trim()).ToList();

    private void SelectFile(IRenderedComponent<ApplicationDetailPage> cut, string name = "potvrzeni.pdf", string contentType = "application/pdf", long size = 1024) =>
        BrowserFiles.Select(cut, "[data-add-file-form]", new FakeBrowserFile(name, contentType, size));

    [Test]
    public void FilesSection_WithoutFiles_ForACancelledApplication_IsNotShown()
    {
        // Nothing can be added to a cancelled application, so an empty section would only confuse.
        _apiClient.ApplicationResult = CreateApplication(ApplicationStatus.Cancelled);
        var cut = RenderDocumentsTab();

        Assert.That(_apiClient.FilesCallCount, Is.EqualTo(1));
        Assert.That(cut.FindAll("[data-application-files]"), Is.Empty);
        Assert.That(cut.Markup, Does.Not.Contain("Další soubory"));
        Assert.That(cut.Markup, Does.Not.Contain("Žádné další soubory"));
    }

    [Test]
    public void FilesSection_WithoutFiles_ForARejectedApplication_IsNotShown()
    {
        _apiClient.ApplicationResult = CreateApplication(ApplicationStatus.Rejected);
        var cut = RenderDocumentsTab();

        Assert.That(cut.FindAll("[data-application-files]"), Is.Empty);
    }

    [Test]
    public void FilesSection_WithoutFiles_ForAnApplicationNotSubmitted_IsNotShown()
    {
        var application = CreateApplication();
        application.SubmittedAt = null;
        _apiClient.ApplicationResult = application;
        var cut = RenderDocumentsTab();

        Assert.That(cut.FindAll("[data-application-files]"), Is.Empty);
    }

    [Test]
    public void FilesSection_WithoutFiles_ForASubmittedApplication_OffersOnlyTheAddButton()
    {
        var cut = RenderDocumentsTab();

        var section = cut.Find("[data-application-files]");
        Assert.That(section.QuerySelector("h2")!.TextContent.Trim(), Is.EqualTo("Další soubory"));
        Assert.That(section.QuerySelectorAll("[data-file-id]"), Is.Empty);
        Assert.That(section.QuerySelector("[data-add-file]")!.TextContent.Trim(), Does.Contain("Přidat soubor"));
        Assert.That(section.QuerySelector("[data-add-file-form]"), Is.Null, "the form opens on a click, not before");
        Assert.That(section.TextContent, Does.Not.Contain("Žádné další soubory"));
    }

    [Test]
    public void FilesSection_ForASubmittedApplication_SaysTheOrganizerSeesTheFileButIsNotNotified()
    {
        var cut = RenderDocumentsTab();

        Assert.That(cut.Find("[data-application-files]").TextContent,
            Does.Contain("Pořadatel přidaný soubor uvidí, ale e-mail o něm nedostane."));
    }

    [Test]
    public void FilesSection_ForAClosedApplication_KeepsTheOldRead_OnlyText()
    {
        _apiClient.ApplicationResult = CreateApplication(ApplicationStatus.Cancelled);
        _apiClient.FilesResult = [CreateFile("alergie.pdf")];
        var cut = RenderDocumentsTab();

        var section = cut.Find("[data-application-files]");
        Assert.That(section.TextContent, Does.Contain("Soubory, které pořadatel uložil k vaší přihlášce"));
        Assert.That(section.QuerySelector("[data-add-file]"), Is.Null, "nothing is added to a cancelled application");
        Assert.That(section.TextContent, Does.Not.Contain("e-mail o něm nedostane"));
    }

    [Test]
    public void FilesSection_IsAskedForOnlyWhenTheDocumentsTabIsShown()
    {
        var cut = Render();
        Assert.That(_apiClient.FilesCallCount, Is.Zero);

        cut.FindAll("button[role='tab']").First(tab => tab.TextContent.Contains("Dokumenty")).Click();

        Assert.That(_apiClient.FilesCallCount, Is.EqualTo(1));
    }

    [Test]
    public void FilesSection_ShowsNothing_WhileLoading_ThenTheFiles()
    {
        // No skeleton: for a parent without files it would appear and vanish, shifting the page.
        _apiClient.FilesGate = new TaskCompletionSource();
        _apiClient.FilesResult = [CreateFile("alergie.pdf")];
        var cut = RenderDocumentsTab();

        Assert.That(cut.FindAll("[data-application-files]"), Is.Empty);
        Assert.That(cut.FindAll("[data-tab-content='documents'] [aria-busy='true']"), Is.Empty);

        _apiClient.FilesGate.SetResult();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-application-files] [data-file-id]"), Has.Count.EqualTo(1)));
    }

    [Test]
    public void FilesSection_ListsTheFilesWithSizeAndDate_AndTheOrganizersFilesOnlyDownload()
    {
        _apiClient.FilesResult =
        [
            CreateFile("alergie.pdf", 1024 * 300),
            CreateFile("rozvrh.docx", 2 * 1024 * 1024),
        ];
        var cut = RenderDocumentsTab();

        var section = cut.Find("[data-application-files]");
        Assert.That(section.QuerySelector("h2")!.TextContent.Trim(), Is.EqualTo("Další soubory"));
        Assert.That(section.TextContent, Does.Contain("Soubory, které pořadatel uložil k vaší přihlášce"));
        var rows = section.QuerySelectorAll("[data-file-id]");
        Assert.That(rows.Select(r => r.QuerySelector("p.font-medium")!.TextContent.Trim()), Is.EqualTo(new[] { "alergie.pdf", "rozvrh.docx" }));
        // One file size format with the decimal comma (D-070); the time is a UTC instant shown in Prague time (winter: UTC+1).
        Assert.That(rows[0].TextContent, Does.Contain("300,0 KB"));
        Assert.That(rows[0].TextContent, Does.Contain("uloženo 16.02.2026 09:00"));
        Assert.That(rows[1].TextContent, Does.Contain("2,0 MB"));
        Assert.That(section.QuerySelectorAll("[data-delete-file]"), Is.Empty, "what the organizer saved is the organizer's to delete");
        Assert.That(section.QuerySelectorAll("[data-file-id] button"), Has.Length.EqualTo(2), "the only action on such a file is its download");
        Assert.That(section.QuerySelectorAll("button[data-download-file]"), Has.Length.EqualTo(2));
    }

    [Test]
    public void FilesSection_NeverShowsTheNote()
    {
        // The API sends no note to the parent; whatever came, the page has no place for it.
        _apiClient.FilesResult = [CreateFile("alergie.pdf", note: "Interní poznámka pořadatele")];
        var cut = RenderDocumentsTab();

        Assert.That(cut.Markup, Does.Not.Contain("Interní poznámka pořadatele"));
        Assert.That(cut.FindAll("[data-file-note]"), Is.Empty);
    }

    [Test]
    public void FilesSection_Download_CallsTheFileAddressOfTheApplication()
    {
        var file = CreateFile("alergie.pdf");
        _apiClient.FilesResult = [file];
        var cut = RenderDocumentsTab();

        var button = cut.Find("[data-application-files] [data-download-file]");
        Assert.That(button.GetAttribute("aria-label"), Is.EqualTo("Stáhnout soubor alergie.pdf"));
        button.Click();

        Assert.That(_fileDownloadService.LastUrl, Is.EqualTo($"api/applications/{TestApplicationId}/files/{file.Id}/file"));
        Assert.That(_fileDownloadService.LastFallbackFileName, Is.EqualTo("alergie.pdf"));
    }

    [Test]
    public void FilesSection_DownloadFailure_ShowsTheError()
    {
        _fileDownloadService.ShouldThrow = new HttpRequestException("offline");
        _apiClient.FilesResult = [CreateFile()];
        var cut = RenderDocumentsTab();

        cut.Find("[data-application-files] [data-download-file]").Click();

        Assert.That(_notificationService.LastErrorMessage, Is.EqualTo("Nepodařilo se připojit k serveru."));
    }

    [Test]
    public void FilesSection_LoadFailure_IsShownWithRetry_AndTheDocumentsStay()
    {
        _apiClient.FilesException = new ApiException("boom", 500, string.Empty, null!, null!);
        var cut = RenderDocumentsTab();

        var section = cut.Find("[data-application-files]");
        Assert.That(section.QuerySelector("[data-inline-error]")!.TextContent, Does.Contain("Další soubory se nepodařilo načíst."));
        Assert.That(cut.FindAll("[data-required-document-id]"), Has.Count.EqualTo(1), "the required documents are still there");

        _apiClient.FilesException = null;
        _apiClient.FilesResult = [CreateFile("alergie.pdf")];
        cut.Find("[data-inline-retry]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-application-files] [data-file-id]"), Has.Count.EqualTo(1)));
        Assert.That(cut.FindAll("[data-inline-error]"), Is.Empty);
    }

    [Test]
    public void FilesSection_NetworkFailure_SaysTheConnection()
    {
        _apiClient.FilesException = new HttpRequestException("offline");
        var cut = RenderDocumentsTab();

        Assert.That(cut.Find("[data-inline-error]").TextContent, Does.Contain("Nepodařilo se připojit k serveru."));
    }

    [Test]
    public void FilesSection_IsOnlyOnTheDocumentsTab()
    {
        _apiClient.FilesResult = [CreateFile("alergie.pdf")];
        var cut = Render();

        Assert.That(cut.Markup, Does.Not.Contain("alergie.pdf"));
        Assert.That(_apiClient.FilesCallCount, Is.Zero);
    }

    // ============================================================
    // ADD A FILE (B-290)
    // ============================================================

    [Test]
    public void Add_Click_OpensTheFormWithTheTypesAndTheLimit()
    {
        var cut = RenderDocumentsTab();

        cut.Find("[data-application-files] [data-add-file]").Click();

        var form = cut.Find("[data-application-files] [data-add-file-form]");
        Assert.That(form.QuerySelector("[data-upload-hint]")!.TextContent, Does.Contain("PDF, JPG, JPEG, PNG, HEIC, DOC, DOCX, ODT, XLS, XLSX, TXT (max. 20 MB)"));
        Assert.That(cut.FindAll("[data-add-file]"), Is.Empty, "the button gives way to the form");
        Assert.That(_apiClient.ParentFileUploads, Is.Empty, "opening the form sends nothing");
    }

    [Test]
    public void Add_Cancel_ClosesTheForm_AndSendsNothing()
    {
        var cut = RenderDocumentsTab();
        cut.Find("[data-add-file]").Click();

        cut.Find("[data-add-file-cancel]").Click();

        Assert.That(cut.FindAll("[data-add-file-form]"), Is.Empty);
        Assert.That(cut.Find("[data-add-file]"), Is.Not.Null);
        Assert.That(_apiClient.ParentFileUploads, Is.Empty);
    }

    [Test]
    public void Add_Upload_SendsTheFile_ListsItAsAddedByTheParent_AndClosesTheForm()
    {
        _apiClient.FilesResult = [CreateFile("rozvrh.docx")];
        var cut = RenderDocumentsTab();
        cut.Find("[data-add-file]").Click();

        SelectFile(cut, "potvrzeni.pdf");

        Assert.That(_apiClient.ParentFileUploads, Is.EqualTo(new[] { "potvrzeni.pdf" }));
        Assert.That(FileNames(cut), Is.EqualTo(new[] { "rozvrh.docx", "potvrzeni.pdf" }));
        var added = cut.FindAll("[data-application-files] [data-file-id]")[1];
        Assert.That(added.TextContent, Does.Contain("přidali jste vy 17.02.2026 09:00"));
        Assert.That(added.QuerySelector("[data-delete-file]"), Is.Not.Null, "what the parent added he can take back");
        Assert.That(cut.FindAll("[data-add-file-form]"), Is.Empty);
        Assert.That(cut.Find("[data-add-file]"), Is.Not.Null, "one more can follow");
        Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Soubor byl přidán k přihlášce."));
    }

    [Test]
    public void Add_Upload_ToAnEmptySection_ShowsTheFile()
    {
        var cut = RenderDocumentsTab();
        cut.Find("[data-add-file]").Click();

        SelectFile(cut, "foto.png", "image/png");

        Assert.That(FileNames(cut), Is.EqualTo(new[] { "foto.png" }));
    }

    [TestCase("program.exe", "application/octet-stream", 1024, "Soubor 'program.exe' má nepodporovaný typ.")]
    [TestCase("sken.pdf", "application/pdf", 21L * 1024 * 1024, "Soubor 'sken.pdf' překračuje maximální velikost 20 MB.")]
    public void Add_InvalidFile_IsRefusedWithoutCallingTheApi(string fileName, string contentType, long size, string expectedError)
    {
        var cut = RenderDocumentsTab();
        cut.Find("[data-add-file]").Click();

        SelectFile(cut, fileName, contentType, size);

        Assert.That(cut.Find("[data-add-file-form]").TextContent, Does.Contain(expectedError));
        Assert.That(_apiClient.ParentFileUploads, Is.Empty);
        Assert.That(FileNames(cut), Is.Empty);
    }

    [Test]
    public void Add_Failure_ShowsTheServersReason_KeepsTheForm_AndAddsNothing()
    {
        _apiClient.ParentFileUploadException = ApiErrorResponses.ServiceError(400, "Typ souboru '.exe' není povolen.");
        var cut = RenderDocumentsTab();
        cut.Find("[data-add-file]").Click();

        SelectFile(cut);

        Assert.That(cut.Find("[data-add-file-form] [data-upload-error]").TextContent, Is.EqualTo("Typ souboru '.exe' není povolen."));
        Assert.That(FileNames(cut), Is.Empty);
        Assert.That(_notificationService.SuccessMessages, Is.Empty);
        Assert.That(cut.FindAll("[data-add-file-uploading]"), Is.Empty, "the upload is over");
    }

    [Test]
    public void Add_Failure_WithoutAMessage_UsesTheFallback()
    {
        _apiClient.ParentFileUploadException = new ApiException("boom", 500, string.Empty, null!, null!);
        var cut = RenderDocumentsTab();
        cut.Find("[data-add-file]").Click();

        SelectFile(cut);

        Assert.That(cut.Find("[data-add-file-form] [data-upload-error]").TextContent, Is.EqualTo("Soubor se nepodařilo přidat."));
    }

    [Test]
    public void Add_NetworkFailure_SaysTheConnection()
    {
        _apiClient.ParentFileUploadException = new HttpRequestException("offline");
        var cut = RenderDocumentsTab();
        cut.Find("[data-add-file]").Click();

        SelectFile(cut);

        Assert.That(cut.Find("[data-add-file-form] [data-upload-error]").TextContent, Is.EqualTo("Nepodařilo se připojit k serveru."));
    }

    [Test]
    public void Add_RateLimit_ShowsTheServersMessage()
    {
        // The limiter answers 429 with { "error": ... } (no ProblemDetails): the text still reaches the parent.
        _apiClient.ParentFileUploadException = new ApiException("Too many", 429, "{\"error\":\"Příliš mnoho nahrávání. Zkuste to později.\"}", null!, null!);
        var cut = RenderDocumentsTab();
        cut.Find("[data-add-file]").Click();

        SelectFile(cut);

        Assert.That(cut.Find("[data-add-file-form] [data-upload-error]").TextContent, Is.EqualTo("Příliš mnoho nahrávání. Zkuste to později."));
    }

    // ===== Focus: the button gives way to the form and comes back; the keyboard must not start again from the top of the page =====

    private IReadOnlyList<JSRuntimeInvocation> FocusCalls() =>
        _ctx.JSInterop.Invocations.Where(i => i.Identifier == "Tabormat.focusIfLost").ToList();

    // bUnit prints the ElementReference id only in the render that created the element: read it right after that render.
    private static string RefId(IRenderedComponent<ApplicationDetailPage> cut, string selector)
    {
        var id = cut.Find(selector).GetAttribute("blazor:elementReference");
        Assert.That(id, Is.Not.Null.And.Not.Empty, $"the reference of {selector} is printed in the render that created it");
        return id!;
    }

    private void AssertLastFocusWentTo(string refId)
    {
        Assert.That(FocusCalls(), Is.Not.Empty);
        Assert.That(((ElementReference)FocusCalls()[^1].Arguments[0]!).Id, Is.EqualTo(refId));
    }

    [Test]
    public void Add_Open_MovesTheFocusToTheForm()
    {
        var cut = RenderDocumentsTab();

        cut.Find("[data-add-file]").Click();

        var form = cut.Find("[data-add-file-form]");
        Assert.That(form.GetAttribute("tabindex"), Is.EqualTo("-1"), "a target the focus can be moved to");
        AssertLastFocusWentTo(RefId(cut, "[data-add-file-form]"));
    }

    [Test]
    public void Add_Cancel_GivesTheFocusBackToTheButton()
    {
        var cut = RenderDocumentsTab();
        cut.Find("[data-add-file]").Click();

        cut.Find("[data-add-file-cancel]").Click();

        AssertLastFocusWentTo(RefId(cut, "[data-add-file]"));
    }

    [Test]
    public void Add_Upload_GivesTheFocusBackToTheButton()
    {
        var cut = RenderDocumentsTab();
        cut.Find("[data-add-file]").Click();

        SelectFile(cut, "potvrzeni.pdf");

        AssertLastFocusWentTo(RefId(cut, "[data-add-file]"));
    }

    [Test]
    public void Add_Upload_ReachingTheCap_MovesTheFocusNowhere()
    {
        // The button does not come back: the sentence about the cap stands there. focusIfLost is not asked to focus a button that is gone.
        _apiClient.FilesResult = Enumerable.Range(1, Tabormat.Shared.ApplicationFileLimits.MaxParentFilesPerApplication - 1)
            .Select(i => CreateFile($"soubor-{i}.pdf", source: ApplicationFileSource.Parent))
            .ToList();
        var cut = RenderDocumentsTab();
        cut.Find("[data-add-file]").Click();
        var calls = FocusCalls().Count;

        SelectFile(cut, "posledni.pdf");

        Assert.That(cut.FindAll("[data-files-limit]"), Has.Count.EqualTo(1));
        Assert.That(FocusCalls(), Has.Count.EqualTo(calls));
    }

    [Test]
    public void Add_AtTheCap_SaysSo_InsteadOfOfferingTheButton()
    {
        _apiClient.FilesResult = Enumerable.Range(1, Tabormat.Shared.ApplicationFileLimits.MaxParentFilesPerApplication)
            .Select(i => CreateFile($"soubor-{i}.pdf", source: ApplicationFileSource.Parent))
            .ToList();
        var cut = RenderDocumentsTab();

        var section = cut.Find("[data-application-files]");
        Assert.That(section.QuerySelector("[data-add-file]"), Is.Null);
        Assert.That(section.QuerySelector("[data-files-limit]")!.TextContent, Does.Contain("Přidali jste nejvyšší počet souborů (20)."));
        Assert.That(section.QuerySelectorAll("[data-delete-file]"), Has.Length.EqualTo(Tabormat.Shared.ApplicationFileLimits.MaxParentFilesPerApplication), "a file can be deleted to make room");
    }

    [Test]
    public void Add_TheCapCountsOnlyWhatTheParentAdded()
    {
        var files = Enumerable.Range(1, Tabormat.Shared.ApplicationFileLimits.MaxParentFilesPerApplication)
            .Select(i => CreateFile($"od-poradatele-{i}.pdf"))
            .ToList();
        _apiClient.FilesResult = files;
        var cut = RenderDocumentsTab();

        Assert.That(cut.Find("[data-application-files] [data-add-file]"), Is.Not.Null);
        Assert.That(cut.FindAll("[data-files-limit]"), Is.Empty);
    }

    // ============================================================
    // DELETE WHAT THE PARENT ADDED (B-290)
    // ============================================================

    [Test]
    public void Delete_IsOnlyOnTheFilesTheParentAdded()
    {
        _apiClient.FilesResult =
        [
            CreateFile("od-poradatele.pdf"),
            CreateFile("moje.pdf", source: ApplicationFileSource.Parent),
            CreateFile("rucne.docx", source: ApplicationFileSource.Organizer),
        ];
        var cut = RenderDocumentsTab();

        var rows = cut.FindAll("[data-application-files] [data-file-id]");
        Assert.That(rows[0].QuerySelector("[data-delete-file]"), Is.Null);
        Assert.That(rows[1].QuerySelector("[data-delete-file]")!.GetAttribute("aria-label"), Is.EqualTo("Smazat soubor moje.pdf"));
        Assert.That(rows[2].QuerySelector("[data-delete-file]"), Is.Null);
        Assert.That(rows[1].TextContent, Does.Contain("přidali jste vy"));
        Assert.That(rows[0].TextContent, Does.Contain("uloženo"));
    }

    [Test]
    public void Delete_AsksFirst_AndNothingIsDeletedUntilConfirmed()
    {
        _apiClient.FilesResult = [CreateFile("moje.pdf", source: ApplicationFileSource.Parent)];
        var cut = RenderDocumentsTab();

        cut.Find("[data-delete-file]").Click();

        var dialog = cut.Find("[role='dialog']");
        Assert.That(dialog.TextContent, Does.Contain("Opravdu chcete smazat soubor „moje.pdf“?"));
        Assert.That(dialog.TextContent, Does.Contain("Zmizí z přihlášky i pořadateli"));
        Assert.That(_apiClient.DeletedParentFileIds, Is.Empty);
        Assert.That(FileNames(cut), Is.EqualTo(new[] { "moje.pdf" }));
    }

    [Test]
    public void Delete_Confirmed_DeletesTheFile_AndTheOthersStay()
    {
        var mine = CreateFile("moje.pdf", source: ApplicationFileSource.Parent);
        var organizers = CreateFile("od-poradatele.pdf");
        _apiClient.FilesResult = [organizers, mine];
        var cut = RenderDocumentsTab();

        cut.Find("[data-delete-file]").Click();
        cut.Find("[role='dialog'] [data-confirm]").Click();

        Assert.That(_apiClient.DeletedParentFileIds, Is.EqualTo(new[] { mine.Id }));
        Assert.That(FileNames(cut), Is.EqualTo(new[] { "od-poradatele.pdf" }));
        Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Soubor byl smazán."));
        Assert.That(cut.FindAll("[role='dialog']"), Is.Empty);
    }

    [Test]
    public void Delete_Cancelled_KeepsTheFile()
    {
        _apiClient.FilesResult = [CreateFile("moje.pdf", source: ApplicationFileSource.Parent)];
        var cut = RenderDocumentsTab();

        cut.Find("[data-delete-file]").Click();
        cut.Find("[role='dialog'] [data-cancel]").Click();

        Assert.That(_apiClient.DeletedParentFileIds, Is.Empty);
        Assert.That(FileNames(cut), Is.EqualTo(new[] { "moje.pdf" }));
        Assert.That(cut.FindAll("[role='dialog']"), Is.Empty);
        Assert.That(_notificationService.History, Is.Empty);
    }

    [Test]
    public void Delete_Failure_KeepsTheFile_AndShowsTheServersReason()
    {
        _apiClient.FilesResult = [CreateFile("moje.pdf", source: ApplicationFileSource.Parent)];
        _apiClient.ParentFileDeleteException = ApiErrorResponses.ServiceError(404, "Soubor nenalezen.");
        var cut = RenderDocumentsTab();

        cut.Find("[data-delete-file]").Click();
        cut.Find("[role='dialog'] [data-confirm]").Click();

        Assert.That(_notificationService.LastErrorMessage, Is.EqualTo("Soubor nenalezen."));
        Assert.That(_notificationService.SuccessMessages, Is.Empty);
        Assert.That(FileNames(cut), Is.EqualTo(new[] { "moje.pdf" }));
    }

    // The deleted file's button is gone with it: the focus goes to "Přidat soubor" instead of the top of the page.
    [Test]
    public void Delete_Confirmed_GivesTheFocusToTheAddButton()
    {
        _apiClient.FilesResult = [CreateFile("moje.pdf", source: ApplicationFileSource.Parent)];
        var cut = RenderDocumentsTab();
        var addButton = RefId(cut, "[data-add-file]");

        cut.Find("[data-delete-file]").Click();
        cut.Find("[role='dialog'] [data-confirm]").Click();

        AssertLastFocusWentTo(addButton);
    }

    [Test]
    public void Delete_Confirmed_WhileTheFormIsOpen_GivesTheFocusToTheForm()
    {
        _apiClient.FilesResult = [CreateFile("moje.pdf", source: ApplicationFileSource.Parent)];
        var cut = RenderDocumentsTab();
        cut.Find("[data-add-file]").Click();
        var form = RefId(cut, "[data-add-file-form]");

        cut.Find("[data-delete-file]").Click();
        cut.Find("[role='dialog'] [data-confirm]").Click();

        AssertLastFocusWentTo(form);
    }

    [Test]
    public void Delete_Failure_DoesNotMoveTheFocus()
    {
        _apiClient.FilesResult = [CreateFile("moje.pdf", source: ApplicationFileSource.Parent)];
        _apiClient.ParentFileDeleteException = ApiErrorResponses.ServiceError(404, "Soubor nenalezen.");
        var cut = RenderDocumentsTab();

        cut.Find("[data-delete-file]").Click();
        cut.Find("[role='dialog'] [data-confirm]").Click();

        Assert.That(FocusCalls(), Is.Empty, "the file and its button stay");
    }

    [Test]
    public void Delete_OfAFileOfAClosedApplication_IsStillPossible()
    {
        // The parent takes back what he added whatever became of the application.
        _apiClient.ApplicationResult = CreateApplication(ApplicationStatus.Cancelled);
        _apiClient.FilesResult = [CreateFile("moje.pdf", source: ApplicationFileSource.Parent)];
        var cut = RenderDocumentsTab();

        Assert.That(cut.Find("[data-delete-file]"), Is.Not.Null);
        Assert.That(cut.FindAll("[data-add-file]"), Is.Empty);
    }
}
