using System.Text.Json.Serialization;

namespace Tabormat.Shared.Enums;

/// <summary>Where the payment of an application stands at the entry check (D-141): the current invoice decides, as in the readiness (D-124).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CheckInPaymentState>))]
public enum CheckInPaymentState
{
    /// <summary>A free event (D-052): there is nothing to pay.</summary>
    NotRequired,

    /// <summary>The event has a price and the organizer has not issued an invoice yet.</summary>
    NoInvoice,

    /// <summary>Issued and not paid, before the due date.</summary>
    Unpaid,

    /// <summary>Some payments are recorded, but not the whole amount.</summary>
    PartiallyPaid,

    /// <summary>Not paid after the due date.</summary>
    Overdue,

    Paid,
}
