using Tabormat.Application.Services;

namespace Tabormat.Api.Demo;

/// <summary>
/// What the public demo accepts as an uploaded file (<see cref="DemoUploadFilter"/>): a PDF, a JPG or a PNG of at most <see cref="MaxFileSize"/> whose first
/// bytes are the signature of the type its extension names (the signatures of <see cref="DocumentFileTypes"/>). A demo takes files from anyone and shows
/// some of them to everyone (the public catalog), so it keeps to these three types whatever an endpoint accepts elsewhere. Fixed on purpose: no
/// configuration.
/// </summary>
public static class DemoUploadSniff
{
    /// <summary>The largest file a demo takes, 2 MB.</summary>
    public const long MaxFileSize = 2 * 1024 * 1024;

    /// <summary>How many first bytes <see cref="IsAllowed"/> needs to tell the type.</summary>
    public const int HeaderLength = DocumentFileTypes.SignatureLength;

    /// <summary>The refusal of a file that is not one of these (400), or of one over the limit (413).</summary>
    public const string RejectedMessage = "V ukázce lze nahrát jen PDF, JPG nebo PNG do 2 MB.";

    // The demo's own list, so a type added to the documents elsewhere does not become uploadable on the demo by the way.
    private static readonly string[] Extensions = ["pdf", "jpg", "jpeg", "png"];

    /// <summary>
    /// Whether a file named <paramref name="fileName"/> of <paramref name="length"/> bytes, which starts with <paramref name="header"/>, may be uploaded on
    /// the demo: an extension <c>.pdf</c>, <c>.jpg</c>, <c>.jpeg</c> or <c>.png</c> (any case), a length from 1 byte to <see cref="MaxFileSize"/> and the
    /// signature of that very type at the start (a PNG named <c>.pdf</c> is refused).
    /// </summary>
    public static bool IsAllowed(string? fileName, long length, ReadOnlySpan<byte> header)
    {
        var extension = DocumentFileTypes.Normalize(Path.GetExtension(fileName ?? string.Empty));
        return length is > 0 and <= MaxFileSize
            && Extensions.Contains(extension)
            && DocumentFileTypes.HasMatchingSignature(extension, header);
    }
}
