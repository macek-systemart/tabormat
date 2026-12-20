using System.Globalization;
using Microsoft.AspNetCore.Components;

namespace Tabormat.Frontend.Services;

/// <summary>
/// The filters of the camp catalog (search, age, dates, location, page) as the query string of its page: <c>?q=…&amp;minAge=3</c>.
/// Without it the filters lived only in the component, so "Zpět" from a camp's detail opened the catalog with everything
/// reset and the parent had to search again (audit P13). The page reflects its filters in the URL (replacing the history
/// entry, so every filter step is not a "Back" stop) and reads them back from it on load.
/// </summary>
public static class CatalogFilterQuery
{
    private const string DateFormat = "yyyy-MM-dd";

    /// <summary>A day from the query string („2026-07-01“); null when missing or not a date.</summary>
    public static DateTime? ParseDate(string? value) =>
        DateTime.TryParseExact(value, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;

    /// <summary>
    /// A number from the query string, null when missing or not a number. The parameters are read as text because the
    /// framework throws for a typed parameter with an unparsable value, and the address is free to edit.
    /// </summary>
    public static int? ParseInt(string? value) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : null;

    /// <summary>
    /// The current address with the filters in its query string: an unset filter is removed, page 1 is not written.
    /// Returns the address it navigated to, or null when the address already had these filters.
    /// </summary>
    public static string? Reflect(NavigationManager navigation, string? search, int? minAge, int? maxAge,
        DateTime? dateFrom, DateTime? dateTo, string? location, int page, string? mine = null)
    {
        var uri = navigation.GetUriWithQueryParameters(new Dictionary<string, object?>
        {
            ["q"] = string.IsNullOrWhiteSpace(search) ? null : search.Trim(),
            ["minAge"] = minAge,
            ["maxAge"] = maxAge,
            ["from"] = dateFrom?.ToString(DateFormat, CultureInfo.InvariantCulture),
            ["to"] = dateTo?.ToString(DateFormat, CultureInfo.InvariantCulture),
            ["location"] = string.IsNullOrWhiteSpace(location) ? null : location.Trim(),
            ["page"] = page > 1 ? page : null,
            ["mine"] = mine
        });

        if (string.Equals(uri, navigation.Uri, StringComparison.Ordinal))
        {
            return null;
        }

        navigation.NavigateTo(uri, replace: true);
        return uri;
    }
}
