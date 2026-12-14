using System.Buffers.Text;
using System.Text;

namespace Tabormat.Api.Mcp;

/// <summary>One page of a list tool: the items, how many there are in all and the cursor of the next page (null on the last one).</summary>
/// <param name="Items">The items of this page.</param>
/// <param name="Total">The number of items on all pages.</param>
/// <param name="NextCursor">Pass it as <c>cursor</c> to get the next page; null when this is the last one.</param>
public sealed record McpPage<T>(IReadOnlyList<T> Items, int Total, [property: McpVerbatim] string? NextCursor);

/// <summary>
/// Paging of the list tools (D-113): <c>cursor</c> and <c>limit</c> (at most <see cref="MaxLimit"/>, so no call returns an unbounded list). The services page by
/// page number and page size, so the cursor is those two values behind a version, opaque to the client. It is not signed: all a changed cursor can do is ask
/// for another page of the same list the caller is already allowed to read, and the values are validated like any argument.
/// </summary>
public static class McpPaging
{
    public const int DefaultLimit = 20;
    public const int MaxLimit = 50;
    private const int MaxPage = 10_000;
    private const string Version = "v1";

    public const string BadCursorText = "Neplatný kurzor, použijte hodnotu nextCursor z předchozí odpovědi.";
    public const string BadLimitText = "Limit musí být číslo od 1 do 50.";

    /// <summary>
    /// The page to ask the service for. A <paramref name="cursor"/> carries its own page size; a <paramref name="limit"/> given with it must be the same
    /// (a client that changes the size in the middle of a list would skip or repeat items).
    /// </summary>
    public static (int Page, int PageSize, string? Error) Resolve(string? cursor, int? limit)
    {
        if (limit is { } l && (l < 1 || l > MaxLimit))
        {
            return (0, 0, BadLimitText);
        }

        if (string.IsNullOrEmpty(cursor))
        {
            return (1, limit ?? DefaultLimit, null);
        }

        if (!TryDecode(cursor, out var page, out var pageSize) || (limit is { } given && given != pageSize))
        {
            return (0, 0, BadCursorText);
        }

        return (page, pageSize, null);
    }

    /// <summary>The cursor of the page after <paramref name="page"/>, or null when everything up to it has been returned.</summary>
    public static string? NextCursor(int page, int pageSize, int totalCount) =>
        (long)page * pageSize < totalCount && page < MaxPage ? Encode(page + 1, pageSize) : null;

    public static McpPage<TOut> Of<TIn, TOut>(Shared.DTOs.PaginatedResponse<TIn> page, Func<TIn, TOut> project) =>
        new([.. page.Items.Select(project)], page.TotalCount, NextCursor(page.Page, page.PageSize, page.TotalCount));

    public static McpPage<T> Of<T>(IReadOnlyList<T> items, int total, int page, int pageSize) => new(items, total, NextCursor(page, pageSize, total));

    /// <summary>A whole list the service does not page (a few dozen rows at most) cut into the page the client asked for.</summary>
    public static McpPage<T> Slice<T>(IReadOnlyList<T> all, int page, int pageSize) =>
        Of<T>([.. all.Skip((page - 1) * pageSize).Take(pageSize)], all.Count, page, pageSize);

    public static string Encode(int page, int pageSize) => Base64Url.EncodeToString(Encoding.ASCII.GetBytes($"{Version}:{page}:{pageSize}"));

    private static bool TryDecode(string cursor, out int page, out int pageSize)
    {
        page = pageSize = 0;
        if (cursor.Length > 64 || !Base64Url.IsValid(cursor))
        {
            return false;
        }

        var parts = Encoding.ASCII.GetString(Base64Url.DecodeFromChars(cursor)).Split(':');
        return parts is [Version, var p, var s]
            && int.TryParse(p, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out page) && page is >= 1 and <= MaxPage
            && int.TryParse(s, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out pageSize) && pageSize is >= 1 and <= MaxLimit;
    }
}

/// <summary>The <c>detail</c> argument of the tools that can answer in two sizes: <c>concise</c> (the default, what a model needs to go on) or <c>full</c>.</summary>
public static class McpDetail
{
    public const string BadDetailText = "Parametr detail smí být \"concise\" nebo \"full\".";

    public static (bool Full, string? Error) Parse(string? detail) => detail switch
    {
        null or "" or "concise" => (false, null),
        "full" => (true, null),
        _ => (false, BadDetailText),
    };
}
