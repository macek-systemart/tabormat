namespace Tabormat.Frontend.Services;

/// <summary>
/// Results of a bulk invoice action with the verb agreeing with the count (faktura is feminine): „Úspěšně vystavena
/// 1 faktura.“, „Vystaveny 3 faktury, 1 selhala.“, „Vystaveno 5 faktur, 2 selhaly.“
/// </summary>
public static class InvoiceBatchText
{
    /// <param name="participleStem">The passive participle without its ending: „vystaven“, „odeslán“, „nahrán“.</param>
    public static string Result(string participleStem, long succeeded, long failed)
    {
        var done = $"{participleStem}{Ending(succeeded)} {CzechPlural.Format(succeeded, "faktura", "faktury", "faktur")}";
        return failed == 0
            ? $"Úspěšně {done}."
            : $"{char.ToUpperInvariant(done[0])}{done[1..]}, {Failed(failed)}.";
    }

    /// <summary>The failed part on its own, e.g. „1 selhala“, „3 selhaly“, „5 selhalo“.</summary>
    public static string Failed(long failed) => CzechPlural.Format(failed, "selhala", "selhaly", "selhalo");

    // Past participle agreeing with „faktura“: 1 → -a, 2–4 → -y, 0 and 5+ → -o (vystavena / vystaveny / vystaveno).
    private static string Ending(long count) => CzechPlural.Select(count, "a", "y", "o");
}
