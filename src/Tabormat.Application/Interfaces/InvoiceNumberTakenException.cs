namespace Tabormat.Application.Interfaces;

/// <summary>
/// A new invoice got a number that another invoice of the same organizer took in the meantime: the unique index
/// organizer + invoice number (D-054) refused the insert. Two series of one organizer (its own, a camp's, the uploads')
/// can render the same text, and the check of the series before the insert does not see a concurrent insert; the index
/// does.
/// </summary>
public sealed class InvoiceNumberTakenException : Exception
{
    public InvoiceNumberTakenException(Exception innerException)
        : base("Číslo faktury mezitím získala jiná faktura pořadatele.", innerException)
    {
    }
}
