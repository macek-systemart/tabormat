using Tabormat.Shared.Enums;

namespace Tabormat.Domain.Entities;

public class ChildInfo
{
    public Guid Id { get; set; }

    public Guid ApplicationId { get; set; }

    public string FirstName { get; set; } = string.Empty;

    public string LastName { get; set; } = string.Empty;

    /// <summary>Null when the event does not ask for it or the parent left it out.</summary>
    public DateTime? DateOfBirth { get; set; }

    public Gender? Gender { get; set; }

    public string Nationality { get; set; } = "CZ";

    public string? BirthNumber { get; set; }

    public Guid? HealthInsuranceCompanyId { get; set; }

    public string? HealthInsuranceCompanyOther { get; set; }

    public string? HealthRestrictions { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public Application Application { get; set; } = null!;
}
