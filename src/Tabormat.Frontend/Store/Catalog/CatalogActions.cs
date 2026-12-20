using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Store.Catalog;

public record CatalogLoadedAction(IReadOnlyList<EventType>? CatalogEventTypes = null, SingleEventHomeResponse? SingleEvent = null);

/// <summary>
/// A page that shows the single event mode opens over an answer the store already has: the mode is live (the registration opens, the event fills up, the organizer
/// switches the mode on), so the answer is asked for again. What the store holds stays until the new answer comes.
/// </summary>
public record RefreshCatalogAction;

/// <summary>The catalog info did not come: the app goes on and names the catalog „akce“ (D-092).</summary>
public record CatalogFailedAction;
