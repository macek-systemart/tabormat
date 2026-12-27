using Microsoft.AspNetCore.Authorization;
using Tabormat.Api.Mcp.Tools;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Mcp;

/// <summary>
/// The tools of the server as the page "AI asistent → Nástroje" shows them: each type of tools (<see cref="ModelContextProtocol.Server.McpServerToolTypeAttribute"/>) belongs
/// to one group in the words of the user, and what a tool does (reads, writes, proposes) and whose AI applications may call it is read from its declaration (the policies of
/// <see cref="McpPolicies"/>, <see cref="McpToolCatalog"/>). A test holds every type of the catalog to a group, so a new type cannot be left out of the page.
/// </summary>
public static class McpToolGroups
{
    /// <summary>One tool on the page.</summary>
    public sealed record Tool(string Name, string Title, string Group, McpToolAccess Access, IReadOnlyList<UserRole> Roles);

    /// <summary>The groups in the order of the page, each with its types of tools.</summary>
    public static IReadOnlyList<(string Group, Type[] Types)> Groups { get; } =
    [
        ("Účet a obecné", [typeof(AccountTools), typeof(PublicTools), typeof(LinkTools)]),
        ("Akce", [typeof(CampTools), typeof(CampWriteTools), typeof(ParentInfoTools), typeof(TransportTools), typeof(LogisticsTools)]),
        ("Přihlášky", [typeof(ApplicationTools), typeof(ApplicationConversationTools), typeof(ChangeRequestTools), typeof(CompositeTools), typeof(FileTools)]),
        ("Náhradníci", [typeof(WaitlistTools), typeof(WaitlistWriteTools)]),
        ("Pošta", [typeof(InboxTools), typeof(InboxWriteTools), typeof(ReplySnippetTools)]),
        ("Návrhy a koncepty", [typeof(ProposalTools)]),
        ("Pořadatel", [typeof(OrganizerTools), typeof(OrganizerWriteTools)]),
        ("Rodič", [typeof(ParentWriteTools)]),
    ];

    /// <summary>The group of a type of tools; null for a type no group has (the test of the groups fails on it).</summary>
    public static string? GroupOf(Type toolType) => Groups.FirstOrDefault(group => group.Types.Contains(toolType)).Group;

    /// <summary>Every tool of the server: by group in the order of the page, inside a group by title.</summary>
    public static IReadOnlyList<Tool> All { get; } = Build();

    /// <summary>The tool of the server with this name; null for a name it does not have.</summary>
    public static Tool? Find(string name) => All.FirstOrDefault(tool => string.Equals(tool.Name, name, StringComparison.Ordinal));

    private static List<Tool> Build()
    {
        var order = Groups.Select((group, index) => (group.Group, index)).ToDictionary(g => g.Group, g => g.index, StringComparer.Ordinal);
        return
        [
            .. McpToolCatalog.All
                .Select(entry => new Tool(entry.Name, entry.Attribute.Title ?? entry.Name, GroupOf(entry.Method.DeclaringType!) ?? "Ostatní", AccessOf(entry), RolesOf(entry)))
                .OrderBy(tool => order.GetValueOrDefault(tool.Group, int.MaxValue))
                .ThenBy(tool => tool.Title, StringComparer.Create(System.Globalization.CultureInfo.GetCultureInfo("cs-CZ"), ignoreCase: true)),
        ];
    }

    private static McpToolAccess AccessOf(McpToolCatalog.Entry entry) =>
        entry.Method.DeclaringType == typeof(ProposalTools) ? McpToolAccess.Propose
        : McpPolicies.IsWrite(entry.Method.GetCustomAttributes(inherit: true)) ? McpToolAccess.Write
        : McpToolAccess.Read;

    /// <summary>The roles the role policy of the tool admits; a tool without one is for both (it checks the ownership itself).</summary>
    private static IReadOnlyList<UserRole> RolesOf(McpToolCatalog.Entry entry)
    {
        var policies = entry.Method.GetCustomAttributes(inherit: true).OfType<IAuthorizeData>().Select(data => data.Policy).ToHashSet(StringComparer.Ordinal);
        return policies.Contains(McpPolicies.Organizer) ? [UserRole.Organizer]
            : policies.Contains(McpPolicies.Parent) ? [UserRole.Parent]
            : [UserRole.Organizer, UserRole.Parent];
    }
}
