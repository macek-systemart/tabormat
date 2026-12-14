namespace Tabormat.Shared;

/// <summary>
/// Why the MCP server is off on this instance whatever its owner chooses in the application: the operator turned it off (<c>Mcp__Enabled=false</c>) or the
/// instance is the public demo, where it is always off. One list for the backend that decides it and the pages that word it.
/// </summary>
public static class McpNotConfiguredReasons
{
    /// <summary><c>Mcp__Enabled=false</c> in the environment of the server.</summary>
    public const string Environment = "environment";

    /// <summary>The public demo (<c>Demo__Enabled=true</c>).</summary>
    public const string Demo = "demo";
}
