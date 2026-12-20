using Bunit;
using NUnit.Framework;
using Microsoft.AspNetCore.Components.Forms;
using Tabormat.Frontend.Components.Forms;
using Tabormat.Frontend.Tests.TestDoubles;

namespace Tabormat.Frontend.Tests.Components.Forms;

[TestFixture]
public class FileUploadTests : BunitContext
{
    // --- Structure ---

    [Test]
    public void RendersDropZone()
    {
        var cut = Render<FileUpload>();

        var dropZone = cut.Find("[data-dropzone]");
        Assert.That(dropZone, Is.Not.Null);
    }

    [Test]
    public void RendersCloudUploadIcon()
    {
        var cut = Render<FileUpload>();

        var icon = cut.Find("span.material-symbols-outlined");
        Assert.That(icon.TextContent.Trim(), Is.EqualTo("cloud_upload"));
    }

    [Test]
    public void RendersUploadText_InCzech()
    {
        var cut = Render<FileUpload>();

        var text = cut.Find("[data-upload-text]");
        Assert.That(text.TextContent, Does.Contain("Klikněte pro nahrání nebo přetáhněte soubor"));
    }

    [Test]
    public void RendersFileSizeInfo_WithDefaultMax()
    {
        var cut = Render<FileUpload>();

        var subText = cut.Find("[data-upload-hint]");
        Assert.That(subText.TextContent, Does.Contain("max. 5 MB"));
    }

    [Test]
    public void RendersFileSizeInfo_WithCustomMax()
    {
        var cut = Render<FileUpload>(parameters => parameters
            .Add(p => p.MaxFileSizeMB, 10));

        var subText = cut.Find("[data-upload-hint]");
        Assert.That(subText.TextContent, Does.Contain("max. 10 MB"));
    }

    [Test]
    public void FileInput_IsTransparentOverlayOfDropZone_NotDisplayNone()
    {
        var cut = Render<FileUpload>();

        var inputFile = cut.Find("[data-dropzone] > input[type='file']");
        Assert.That(inputFile.ClassList, Does.Not.Contain("hidden"), "display:none would make it unfocusable and undroppable");
        Assert.That(inputFile.ClassList, Does.Contain("absolute").And.Contain("inset-0").And.Contain("opacity-0"));
        Assert.That(inputFile.HasAttribute("tabindex"), Is.False);
    }

    // --- Drop Zone Styling ---

    [Test]
    public void DropZone_HasBorderInputColor_WhenNoError()
    {
        var cut = Render<FileUpload>();

        var dropZone = cut.Find("[data-dropzone]");
        Assert.That(dropZone.ClassList, Does.Contain("border-border-input"));
    }

    // --- Label ---

    [Test]
    public void RendersLabel_WhenProvided()
    {
        var cut = Render<FileUpload>(parameters => parameters
            .Add(p => p.Label, "Fotky tábora"));

        var label = cut.Find("label");
        Assert.That(label.TextContent.Trim(), Is.EqualTo("Fotky tábora"));
    }

    [Test]
    public void DoesNotRenderLabel_WhenNotProvided()
    {
        var cut = Render<FileUpload>();

        Assert.That(cut.FindAll("label"), Has.Count.EqualTo(0));
    }

    [Test]
    public void DoesNotRenderLabel_WhenEmpty()
    {
        var cut = Render<FileUpload>(parameters => parameters
            .Add(p => p.Label, ""));

        Assert.That(cut.FindAll("label"), Has.Count.EqualTo(0));
    }

    // --- Accepted File Types ---

    [Test]
    public void DisplaysAcceptedFileTypes()
    {
        var cut = Render<FileUpload>(parameters => parameters
            .Add(p => p.AcceptedFileTypes, new[] { ".png", ".jpg", ".gif" }));

        var subText = cut.Find("[data-upload-hint]");
        Assert.That(subText.TextContent, Does.Contain("PNG"));
        Assert.That(subText.TextContent, Does.Contain("JPG"));
        Assert.That(subText.TextContent, Does.Contain("GIF"));
    }

    [Test]
    public void DisplaysDefaultTypesText_WhenNoAcceptedTypes()
    {
        var cut = Render<FileUpload>();

        var subText = cut.Find("[data-upload-hint]");
        Assert.That(subText.TextContent, Does.Contain("Všechny soubory"));
    }

    [Test]
    public void SetsAcceptAttribute_OnInputFile()
    {
        var cut = Render<FileUpload>(parameters => parameters
            .Add(p => p.AcceptedFileTypes, new[] { ".png", ".jpg" }));

        var inputFile = cut.Find("input[type='file']");
        Assert.That(inputFile.GetAttribute("accept"), Is.EqualTo(".png,.jpg"));
    }

    [Test]
    public void AcceptAttribute_EmptyWhenNoTypes()
    {
        var cut = Render<FileUpload>();

        var inputFile = cut.Find("input[type='file']");
        Assert.That(inputFile.GetAttribute("accept"), Is.EqualTo(""));
    }

    [TestCase(".jpg")]
    [TestCase(".JPEG")]
    [TestCase("png")]
    public void Document_CameraIsSeparateFromTheNamedPickerAndUsesItsValidation(string type)
    {
        var selected = new List<string>();
        var cut = Render<FileUpload>(parameters => parameters
            .Add(p => p.DocumentName, "Posudek")
            .Add(p => p.AcceptedFileTypes, new[] { ".pdf", type })
            .Add(p => p.OnFilesSelected, files => selected.Add(files.Single().Name)));

        var picker = cut.Find("[data-dropzone-input]");
        Assert.That(picker.GetAttribute("aria-label"), Is.EqualTo("Vybrat soubor: Posudek"));
        Assert.That(picker.GetAttribute("accept"), Is.EqualTo($".pdf,{type}"));
        Assert.That(picker.HasAttribute("capture"), Is.False);
        var camera = cut.Find("input[capture='environment']");
        Assert.That(camera.GetAttribute("aria-label"), Is.EqualTo("Vyfotit dokument: Posudek"));
        Assert.That(camera.GetAttribute("accept"), Is.EqualTo("image/*"));
        BrowserFiles.SelectInto(cut, "input[capture]", new FakeBrowserFile("photo.heic", "image/heic", 100));
        Assert.That(selected, Is.Empty);
        Assert.That(cut.Find("input[capture]").GetAttribute("aria-describedby"), Is.EqualTo(cut.Find("[data-upload-error]").Id));
        var name = $"photo.{type.TrimStart('.')}";
        BrowserFiles.SelectInto(cut, "input[capture]", new FakeBrowserFile(name, "image/jpeg", 100));
        BrowserFiles.SelectInto(cut, "[data-dropzone-input]", new FakeBrowserFile("file.pdf", "application/pdf", 100));
        Assert.That(selected, Is.EqualTo(new[] { name, "file.pdf" }));
    }

    [Test]
    public async Task Document_BothInputsWaitWhileThePhotoIsBeingRead()
    {
        var preview = new TaskCompletionSource<string?>();
        var cut = Render<FileUploadWithPreview>(p => p
            .Add(x => x.DocumentName, "Posudek")
            .Add(x => x.AcceptedFileTypes, new[] { ".jpg" }));
        cut.Instance.Preview = () => preview.Task;
        var camera = cut.FindComponents<InputFile>().Single(f => f.Instance.AdditionalAttributes!.ContainsKey("capture"));
        var pending = cut.InvokeAsync(() => camera.Instance.OnChange.InvokeAsync(new InputFileChangeEventArgs([new FakeBrowserFile("photo.jpg", "image/jpeg", 100)])));
        try
        {
            Assert.That(cut.FindAll("input[disabled]"), Has.Count.EqualTo(2));
        }
        finally
        {
            preview.SetResult(null);
            await pending;
        }
        Assert.That(cut.FindAll("input[disabled]"), Is.Empty);
    }

    [TestCase("Posudek", ".pdf")]
    [TestCase("Posudek", ".svg")]
    [TestCase(null, ".jpg")]
    public void NoCameraForUnsupportedDocumentsOrOtherUploads(string? documentName, string type)
    {
        var cut = Render<FileUpload>(parameters => parameters
            .Add(p => p.DocumentName, documentName)
            .Add(p => p.AcceptedFileTypes, new[] { type }));

        Assert.That(cut.FindAll("input[type=file]"), Has.Count.EqualTo(1));
        Assert.That(cut.FindAll("input[capture]"), Is.Empty);
    }

    // --- Multiple ---

    [Test]
    public void SetsMultipleAttribute_WhenTrue()
    {
        var cut = Render<FileUpload>(parameters => parameters
            .Add(p => p.Multiple, true));

        var inputFile = cut.Find("input[type='file']");
        Assert.That(inputFile.HasAttribute("multiple"), Is.True);
    }

    [Test]
    public void DoesNotSetMultipleAttribute_WhenFalse()
    {
        var cut = Render<FileUpload>(parameters => parameters
            .Add(p => p.Multiple, false));

        var inputFile = cut.Find("input[type='file']");
        Assert.That(inputFile.HasAttribute("multiple"), Is.False);
    }

    // --- Error Message ---

    [Test]
    public void RendersErrorMessage_WhenProvided()
    {
        var cut = Render<FileUpload>(parameters => parameters
            .Add(p => p.ErrorMessage, "Soubor je příliš velký."));

        var error = cut.Find("[data-upload-error]");
        Assert.That(error.TextContent, Does.Contain("Soubor je příliš velký."));
    }

    [Test]
    public void DoesNotRenderErrorMessage_WhenNotProvided()
    {
        var cut = Render<FileUpload>();

        var errors = cut.FindAll("[data-upload-error]");
        Assert.That(errors, Has.Count.EqualTo(0));
    }

    [Test]
    public void DropZone_HasErrorBorder_WhenErrorMessage()
    {
        var cut = Render<FileUpload>(parameters => parameters
            .Add(p => p.ErrorMessage, "Chyba"));

        var dropZone = cut.Find("[data-dropzone]");
        Assert.That(dropZone.ClassList, Does.Contain("border-status-error-text"));
    }

    [Test]
    public void DoesNotRenderErrorMessage_WhenEmpty()
    {
        var cut = Render<FileUpload>(parameters => parameters
            .Add(p => p.ErrorMessage, ""));

        var errors = cut.FindAll("[data-upload-error]");
        Assert.That(errors, Has.Count.EqualTo(0));
    }

    // --- Existing File URL ---

    [Test]
    public void RendersExistingFilePreview_WhenUrlProvided_LazyLoaded()
    {
        var cut = Render<FileUpload>(parameters => parameters
            .Add(p => p.ExistingFileUrl, "https://example.com/photo.jpg"));

        var img = cut.Find("img");
        Assert.Multiple(() =>
        {
            Assert.That(img.GetAttribute("src"), Is.EqualTo("https://example.com/photo.jpg"));
            Assert.That(img.GetAttribute("loading"), Is.EqualTo("lazy"));
        });
    }

    [Test]
    public void DoesNotRenderPreviewGrid_WhenNoExistingUrl()
    {
        var cut = Render<FileUpload>();

        Assert.That(cut.FindAll("[data-upload-previews]"), Has.Count.EqualTo(0));
    }

    [Test]
    public void ExistingFileImage_HasAltText()
    {
        var cut = Render<FileUpload>(parameters => parameters
            .Add(p => p.ExistingFileUrl, "https://example.com/photo.jpg"));

        var img = cut.Find("img");
        Assert.That(img.GetAttribute("alt"), Is.Not.Null.And.Not.Empty);
    }

    // --- Accessibility ---

    [Test]
    public void DropZone_HasNoFakeButton_TheFileInputIsTheSingleTabStop()
    {
        var cut = Render<FileUpload>();

        Assert.That(cut.FindAll("[role='button']"), Is.Empty);
        Assert.That(cut.Find("[data-dropzone]").HasAttribute("tabindex"), Is.False);
        Assert.That(cut.FindAll("input[type='file']"), Has.Count.EqualTo(1));
    }

    [Test]
    public void DropZone_ShowsKeyboardFocusRing()
    {
        var cut = Render<FileUpload>();

        Assert.That(cut.Find("[data-dropzone]").ClassList, Does.Contain("focus-within:ring-2"));
    }

    [Test]
    public void DropZone_DoesNotCancelDrop_SoTheFileReachesTheInput()
    {
        var cut = Render<FileUpload>();

        // preventDefault on drop/dragover discarded the dropped file before.
        Assert.That(cut.Markup, Does.Not.Contain("preventdefault").IgnoreCase);
    }

    [Test]
    public void FileInput_HasAriaLabel_WithLabel()
    {
        var cut = Render<FileUpload>(parameters => parameters
            .Add(p => p.Label, "Fotky"));

        Assert.That(cut.Find("input[type='file']").GetAttribute("aria-label"), Is.EqualTo("Fotky"));
    }

    [Test]
    public void FileInput_HasDefaultAriaLabel_WithoutLabel()
    {
        var cut = Render<FileUpload>();

        Assert.That(cut.Find("input[type='file']").GetAttribute("aria-label"), Is.EqualTo("Nahrát soubor"));
    }

    [Test]
    public void FileInput_IsNamedByTheCallersElement_WithLabelledBy()
    {
        var cut = Render<FileUpload>(parameters => parameters
            .Add(p => p.LabelledBy, "field-heading"));

        var input = cut.Find("input[type='file']");
        Assert.That(input.GetAttribute("aria-labelledby"), Is.EqualTo("field-heading"));
        Assert.That(input.HasAttribute("aria-label"), Is.False);
        Assert.That(input.HasAttribute("title"), Is.False);
    }

    [Test]
    public void FileInput_IsInvalidAndDescribedByTheErrorMessage()
    {
        var cut = Render<FileUpload>(parameters => parameters
            .Add(p => p.ErrorMessage, "Soubor je povinný."));

        var input = cut.Find("input[type='file']");
        Assert.That(input.GetAttribute("aria-invalid"), Is.EqualTo("true"));
        Assert.That(cut.Find($"#{input.GetAttribute("aria-describedby")}").TextContent.Trim(), Is.EqualTo("Soubor je povinný."));
    }

    [Test]
    public void FileInput_WithoutError_IsNeitherInvalidNorDescribed()
    {
        var input = Render<FileUpload>().Find("input[type='file']");

        Assert.That(input.HasAttribute("aria-invalid"), Is.False);
        Assert.That(input.HasAttribute("aria-describedby"), Is.False);
    }

    // --- MaxFileSizeMB default ---

    // --- Drag and Drop Events ---

    [Test]
    public void DropZone_ChangesStyleOnDragEnter()
    {
        var cut = Render<FileUpload>();

        var dropZone = cut.Find("[data-dropzone]");
        dropZone.DragEnter();

        // After drag enter, should have primary border
        var updatedDropZone = cut.Find("[data-dropzone]");
        Assert.That(updatedDropZone.ClassList, Does.Contain("border-primary-strong"));
    }

    [Test]
    public void DropZone_ShowsHighlightOnDragOver()
    {
        var cut = Render<FileUpload>();

        var dropZone = cut.Find("[data-dropzone]");
        dropZone.DragEnter();

        var updatedDropZone = cut.Find("[data-dropzone]");
        Assert.That(updatedDropZone.GetAttribute("class"), Does.Contain("bg-primary/10"));
    }

    [Test]
    public void DropZone_RemovesHighlightOnDragLeave()
    {
        var cut = Render<FileUpload>();

        var dropZone = cut.Find("[data-dropzone]");
        dropZone.DragEnter();
        dropZone.DragLeave();

        var updatedDropZone = cut.Find("[data-dropzone]");
        Assert.That(updatedDropZone.ClassList, Does.Not.Contain("border-primary-strong"));
    }

    [Test]
    public void DropZone_RemovesHighlightOnDrop()
    {
        var cut = Render<FileUpload>();

        var dropZone = cut.Find("[data-dropzone]");
        dropZone.DragEnter();
        dropZone.Drop();

        var updatedDropZone = cut.Find("[data-dropzone]");
        Assert.That(updatedDropZone.ClassList, Does.Not.Contain("border-primary-strong"));
    }

    // --- No Progress Initially ---

    [Test]
    public void DoesNotShowProgress_Initially()
    {
        var cut = Render<FileUpload>();

        var progressBars = cut.FindAll("[data-upload-progress]");
        Assert.That(progressBars, Has.Count.EqualTo(0));
    }

    [Test]
    public void DoesNotShowUploadingText_Initially()
    {
        var cut = Render<FileUpload>();

        Assert.That(cut.Markup, Does.Not.Contain("Nahrávání..."));
    }

    // --- Combined Parameters ---

    [Test]
    public void CombinedParameters_AllRenderCorrectly()
    {
        var cut = Render<FileUpload>(parameters => parameters
            .Add(p => p.Label, "Fotografie tábora")
            .Add(p => p.AcceptedFileTypes, new[] { ".png", ".jpg", ".gif" })
            .Add(p => p.MaxFileSizeMB, 10)
            .Add(p => p.Multiple, true)
            .Add(p => p.ExistingFileUrl, "https://example.com/photo.jpg"));

        // Label rendered
        var label = cut.Find("label");
        Assert.That(label.TextContent.Trim(), Is.EqualTo("Fotografie tábora"));

        // File types displayed
        var subText = cut.Find("[data-upload-hint]");
        Assert.That(subText.TextContent, Does.Contain("PNG"));
        Assert.That(subText.TextContent, Does.Contain("max. 10 MB"));

        // Multiple attribute set
        var inputFile = cut.Find("input[type='file']");
        Assert.That(inputFile.HasAttribute("multiple"), Is.True);

        // Existing image preview
        var img = cut.Find("img");
        Assert.That(img.GetAttribute("src"), Is.EqualTo("https://example.com/photo.jpg"));

        // Drop zone present
        var dropZone = cut.Find("[data-dropzone]");
        Assert.That(dropZone, Is.Not.Null);
    }

    [Test]
    public void AcceptedFileTypes_StripsDotsForDisplay()
    {
        var cut = Render<FileUpload>(parameters => parameters
            .Add(p => p.AcceptedFileTypes, new[] { ".svg", ".png" }));

        var subText = cut.Find("[data-upload-hint]");
        Assert.That(subText.TextContent, Does.Contain("SVG"));
        Assert.That(subText.TextContent, Does.Contain("PNG"));
        // Should not contain the dot prefix
        Assert.That(subText.TextContent, Does.Not.Contain(".SVG"));
    }

    [Test]
    public void AcceptedFileTypes_SetsAcceptWithDots()
    {
        var cut = Render<FileUpload>(parameters => parameters
            .Add(p => p.AcceptedFileTypes, new[] { ".svg", ".png" }));

        var inputFile = cut.Find("input[type='file']");
        // Accept attribute keeps the original format with dots
        Assert.That(inputFile.GetAttribute("accept"), Is.EqualTo(".svg,.png"));
    }

    [Test]
    public void DropZone_NoBorderError_WhenNoError()
    {
        var cut = Render<FileUpload>();

        var dropZone = cut.Find("[data-dropzone]");
        Assert.That(dropZone.ClassList, Does.Not.Contain("border-status-error-text"));
    }

    // ===== Choosing files (InputFile.OnChange): size and type checks before OnFilesSelected =====

    private IRenderedComponent<FileUpload> RenderUpload(List<IReadOnlyList<IBrowserFile>> selections, string[]? accepted = null,
        int maxMb = 5, bool multiple = false) =>
        Render<FileUpload>(p => p
            .Add(x => x.Label, "Posudek lékaře")
            .Add(x => x.AcceptedFileTypes, accepted)
            .Add(x => x.MaxFileSizeMB, maxMb)
            .Add(x => x.Multiple, multiple)
            .Add(x => x.OnFilesSelected, files => selections.Add(files)));

    private static InputFileContent File(string name, int bytes, string contentType = "application/pdf") =>
        InputFileContent.CreateFromBinary(new byte[bytes], name, contentType: contentType);

    [Test]
    public void ValidFile_IsHandedToTheCaller_WithoutAnError()
    {
        var selections = new List<IReadOnlyList<IBrowserFile>>();
        var cut = RenderUpload(selections, accepted: [".pdf", ".jpg"]);

        cut.FindComponent<InputFile>().UploadFiles(File("posudek.PDF", 1024));

        cut.WaitForAssertion(() => Assert.That(selections, Has.Count.EqualTo(1)));
        Assert.Multiple(() =>
        {
            Assert.That(selections[0].Select(f => f.Name), Is.EqualTo(new[] { "posudek.PDF" }));
            Assert.That(cut.Find("input[type=file]").HasAttribute("aria-invalid"), Is.False);
        });
    }

    [Test]
    public void TooLargeFile_ShowsACzechError_TiedToTheInput_AndIsNotHandedOn()
    {
        var selections = new List<IReadOnlyList<IBrowserFile>>();
        var cut = RenderUpload(selections, maxMb: 1);

        cut.FindComponent<InputFile>().UploadFiles(File("sken.pdf", 1024 * 1024 + 1));

        var input = cut.Find("input[type=file]");
        var error = cut.Find("#" + input.GetAttribute("aria-describedby"));
        Assert.Multiple(() =>
        {
            Assert.That(error.TextContent, Is.EqualTo("Soubor 'sken.pdf' překračuje maximální velikost 1 MB."));
            Assert.That(input.GetAttribute("aria-invalid"), Is.EqualTo("true"));
            Assert.That(selections, Is.Empty);
        });
    }

    // The progress bar stands while the caller takes the file and goes with it.
    [Test]
    public void TheProgressBar_StandsWhileTheCallerTakesTheFile_AndGoesWithIt()
    {
        var taken = new TaskCompletionSource();
        var cut = Render<FileUpload>(p => p.Add(x => x.OnFilesSelected, _ => taken.Task));
        var input = cut.FindComponent<InputFile>().Instance;

        // Not UploadFiles: it blocks until the selection is done, and this one waits for the caller.
        var selection = cut.InvokeAsync(() => input.OnChange.InvokeAsync(new InputFileChangeEventArgs([new FakeBrowserFile("posudek.pdf", "application/pdf", 10)])));
        Assert.That(cut.FindAll("[data-upload-progress]"), Has.Count.EqualTo(1));

        cut.InvokeAsync(taken.SetResult).GetAwaiter().GetResult();

        // The bar goes at once, with the caller's task (no wait on the clock). The task of the selection itself is ended by the
        // dispatcher of Blazor: InvokeAsync(Func<Task>) awaits the work with ConfigureAwait(false), and a continuation is never
        // inlined under the synchronization context of the renderer, so it completes a moment later on the thread pool (on a busy
        // machine after the next line, the flake of the gate).
        Assert.That(cut.FindAll("[data-upload-progress]"), Is.Empty);
        Assert.That(selection.Wait(TimeSpan.FromSeconds(5)), Is.True);
    }

    // UX review P5: how long the caller takes the file is not known, so the bar is an indeterminate, named progress bar, not a width
    // that stood at half and vanished there (it read as a stalled upload).
    [Test]
    public void TheProgressBar_IsIndeterminate_AndNamed()
    {
        var taken = new TaskCompletionSource();
        var cut = Render<FileUpload>(p => p.Add(x => x.OnFilesSelected, _ => taken.Task));
        var input = cut.FindComponent<InputFile>().Instance;

        var selection = cut.InvokeAsync(() => input.OnChange.InvokeAsync(new InputFileChangeEventArgs([new FakeBrowserFile("posudek.pdf", "application/pdf", 10)])));

        var bar = cut.Find("[data-upload-progress] [role='progressbar']");
        Assert.Multiple(() =>
        {
            Assert.That(bar.GetAttribute("aria-label"), Is.EqualTo("Nahrávání souboru"));
            Assert.That(bar.HasAttribute("aria-valuenow"), Is.False, "the length of the upload is not known");
            Assert.That(cut.FindAll("[data-upload-progress] [style*='width']"), Is.Empty, "no made-up share of the upload");
            Assert.That(bar.FirstElementChild!.ClassList, Does.Contain("motion-safe:animate-indeterminate"));
        });

        cut.InvokeAsync(taken.SetResult).GetAwaiter().GetResult();
        Assert.That(cut.FindAll("[data-upload-progress]"), Is.Empty);
        Assert.That(selection.Wait(TimeSpan.FromSeconds(5)), Is.True);
    }

    // A selection is done when the caller has the file, with no wait on the clock after it: a timer that ended the selection
    // re-entered the renderer from another thread after the selection was reported done, so a click right after it ran late
    // (the flake of ApplicationFilesSectionTests).
    [Test]
    public void ASelection_IsDoneWhenTheCallerHasTheFile()
    {
        var selections = new List<IReadOnlyList<IBrowserFile>>();
        var cut = RenderUpload(selections);
        var input = cut.FindComponent<InputFile>().Instance;

        var selection = cut.InvokeAsync(() => input.OnChange.InvokeAsync(new InputFileChangeEventArgs([new FakeBrowserFile("posudek.pdf", "application/pdf", 10)])));

        Assert.Multiple(() =>
        {
            Assert.That(selection.IsCompleted, Is.True);
            Assert.That(selections, Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("[data-upload-progress]"), Is.Empty);
        });
    }

    [Test]
    public void FileAtTheSizeLimit_IsAccepted()
    {
        var selections = new List<IReadOnlyList<IBrowserFile>>();
        var cut = RenderUpload(selections, maxMb: 1);

        cut.FindComponent<InputFile>().UploadFiles(File("sken.pdf", 1024 * 1024));

        cut.WaitForAssertion(() => Assert.That(selections, Has.Count.EqualTo(1)));
    }

    [TestCase("program.exe")]
    [TestCase("bez-pripony")]
    public void FileOfAnotherType_ShowsWhichTypesAreAllowed_AndIsNotHandedOn(string name)
    {
        var selections = new List<IReadOnlyList<IBrowserFile>>();
        var cut = RenderUpload(selections, accepted: [".pdf", ".jpg"]);

        cut.FindComponent<InputFile>().UploadFiles(File(name, 100, "application/octet-stream"));

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("input[type=file]").GetAttribute("aria-invalid"), Is.EqualTo("true"));
            Assert.That(cut.FindAll("p").Select(p => p.TextContent), Does.Contain($"Soubor '{name}' má nepodporovaný typ. Povolené: PDF, JPG."));
            Assert.That(selections, Is.Empty);
        });
    }

    // A caller that keeps an earlier pick (the dialog "Přidat další soubor") hears about a refused one, so it can drop the old pick.
    [TestCase("program.exe", 100, TestName = "Rejected_WrongType_TellsTheCaller")]
    [TestCase("sken.pdf", 1024 * 1024 + 1, TestName = "Rejected_TooLarge_TellsTheCaller")]
    public void ARefusedPick_RaisesOnFilesRejected_NotOnFilesSelected(string name, int bytes)
    {
        var selections = new List<IReadOnlyList<IBrowserFile>>();
        var rejections = 0;
        var cut = Render<FileUpload>(p => p
            .Add(x => x.AcceptedFileTypes, [".pdf"])
            .Add(x => x.MaxFileSizeMB, 1)
            .Add(x => x.OnFilesSelected, files => selections.Add(files))
            .Add(x => x.OnFilesRejected, () => rejections++));

        cut.FindComponent<InputFile>().UploadFiles(File(name, bytes, "application/octet-stream"));

        Assert.Multiple(() =>
        {
            Assert.That(rejections, Is.EqualTo(1));
            Assert.That(selections, Is.Empty);
        });
    }

    [Test]
    public void AValidPick_DoesNotRaiseOnFilesRejected()
    {
        var rejections = 0;
        var selected = 0;
        var cut = Render<FileUpload>(p => p
            .Add(x => x.AcceptedFileTypes, [".pdf"])
            .Add(x => x.OnFilesSelected, _ => selected++)
            .Add(x => x.OnFilesRejected, () => rejections++));

        cut.FindComponent<InputFile>().UploadFiles(File("posudek.pdf", 100));

        cut.WaitForAssertion(() => Assert.That(selected, Is.EqualTo(1)));
        Assert.That(rejections, Is.Zero);
    }

    [Test]
    public void Multiple_HandsOnAllFiles_ButOneInvalidFileRejectsTheSelection()
    {
        var accepted = new List<IReadOnlyList<IBrowserFile>>();
        var rejected = new List<IReadOnlyList<IBrowserFile>>();
        var ok = RenderUpload(accepted, accepted: [".pdf"], multiple: true);
        var bad = RenderUpload(rejected, accepted: [".pdf"], multiple: true);

        ok.FindComponent<InputFile>().UploadFiles(File("a.pdf", 10), File("b.pdf", 10));
        bad.FindComponent<InputFile>().UploadFiles(File("a.pdf", 10), File("b.exe", 10));

        ok.WaitForAssertion(() => Assert.That(accepted, Has.Count.EqualTo(1)));
        Assert.Multiple(() =>
        {
            Assert.That(accepted[0].Select(f => f.Name), Is.EqualTo(new[] { "a.pdf", "b.pdf" }));
            Assert.That(rejected, Is.Empty);
        });
    }

    [Test]
    public void ChoosingAValidFile_ClearsThePreviousError()
    {
        var selections = new List<IReadOnlyList<IBrowserFile>>();
        var cut = RenderUpload(selections, maxMb: 1);
        cut.FindComponent<InputFile>().UploadFiles(File("velky.pdf", 2 * 1024 * 1024));
        Assert.That(cut.Find("input[type=file]").GetAttribute("aria-invalid"), Is.EqualTo("true"));

        cut.FindComponent<InputFile>().UploadFiles(File("maly.pdf", 10));

        cut.WaitForAssertion(() => Assert.That(selections, Has.Count.EqualTo(1)));
        Assert.That(cut.Find("input[type=file]").HasAttribute("aria-invalid"), Is.False);
    }

    // ===== Audit O21: the browser's image resizing never finishes for a file that only has an image extension =====

    /// <summary>A FileUpload whose preview is made by <see cref="Preview"/> (the real one needs the browser's image decoder).</summary>
    private sealed class FileUploadWithPreview : FileUpload
    {
        public Func<Task<string?>> Preview { get; set; } = () => Task.FromResult<string?>(null);

        protected override Task<string?> CreatePreviewAsync(IBrowserFile file, long maxSizeBytes) => Preview();
    }

    private IRenderedComponent<FileUploadWithPreview> RenderImageUpload(
        List<IReadOnlyList<IBrowserFile>> selections, Func<Task<string?>> preview)
    {
        var cut = Render<FileUploadWithPreview>(p => p
            .Add(x => x.Label, "Logo")
            .Add(x => x.AcceptedFileTypes, new[] { ".jpg", ".png" })
            .Add(x => x.PreviewTimeout, TimeSpan.FromMilliseconds(50))
            .Add(x => x.OnFilesSelected, files => selections.Add(files)));
        cut.Instance.Preview = preview;
        return cut;
    }

    // A logo.png with text inside never decoded, so OnFilesSelected was never called: nothing was uploaded, the page said
    // "Profil byl úspěšně uložen." and the camp was created without its photo.
    [Test]
    public void ImageThePreviewNeverFinishesFor_IsStillHandedToTheCaller_SoTheServerCanRefuseIt()
    {
        var selections = new List<IReadOnlyList<IBrowserFile>>();
        var cut = RenderImageUpload(selections, () => new TaskCompletionSource<string?>().Task);

        cut.FindComponent<InputFile>().UploadFiles(File("logo.png", 100, "image/png"));

        cut.WaitForAssertion(() => Assert.That(selections, Has.Count.EqualTo(1)), TimeSpan.FromSeconds(5));
        Assert.Multiple(() =>
        {
            Assert.That(selections[0].Select(f => f.Name), Is.EqualTo(new[] { "logo.png" }));
            Assert.That(cut.FindAll("[data-upload-previews] img"), Is.Empty, "no preview for a file the browser could not decode");
        });
    }

    [Test]
    public void ImageThePreviewFailsFor_IsStillHandedToTheCaller()
    {
        var selections = new List<IReadOnlyList<IBrowserFile>>();
        var cut = RenderImageUpload(selections, () => Task.FromException<string?>(new InvalidOperationException("decode failed")));

        cut.FindComponent<InputFile>().UploadFiles(File("logo.png", 100, "image/png"));

        cut.WaitForAssertion(() => Assert.That(selections, Has.Count.EqualTo(1)));
    }

    [Test]
    public void ImageWithAPreview_ShowsItAndHandsTheFileOn()
    {
        var selections = new List<IReadOnlyList<IBrowserFile>>();
        var cut = RenderImageUpload(selections, () => Task.FromResult<string?>("data:image/png;base64,AAAA"));

        cut.FindComponent<InputFile>().UploadFiles(File("logo.png", 100, "image/png"));

        cut.WaitForAssertion(() => Assert.That(selections, Has.Count.EqualTo(1)));
        Assert.That(cut.Find("[data-upload-previews] img").GetAttribute("src"), Is.EqualTo("data:image/png;base64,AAAA"));
    }
}
