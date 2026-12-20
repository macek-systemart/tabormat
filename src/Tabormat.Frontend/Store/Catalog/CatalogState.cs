using Fluxor;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Store.Catalog;

/// <summary>
/// Types of the events the public catalog offers, as the API reports them (<c>GET api/system/catalog</c>, D-092). Není vázaný na uživatele,
/// takže ho odhlášení nemaže. Dokud odpověď nedorazí (nebo selže), katalog se jmenuje „akce“. Odpověď se čte při startu a znovu při otevření stránek
/// režimu jedné akce (<see cref="RefreshCatalogAction"/>); neúspěšné čtení nechává, co store už drží.
/// </summary>
[FeatureState]
public record CatalogState
{
    /// <summary>
    /// The answer came or failed: from now on the word of the catalog is never unknown again (D-092). A newer answer (<see cref="RefreshCatalogAction"/>) may
    /// change it together with the events the catalog offers.
    /// </summary>
    public bool IsResolved { get; init; }

    /// <summary>Types of the events the public catalog offers; null while unknown (no answer, a failed request).</summary>
    public IReadOnlyList<EventType>? CatalogEventTypes { get; init; }

    /// <summary>
    /// The instance is in the single event mode: what the home page and the catalog of a parent show instead of the catalog (the one event, or the text of the
    /// organizer). Null without the mode, while unknown and when the request failed: the catalog is as it was.
    /// </summary>
    public SingleEventHomeResponse? SingleEvent { get; init; }

    /// <summary>
    /// The type that names the public catalog and the menu of a parent (D-092): one type among the offered events → that
    /// type, different types or an unknown catalog → the neutral „akce“, an empty catalog → „tábor“.
    /// </summary>
    public EventType CatalogEventType => EventTypeLabelService.ForTypesOrNeutral(CatalogEventTypes);
}
