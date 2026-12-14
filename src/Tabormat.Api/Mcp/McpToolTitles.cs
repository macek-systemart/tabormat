namespace Tabormat.Api.Mcp;

/// <summary>
/// The titles of the tools in the words of the user (D-120): every tool has a Czech <c>Title</c>, and "Poslední akce AI" on the tab of the AI assistant says "Změnit stav
/// přihlášky" instead of <c>update_application_status</c>. They are read from the attributes of the tools themselves (<see cref="McpToolCatalog"/>), so there is no second list
/// to keep in step; a tool that is gone (an old entry of the audit) has no title, and the page shows its name.
/// </summary>
public static class McpToolTitles
{
    /// <summary>The title of the tool called <paramref name="tool"/>, or null when there is no such tool (any more).</summary>
    public static string? TitleOf(string tool) => McpToolCatalog.Find(tool)?.Attribute.Title is { Length: > 0 } title ? title : null;
}
