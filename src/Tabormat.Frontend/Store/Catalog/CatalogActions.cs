using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Store.Catalog;

public record CatalogLoadedAction(IReadOnlyList<EventType>? CatalogEventTypes = null, SingleEventHomeResponse? SingleEvent = null);

/// <summary>The catalog info did not come: the app goes on and names the catalog „akce“ (D-092).</summary>
public record CatalogFailedAction;
