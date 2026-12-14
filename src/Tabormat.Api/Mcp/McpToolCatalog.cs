using System.Reflection;
using ModelContextProtocol.Server;

namespace Tabormat.Api.Mcp;

/// <summary>
/// The tools of the server as the code declares them (D-120): the name, the method and its attribute, found by reflection over the types marked <see cref="McpServerToolTypeAttribute"/>.
/// What a call filter needs to know about a tool that the SDK does not hand it (the declared type of each argument) is read from here, so there is one list and it is the code.
/// </summary>
public static class McpToolCatalog
{
    public sealed record Entry(string Name, MethodInfo Method, McpServerToolAttribute Attribute);

    private static readonly Lazy<IReadOnlyDictionary<string, Entry>> Entries = new(() => Scan(typeof(McpToolCatalog).Assembly));

    private static readonly object IncludeGate = new();
    private static volatile IReadOnlyDictionary<string, Entry> _included = new Dictionary<string, Entry>();

    private static IReadOnlyDictionary<string, Entry> Scan(Assembly assembly) =>
        assembly.GetTypes()
            .Where(type => type.GetCustomAttribute<McpServerToolTypeAttribute>() is not null)
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            .Select(method => (Method: method, Attribute: method.GetCustomAttribute<McpServerToolAttribute>()))
            .Where(tool => tool.Attribute is { Name.Length: > 0 })
            .ToDictionary(tool => tool.Attribute!.Name!, tool => new Entry(tool.Attribute!.Name!, tool.Method, tool.Attribute), StringComparer.Ordinal);

    public static IReadOnlyCollection<Entry> All => Entries.Value.Values.ToList();

    public static Entry? Find(string tool) => Entries.Value.TryGetValue(tool, out var entry) ? entry : null;

    /// <summary>The tool a call filter works on: one of the server (<see cref="Find"/>) or one of an assembly added with <see cref="Include"/>; null for a name nobody declared.</summary>
    internal static Entry? Resolve(string tool) => Find(tool) ?? (_included.TryGetValue(tool, out var entry) ? entry : null);

    /// <summary>
    /// Makes the tools of another assembly known to <see cref="Resolve"/> (and to nothing else: <see cref="Find"/> and <see cref="All"/> stay the tools of the server, so the titles of the
    /// audit and the tests of the catalog do not see them): the write tools that the tests of the integration project register next to the real ones, which the input guard would refuse as
    /// unknown. Nothing in the application calls it, and a tool is served only when it is registered with the server as well.
    /// </summary>
    internal static void Include(Assembly assembly)
    {
        lock (IncludeGate)
        {
            _included = new Dictionary<string, Entry>(_included.Concat(Scan(assembly).Where(pair => !_included.ContainsKey(pair.Key))), StringComparer.Ordinal);
        }
    }
}
