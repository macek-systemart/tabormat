namespace Tabormat.Infrastructure.Repositories;

/// <summary>
/// The <c>sortBy</c> of a list: a key, ascending, or with the suffix <c>_desc</c> descending (<c>dueDate_desc</c>). Keys
/// ignore case; the list falls back to its own default for an empty or unknown key.
/// </summary>
internal readonly record struct ListSort(string Key, bool Descending)
{
    private const string DescendingSuffix = "_desc";

    public static ListSort Parse(string? sortBy)
    {
        var key = sortBy?.Trim().ToLowerInvariant() ?? string.Empty;
        return key.EndsWith(DescendingSuffix, StringComparison.Ordinal)
            ? new ListSort(key[..^DescendingSuffix.Length], true)
            : new ListSort(key, false);
    }
}
