using System.Text.Json;
using System.Text.Json.Nodes;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// The two steps of a bulk tool (D-120, R4): the preview (<c>dryRun=true</c>), which answers with a <c>previewToken</c>, and the real call, which brings that token back with the
/// same arguments. A test that wants the real run goes through here, so no test calls a bulk tool with <c>dryRun=false</c> and no token by accident; the tests of the refusals build
/// their calls by hand.
/// </summary>
public static class McpTwoStep
{
    /// <summary>The arguments of a call as the JSON object they are sent as, without the two that belong to the steps.</summary>
    public static JsonObject Arguments(object arguments)
    {
        var node = JsonSerializer.SerializeToNode(arguments)!.AsObject();
        node.Remove("dryRun");
        node.Remove("previewToken");
        return node;
    }

    public static JsonObject Preview(object arguments)
    {
        var node = Arguments(arguments);
        node["dryRun"] = true;
        return node;
    }

    /// <summary>The real call: the arguments of the preview, <c>dryRun=false</c>, and the token the preview gave (none when there was none, as for a preview that was refused).</summary>
    public static JsonObject Real(object arguments, string? previewToken)
    {
        var node = Arguments(arguments);
        node["dryRun"] = false;
        if (previewToken is not null)
        {
            node["previewToken"] = previewToken;
        }

        return node;
    }

    public static string? TokenOf(RawMcp.Reply preview) => McpReadWorld.StructuredOf(preview)?["previewToken"]?.GetValue<string>();

    /// <summary>The preview and then the real call with its token, both made by <paramref name="call"/> (so by the same user and grant).</summary>
    public static async Task<(RawMcp.Reply Preview, RawMcp.Reply Real)> RunAsync(Func<object, Task<RawMcp.Reply>> call, object arguments)
    {
        var preview = await call(Preview(arguments));
        return (preview, await call(Real(arguments, TokenOf(preview))));
    }
}
