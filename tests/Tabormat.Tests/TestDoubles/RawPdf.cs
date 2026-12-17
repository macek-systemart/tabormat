using System.IO.Compression;
using System.Text;

namespace Tabormat.Tests.TestDoubles;

/// <summary>PDFs written object by object, so a test can make one that claims much more than it holds. Every file has one page with the text <see cref="Text"/>.</summary>
internal static class RawPdf
{
    public const string Text = "Posudek";

    private const string ShowText = $"BT /F1 12 Tf 40 700 Td ({Text}) Tj ET\n";

    private const string Font = "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>";

    private sealed record PdfObject(string Dictionary, byte[]? Stream = null);

    /// <summary>The page drawn by one packed stream that unpacks to the text and <paramref name="padding"/> spaces; the page draws it <paramref name="times"/> times.</summary>
    public static byte[] Packed(int padding, int times = 1) => Page(Repeat("5 0 R ", times), PackedStream(padding));

    /// <summary>The page drawn by <paramref name="count"/> packed streams, each of which unpacks to the text and <paramref name="padding"/> spaces.</summary>
    public static byte[] PackedStreams(int padding, int count) =>
        Page(string.Concat(Enumerable.Range(5, count).Select(number => $"{number} 0 R ")), [.. Enumerable.Repeat(PackedStream(padding), count)]);

    /// <summary>A stream that is not packed at all, drawn by the page again and again.</summary>
    public static byte[] Plain(int padding, int times) => Page(Repeat("5 0 R ", times), new PdfObject("<< /Length $ >>", Encoding.ASCII.GetBytes(ShowText + new string(' ', padding))));

    /// <summary>A few bytes of a fax that say the picture has <paramref name="columns"/> × <paramref name="rows"/> points.</summary>
    public static byte[] Fax(int columns, int rows) =>
        Page("5 0 R", new PdfObject($"<< /Length $ /Filter /CCITTFaxDecode /DecodeParms << /K -1 /Columns {columns} /Rows {rows} >> >>", [0x00, 0x10, 0x01, 0x00, 0x10, 0x01]));

    /// <summary>A packed stream whose rows (a predictor of PNG) are said to have <paramref name="columns"/> points.</summary>
    public static byte[] Rows(int columns) =>
        Page("5 0 R", new PdfObject($"<< /Length $ /Filter /FlateDecode /DecodeParms << /Predictor 12 /BitsPerComponent 1 /Columns {columns} >> >>", Pack(0)));

    /// <summary>A table of objects that says it lists <paramref name="count"/> of them.</summary>
    public static byte[] ObjectTable(int count)
    {
        var objects = PageObjects("5 0 R", new PdfObject("<< /Length $ >>", Encoding.ASCII.GetBytes(ShowText)));
        objects.Add(new PdfObject($"<< /Type /XRef /Size 8 /Root 1 0 R /W [1 1 1] /Index [0 {count}] /Length $ >>", new byte[40]));
        return Build(objects, tableInStream: true);
    }

    /// <summary>Forms that draw the next one ten times, <paramref name="depth"/> of them in each other; the last one writes the text (or nothing, so the drawing only takes time).</summary>
    public static byte[] NestedForms(int depth, bool withText)
    {
        var drawTen = Encoding.ASCII.GetBytes(Repeat("/X1 Do\n", 10));
        var forms = Enumerable.Range(1, depth).Select(level => new PdfObject(
            $"<< /Type /XObject /Subtype /Form /BBox [0 0 595 842] /Length $ /Resources << /Font << /F1 4 0 R >> /XObject << /X1 {5 + level + 1} 0 R >> >> >>",
            level < depth ? drawTen : Encoding.ASCII.GetBytes(withText ? ShowText : "q Q\n")));
        return Page("5 0 R", [new PdfObject("<< /Length $ >>", "/X1 Do\n"u8.ToArray()), .. forms]);
    }

    /// <summary>A scan: a picture of <paramref name="size"/> bytes (no real JPEG, the text of a page does not need its points) with the text over it.</summary>
    public static byte[] Scan(int size)
    {
        var picture = new byte[size];
        new Random(1).NextBytes(picture);
        return Page("5 0 R",
            new PdfObject("<< /Length $ >>", Encoding.ASCII.GetBytes("q 595 0 0 842 0 0 cm /X1 Do Q\n" + ShowText)),
            new PdfObject("<< /Type /XObject /Subtype /Image /Width 5000 /Height 7000 /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length $ >>", picture));
    }

    /// <summary>A file protected by a password nobody knows.</summary>
    public static byte[] Encrypted()
    {
        var objects = PageObjects("5 0 R", PackedStream(0));
        const string hash = "<00112233445566778899AABBCCDDEEFF00112233445566778899AABBCCDDEEFF>";
        objects.Add(new PdfObject($"<< /Filter /Standard /V 1 /R 2 /Length 40 /P -4 /O {hash} /U {hash} >>"));
        return Build(objects, "/Encrypt 6 0 R /ID [<00> <00>] ");
    }

    private static string Repeat(string text, int times) => string.Concat(Enumerable.Repeat(text, times));

    private static PdfObject PackedStream(int padding) => new("<< /Length $ /Filter /FlateDecode >>", Pack(padding));

    private static byte[] Pack(int padding)
    {
        using var packed = new MemoryStream();
        using (var deflate = new ZLibStream(packed, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            deflate.Write(Encoding.ASCII.GetBytes(ShowText));
            var spaces = Encoding.ASCII.GetBytes(new string(' ', 1024 * 1024));
            for (var written = 0; written < padding; written += spaces.Length)
            {
                deflate.Write(spaces);
            }
        }

        return packed.ToArray();
    }

    private static byte[] Page(string contents, params PdfObject[] streams) => Build(PageObjects(contents, streams));

    private static List<PdfObject> PageObjects(string contents, params PdfObject[] streams) =>
    [
        new("<< /Type /Catalog /Pages 2 0 R >>"),
        new("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
        new($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents [{contents}] /Resources << /Font << /F1 4 0 R >> /XObject << /X1 6 0 R >> >> >>"),
        new(Font),
        .. streams,
    ];

    private static byte[] Build(List<PdfObject> objects, string trailer = "", bool tableInStream = false)
    {
        using var pdf = new MemoryStream();
        var offsets = new List<long>();
        void Write(string text) => pdf.Write(Encoding.ASCII.GetBytes(text));

        Write("%PDF-1.5\n");
        foreach (var (dictionary, stream) in objects)
        {
            offsets.Add(pdf.Position);
            Write($"{offsets.Count} 0 obj\n{dictionary.Replace("$", stream?.Length.ToString())}\n");
            if (stream is not null)
            {
                Write("stream\n");
                pdf.Write(stream);
                Write("\nendstream\n");
            }

            Write("endobj\n");
        }

        if (tableInStream)
        {
            Write($"startxref\n{offsets[^1]}\n%%EOF\n");
            return pdf.ToArray();
        }

        var table = pdf.Position;
        Write($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets)
        {
            Write($"{offset:D10} 00000 n \n");
        }

        Write($"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R {trailer}>>\nstartxref\n{table}\n%%EOF\n");
        return pdf.ToArray();
    }
}
