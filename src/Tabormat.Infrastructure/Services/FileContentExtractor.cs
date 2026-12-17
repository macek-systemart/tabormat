using System.Text;
using SkiaSharp;
using Tabormat.Application.Interfaces;

namespace Tabormat.Infrastructure.Services;

/// <inheritdoc cref="IFileContentExtractor"/>
public class FileContentExtractor : IFileContentExtractor
{
    /// <summary>The longer edge of an image given to a model, in px: models scale a larger one down themselves, and the answer stays small enough for the clients.</summary>
    public const int ImageMaxEdge = 1568;

    /// <summary>The most characters of a text (a PDF of some twenty full pages).</summary>
    public const int MaxTextLength = 60_000;

    // The header of a PDF may follow a few bytes of something else (the readers accept it in the first kilobyte).
    private const int PdfHeaderWindow = 1024;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public async Task<ExtractedFileContent> ExtractAsync(byte[] content, CancellationToken cancellationToken = default)
    {
        if (content.AsSpan(0, Math.Min(content.Length, PdfHeaderWindow)).IndexOf("%PDF-"u8) >= 0)
        {
            var (text, truncated, pages) = await PdfTextReader.ReadAsync(content, MaxTextLength, cancellationToken);
            return new(FileContentKind.Pdf, Text: text, TextTruncated: truncated, PageCount: pages);
        }

        if (ImageFormatOf(content) is { } format)
        {
            using var stream = new MemoryStream(content, writable: false);
            var asPng = format != SKEncodedImageFormat.Jpeg;
            var (image, _) = await UploadedImage.ReencodeAsync(stream, asPng, ImageMaxEdge, cancellationToken);
            return new(FileContentKind.Image, Image: image is null ? null : new(image, asPng ? "image/png" : "image/jpeg"));
        }

        return ReadText(content) is var (plain, cut) && plain is not null
            ? new(FileContentKind.Text, Text: plain, TextTruncated: cut)
            : new(FileContentKind.Other);
    }

    // Only the header is read here; the size of the canvas is judged before anything is decoded (UploadedImage).
    private static SKEncodedImageFormat? ImageFormatOf(byte[] content)
    {
        using var data = SKData.CreateCopy(content);
        using var codec = SKCodec.Create(data);
        return codec?.EncodedFormat is SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Png or SKEncodedImageFormat.Gif or SKEncodedImageFormat.Webp ? codec.EncodedFormat : null;
    }

    private static (string? Text, bool Truncated) ReadText(byte[] content)
    {
        if (content.Length == 0 || content.AsSpan().IndexOf((byte)0) >= 0)
        {
            return (null, false);
        }

        try
        {
            var text = StrictUtf8.GetString(content).TrimStart('\uFEFF');
            return text.Length <= MaxTextLength ? (text, false) : (text[..MaxTextLength], true);
        }
        catch (DecoderFallbackException)
        {
            return (null, false);
        }
    }
}
