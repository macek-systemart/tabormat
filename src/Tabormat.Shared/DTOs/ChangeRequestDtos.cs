using System.Text.Json.Serialization;
using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

/// <summary>
/// A parent's request to correct the core of a sent application (D-144): the name, the date of birth, the birth number or the health insurance company of the child.
/// Only what is set is asked for to change. The birth number is held in the request until it is decided and nowhere else.
/// </summary>
public class CreateChangeRequestRequest
{
    /// <summary>What is wrong and why (≤ 500 characters); the organizer reads it with the request.</summary>
    public string? Note { get; set; }

    public string? FirstName { get; set; }

    public string? LastName { get; set; }

    /// <summary>A Czech child's date of birth follows from the birth number, so it is asked for only together with it or for a child without one.</summary>
    public DateTime? DateOfBirth { get; set; }

    public string? BirthNumber { get; set; }

    public Guid? HealthInsuranceCompanyId { get; set; }

    public string? HealthInsuranceCompanyOther { get; set; }
}

/// <summary>The organizer's rejection of a request: the words the parent reads in the e-mail and in the application (≤ 500 characters, optional).</summary>
public class RejectChangeRequestRequest
{
    public string? Note { get; set; }
}

/// <summary>One field a request asks to change: what is on file and what is asked for. Where <see cref="ValuesHidden"/> is true the values are not given out.</summary>
public class ChangeRequestFieldResponse
{
    /// <summary><c>firstName</c>, <c>lastName</c>, <c>dateOfBirth</c>, <c>birthNumber</c>, <c>healthInsurance</c>.</summary>
    public string Key { get; set; } = string.Empty;

    public string Label { get; set; } = string.Empty;

    /// <summary>The field is the birth number or the health insurance company, whatever state the request is in (a key of the REST API without the sensitive data does not get its values).</summary>
    [JsonIgnore]
    public bool IsSensitive => Key is "birthNumber" or "healthInsurance";

    [SensitiveData(When = nameof(IsSensitive))]
    public string? CurrentValue { get; set; }

    [SensitiveData(When = nameof(IsSensitive))]
    public string? RequestedValue { get; set; }

    /// <summary>The birth number is shown only to the organizer while the request waits (he compares it with the document and the application shows it to him anyway); everywhere else it is hidden.</summary>
    public bool ValuesHidden { get; set; }
}

public class ChangeRequestResponse
{
    public Guid Id { get; set; }

    public Guid ApplicationId { get; set; }

    public Guid CampId { get; set; }

    public string CampName { get; set; } = string.Empty;

    /// <summary>The child as the application has it now.</summary>
    public string? ChildName { get; set; }

    public ChangeRequestStatus Status { get; set; }

    [SensitiveData]
    public string? Note { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime? DecidedAt { get; set; }

    [SensitiveData]
    public string? DecisionNote { get; set; }

    public List<ChangeRequestFieldResponse> Fields { get; set; } = [];
}
