using System.Reflection;
using ModelContextProtocol.Server;
using Tabormat.Api.Mcp;
using Tabormat.Api.Mcp.Tools;
using Tabormat.Shared.Enums;

namespace Tabormat.Tests.Mcp;

/// <summary>
/// The tools of the server as the page "AI asistent → Nástroje" groups and labels them: every type of tools of the catalog has its group, so a type added later is not left
/// out of the page (where it could not be switched off), and what a tool does and for whom is read from its declaration.
/// </summary>
[TestFixture]
public class McpToolGroupsTests
{
    private static IEnumerable<Type> ToolTypes() =>
        typeof(McpToolCatalog).Assembly.GetTypes().Where(type => type.GetCustomAttribute<McpServerToolTypeAttribute>() is not null);

    [Test]
    public void EveryTypeOfTools_HasAGroup()
    {
        Assert.That(ToolTypes().Where(type => McpToolGroups.GroupOf(type) is null).Select(type => type.Name), Is.Empty);
    }

    [Test]
    public void EveryGroup_HasTools_AndATypeIsInOneGroupOnly()
    {
        var types = McpToolGroups.Groups.SelectMany(group => group.Types).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(McpToolGroups.Groups.Select(group => group.Group), Is.Unique);
            Assert.That(types, Is.Unique);
            Assert.That(McpToolGroups.Groups.Where(group => !McpToolGroups.All.Any(tool => tool.Group == group.Group)).Select(group => group.Group), Is.Empty);
        });
    }

    [Test]
    public void EveryToolOfTheCatalog_IsOnThePage_InTheOrderOfTheGroups()
    {
        var groupOrder = McpToolGroups.Groups.Select(group => group.Group).ToList();
        var shownOrder = McpToolGroups.All.Select(tool => tool.Group).Distinct().ToList();

        Assert.Multiple(() =>
        {
            Assert.That(McpToolGroups.All.Select(tool => tool.Name), Is.EquivalentTo(McpToolCatalog.All.Select(entry => entry.Name)));
            Assert.That(McpToolGroups.All.Select(tool => tool.Title), Has.None.Empty);
            Assert.That(shownOrder, Is.EqualTo(groupOrder));
        });
    }

    [TestCase("get_current_user", McpToolAccess.Read, new[] { UserRole.Organizer, UserRole.Parent })]
    [TestCase("list_organizer_camps", McpToolAccess.Read, new[] { UserRole.Organizer })]
    [TestCase("list_camp_custom_fields", McpToolAccess.Read, new[] { UserRole.Organizer, UserRole.Parent })]
    [TestCase("get_file_content", McpToolAccess.Read, new[] { UserRole.Organizer, UserRole.Parent })]
    [TestCase("delete_camp", McpToolAccess.Write, new[] { UserRole.Organizer })]
    [TestCase("propose_event_change", McpToolAccess.Propose, new[] { UserRole.Organizer })]
    [TestCase("draft_bulk_email", McpToolAccess.Propose, new[] { UserRole.Organizer })]
    public void ATool_IsLabelledByItsDeclaration(string name, McpToolAccess access, UserRole[] roles)
    {
        var tool = McpToolGroups.Find(name);

        Assert.That(tool, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(tool!.Access, Is.EqualTo(access));
            Assert.That(tool.Roles, Is.EquivalentTo(roles));
        });
    }

    [Test]
    public void ATool_OfParents_IsLabelledForParents()
    {
        var parentTools = McpToolGroups.All.Where(tool => tool.Roles.SequenceEqual([UserRole.Parent])).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(parentTools, Is.Not.Empty);
            Assert.That(parentTools.Select(tool => McpToolCatalog.Find(tool.Name)!.Method.DeclaringType), Has.Member(typeof(ParentWriteTools)));
        });
    }

    [Test]
    public void AProposal_IsNeverLabelledAsAWrite()
    {
        Assert.That(McpToolGroups.All.Where(tool => McpToolCatalog.Find(tool.Name)!.Method.DeclaringType == typeof(ProposalTools)).Select(tool => tool.Access),
            Has.All.EqualTo(McpToolAccess.Propose));
    }

    [Test]
    public void AnUnknownName_IsNoTool()
    {
        Assert.That(McpToolGroups.Find("no_such_tool"), Is.Null);
    }
}
