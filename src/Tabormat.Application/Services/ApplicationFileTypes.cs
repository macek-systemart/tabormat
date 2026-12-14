using Tabormat.Shared;

namespace Tabormat.Application.Services;

/// <summary>
/// What may be kept as a file of the "Další soubory" of an application (<c>ApplicationFile</c>, D-098): the types of a file custom field
/// without an own list (<see cref="CustomFieldFileDefaults.AllowedFileTypes"/>), at most 20 MB, and the leading bytes of the content have to
/// be those of the type where the type has any (a renamed HTML, SVG or executable is refused). The content type is derived from the extension,
/// never taken from the sender of the e-mail the file came from.
/// </summary>
public static class ApplicationFileTypes
{
    public const int MaxSizeMB = ApplicationFileLimits.MaxFileSizeMB;

    public const long MaxSizeBytes = MaxSizeMB * 1024L * 1024L;

    // A text file is checked on this many leading bytes: any zero byte means binary content.
    private const int TextProbeLength = 4096;

    private static readonly byte[] Zip = [0x50, 0x4B, 0x03, 0x04];
    private static readonly byte[] Ole2 = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1];

    public static bool IsAllowed(string extension) => CustomFieldFileDefaults.AllowedFileTypes.Contains(DocumentFileTypes.Normalize(extension));

    /// <summary>The content type of an allowed extension; <c>application/octet-stream</c> for anything else.</summary>
    public static string ContentTypeOf(string extension) => CustomFieldFile.ContentType("file." + DocumentFileTypes.Normalize(extension));

    /// <summary>Whether the content is what the extension claims. Every allowed extension has a rule; an extension without one never matches.</summary>
    public static bool HasMatchingContent(string extension, ReadOnlySpan<byte> content)
    {
        var type = DocumentFileTypes.Normalize(extension);
        if (DocumentFileTypes.IsSupported(type))
        {
            return DocumentFileTypes.HasMatchingSignature(type, content);
        }

        return type switch
        {
            // ISO base media: four bytes of the box size, then "ftyp" (HEIC and HEIF are ISO base media files).
            "heic" => content.Length >= 12 && content[4..8].SequenceEqual("ftyp"u8),
            // OOXML and ODF documents are zip archives.
            "docx" or "xlsx" or "odt" => content.StartsWith(Zip),
            // Binary Word and Excel documents are OLE2 compound files.
            "doc" or "xls" => content.StartsWith(Ole2),
            "txt" => content[..Math.Min(content.Length, TextProbeLength)].IndexOf((byte)0) < 0,
            _ => false,
        };
    }
}
