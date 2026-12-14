using System.Text.Json.Serialization;

namespace Tabormat.Shared.Enums;

/// <summary>Where a request of a parent to correct the core of an application (name, date of birth, birth number, health insurance company) stands (D-144).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ChangeRequestStatus>))]
public enum ChangeRequestStatus
{
    /// <summary>Waits for the organizer.</summary>
    Pending = 0,

    /// <summary>The organizer approved it; the values were written to the application.</summary>
    Approved = 1,

    /// <summary>The organizer rejected it; the application is as it was.</summary>
    Rejected = 2,

    /// <summary>The parent took it back before the organizer decided.</summary>
    Withdrawn = 3
}
