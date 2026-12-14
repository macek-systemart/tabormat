using SkiaSharp;

namespace Tabormat.Infrastructure.Services;

/// <summary>
/// A camp photo or an organizer logo is public (anonymous GET), so it is never stored as uploaded (D-057, B-057): the
/// image is decoded and encoded again, which leaves the metadata of the original behind (EXIF with GPS position, device
/// and time, XMP, comments, ICC profile). JPEG stays JPEG (quality <see cref="JpegQuality"/>), PNG stays PNG with its
/// transparency. The EXIF orientation is applied to the pixels first, so a phone photo keeps standing upright once the
/// tag is gone. A larger image is scaled down so that its longer edge fits the limit of its use (<see cref="PhotoMaxEdge"/>,
/// <see cref="LogoMaxEdge"/>, D-072); a smaller one keeps its size. Refused are only a file that does not decode and a
/// canvas over <see cref="MaxSide"/> px on a side or over <see cref="MaxPixels"/> px in all: the dimensions come from the
/// header before any pixel is allocated (a small PNG can claim a huge canvas). A format that must be decoded at full size
/// (PNG; a JPEG decodes directly at n/8) is limited to <see cref="MaxFullDecodePixels"/>, and at most
/// <see cref="MaxConcurrentReencodes"/> images are decoded at once, so parallel uploads cannot multiply the peak memory
/// (security review of D-072).
/// </summary>
internal static class UploadedImage
{
    /// <summary>The longer edge of a stored camp photo, in px.</summary>
    public const int PhotoMaxEdge = 2560;

    /// <summary>The longer edge of a stored organizer logo, in px.</summary>
    public const int LogoMaxEdge = 1024;

    /// <summary>A canvas wider or taller than this is refused undecoded (decompression bomb).</summary>
    public const int MaxSide = 12_000;

    /// <summary>A canvas of more pixels than this (50 Mpx) is refused undecoded (decompression bomb).</summary>
    public const long MaxPixels = 50_000_000;

    /// <summary>
    /// The most pixels decoded at full size (20 Mpx, about 80 MB of pixels): a PNG over it is refused; a JPEG decodes
    /// scaled down and never reaches it.
    /// </summary>
    public const long MaxFullDecodePixels = 20_000_000;

    /// <summary>Images decoded and encoded at the same time; another upload waits for a free slot.</summary>
    public const int MaxConcurrentReencodes = 2;

    private static readonly SemaphoreSlim Concurrency = new(MaxConcurrentReencodes, MaxConcurrentReencodes);

    public const int JpegQuality = 85;

    public const string UndecodableError = "Obrázek se nepodařilo načíst. Nahrajte platný obrázek JPG nebo PNG.";

    public static string TooLargeError(int width, int height) =>
        $"Obrázek je příliš velký ({width} × {height} px). Nahrajte obrázek nejvýš 12 000 px na delší straně a nejvýš 50 Mpx.";

    public static string TooLargeToDecodeError(int width, int height) =>
        $"Obrázek je příliš velký ({width} × {height} px). Obrázek PNG nahrajte nejvýš 20 Mpx (například 5000 × 4000 px), fotku JPG nejvýš 50 Mpx.";

    /// <summary>The number of free decoding slots (for tests: every path gives its slot back).</summary>
    internal static int FreeSlots => Concurrency.CurrentCount;

    // Linear filtering between mipmap levels averages all the pixels a stored pixel covers, also for a large reduction
    // (a 12 000 px PNG into a 1024 px logo), where a cubic or a plain linear filter would skip most of them and alias.
    private static readonly SKSamplingOptions Downscaling = new(SKFilterMode.Linear, SKMipmapMode.Linear);

    /// <summary>
    /// The image of <paramref name="content"/> with its longer edge at most <paramref name="maxEdge"/> px, encoded again
    /// without metadata, as PNG when <paramref name="asPng"/>, otherwise as JPEG; or the Czech reason of the refusal.
    /// </summary>
    public static async Task<(byte[]? Bytes, string? Error)> ReencodeAsync(
        Stream content, bool asPng, int maxEdge, CancellationToken cancellationToken = default)
    {
        await Concurrency.WaitAsync(cancellationToken);
        try
        {
            return Reencode(content, asPng, maxEdge);
        }
        finally
        {
            Concurrency.Release();
        }
    }

    private static (byte[]? Bytes, string? Error) Reencode(Stream content, bool asPng, int maxEdge)
    {
        using var data = SKData.Create(content);
        using var codec = data is null ? null : SKCodec.Create(data);
        if (codec is null)
        {
            return (null, UndecodableError);
        }

        var info = codec.Info;
        if (info.Width <= 0 || info.Height <= 0)
        {
            return (null, UndecodableError);
        }

        if (info.Width > MaxSide || info.Height > MaxSide || (long)info.Width * info.Height > MaxPixels)
        {
            return (null, TooLargeError(info.Width, info.Height));
        }

        var target = Fit(info.Width, info.Height, maxEdge);
        var decodeSize = DecodeSize(codec, target);
        if ((long)decodeSize.Width * decodeSize.Height > MaxFullDecodePixels)
        {
            return (null, TooLargeToDecodeError(info.Width, info.Height));
        }

        // No colour space: the pixels are taken as they are and no ICC profile goes into the output.
        var decodeInfo = new SKImageInfo(decodeSize.Width, decodeSize.Height, SKImageInfo.PlatformColorType,
            info.AlphaType == SKAlphaType.Opaque ? SKAlphaType.Opaque : SKAlphaType.Premul);
        using var decoded = new SKBitmap(decodeInfo);
        // A truncated file (IncompleteInput) would be stored with a grey remainder: refused like any other broken file.
        if (codec.GetPixels(decodeInfo, decoded.GetPixels()) != SKCodecResult.Success)
        {
            return (null, UndecodableError);
        }

        using var resized = decodeSize == target ? null : decoded.Resize(decodeInfo.WithSize(target), Downscaling);
        var fitted = decodeSize == target ? decoded : resized;
        if (fitted is null)
        {
            return (null, UndecodableError);
        }

        using var upright = Upright(fitted, codec.EncodedOrigin);
        using var pixmap = (upright ?? fitted).PeekPixels();
        using var encoded = asPng
            ? pixmap.Encode(new SKPngEncoderOptions(SKPngEncoderFilterFlags.AllFilters, zLibLevel: 6))
            : pixmap.Encode(new SKJpegEncoderOptions(JpegQuality));

        return encoded is null ? (null, UndecodableError) : (encoded.ToArray(), null);
    }

    /// <summary>
    /// The stored size: the longer edge <paramref name="maxEdge"/> px and the shorter one in proportion, rounded half
    /// away from zero and at least 1 px (3000 × 1000 into 1024 is 1024 × 341); an image that fits keeps its size.
    /// </summary>
    private static SKSizeI Fit(int width, int height, int maxEdge)
    {
        if (width <= maxEdge && height <= maxEdge)
        {
            return new SKSizeI(width, height);
        }

        static int Shorter(int side, int longer, int maxEdge) =>
            Math.Max(1, (int)Math.Round((double)side * maxEdge / longer, MidpointRounding.AwayFromZero));

        return width >= height
            ? new SKSizeI(maxEdge, Shorter(height, width, maxEdge))
            : new SKSizeI(Shorter(width, height, maxEdge), maxEdge);
    }

    /// <summary>
    /// The size to decode at: a JPEG decodes directly at n/8 of its size, so a phone photo is not held in memory at full
    /// size only to be shrunk; the smallest such size that still covers <paramref name="target"/> is taken (the codec
    /// rounds a requested scale to the nearest eighth, so every eighth is asked for in turn). Other formats decode at
    /// full size.
    /// </summary>
    private static SKSizeI DecodeSize(SKCodec codec, SKSizeI target)
    {
        for (var eighths = 1; eighths < 8; eighths++)
        {
            var size = codec.GetScaledDimensions(eighths / 8f);
            if (size.Width >= target.Width && size.Height >= target.Height)
            {
                return size;
            }
        }

        return codec.Info.Size;
    }

    /// <summary>The pixels turned as the EXIF orientation says, or null when they already stand upright.</summary>
    private static SKBitmap? Upright(SKBitmap source, SKEncodedOrigin origin)
    {
        float w = source.Width, h = source.Height;
        // x' = ScaleX·x + SkewX·y + TransX, y' = SkewY·x + ScaleY·y + TransY: where a pixel of the stored image lands.
        SKMatrix? turn = origin switch
        {
            SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, w, 0, 1, 0, 0, 0, 1),     // mirrored horizontally
            SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, w, 0, -1, h, 0, 0, 1), // turned by 180°
            SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, h, 0, 0, 1),   // mirrored vertically
            SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),       // transposed
            SKEncodedOrigin.RightTop => new SKMatrix(0, -1, h, 1, 0, 0, 0, 0, 1),     // turned by 90° clockwise
            SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, h, -1, 0, w, 0, 0, 1), // transverse
            SKEncodedOrigin.LeftBottom => new SKMatrix(0, 1, 0, -1, 0, w, 0, 0, 1),   // turned by 90° counter-clockwise
            _ => null,
        };
        if (turn is null)
        {
            return null;
        }

        var swapsSides = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop
            or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var target = new SKBitmap(source.Info.WithSize(swapsSides ? source.Height : source.Width, swapsSides ? source.Width : source.Height));
        using var canvas = new SKCanvas(target);
        canvas.Clear(SKColors.Transparent);
        canvas.SetMatrix(turn.Value);
        // Quarter turns and mirrors map pixel to pixel: no resampling.
        canvas.DrawBitmap(source, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest));
        return target;
    }
}
