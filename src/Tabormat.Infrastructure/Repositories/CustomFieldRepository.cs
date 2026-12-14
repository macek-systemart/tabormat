using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Tabormat.Infrastructure.Repositories;

public class CustomFieldRepository : ICustomFieldRepository
{
    private readonly TabormatDbContext _context;

    public CustomFieldRepository(TabormatDbContext context)
    {
        _context = context;
    }

    public async Task<CustomField?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return await _context.CustomFields
            .FirstOrDefaultAsync(cf => cf.Id == id, cancellationToken);
    }

    public async Task<CustomField?> GetByIdWithOptionsAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return await _context.CustomFields
            .Include(cf => cf.Options.OrderBy(o => o.SortOrder))
            .FirstOrDefaultAsync(cf => cf.Id == id, cancellationToken);
    }

    public async Task<List<CustomField>> GetByCampIdAsync(Guid campId, CancellationToken cancellationToken = default)
    {
        return await _context.CustomFields
            .Where(cf => cf.CampId == campId)
            .OrderBy(cf => cf.SortOrder)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<CustomField>> GetRequiredByCampIdsAsync(IReadOnlyCollection<Guid> campIds, CancellationToken cancellationToken = default)
    {
        return await _context.CustomFields
            .Where(cf => campIds.Contains(cf.CampId) && cf.IsRequired)
            .OrderBy(cf => cf.SortOrder)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<CustomField>> GetByCampIdWithOptionsAsync(Guid campId, CancellationToken cancellationToken = default)
    {
        return await _context.CustomFields
            .Include(cf => cf.Options.OrderBy(o => o.SortOrder))
            .Where(cf => cf.CampId == campId)
            .OrderBy(cf => cf.SortOrder)
            .ToListAsync(cancellationToken);
    }

    public async Task<CustomField> AddAsync(CustomField customField, CancellationToken cancellationToken = default)
    {
        await _context.CustomFields.AddAsync(customField, cancellationToken);
        return customField;
    }

    public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        await _context.SaveChangesAsync(cancellationToken);
    }

    public void Remove(CustomField customField)
    {
        _context.CustomFields.Remove(customField);
    }

    public async Task<bool> HasValuesAsync(Guid customFieldId, CancellationToken cancellationToken = default)
    {
        return await _context.CustomFieldValues
            .AnyAsync(v => v.CustomFieldId == customFieldId, cancellationToken);
    }
}
