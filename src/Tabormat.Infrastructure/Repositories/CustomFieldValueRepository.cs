using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Tabormat.Infrastructure.Repositories;

public class CustomFieldValueRepository : ICustomFieldValueRepository
{
    private readonly TabormatDbContext _context;

    public CustomFieldValueRepository(TabormatDbContext context)
    {
        _context = context;
    }

    public async Task<List<CustomFieldValue>> GetByApplicationIdAsync(Guid applicationId, CancellationToken cancellationToken = default)
    {
        return await _context.CustomFieldValues
            .Where(v => v.ApplicationId == applicationId)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<CustomFieldValue>> GetByApplicationIdsAsync(List<Guid> applicationIds, CancellationToken cancellationToken = default)
    {
        return await _context.CustomFieldValues
            .Where(v => applicationIds.Contains(v.ApplicationId))
            .ToListAsync(cancellationToken);
    }

    public async Task<List<CustomFieldValue>> GetByApplicationIdWithFieldAsync(Guid applicationId, CancellationToken cancellationToken = default)
    {
        return await _context.CustomFieldValues
            .Include(v => v.CustomField).ThenInclude(f => f.Options)
            .Where(v => v.ApplicationId == applicationId)
            .OrderBy(v => v.CustomField.SortOrder)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<CustomFieldValue>> GetByApplicationIdsWithFieldAsync(List<Guid> applicationIds, CancellationToken cancellationToken = default)
    {
        return await _context.CustomFieldValues
            .Include(v => v.CustomField).ThenInclude(f => f.Options)
            .Where(v => applicationIds.Contains(v.ApplicationId))
            .OrderBy(v => v.CustomField.SortOrder)
            .ToListAsync(cancellationToken);
    }

    public async Task<CustomFieldValue?> GetByApplicationAndFieldAsync(Guid applicationId, Guid customFieldId, CancellationToken cancellationToken = default)
    {
        return await _context.CustomFieldValues
            .FirstOrDefaultAsync(v => v.ApplicationId == applicationId && v.CustomFieldId == customFieldId, cancellationToken);
    }

    public async Task<CustomFieldValue> AddAsync(CustomFieldValue value, CancellationToken cancellationToken = default)
    {
        await _context.CustomFieldValues.AddAsync(value, cancellationToken);
        return value;
    }

    public void Remove(CustomFieldValue value)
    {
        _context.CustomFieldValues.Remove(value);
    }

    public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        await _context.SaveChangesAsync(cancellationToken);
    }
}
