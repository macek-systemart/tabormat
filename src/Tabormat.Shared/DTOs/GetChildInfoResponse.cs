using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

public class GetChildInfoResponse
{
    public string? FirstName { get; set; }
    public string? LastName { get; set; }
    public DateTime? DateOfBirth { get; set; }
    public int? Age { get; set; }
    public Gender? Gender { get; set; }
    public string? Nationality { get; set; }
    [SensitiveData]
    public string? BirthNumber { get; set; }
    [SensitiveData]
    public HealthInsuranceCompanyInfo? HealthInsuranceCompany { get; set; }
    [SensitiveData]
    public string? HealthInsuranceCompanyOther { get; set; }
    [SensitiveData]
    public string? HealthRestrictions { get; set; }
}

public class HealthInsuranceCompanyInfo
{
    public Guid Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
}
