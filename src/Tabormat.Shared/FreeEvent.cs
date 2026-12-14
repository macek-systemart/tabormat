namespace Tabormat.Shared;

/// <summary>
/// An event with the price 0 Kč (D-045) is free: parents get no invoice for it (D-052). The server refuses to issue and
/// send its invoices and the UI does not offer them; one rule for both.
/// </summary>
public static class FreeEvent
{
    /// <summary>What every refusal of an invoice of a free event says (the server and the tools that preview it).</summary>
    public const string InvoicesRefusedText = "U akce zdarma se faktury nevystavují.";

    public static bool IsFree(decimal price) => price == 0m;
}
