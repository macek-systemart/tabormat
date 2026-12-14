using Tabormat.Shared;

namespace Tabormat.Infrastructure.Data;

/// <summary>
/// Databázové funkce pro hledání (D-047). Dotaz je překládá na PostgreSQL <c>unaccent</c> (mapování v
/// <see cref="TabormatDbContext"/>, rozšíření zakládá migrace <c>Initial</c>); tělo metody platí jen mimo
/// relační poskytovatele (EF InMemory v unit testech) a dělá totéž v .NET.
/// </summary>
public static class SearchDbFunctions
{
    public static string Unaccent(string value) => SearchText.RemoveDiacritics(value);
}
