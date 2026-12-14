using Tabormat.Shared.DTOs;
using Tabormat.Application.Interfaces;

namespace Tabormat.Application.Services;

public class HealthInsuranceCompanyService : IHealthInsuranceCompanyService
{
    private readonly IHealthInsuranceCompanyRepository _repository;

    public HealthInsuranceCompanyService(IHealthInsuranceCompanyRepository repository)
    {
        _repository = repository;
    }

    public async Task<(List<HealthInsuranceCompanyResponse>? Response, string? Error, int StatusCode)> GetAllAsync(
        bool includeInactive,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        // Only admins can see inactive companies
        var effectiveIncludeInactive = isAdmin && includeInactive;

        var companies = await _repository.GetAllAsync(effectiveIncludeInactive, cancellationToken);

        var response = companies.Select(c => new HealthInsuranceCompanyResponse
        {
            Id = c.Id,
            Code = c.Code,
            Name = c.Name
        }).ToList();

        return (response, null, 200);
    }
}
