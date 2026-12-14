using System.Text.Json.Serialization;

namespace Tabormat.Shared.Enums;

/// <summary>
/// What is missing or waiting at a submitted application (D-124, W7). The list grows by packages that know more (W1 invalid documents and originals, W2 transport and handover,
/// W5 the payer): a new kind goes to the server and to the client in one deploy, like every other enum of the contract (a client that does not know a kind cannot read the list, so the screens never guess).
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<ReadinessItemKind>))]
public enum ReadinessItemKind
{
    /// <summary>A required document of the event was not uploaded (or only a rejected one was).</summary>
    DocumentMissing,

    /// <summary>The organizer rejected the document (the reason is in the detail); the parent uploads a new one.</summary>
    DocumentRejected,

    /// <summary>The document is uploaded and waits for the organizer: a state, not a gap.</summary>
    DocumentPendingReview,

    /// <summary>The document is accepted.</summary>
    DocumentApproved,

    /// <summary>The organizer asked the parent to complete the application (<c>PendingCompletion</c>); the detail holds what was asked.</summary>
    CompletionRequested,

    /// <summary>An approved application of an event with a price has no invoice yet (the organizer's turn).</summary>
    InvoiceNotIssued,

    /// <summary>The invoice is issued and not paid; the due date has not passed.</summary>
    InvoiceUnpaid,

    /// <summary>The invoice is not paid and the due date has passed.</summary>
    InvoiceOverdue,

    /// <summary>Some payments are recorded and the rest is still due.</summary>
    InvoicePartiallyPaid,

    /// <summary>The invoice is paid.</summary>
    InvoicePaid,

    /// <summary>A required question of the event has no answer (only the label, never the value).</summary>
    CustomFieldMissing,

    /// <summary>An uploaded document of a type with a validity ends its validity before the last day of the event (D-138); the parent uploads a newer one or the organizer accepts it anyway.</summary>
    DocumentInvalid,

    /// <summary>The type needs the issue date and the document has none: the organizer's turn (he fills it in at the review).</summary>
    DocumentDateMissing,

    /// <summary>The type needs the original and it has not been presented, though the event has started (the organizer's turn at the entry check, D-141).</summary>
    OriginalNotPresented,

    /// <summary>The original was presented and not returned, and the event is over (the organizer's turn: give it back).</summary>
    OriginalNotReturned,

    /// <summary>The original was presented (the detail says when it was returned).</summary>
    OriginalPresented,

    /// <summary>The event offers transport for a direction and the application chose neither an option nor its own transport (D-145, W2).</summary>
    TransportMissing,
}
