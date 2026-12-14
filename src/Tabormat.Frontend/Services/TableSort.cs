using System.Globalization;
using Microsoft.AspNetCore.Components;

namespace Tabormat.Frontend.Services;

/// <summary>
/// The order of a table sorted by a click on a column header (B-101): the column's key and the direction, kept in the
/// address as <c>?sort=name</c> (ascending) or <c>?sort=-name</c> (descending) next to <c>?tab=</c>, so a reload or a
/// shared link keeps it. No key = the table's default order (as the API returns it).
/// </summary>
public readonly record struct TableSort(string? Key, bool Descending)
{
    /// <summary>The query parameter of the order.</summary>
    public const string QueryName = "sort";

    /// <summary>The order the address names, when it is one of the table's keys (anything else = the default order).</summary>
    public static TableSort FromUri(NavigationManager navigation, IReadOnlyCollection<string> keys)
    {
        var query = new Uri(navigation.Uri).Query;
        var value = System.Web.HttpUtility.ParseQueryString(query)[QueryName];
        return Parse(value, keys);
    }

    public static TableSort Parse(string? value, IReadOnlyCollection<string> keys)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return default;
        }

        var descending = value.StartsWith('-');
        var key = descending ? value[1..] : value;
        return keys.Contains(key) ? new TableSort(key, descending) : default;
    }

    /// <summary>The value of <c>?sort=</c>; null for the default order (the parameter is left out).</summary>
    public string? ToQuery() => Key is null ? null : (Descending ? "-" : string.Empty) + Key;

    /// <summary>A click on the header of <paramref name="key"/>: a new column sorts ascending, the sorted one turns round.</summary>
    public TableSort Toggle(string key) => Key == key ? this with { Descending = !Descending } : new TableSort(key, false);

    /// <summary>The <c>aria-sort</c> of a sortable column: only the sorted one says its direction.</summary>
    public string? AriaSort(string key) => Key == key ? (Descending ? "descending" : "ascending") : null;

    /// <summary>Writes the order into the address (replacing the history entry, like the tab, so Back is not a list of clicks).</summary>
    public void WriteTo(NavigationManager navigation) =>
        navigation.NavigateTo(navigation.GetUriWithQueryParameter(QueryName, ToQuery()), replace: true);

    /// <summary>Czech order of names and texts (Č after C, Ch after H), case-insensitive.</summary>
    public static readonly StringComparer Czech = StringComparer.Create(CultureInfo.GetCultureInfo("cs-CZ"), ignoreCase: true);

    /// <summary>
    /// Orders <paramref name="items"/> by <paramref name="value"/> in the sort's direction; stable (equal rows keep the
    /// default order) and missing values (null) last in both directions.
    /// </summary>
    public IEnumerable<T> Order<T, TValue>(IEnumerable<T> items, Func<T, TValue> value, IComparer<TValue>? comparer = null)
    {
        var valuesFirst = items.OrderBy(item => value(item) is null);
        return Descending ? valuesFirst.ThenByDescending(value, comparer) : valuesFirst.ThenBy(value, comparer);
    }
}
