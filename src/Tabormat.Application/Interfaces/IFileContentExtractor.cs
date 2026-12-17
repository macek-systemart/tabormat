namespace Tabormat.Application.Interfaces;

/// <summary>Turns the bytes of a stored file into what an AI model can read: an image it can be shown, the text of a PDF or of a text file.</summary>
public interface IFileContentExtractor
{
    /// <summary>
    /// What <paramref name="content"/> is, judged by the bytes and never by the name or the declared type (a file of the mailbox comes from a stranger), and what can be read from it.
    /// Never throws for a broken, encrypted or hostile file: it is then <see cref="FileContentKind.Other"/>, an image without <see cref="ExtractedFileContent.Image"/> or a PDF without a text.
    /// </summary>
    Task<ExtractedFileContent> ExtractAsync(byte[] content, CancellationToken cancellationToken = default);
}

public enum FileContentKind
{
    /// <summary>A JPEG, PNG, GIF or WebP.</summary>
    Image,
    Pdf,
    /// <summary>Plain text in UTF-8 (a CSV, an HTML page and a calendar too).</summary>
    Text,
    /// <summary>Anything else (a Word document, a HEIC photo, an archive).</summary>
    Other,
}

/// <summary>An image to show: scaled down, upright and without metadata.</summary>
public sealed record ExtractedImage(byte[] Content, string ContentType);

/// <param name="Image">The image of <see cref="FileContentKind.Image"/>; null when it could not be decoded or is too large to decode.</param>
/// <param name="Text">The text of a PDF or of a text file; null for anything else and for a PDF whose text could not be read. A scanned PDF has an empty text.</param>
/// <param name="TextTruncated">The text was cut at a limit (characters, pages or time).</param>
/// <param name="PageCount">The number of pages of a PDF that could be opened.</param>
public sealed record ExtractedFileContent(FileContentKind Kind, ExtractedImage? Image = null, string? Text = null, bool TextTruncated = false, int? PageCount = null);
