using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Tabormat.Infrastructure.Repositories;

public class HealthInsuranceCompanyRepository : IHealthInsuranceCompanyRepository
{
    private readonly TabormatDbContext _context;

    public HealthInsuranceCompanyRepository(TabormatDbContext context)
    {
        _context = context;
    }

    public async Task<HealthInsuranceCompany?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return await _context.HealthInsuranceCompanies
            .FirstOrDefaultAsync(h => h.Id == id, cancellationToken);
    }

    public async Task<List<HealthInsuranceCompany>> GetAllAsync(bool includeInactive = false, CancellationToken cancellationToken = default)
    {
        var query = _context.HealthInsuranceCompanies.AsQueryable();

        if (!includeInactive)
        {
            query = query.Where(h => h.IsActive);
        }

        return await query.OrderBy(h => h.Code).ToListAsync(cancellationToken);
    }
}
