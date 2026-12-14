using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

/// <summary>An extra column of the entry check that another part of the application adds (the transport, the persons who may pick the child up, D-141).</summary>
public class CheckInColumnResponse
{
    /// <summary>The stable key of the column; the keys of <see cref="CheckInRowResponse.Cells"/> are these.</summary>
    public string Key { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;
}

/// <summary>The value of an extra column for one application: a short text for the organizer at the door. It never carries a birth number, a health datum or an insurance company.</summary>
public class CheckInCellResponse
{
    public string Text { get; set; } = string.Empty;

    public CheckInCellState State { get; set; }
}

/// <summary>One required document of the event for one child at the entry check: whether it came, whether it is valid and where its paper original is.</summary>
public class CheckInDocumentResponse
{
    public Guid RequiredDocumentId { get; set; }

    /// <summary>The name of the type of the document (never the name of the uploaded file).</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>The newest upload of the type; null when nothing was uploaded.</summary>
    public Guid? DocumentId { get; set; }

    /// <summary>The review state of the newest upload; null when nothing was uploaded.</summary>
    public ApplicationDocumentStatus? Status { get; set; }

    /// <summary>Whether the upload is valid on the last day of the event (D-138).</summary>
    public DocumentValidityState Validity { get; set; }

    /// <summary>The organizer accepted the document although its validity ends before the end of the event.</summary>
    public bool ValidityAcceptedAnyway { get; set; }

    /// <summary>The organizer checks the paper original of this document at the entry (D-141).</summary>
    public bool RequiresOriginal { get; set; }

    public DocumentOriginalState OriginalState { get; set; }

    public DateTime? OriginalPresentedAt { get; set; }

    public DateTime? OriginalReturnedAt { get; set; }
}

/// <summary>A child of the entry check: the payment, the documents with their originals and the cells of the extra columns. No birth number, health datum or insurance company.</summary>
public class CheckInRowResponse
{
    public Guid ApplicationId { get; set; }

    public string? ChildFirstName { get; set; }

    public string? ChildLastName { get; set; }

    public string? GuardianName { get; set; }

    public CheckInPaymentState Payment { get; set; }

    /// <summary>What is still to pay (the current invoice); null when the payment is not open.</summary>
    public decimal? AmountDue { get; set; }

    public string? Currency { get; set; }

    public List<CheckInDocumentResponse> Documents { get; set; } = new();

    /// <summary>
    /// Older uploads of the types of <see cref="Documents"/> whose paper original was presented and not given back yet, so they are still with the organizer although a newer upload is shown
    /// there. Each is returned with the same call as a current original (by its <see cref="CheckInDocumentResponse.DocumentId"/>). Names of types only, never a file name.
    /// </summary>
    public List<CheckInDocumentResponse> PreviousOriginalsToReturn { get; set; } = new();

    /// <summary>The cells of the extra columns by <see cref="CheckInColumnResponse.Key"/>; a column that has nothing for this child has no entry.</summary>
    public Dictionary<string, CheckInCellResponse> Cells { get; set; } = new();
}

/// <summary>
/// The entry check of an event (D-141): the children whose applications are approved, with what the organizer needs at the door, and the counts of the paper originals. The same data
/// the printed list shows.
/// </summary>
public class CampCheckInResponse
{
    public Guid CampId { get; set; }

    public string CampName { get; set; } = string.Empty;

    public DateTime StartDate { get; set; }

    public DateTime EndDate { get; set; }

    /// <summary>The event is free (D-052): the payment column is not needed.</summary>
    public bool IsFree { get; set; }

    public List<CheckInColumnResponse> Columns { get; set; } = new();

    public List<CheckInRowResponse> Rows { get; set; } = new();

    /// <summary>How many originals the organizer is to check: documents of a type that asks for the original that were uploaded and not rejected.</summary>
    public int OriginalsExpected { get; set; }

    /// <summary>How many of them were presented (given back ones included).</summary>
    public int OriginalsPresented { get; set; }

    /// <summary>How many were presented and not given back yet: the originals of the documents shown on the rows and the <see cref="CheckInRowResponse.PreviousOriginalsToReturn"/> of older uploads.</summary>
    public int OriginalsToReturn { get; set; }

    public int OriginalsReturned { get; set; }
}
