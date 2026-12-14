using System.Reflection;
using ModelContextProtocol.Server;
using Tabormat.Api.Mcp;

namespace Tabormat.Tests.Mcp;

/// <summary>
/// The title of a tool in the words of the user (D-120), which "Poslední akce AI" shows instead of the technical name: read from the attribute of the tool itself, so there is no
/// second list, and nothing for a tool that does not exist any more.
/// </summary>
[TestFixture]
public class McpToolTitlesTests
{
    private static IEnumerable<McpServerToolAttribute> AllTools() =>
        typeof(McpToolTitles).Assembly.GetTypes()
            .Where(type => type.GetCustomAttribute<McpServerToolTypeAttribute>() is not null)
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            .Select(method => method.GetCustomAttribute<McpServerToolAttribute>())
            .Where(attribute => attribute is not null)!;

    [Test]
    public void EveryToolOfTheServer_HasItsOwnTitleFromItsAttribute()
    {
        var tools = AllTools().ToList();

        Assert.That(tools, Has.Count.GreaterThan(90), "the catalog was found");
        Assert.Multiple(() =>
        {
            foreach (var tool in tools)
            {
                Assert.That(McpToolTitles.TitleOf(tool.Name!), Is.EqualTo(tool.Title).And.Not.Empty, $"title of {tool.Name}");
            }
        });
    }

    [Test]
    public void AToolIsNamedInTheWordsOfTheUser()
    {
        Assert.That(McpToolTitles.TitleOf("update_camp_custom_field"), Is.EqualTo("Upravit vlastní pole"));
    }

    [TestCase("a_tool_that_is_gone")]
    [TestCase("")]
    [TestCase("UPDATE_CAMP_CUSTOM_FIELD")]
    [TestCase("update_camp", TestName = "a_tool_taken_away_in_the_fifth_round_(D-121)")]
    [TestCase("update_invoice_numbering", TestName = "a_tool_taken_away_in_the_fifth_round_(D-121)_numbering")]
    public void AToolThatDoesNotExist_HasNoTitle_SoThePageShowsItsName(string name)
    {
        Assert.That(McpToolTitles.TitleOf(name), Is.Null);
    }
}
