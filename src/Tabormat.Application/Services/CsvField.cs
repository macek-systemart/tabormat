using System.Text;
using System.Text.RegularExpressions;

namespace Tabormat.Application.Services;

/// <summary>Bezpečné pole CSV exportu: uvozovky podle RFC 4180 a ochrana proti CSV/formula injection (OWASP).</summary>
public static class CsvField
{
    // Čísla, částky a telefony (např. "-150", "1 490,00", "+420 777 123 456") vzorcem nejsou a zůstávají beze změny.
    private static readonly Regex PlainNumber = new(@"^[+-]?\d[\d\s.,]*$", RegexOptions.Compiled);

    private const string FormulaTriggers = "=+-@";

    // Český Excel dělí soubor oddělený čárkami na ';' a uvozovku bere jako text qualifier jen na začátku buňky,
    // takže ';' nebo konec řádku uvnitř hodnoty ve sloupci uprostřed řádku začne novou buňku (nebo nový řádek).
    private const string CellBreaks = ";\r\n";

    private static readonly char[] QuotedCharacters = { ',', ';', '"', '\t', '\n', '\r' };

    /// <summary>
    /// Field separator of the exports: the list separator of Czech Windows and Excel, so a double click on the file puts
    /// every value into its own column (with „,“ everything landed in column A, audit O23). The file carries a UTF-8 BOM.
    /// </summary>
    public const char Separator = ';';

    /// <summary>One CSV line (without the line break): every field escaped and joined with <see cref="Separator"/>.</summary>
    public static string Row(IEnumerable<string> fields) => string.Join(Separator, fields.Select(Escape));

    public static string Escape(string field)
    {
        // Excel, LibreOffice i Google Sheets vyhodnotí buňku začínající =, +, -, @ (i po mezerách) jako vzorec
        // (např. =HYPERLINK(...) vynese data dalších dětí) — apostrof ji změní na text. Kontroluje se začátek hodnoty
        // i každá část za ';' a za koncem řádku, protože i ta se může stát začátkem buňky.
        var value = new StringBuilder(field.Length + 2);
        var segmentStart = 0;
        for (var i = 0; i <= field.Length; i++)
        {
            if (i < field.Length && !CellBreaks.Contains(field[i]))
            {
                continue;
            }

            var segment = field.Substring(segmentStart, i - segmentStart);
            if (StartsFormula(segment))
            {
                value.Append('\'');
            }

            value.Append(segment);
            if (i < field.Length)
            {
                value.Append(field[i]);
            }

            segmentStart = i + 1;
        }

        // OWASP: tabulátor nebo CR na začátku hodnoty (některé aplikace je odříznou a zbytek vyhodnotí)
        if (field.Length > 0 && field[0] is '\t' or '\r' && value[0] != '\'')
        {
            value.Insert(0, '\'');
        }

        var escaped = value.ToString();
        if (escaped.IndexOfAny(QuotedCharacters) >= 0)
        {
            return $"\"{escaped.Replace("\"", "\"\"")}\"";
        }

        return escaped;
    }

    private static bool StartsFormula(string segment)
    {
        var trimmed = segment.TrimStart();
        return trimmed.Length > 0 && FormulaTriggers.Contains(trimmed[0]) && !PlainNumber.IsMatch(trimmed);
    }
}
