using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

/// <summary>
/// Veřejná informace o katalogu (<c>GET api/system/catalog</c>): frontend podle <paramref name="CatalogEventTypes"/>, tedy typů
/// akcí, které katalog nabízí, pojmenuje veřejný katalog a menu rodiče (D-092). Prázdný seznam je známý prázdný katalog, null neznámý.
/// </summary>
public sealed record CatalogInfoResponse(List<EventType>? CatalogEventTypes = null);
