using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Interfaces;

public interface IApplicationFileRepository
{
    /// <summary>The files of an application, the oldest first.</summary>
    Task<List<ApplicationFile>> GetByApplicationIdAsync(Guid applicationId, CancellationToken cancellationToken = default);

    Task<ApplicationFile?> GetByIdAsync(Guid fileId, CancellationToken cancellationToken = default);

    /// <summary>How many files of this source the application holds (the cap of what a parent adds).</summary>
    Task<int> CountBySourceAsync(Guid applicationId, ApplicationFileSource source, CancellationToken cancellationToken = default);

    Task AddAsync(ApplicationFile file, CancellationToken cancellationToken = default);

    /// <summary>Marks the file for deletion; persisted by <see cref="SaveChangesAsync"/>.</summary>
    void Remove(ApplicationFile file);

    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}
