using System.Text.RegularExpressions;
using UglyToad.PdfPig;

namespace Tabormat.Tests.TestDoubles;

/// <summary>
/// Text vygenerovaného PDF (PdfPig) pro aserce na obsah dokladu. Slova jsou spojená jednou mezerou a nedělitelné
/// mezery (oddělovač tisíců v cs-CZ) jsou převedené na běžné, takže „4 132,23 CZK“ jde hledat jako prostý text.
/// Otevření zároveň ověří, že jde o platné PDF.
/// </summary>
public static partial class PdfText
{
    public static string Of(byte[] pdf) => string.Join(' ', Pages(pdf));

    public static List<string> Pages(byte[] pdf)
    {
        using var document = PdfDocument.Open(pdf);
        return document.GetPages().Select(page => Normalize(page.GetWords().Select(word => word.Text))).ToList();
    }

    private static string Normalize(IEnumerable<string> words)
    {
        return Whitespace().Replace(string.Join(' ', words).Replace(' ', ' ').Replace(' ', ' '), " ");
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
