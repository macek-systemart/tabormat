using Bunit;
using NUnit.Framework;
using Microsoft.AspNetCore.Components.Forms;
using Tabormat.Frontend.Components.Forms;

namespace Tabormat.Frontend.Tests.Components.Forms;

[TestFixture]
public class TmFileDropZoneTests : BunitContext
{
    // --- Structure ---

    [Test]
    public void RendersDropZone_WhenNoFileSelected()
    {
        var cut = Render<TmFileDropZone>();

        var dropZone = cut.Find("[data-dropzone]");
        Assert.That(dropZone, Is.Not.Null);
    }

    [Test]
    public void RendersUploadFileIcon()
    {
        var cut = Render<TmFileDropZone>();

        var icon = cut.Find("[data-dropzone] span.material-symbols-outlined");
        Assert.That(icon.TextContent.Trim(), Is.EqualTo("upload_file"));
    }

    [Test]
    public void RendersCzechDropText_SingleMode()
    {
        var cut = Render<TmFileDropZone>();

        var text = cut.Find("[data-dropzone-text]");
        Assert.That(text.TextContent, Does.Contain("Přetáhněte soubor nebo klikněte pro výběr"));
    }

    [Test]
    public void RendersCzechDropText_MultipleMode()
    {
        var cut = Render<TmFileDropZone>(p => p
            .Add(x => x.Multiple, true));

        var text = cut.Find("[data-dropzone-text]");
        Assert.That(text.TextContent, Does.Contain("Přetáhněte soubory nebo klikněte pro výběr"));
    }

    [Test]
    public void RendersAcceptHint_WithPdfAccept()
    {
        var cut = Render<TmFileDropZone>(p => p
            .Add(x => x.Accept, ".pdf"));

        var hint = cut.Find("[data-dropzone-hint]");
        Assert.That(hint.TextContent, Does.Contain("PDF"));
    }

    [Test]
    public void RendersMaxSizeHint_Default10MB()
    {
        var cut = Render<TmFileDropZone>();

        var hint = cut.Find("[data-dropzone-hint]");
        Assert.That(hint.TextContent, Does.Contain("max. 10 MB"));
    }

    [Test]
    public void RendersMaxSizeHint_Custom5MB()
    {
        var cut = Render<TmFileDropZone>(p => p
            .Add(x => x.MaxSizeBytes, 5L * 1024 * 1024));

        var hint = cut.Find("[data-dropzone-hint]");
        Assert.That(hint.TextContent, Does.Contain("max. 5 MB"));
    }

    [Test]
    public void FileInput_OverlaysDropZone_WhenNoFileSelected()
    {
        var cut = Render<TmFileDropZone>();

        var inputFile = cut.Find("[data-dropzone-area] > input[type='file']");
        Assert.That(inputFile.ClassList, Does.Not.Contain("hidden"), "display:none would make it unfocusable and undroppable");
        Assert.That(inputFile.ClassList, Does.Contain("absolute").And.Contain("inset-0").And.Contain("opacity-0"));
        Assert.That(inputFile.HasAttribute("tabindex"), Is.False);
    }

    [Test]
    public void FileInput_StaysInDomButOutOfTabOrder_WhenFileSelected()
    {
        // The consumer reads the selected IBrowserFile later (upload button) - the input must not leave the DOM.
        var cut = Render<TmFileDropZone>(p => p.Add(x => x.SelectedFileName, "faktura.pdf"));

        var inputFile = cut.Find("input[type='file']");
        Assert.That(inputFile.ClassList, Does.Contain("sr-only"));
        Assert.That(inputFile.GetAttribute("tabindex"), Is.EqualTo("-1"));
    }

    [Test]
    public void FileInput_IsDisabled_WhenDisabled()
    {
        var cut = Render<TmFileDropZone>(p => p.Add(x => x.Disabled, true));

        Assert.That(cut.Find("input[type='file']").HasAttribute("disabled"), Is.True);
    }

    [Test]
    public void SetsAcceptAttribute_OnHiddenInputFile()
    {
        var cut = Render<TmFileDropZone>(p => p
            .Add(x => x.Accept, ".pdf"));

        var inputFile = cut.Find("input[type='file']");
        Assert.That(inputFile.GetAttribute("accept"), Is.EqualTo(".pdf"));
    }

    [Test]
    public void SetsMultipleAttribute_WhenMultipleTrue()
    {
        var cut = Render<TmFileDropZone>(p => p
            .Add(x => x.Multiple, true));

        var inputFile = cut.Find("input[type='file']");
        Assert.That(inputFile.HasAttribute("multiple"), Is.True);
    }

    [Test]
    public void DoesNotSetMultiple_WhenMultipleFalse()
    {
        var cut = Render<TmFileDropZone>(p => p
            .Add(x => x.Multiple, false));

        var inputFile = cut.Find("input[type='file']");
        Assert.That(inputFile.HasAttribute("multiple"), Is.False);
    }

    // --- Label ---

    [Test]
    public void RendersLabel_WhenProvided()
    {
        var cut = Render<TmFileDropZone>(p => p
            .Add(x => x.Label, "Soubor (PDF)"));

        var label = cut.Find("label");
        Assert.That(label.TextContent.Trim(), Is.EqualTo("Soubor (PDF)"));
    }

    [Test]
    public void DoesNotRenderLabel_WhenNotProvided()
    {
        var cut = Render<TmFileDropZone>();

        Assert.That(cut.FindAll("label"), Has.Count.EqualTo(0));
    }

    [Test]
    public void DoesNotRenderLabel_WhenEmpty()
    {
        var cut = Render<TmFileDropZone>(p => p
            .Add(x => x.Label, ""));

        Assert.That(cut.FindAll("label"), Has.Count.EqualTo(0));
    }

    // --- Help Text ---

    [Test]
    public void RendersHelpText_WhenProvided()
    {
        var cut = Render<TmFileDropZone>(p => p
            .Add(x => x.HelpText, "Maximální velikost 10 MB"));

        var helpText = cut.Find("[data-help-text]");
        Assert.That(helpText.TextContent, Does.Contain("Maximální velikost 10 MB"));
    }

    [Test]
    public void DoesNotRenderHelpText_WhenNotProvided()
    {
        var cut = Render<TmFileDropZone>();

        Assert.That(cut.FindAll("[data-help-text]"), Has.Count.EqualTo(0));
    }

    // --- Drop Zone Styling ---

    // --- Drag Events ---

    [Test]
    public void DropZone_ChangesStyleOnDragEnter()
    {
        var cut = Render<TmFileDropZone>();

        var dropZone = cut.Find("[data-dropzone]");
        dropZone.DragEnter();

        var updated = cut.Find("[data-dropzone]");
        Assert.That(updated.ClassList, Does.Contain("border-primary-strong"));
    }

    [Test]
    public void DropZone_ShowsHighlightOnDragOver()
    {
        var cut = Render<TmFileDropZone>();

        var dropZone = cut.Find("[data-dropzone]");
        dropZone.DragEnter();

        var updated = cut.Find("[data-dropzone]");
        Assert.That(updated.GetAttribute("class"), Does.Contain("bg-primary/5"));
    }

    [Test]
    public void DropZone_RemovesHighlightOnDragLeave()
    {
        var cut = Render<TmFileDropZone>();

        var dropZone = cut.Find("[data-dropzone]");
        dropZone.DragEnter();
        dropZone.DragLeave();

        var updated = cut.Find("[data-dropzone]");
        Assert.That(updated.ClassList, Does.Not.Contain("border-primary-strong"));
    }

    [Test]
    public void DropZone_RemovesHighlightOnDrop()
    {
        var cut = Render<TmFileDropZone>();

        var dropZone = cut.Find("[data-dropzone]");
        dropZone.DragEnter();
        dropZone.Drop();

        var updated = cut.Find("[data-dropzone]");
        Assert.That(updated.ClassList, Does.Not.Contain("border-primary-strong"));
    }

    // --- Accessibility ---

    [Test]
    public void DropZone_HasNoFakeButton_TheFileInputIsTheSingleTabStop()
    {
        var cut = Render<TmFileDropZone>();

        Assert.That(cut.FindAll("[role='button']"), Is.Empty);
        Assert.That(cut.Find("[data-dropzone]").HasAttribute("tabindex"), Is.False);
    }

    [Test]
    public void DropZone_ShowsKeyboardFocusRing()
    {
        var cut = Render<TmFileDropZone>();

        Assert.That(cut.Find("[data-dropzone-area]").ClassList, Does.Contain("focus-within:ring-2"));
    }

    [Test]
    public void DropZone_DoesNotCancelDrop_SoTheFileReachesTheInput()
    {
        var cut = Render<TmFileDropZone>();

        Assert.That(cut.Markup, Does.Not.Contain("preventdefault").IgnoreCase);
    }

    [Test]
    public void FileInput_HasAriaLabel_WithLabel()
    {
        var cut = Render<TmFileDropZone>(p => p
            .Add(x => x.Label, "Faktura"));

        Assert.That(cut.Find("input[type='file']").GetAttribute("aria-label"), Is.EqualTo("Faktura"));
    }

    [Test]
    public void FileInput_HasDefaultAriaLabel_WithoutLabel()
    {
        var cut = Render<TmFileDropZone>();

        Assert.That(cut.Find("input[type='file']").GetAttribute("aria-label"), Is.EqualTo("Nahrát soubor"));
    }

    // --- File Selected (Single Mode) ---

    [Test]
    public void ShowsFileInfo_WhenFileNameProvided()
    {
        var cut = Render<TmFileDropZone>(p => p
            .Add(x => x.SelectedFileName, "faktura.pdf")
            .Add(x => x.SelectedFileSize, 2_400_000L));

        var fileInfo = cut.Find("[data-file-info]");
        Assert.That(fileInfo, Is.Not.Null);
    }

    [Test]
    public void ShowsFileName_WhenFileNameProvided()
    {
        var cut = Render<TmFileDropZone>(p => p
            .Add(x => x.SelectedFileName, "faktura.pdf")
            .Add(x => x.SelectedFileSize, 2_400_000L));

        var fileName = cut.Find("[data-file-name]");
        Assert.That(fileName.TextContent.Trim(), Is.EqualTo("faktura.pdf"));
    }

    [Test]
    public void ShowsFileSize_WhenFileSizeProvided()
    {
        var cut = Render<TmFileDropZone>(p => p
            .Add(x => x.SelectedFileName, "faktura.pdf")
            .Add(x => x.SelectedFileSize, 2_400_000L));

        var fileSize = cut.Find("[data-file-size]");
        Assert.That(fileSize.TextContent, Does.Contain("2,3 MB"));
    }

    [Test]
    public void HidesDropZone_WhenFileSelected()
    {
        var cut = Render<TmFileDropZone>(p => p
            .Add(x => x.SelectedFileName, "faktura.pdf"));

        Assert.That(cut.FindAll("[data-dropzone]"), Has.Count.EqualTo(0));
    }

    [Test]
    public void ShowsRemoveButton_WhenFileSelected_SingleMode()
    {
        var cut = Render<TmFileDropZone>(p => p
            .Add(x => x.SelectedFileName, "faktura.pdf"));

        var removeBtn = cut.Find("[data-remove-file]");
        Assert.That(removeBtn, Is.Not.Null);
    }

    [Test]
    public void RemoveButton_HasCloseIcon()
    {
        var cut = Render<TmFileDropZone>(p => p
            .Add(x => x.SelectedFileName, "faktura.pdf"));

        var removeIcon = cut.Find("[data-remove-file] span.material-symbols-outlined");
        Assert.That(removeIcon.TextContent.Trim(), Is.EqualTo("close"));
    }

    [Test]
    public void RemoveButton_TriggersOnFileRemoved()
    {
        var removed = false;
        var cut = Render<TmFileDropZone>(p => p
            .Add(x => x.SelectedFileName, "faktura.pdf")
            .Add(x => x.OnFileRemoved, () => { removed = true; }));

        cut.Find("[data-remove-file]").Click();

        Assert.That(removed, Is.True);
    }

    [Test]
    public void FileInfo_HasDocumentIcon()
    {
        var cut = Render<TmFileDropZone>(p => p
            .Add(x => x.SelectedFileName, "faktura.pdf"));

        var icon = cut.Find("[data-file-info] span.material-symbols-outlined");
        Assert.That(icon.TextContent.Trim(), Is.EqualTo("description"));
    }

    // --- File Selected (Multiple Mode) ---

    [Test]
    public void MultipleMode_ShowsFileCount()
    {
        var cut = Render<TmFileDropZone>(p => p
            .Add(x => x.Multiple, true)
            .Add(x => x.SelectedFileCount, 3));

        var fileName = cut.Find("[data-file-name]");
        Assert.That(fileName.TextContent, Does.Contain("3"));
        Assert.That(fileName.TextContent, Does.Contain("soubory"));
    }

    [Test]
    public void MultipleMode_ShowsSingularForOneFile()
    {
        var cut = Render<TmFileDropZone>(p => p
            .Add(x => x.Multiple, true)
            .Add(x => x.SelectedFileCount, 1));

        var fileName = cut.Find("[data-file-name]");
        Assert.That(fileName.TextContent, Does.Contain("1"));
        Assert.That(fileName.TextContent, Does.Contain("soubor"));
    }

    [Test]
    public void MultipleMode_ShowsPluralForFiveFiles()
    {
        var cut = Render<TmFileDropZone>(p => p
            .Add(x => x.Multiple, true)
            .Add(x => x.SelectedFileCount, 5));

        var fileName = cut.Find("[data-file-name]");
        Assert.That(fileName.TextContent, Does.Contain("5"));
        Assert.That(fileName.TextContent, Does.Contain("souborů"));
    }

    [Test]
    public void MultipleMode_DoesNotShowRemoveButton()
    {
        var cut = Render<TmFileDropZone>(p => p
            .Add(x => x.Multiple, true)
            .Add(x => x.SelectedFileCount, 3));

        Assert.That(cut.FindAll("[data-remove-file]"), Has.Count.EqualTo(0));
    }

    [Test]
    public void MultipleMode_ShowsDropZone_WhenNoFiles()
    {
        var cut = Render<TmFileDropZone>(p => p
            .Add(x => x.Multiple, true)
            .Add(x => x.SelectedFileCount, 0));

        Assert.That(cut.FindAll("[data-dropzone]"), Has.Count.EqualTo(1));
    }

    // --- Disabled State ---

    [Test]
    public void DisabledState_HasOpacity()
    {
        var cut = Render<TmFileDropZone>(p => p
            .Add(x => x.Disabled, true));

        var dropZone = cut.Find("[data-dropzone]");
        Assert.That(dropZone.ClassList, Does.Contain("opacity-50"));
    }

    [Test]
    public void DisabledState_HasCursorNotAllowed()
    {
        var cut = Render<TmFileDropZone>(p => p
            .Add(x => x.Disabled, true));

        var dropZone = cut.Find("[data-dropzone]");
        Assert.That(dropZone.ClassList, Does.Contain("cursor-not-allowed"));
    }

    [Test]
    public void DisabledState_DoesNotHighlightOnDrag()
    {
        var cut = Render<TmFileDropZone>(p => p
            .Add(x => x.Disabled, true));

        var dropZone = cut.Find("[data-dropzone]");
        dropZone.DragEnter();

        var updated = cut.Find("[data-dropzone]");
        Assert.That(updated.ClassList, Does.Not.Contain("border-primary-strong"));
    }

    // --- Wrapper ---

    // --- Accept Display ---

    [Test]
    public void AcceptDisplay_ShowsAllFileTypes_WhenNoAccept()
    {
        var cut = Render<TmFileDropZone>();

        var hint = cut.Find("[data-dropzone-hint]");
        Assert.That(hint.TextContent, Does.Contain("Všechny soubory"));
    }

    [Test]
    public void AcceptDisplay_ShowsMultipleTypes()
    {
        var cut = Render<TmFileDropZone>(p => p
            .Add(x => x.Accept, ".pdf,.doc,.xlsx"));

        var hint = cut.Find("[data-dropzone-hint]");
        Assert.That(hint.TextContent, Does.Contain("PDF"));
        Assert.That(hint.TextContent, Does.Contain("DOC"));
        Assert.That(hint.TextContent, Does.Contain("XLSX"));
    }

    // --- Icon Container ---

    // --- Additional Attributes ---

    [Test]
    public void PassesThroughAdditionalAttributes()
    {
        var cut = Render<TmFileDropZone>(p => p
            .AddUnmatched("data-testid", "my-dropzone"));

        var wrapper = cut.Find("[data-testid='my-dropzone']");
        Assert.That(wrapper, Is.Not.Null);
    }

    // --- File Size Formatting ---

    [Test]
    public void FileSize_ShowsBytes_ForSmallFiles()
    {
        var cut = Render<TmFileDropZone>(p => p
            .Add(x => x.SelectedFileName, "tiny.pdf")
            .Add(x => x.SelectedFileSize, 512L));

        var fileSize = cut.Find("[data-file-size]");
        Assert.That(fileSize.TextContent, Does.Contain("512 B"));
    }

    [Test]
    public void FileSize_ShowsKB_ForMediumFiles()
    {
        var cut = Render<TmFileDropZone>(p => p
            .Add(x => x.SelectedFileName, "medium.pdf")
            .Add(x => x.SelectedFileSize, 150_000L));

        var fileSize = cut.Find("[data-file-size]");
        Assert.That(fileSize.TextContent, Does.Contain("KB"));
    }

    [Test]
    public void FileSize_ShowsMB_ForLargeFiles()
    {
        var cut = Render<TmFileDropZone>(p => p
            .Add(x => x.SelectedFileName, "large.pdf")
            .Add(x => x.SelectedFileSize, 5_000_000L));

        var fileSize = cut.Find("[data-file-size]");
        Assert.That(fileSize.TextContent, Does.Contain("MB"));
    }

    // --- No file size when not provided ---

    [Test]
    public void DoesNotShowFileSize_WhenNotProvided()
    {
        var cut = Render<TmFileDropZone>(p => p
            .Add(x => x.SelectedFileName, "faktura.pdf"));

        Assert.That(cut.FindAll("[data-file-size]"), Has.Count.EqualTo(0));
    }

    // --- File info icon styling ---

    // --- Remove button styling ---

    [Test]
    public void RemoveButton_HasTitle()
    {
        var cut = Render<TmFileDropZone>(p => p
            .Add(x => x.SelectedFileName, "faktura.pdf"));

        var removeBtn = cut.Find("[data-remove-file]");
        Assert.That(removeBtn.GetAttribute("title"), Is.EqualTo("Odebrat soubor"));
    }

    // The drop zone does no validation of its own: the chosen files go to the caller as they are.
    [Test]
    public void ChosenFiles_AreHandedToTheCaller()
    {
        InputFileChangeEventArgs? selected = null;
        var cut = Render<TmFileDropZone>(p => p
            .Add(x => x.Label, "Faktura")
            .Add(x => x.Multiple, true)
            .Add(x => x.OnFilesSelected, (InputFileChangeEventArgs e) => selected = e));

        cut.FindComponent<InputFile>().UploadFiles(
            InputFileContent.CreateFromBinary(new byte[10], "faktura.pdf", contentType: "application/pdf"),
            InputFileContent.CreateFromBinary(new byte[20], "priloha.pdf", contentType: "application/pdf"));

        Assert.That(selected!.GetMultipleFiles().Select(f => (f.Name, f.Size)), Is.EqualTo(new[] { ("faktura.pdf", 10L), ("priloha.pdf", 20L) }));
    }
}
