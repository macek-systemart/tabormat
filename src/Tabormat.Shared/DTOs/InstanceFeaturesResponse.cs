namespace Tabormat.Shared.DTOs;

/// <summary>
/// What this instance offers, read before sign-in (<c>GET api/system/features</c>): whether an AI application can be connected (MCP) and, on the public
/// demo, the accounts to sign in with. Nothing in it is about a user or an organization.
/// </summary>
public class InstanceFeaturesResponse
{
    /// <summary>Whether the MCP server is on (the operator has not turned it off and the instance is not a demo).</summary>
    public bool McpAvailable { get; set; }

    /// <summary>The public demo, or null on every other instance.</summary>
    public DemoInfoResponse? Demo { get; set; }
}
