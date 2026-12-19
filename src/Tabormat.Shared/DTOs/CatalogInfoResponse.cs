using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

/// <summary>
/// Veřejná informace o katalogu (<c>GET api/system/catalog</c>): frontend podle <paramref name="CatalogEventTypes"/>, tedy typů
/// akcí, které katalog nabízí, pojmenuje veřejný katalog a menu rodiče (D-092). Prázdný seznam je známý prázdný katalog, null neznámý.
/// <paramref name="SingleEvent"/> je jen u instance v režimu jedné akce: domovská stránka pak místo katalogu ukáže kartu té jedné akce nebo text pořadatele,
/// jinak je null a katalog je jako dřív.
/// </summary>
public sealed record CatalogInfoResponse(List<EventType>? CatalogEventTypes = null, SingleEventHomeResponse? SingleEvent = null);
