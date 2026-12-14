using System.Buffers.Binary;
using System.Text;
using SkiaSharp;

namespace Tabormat.Tests.TestDoubles;

/// <summary>
/// Small real images for the upload tests (D-057), built in memory, and readers of their metadata blocks. Also compiled
/// into the integration tests (linked file). The GPS position is synthetic (a point in the middle of nowhere), the
/// device name made up.
/// </summary>
public static class TestImages
{
    /// <summary>The device name written into the EXIF of <see cref="JpegWithExif"/>; the stored image must not carry it.</summary>
    public const string ExifDeviceMarker = "TabormatTestCam";

    /// <summary>A JPEG whose left half is red and right half blue.</summary>
    public static byte[] Jpeg(int width, int height) => Encode(width, height, SKEncodedImageFormat.Jpeg, (canvas, w, h) =>
    {
        canvas.Clear(SKColors.Blue);
        using var red = new SKPaint { Color = SKColors.Red };
        canvas.DrawRect(0, 0, w / 2f, h, red);
    });

    /// <summary>A PNG filled with one colour (opaque unless the colour says otherwise).</summary>
    public static byte[] Png(int width, int height, SKColor? fill = null) =>
        Encode(width, height, SKEncodedImageFormat.Png, (canvas, _, _) => canvas.Clear(fill ?? SKColors.Green));

    /// <summary>
    /// A 3×1 PNG: a fully transparent, a half transparent red and an opaque green pixel. The pixels are written
    /// unpremultiplied, so the stored values are exactly these.
    /// </summary>
    public static byte[] PngWithTransparency()
    {
        using var bitmap = new SKBitmap(new SKImageInfo(3, 1, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        bitmap.SetPixel(0, 0, new SKColor(0, 0, 0, 0));
        bitmap.SetPixel(1, 0, new SKColor(255, 0, 0, 128));
        bitmap.SetPixel(2, 0, new SKColor(0, 255, 0, 255));
        using var pixmap = bitmap.PeekPixels();
        using var data = pixmap.Encode(new SKPngEncoderOptions(SKPngEncoderFilterFlags.AllFilters, 6));
        return data!.ToArray();
    }

    /// <summary>A PNG whose left half is fully transparent and right half half transparent red (alpha 128).</summary>
    public static byte[] PngTransparentHalves(int width, int height) => Encode(width, height, SKEncodedImageFormat.Png, (canvas, w, h) =>
    {
        canvas.Clear(SKColors.Transparent);
        using var halfRed = new SKPaint { Color = new SKColor(255, 0, 0, 128) };
        canvas.DrawRect(w / 2f, 0, w / 2f, h, halfRed);
    });

    /// <summary>
    /// A PNG of 1 px wide columns, two white and one black in turn: a reduction that skips pixels keeps it white or black,
    /// one that averages them turns it grey (about 170).
    /// </summary>
    public static byte[] PngColumns(int width, int height) => Encode(width, height, SKEncodedImageFormat.Png, (canvas, w, h) =>
    {
        canvas.Clear(SKColors.White);
        using var black = new SKPaint { Color = SKColors.Black };
        for (var x = 2; x < w; x += 3)
        {
            canvas.DrawRect(x, 0, 1, h, black);
        }
    });

    /// <summary>
    /// <see cref="Jpeg"/> with an EXIF block right after SOI: Make (<see cref="ExifDeviceMarker"/>), the orientation tag and
    /// a GPS IFD with a latitude and longitude.
    /// </summary>
    public static byte[] JpegWithExif(int width, int height, ushort orientation = 1)
    {
        var jpeg = Jpeg(width, height);
        var exif = ExifSegment(orientation);
        return [.. jpeg.AsSpan(0, 2), .. exif, .. jpeg.AsSpan(2)];
    }

    /// <summary>A PNG with a tEXt chunk (a comment with <see cref="ExifDeviceMarker"/>) after IHDR.</summary>
    public static byte[] PngWithTextChunk(int width, int height)
    {
        var png = Png(width, height);
        var text = Chunk("tEXt", Encoding.Latin1.GetBytes("Comment\0" + ExifDeviceMarker));
        const int afterIhdr = 8 + 4 + 4 + 13 + 4;
        return [.. png.AsSpan(0, afterIhdr), .. text, .. png.AsSpan(afterIhdr)];
    }

    /// <summary>
    /// A PNG that claims a <paramref name="width"/>×<paramref name="height"/> canvas in its header but carries a few bytes
    /// of data only: decoding it in full would allocate gigabytes.
    /// </summary>
    public static byte[] PngClaiming(int width, int height)
    {
        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr, width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), height);
        ihdr[8] = 8;  // bit depth
        ihdr[9] = 6;  // RGBA
        return [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. Chunk("IHDR", ihdr), .. Chunk("IDAT", [0x78, 0x9C, 0x03, 0x00]), .. Chunk("IEND", [])];
    }

    /// <summary>The markers of a JPEG up to the image data (SOS), e.g. 0xE1 for an APP1 (EXIF / XMP) segment.</summary>
    public static IReadOnlyList<byte> JpegMarkers(byte[] jpeg)
    {
        var markers = new List<byte>();
        var i = 2; // after SOI
        while (i + 4 <= jpeg.Length && jpeg[i] == 0xFF)
        {
            var marker = jpeg[i + 1];
            markers.Add(marker);
            if (marker == 0xDA)
            {
                break;
            }
            i += 2 + BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(i + 2));
        }
        return markers;
    }

    /// <summary>The chunk types of a PNG in their order.</summary>
    public static IReadOnlyList<string> PngChunks(byte[] png)
    {
        var chunks = new List<string>();
        var i = 8;
        while (i + 8 <= png.Length)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(i));
            chunks.Add(Encoding.ASCII.GetString(png, i + 4, 4));
            i += 12 + length;
        }
        return chunks;
    }

    public static bool Contains(byte[] bytes, string text) => bytes.AsSpan().IndexOf(Encoding.ASCII.GetBytes(text)) >= 0;

    /// <summary>Decodes an image (format, size and the pixels, unpremultiplied RGBA).</summary>
    public static (SKEncodedImageFormat Format, int Width, int Height, SKBitmap Pixels) Decode(byte[] bytes)
    {
        using var codec = SKCodec.Create(new MemoryStream(bytes)) ?? throw new InvalidOperationException("not an image");
        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        var bitmap = new SKBitmap(info);
        var result = codec.GetPixels(info, bitmap.GetPixels());
        if (result != SKCodecResult.Success)
        {
            throw new InvalidOperationException($"not decodable: {result}");
        }
        return (codec.EncodedFormat, info.Width, info.Height, bitmap);
    }

    private static byte[] Encode(int width, int height, SKEncodedImageFormat format, Action<SKCanvas, int, int> paint)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap))
        {
            paint(canvas, width, height);
        }
        using var pixmap = bitmap.PeekPixels();
        using var data = format == SKEncodedImageFormat.Png
            ? pixmap.Encode(new SKPngEncoderOptions(SKPngEncoderFilterFlags.AllFilters, 6))
            : pixmap.Encode(new SKJpegEncoderOptions(95));
        return data!.ToArray();
    }

    // APP1 "Exif\0\0" + TIFF (big endian): IFD0 with Make, Orientation and the GPS IFD pointer; GPS IFD with
    // GPSLatitudeRef N, GPSLatitude 49°30'0", GPSLongitudeRef E, GPSLongitude 15°15'0".
    private static byte[] ExifSegment(ushort orientation)
    {
        var tiff = new List<byte>();
        void U16(int v) { tiff.Add((byte)(v >> 8)); tiff.Add((byte)v); }
        void U32(int v) { U16(v >> 16); U16(v & 0xFFFF); }
        void Entry(int tag, int type, int count, int valueOrOffset, bool shortValue = false)
        {
            U16(tag); U16(type); U32(count);
            if (shortValue) { U16(valueOrOffset); U16(0); } else { U32(valueOrOffset); }
        }

        var make = Encoding.ASCII.GetBytes(ExifDeviceMarker + "\0");
        // Layout: header 8 | IFD0 (2 + 3×12 + 4 = 42) | GPS IFD (2 + 4×12 + 4 = 54) | make | latitude 3×8 | longitude 3×8
        const int ifd0 = 8, gpsIfd = ifd0 + 42, makeAt = gpsIfd + 54;
        var latitudeAt = makeAt + make.Length;
        var longitudeAt = latitudeAt + 24;

        tiff.AddRange("MM"u8.ToArray()); U16(42); U32(ifd0);
        U16(3);
        Entry(0x010F, 2, make.Length, makeAt);                // Make (ASCII)
        Entry(0x0112, 3, 1, orientation, shortValue: true);   // Orientation (SHORT)
        Entry(0x8825, 4, 1, gpsIfd);                          // GPSInfo IFD pointer
        U32(0);
        U16(4);
        Entry(0x0001, 2, 2, 'N' << 24);                       // GPSLatitudeRef "N\0" inline
        Entry(0x0002, 5, 3, latitudeAt);                      // GPSLatitude (RATIONAL×3)
        Entry(0x0003, 2, 2, 'E' << 24);                       // GPSLongitudeRef "E\0" inline
        Entry(0x0004, 5, 3, longitudeAt);                     // GPSLongitude
        U32(0);
        tiff.AddRange(make);
        foreach (var (numerator, denominator) in new[] { (49, 1), (30, 1), (0, 1), (15, 1), (15, 1), (0, 1) })
        {
            U32(numerator); U32(denominator);
        }

        var payload = (byte[])[.. "Exif\0\0"u8.ToArray(), .. tiff];
        var segment = new byte[4 + payload.Length];
        segment[0] = 0xFF;
        segment[1] = 0xE1;
        BinaryPrimitives.WriteUInt16BigEndian(segment.AsSpan(2), (ushort)(payload.Length + 2));
        payload.CopyTo(segment, 4);
        return segment;
    }

    private static byte[] Chunk(string type, byte[] data)
    {
        var typeBytes = Encoding.ASCII.GetBytes(type);
        var chunk = new byte[12 + data.Length];
        BinaryPrimitives.WriteInt32BigEndian(chunk, data.Length);
        typeBytes.CopyTo(chunk, 4);
        data.CopyTo(chunk, 8);
        BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(8 + data.Length), Crc32([.. typeBytes, .. data]));
        return chunk;
    }

    private static uint Crc32(byte[] bytes)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in bytes)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++)
            {
                crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
            }
        }
        return ~crc;
    }
}
