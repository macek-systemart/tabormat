namespace Tabormat.Application.Models;

/// <summary>Which printed list of the entry check (D-141): the list for the door, or the list of the originals that are to be given back after the event.</summary>
public enum CheckInPdfMode
{
    /// <summary>All the children with the payment, the documents, the originals to tick and the extra columns.</summary>
    Entry,

    /// <summary>Only the originals that were presented and not given back.</summary>
    Return,
}

/// <summary>
/// What the printed entry check carries (D-141). Deliberately a closed list of fields: the names of the child and of the guardian, texts for the payment and the documents, and the cells of the
/// extra columns. <b>No birth number, health datum, insurance company or content of a document</b>; a test pins the shape.
/// </summary>
public class CheckInPdfData
{
    public CheckInPdfMode Mode { get; set; }

    public string CampName { get; set; } = string.Empty;

    public DateTime StartDate { get; set; }

    public DateTime EndDate { get; set; }

    public string OrganizerName { get; set; } = string.Empty;

    /// <summary>The headings of the extra columns, in the order of <see cref="CheckInPdfRow.Cells"/>.</summary>
    public List<string> ExtraColumns { get; set; } = new();

    /// <summary>Whether the payment column is printed (not for a free event).</summary>
    public bool ShowPayment { get; set; }

    public List<CheckInPdfRow> Rows { get; set; } = new();
}

public class CheckInPdfRow
{
    /// <summary>„Příjmení Jméno“.</summary>
    public string ChildName { get; set; } = string.Empty;

    public string GuardianName { get; set; } = string.Empty;

    /// <summary>„Uhrazeno“, „Zbývá 1 500 Kč“, „Faktura není vystavena“.</summary>
    public string Payment { get; set; } = string.Empty;

    public List<CheckInPdfDocument> Documents { get; set; } = new();

    /// <summary>The texts of the extra columns, one per column of <see cref="CheckInPdfData.ExtraColumns"/> (empty when the source has nothing for this child).</summary>
    public List<string> Cells { get; set; } = new();
}

public class CheckInPdfDocument
{
    public string Name { get; set; } = string.Empty;

    /// <summary>„Přijat“, „Čeká na kontrolu“, „Chybí“, „Neplatný“, „Zamítnut“.</summary>
    public string State { get; set; } = string.Empty;

    /// <summary>The paper original is checked at the entry: the list prints a box to tick (a presented original is already ticked).</summary>
    public bool RequiresOriginal { get; set; }

    public bool OriginalPresented { get; set; }

    public DateTime? OriginalPresentedAt { get; set; }
}
