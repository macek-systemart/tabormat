using Tabormat.Shared.Enums;

namespace Tabormat.Application.Security;

/// <summary>
/// The scopes of the MCP server (D-108). <c>tabormat.write</c> includes <c>tabormat.read</c>. <c>offline_access</c> is accepted and ignored: a
/// refresh token is always issued, a client that asks for it when the metadata advertise it (the C# SDK does) is not refused.
/// </summary>
public static class McpScopes
{
    public const string Read = "tabormat.read";
    public const string Write = "tabormat.write";
    public const string OfflineAccess = "offline_access";

    /// <summary>The scopes the authorization server advertises (<c>scopes_supported</c>).</summary>
    public static readonly string[] Supported = [Read, Write, OfflineAccess];

    /// <summary>The scopes the protected resource advertises (<c>scopes_supported</c> of its metadata): what a token can carry.</summary>
    public static readonly string[] Resource = [Read, Write];

    public static string[] Split(string? scopes) =>
        scopes is null ? [] : [.. scopes.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.Ordinal)];

    /// <summary>The scopes of a grant as stored: <c>tabormat.read</c> or <c>tabormat.read tabormat.write</c>.</summary>
    public static string Of(McpAccess access) => access == McpAccess.Write ? $"{Read} {Write}" : Read;

    /// <summary>The widest access a set of scopes asks for: write when it names the write scope, else read.</summary>
    public static McpAccess AccessOf(IEnumerable<string> scopes) => scopes.Contains(Write, StringComparer.Ordinal) ? McpAccess.Write : McpAccess.Read;

    /// <summary>The scope is granted by <paramref name="granted"/>: the write scope grants the read scope as well.</summary>
    public static bool Has(IEnumerable<string> granted, string scope)
    {
        var set = granted as ICollection<string> ?? [.. granted];
        return set.Contains(scope, StringComparer.Ordinal) || (scope == Read && set.Contains(Write, StringComparer.Ordinal));
    }
}
