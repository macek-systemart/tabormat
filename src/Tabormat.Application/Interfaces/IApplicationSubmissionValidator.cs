using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Application.Interfaces;

/// <summary>Ověří, že přihláška obsahuje vše, co je k odeslání povinné (dítě, zákonný zástupce, povinná pole a dokumenty).</summary>
public interface IApplicationSubmissionValidator
{
    /// <returns>Česká chybová hláška pro rodiče, nebo <c>null</c>, když je přihláška kompletní.</returns>
    Task<string?> ValidateAsync(CampApplication application, CancellationToken cancellationToken = default);
}
