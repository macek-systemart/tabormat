using System.Text.Json.Serialization;

namespace Tabormat.Shared.Enums;

[JsonConverter(typeof(JsonStringEnumConverter<InvoiceStatus>))]
public enum InvoiceStatus
{
    Draft,
    Issued,
    Sent,
    Paid,
    Overdue,
    Cancelled,
    /// <summary>Some payments are recorded but they do not settle the amount yet (D-053).</summary>
    PartiallyPaid
}
