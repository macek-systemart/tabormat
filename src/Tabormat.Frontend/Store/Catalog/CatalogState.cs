using Fluxor;
using Tabormat.Shared;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Store.Catalog;

/// <summary>
/// Types of the events the public catalog offers, as the API reports them (<c>GET api/system/catalog</c>, D-092). Není vázaný na uživatele,
/// takže ho odhlášení nemaže. Dokud odpověď nedorazí (nebo selže), katalog se jmenuje „akce“.
/// </summary>
[FeatureState]
public record CatalogState
{
    /// <summary>The answer came or failed: from now on <see cref="CatalogEventType"/> is what it stays (D-092).</summary>
    public bool IsResolved { get; init; }

    /// <summary>Types of the events the public catalog offers; null while unknown (no answer, a failed request).</summary>
    public IReadOnlyList<EventType>? CatalogEventTypes { get; init; }

    /// <summary>
    /// The type that names the public catalog and the menu of a parent (D-092): one type among the offered events → that
    /// type, different types or an unknown catalog → the neutral „akce“, an empty catalog → „tábor“.
    /// </summary>
    public EventType CatalogEventType => EventTypeLabelService.ForTypesOrNeutral(CatalogEventTypes);
}
