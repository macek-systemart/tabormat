namespace Tabormat.Application.Services;

/// <summary>
/// Fixed whitelist of the files a parent may upload for an application document (B5). The organizer chooses which of
/// these types a required document accepts; nothing outside the whitelist is ever stored. The content type is derived
/// here from the extension, never taken from the client, and the first bytes of the file must be the signature of the
/// type (a renamed HTML or SVG file is refused). The camp photo and the organizer logo (.jpg, .jpeg, .png) are checked
/// against the same signatures.
/// </summary>
public static class DocumentFileTypes
{
    /// <summary>Number of leading bytes <see cref="HasMatchingSignature"/> needs.</summary>
    public const int SignatureLength = 8;

    public const string FallbackContentType = "application/octet-stream";

    private static readonly byte[] Pdf = "%PDF-"u8.ToArray();
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF];
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static readonly Dictionary<string, (string ContentType, byte[] Signature)> Types = new()
    {
        ["pdf"] = ("application/pdf", Pdf),
        ["jpg"] = ("image/jpeg", Jpeg),
        ["jpeg"] = ("image/jpeg", Jpeg),
        ["png"] = ("image/png", Png),
    };

    public static IReadOnlyCollection<string> Extensions => Types.Keys;

    /// <summary>Lower case without the leading dot and whitespace: " .PDF" becomes "pdf".</summary>
    public static string Normalize(string? type) => (type ?? string.Empty).Trim().TrimStart('.').ToLowerInvariant();

    public static bool IsSupported(string extension) => Types.ContainsKey(Normalize(extension));

    /// <summary>Content type of a supported extension, otherwise <see cref="FallbackContentType"/>.</summary>
    public static string ContentTypeOf(string extension) =>
        Types.TryGetValue(Normalize(extension), out var type) ? type.ContentType : FallbackContentType;

    public static bool HasMatchingSignature(string extension, ReadOnlySpan<byte> header) =>
        Types.TryGetValue(Normalize(extension), out var type) && header.StartsWith(type.Signature);

    /// <summary>Reads the leading bytes, compares them with the signature of the extension and rewinds the stream.</summary>
    public static async Task<bool> HasMatchingSignatureAsync(Stream stream, string extension, CancellationToken cancellationToken)
    {
        if (!stream.CanSeek)
        {
            // Skipping the header bytes would store a truncated file. IFormFile streams are always seekable.
            throw new ArgumentException("The upload stream must be seekable.", nameof(stream));
        }

        var header = new byte[SignatureLength];
        var read = await stream.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, cancellationToken);
        stream.Seek(0, SeekOrigin.Begin);
        return HasMatchingSignature(extension, header.AsSpan(0, read));
    }
}
