using System.Globalization;

namespace Tabormat.Application.Services;

/// <summary>
/// Czech payment variable symbol (variabilní symbol): digits only, at most 10. Banks reject or truncate anything else
/// and SPD QR payments carry it in X-VS, so every VS printed on a document or put into a QR code must pass
/// <see cref="IsValid"/>.
/// </summary>
public static class VariableSymbol
{
    public const int MaxLength = 10;

    public static bool IsValid(string? value) =>
        !string.IsNullOrEmpty(value) && value.Length <= MaxLength && value.All(char.IsAsciiDigit);

    /// <summary>Largest sequence that fits into an invoice VS of one year.</summary>
    public const int MaxInvoiceSequence = 99_999_999;

    /// <summary>
    /// VS of an invoice to a parent: two-digit issue year + eight-digit sequence of that year, e.g. 2600000042.
    /// The sequence comes from an atomic database counter, so a generated symbol never repeats another generated one.
    /// An uploaded external invoice carries the organizer's own VS: the upload is rejected when another active invoice of
    /// the organizer already has it (InvoiceIssuingService.UploadExternalInvoiceAsync). The counter does not skip uploaded
    /// symbols, so an uploaded VS of this shape can still be generated later for another invoice.
    /// </summary>
    public static string ForInvoice(int year, int sequence)
    {
        if (sequence is < 1 or > MaxInvoiceSequence)
        {
            throw new ArgumentOutOfRangeException(nameof(sequence), sequence, "Pořadové číslo variabilního symbolu je mimo rozsah.");
        }

        return string.Create(CultureInfo.InvariantCulture, $"{year % 100:D2}{sequence:D8}");
    }

    /// <summary>Sequence part of an invoice VS of the given year (see <see cref="ForInvoice"/>), or null.</summary>
    public static int? InvoiceSequenceOf(string? variableSymbol, int year)
    {
        var yearPrefix = string.Create(CultureInfo.InvariantCulture, $"{year % 100:D2}");
        if (variableSymbol is not { Length: MaxLength } || !IsValid(variableSymbol) || !variableSymbol.StartsWith(yearPrefix, StringComparison.Ordinal))
        {
            return null;
        }

        return int.Parse(variableSymbol.AsSpan(2), NumberStyles.None, CultureInfo.InvariantCulture);
    }
}
