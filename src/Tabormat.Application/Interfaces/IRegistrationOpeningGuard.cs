using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

/// <summary>
/// Jediné místo s podmínkami otevření registrace (ruční i plánované): vyplněné zásady ochrany osobních údajů pořadatele.
/// </summary>
public interface IRegistrationOpeningGuard
{
    /// <summary>
    /// Ověří podmínky otevření. Nic nespotřebovává ani nezapisuje.
    /// </summary>
    /// <returns>Česká chybová hláška, nebo <c>null</c>, když se registrace smí otevřít.</returns>
    Task<string?> EnsureCanOpenAsync(Camp camp, CancellationToken cancellationToken = default);

    /// <summary>
    /// Stejné podmínky jen ke čtení, všechny najednou (B-027): co pořadatel ještě musí udělat, než registraci otevře.
    /// <paramref name="camp"/> je <c>null</c> pro tábor, který teprve vzniká.
    /// </summary>
    Task<RegistrationReadinessResponse> GetReadinessAsync(Guid organizerId, Camp? camp, CancellationToken cancellationToken = default);
}
