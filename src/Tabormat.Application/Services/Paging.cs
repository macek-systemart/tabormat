namespace Tabormat.Application.Services;

/// <summary>Stránkování seznamů: stránka od 1, velikost 1–100 (anonymní katalog i seznamy pořadatele).</summary>
public static class Paging
{
    public const int MaxPageSize = 100;

    public static (int Page, int PageSize) Normalize(int page, int pageSize) =>
        (Math.Max(1, page), Math.Clamp(pageSize, 1, MaxPageSize));
}
