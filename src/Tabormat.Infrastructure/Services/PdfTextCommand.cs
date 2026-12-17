using System.Diagnostics;
using System.Globalization;
using System.Text;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace Tabormat.Infrastructure.Services;

/// <summary>
/// <c>dotnet Tabormat.Api.dll read-pdf &lt;max length&gt;</c>: reads the text of the PDF on the standard input. The application starts it for itself (<see cref="PdfTextReader"/>, which gives it the limits of
/// memory and time), it is no command for the operator. Exit code 1 when the file has no text to give.
/// </summary>
public static class PdfTextCommand
{
    public const string Name = "read-pdf";

    public const int MaxPages = 100;

    /// <summary>The reading of a long file ends here with the pages read so far, before the process is killed and nothing is left of them.</summary>
    private static readonly TimeSpan MaxTime = PdfTextReader.Timeout / 2;

    public static int Run(string[] args, Stream input, Stream output)
    {
        var watch = Stopwatch.StartNew();
        // The library hides some of the failures (a stream that does not fit into the memory is an empty one for it), so a text read after one would pass for the whole text.
        var outOfMemory = false;
        AppDomain.CurrentDomain.FirstChanceException += (_, e) => outOfMemory |= e.Exception is OutOfMemoryException;
        try
        {
            using var content = new MemoryStream();
            input.CopyTo(content);
            var (text, truncated, pages) = Read(content.ToArray(), int.Parse(args[0], CultureInfo.InvariantCulture), watch);
            if (outOfMemory)
            {
                return 1;
            }

            output.Write(Encoding.UTF8.GetBytes($"{pages.ToString(CultureInfo.InvariantCulture)} {(truncated ? 1 : 0)}\n{text}"));
            return 0;
        }
        // Whatever the library throws on a broken or hostile file (it has no one type of its own): the file has no text to give.
        catch (Exception)
        {
            return 1;
        }
    }

    internal static (string? Text, bool Truncated, int? Pages) ParseOutput(string? output)
    {
        if (output is null)
        {
            return (null, false, null);
        }

        var end = output.IndexOf('\n');
        var head = output[..end].Split(' ');
        return (output[(end + 1)..], head[1] == "1", int.Parse(head[0], CultureInfo.InvariantCulture));
    }

    private static (string Text, bool Truncated, int Pages) Read(byte[] content, int maxLength, Stopwatch watch)
    {
        using var document = PdfDocument.Open(content, new ParsingOptions { SkipMissingFonts = true });
        var text = new StringBuilder();
        for (var number = 1; number <= document.NumberOfPages; number++)
        {
            if (number > MaxPages || watch.Elapsed > MaxTime)
            {
                return (text.ToString(), true, document.NumberOfPages);
            }

            if (text.Length > 0)
            {
                text.Append('\n');
            }

            text.Append(ContentOrderTextExtractor.GetText(document.GetPage(number)).Trim());
            if (text.Length > maxLength)
            {
                return (text.ToString(0, maxLength), true, document.NumberOfPages);
            }
        }

        return (text.ToString().Trim(), false, document.NumberOfPages);
    }
}
