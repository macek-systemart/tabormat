using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

public class UpsertChildInfoResponse
{
    public Guid ChildInfoId { get; set; }
    public Guid ApplicationId { get; set; }
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public DateTime? DateOfBirth { get; set; }
    public Gender? Gender { get; set; }
    public string Nationality { get; set; } = "CZ";
    public string? BirthNumber { get; set; }
    public Guid? HealthInsuranceCompanyId { get; set; }
    public string? HealthInsuranceCompanyOther { get; set; }
    public string? HealthRestrictions { get; set; }
    public DateTime UpdatedAt { get; set; }
}
