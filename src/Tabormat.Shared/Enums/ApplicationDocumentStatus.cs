using System.Text.Json.Serialization;

namespace Tabormat.Shared.Enums;

[JsonConverter(typeof(JsonStringEnumConverter<ApplicationDocumentStatus>))]
public enum ApplicationDocumentStatus
{
    PendingReview,
    Approved,
    Rejected
}
