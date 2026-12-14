using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Authz;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Api.Mcp;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// The switches of single tools (the page "AI asistent → Nástroje", phase 6): a tool the owner turned off is left out of the list of the tools and its call is refused with a sentence that says
/// where to turn it on (a result of the tool, never a refusal of the access, even for a tool that writes called with a grant that only reads), and the refusal is in the audit; turned on
/// again it works at once. Only an organizer of the instance switches tools, and only tools the server has. The switches are the instance's, so the class has a database of its own.
/// </summary>
[TestFixture]
public class McpToolSwitchTests
{
    private const string ReadTool = "list_organizer_camps";
    private const string ReadToolTitle = "Moje akce";
    private const string WriteTool = "create_reply_snippet";
    private const string WriteToolTitle = "Přidat rychlou odpověď";

    private IsolatedDatabase _database = null!;
    private McpReadWorld _world = null!;

    [OneTimeSetUp]
    public async Task SetUp()
    {
        _database = new IsolatedDatabase("mcp_tool_switches");
        _world = await McpReadWorld.BuildAsync(new Dictionary<string, string?>
        {
            [_database.Setting.Key] = _database.Setting.Value,
            ["Mcp:WritePermitLimit"] = "1000",
        });
    }

    [OneTimeTearDown]
    public async Task TearDown()
    {
        _world.Dispose();
        await _database.DisposeAsync();
    }

    /// <summary>Every test starts and ends with every tool on.</summary>
    [TearDown]
    public Task TurnEverythingOn() => SwitchAsync(Actor.OrganizerA, HttpStatusCode.OK, (ReadTool, true), (WriteTool, true));

    private async Task<HttpResponseMessage> SwitchAsync(Actor actor, HttpStatusCode expected, params (string Name, bool Enabled)[] tools)
    {
        var response = await _world.SessionOf(actor).Client.PutAsJsonAsync("/api/mcp/settings/tools",
            new UpdateMcpToolsRequest { Tools = [.. tools.Select(tool => new McpToolSwitchRequest { Name = tool.Name, Enabled = tool.Enabled })] });
        Assert.That(response.StatusCode, Is.EqualTo(expected), await response.Content.ReadAsStringAsync());
        return response;
    }

    private async Task<McpAuditEntryResponse> LastAuditAsync(string tool) =>
        (await _world.SessionOf(Actor.OrganizerA).Client.GetFromJsonAsync<PaginatedResponse<McpAuditEntryResponse>>("/api/mcp/audit?pageSize=50"))!.Items.First(e => e.Tool == tool);

    private Task<int> SnippetsAsync() => _world.WithDbAsync(db => db.OrganizerReplySnippets.CountAsync());

    [Test]
    public async Task AReadToolTurnedOff_IsNotListed_AndItsCallIsRefused_WithTheSentence_AndAudited()
    {
        Assert.That(await _world.ToolNamesAsync(Actor.OrganizerA), Does.Contain(ReadTool));

        var saved = await (await SwitchAsync(Actor.OrganizerA, HttpStatusCode.OK, (ReadTool, false))).Content.ReadFromJsonAsync<McpSettingsResponse>();
        var listed = await _world.ToolNamesAsync(Actor.OrganizerA);
        var reply = await _world.CallAsync(Actor.OrganizerA, ReadTool);

        Assert.Multiple(() =>
        {
            Assert.That(saved!.Tools.Single(tool => tool.Name == ReadTool).Enabled, Is.False);
            Assert.That(saved.Tools.Where(tool => tool.Name != ReadTool).Select(tool => tool.Enabled), Has.All.True);
            Assert.That(listed, Does.Not.Contain(ReadTool), "the list is what a client is offered");
            Assert.That(reply.Status, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(McpReadWorld.IsError(reply), Is.True);
            Assert.That(McpReadWorld.TextOf(reply), Is.EqualTo(McpToolSwitches.DisabledText(ReadToolTitle)), "a client that kept the old list learns why and where to turn it on");
        });
        var audit = await LastAuditAsync(ReadTool);
        Assert.Multiple(() =>
        {
            Assert.That(audit.Outcome, Is.EqualTo(McpAuditOutcome.Rejected));
            Assert.That(audit.Reason, Is.EqualTo(McpAuditReasons.ToolDisabled));
            Assert.That(audit.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));
        });
    }

    [Test]
    public async Task AWriteToolTurnedOff_CalledWithAGrantThatOnlyReads_IsRefusedAsTurnedOff_NotForTheScope()
    {
        await SwitchAsync(Actor.OrganizerA, HttpStatusCode.OK, (WriteTool, false));
        var before = await SnippetsAsync();

        var reply = await _world.CallAsync(Actor.OrganizerA, WriteTool, new { name = "Pozdrav", body = "Dobrý den" }, access: "read");

        Assert.Multiple(() =>
        {
            Assert.That(reply.Status, Is.EqualTo(HttpStatusCode.OK), "not 403 insufficient_scope: asking for more access would not help");
            Assert.That(reply.Header("WWW-Authenticate"), Is.Null);
            Assert.That(McpReadWorld.IsError(reply), Is.True);
            Assert.That(McpReadWorld.TextOf(reply), Is.EqualTo(McpToolSwitches.DisabledText(WriteToolTitle)));
        });
        Assert.That(await SnippetsAsync(), Is.EqualTo(before));
        Assert.That((await LastAuditAsync(WriteTool)).Reason, Is.EqualTo(McpAuditReasons.ToolDisabled));
    }

    [Test]
    public async Task AWriteToolTurnedOff_CalledWithAWriteGrant_ChangesNothing_AndIsAudited()
    {
        await SwitchAsync(Actor.OrganizerA, HttpStatusCode.OK, (WriteTool, false));
        var before = await SnippetsAsync();

        var reply = await _world.CallAsync(Actor.OrganizerA, WriteTool, new { name = "Pozdrav", body = "Dobrý den" });
        var listed = await _world.ToolNamesAsync(Actor.OrganizerA, "write");

        Assert.Multiple(() =>
        {
            Assert.That(McpReadWorld.IsError(reply), Is.True);
            Assert.That(McpReadWorld.TextOf(reply), Is.EqualTo(McpToolSwitches.DisabledText(WriteToolTitle)));
            Assert.That(listed, Does.Not.Contain(WriteTool));
        });
        Assert.That(await SnippetsAsync(), Is.EqualTo(before));
        var audit = await LastAuditAsync(WriteTool);
        Assert.Multiple(() =>
        {
            Assert.That(audit.Outcome, Is.EqualTo(McpAuditOutcome.Rejected));
            Assert.That(audit.Reason, Is.EqualTo(McpAuditReasons.ToolDisabled));
        });
    }

    [Test]
    public async Task ATool_TurnedOnAgain_WorksAtOnce()
    {
        await SwitchAsync(Actor.OrganizerA, HttpStatusCode.OK, (ReadTool, false));
        Assert.That(McpReadWorld.IsError(await _world.CallAsync(Actor.OrganizerA, ReadTool)), Is.True);

        await SwitchAsync(Actor.OrganizerA, HttpStatusCode.OK, (ReadTool, true));
        var reply = await _world.CallAsync(Actor.OrganizerA, ReadTool);
        var listed = await _world.ToolNamesAsync(Actor.OrganizerA);

        Assert.Multiple(() =>
        {
            Assert.That(McpReadWorld.IsError(reply), Is.False, "the save forgot the kept state: " + reply.Body);
            Assert.That(listed, Does.Contain(ReadTool));
        });
    }

    [Test]
    public async Task TheOtherOrganizerOfTheInstance_SeesTheSameSwitches()
    {
        await SwitchAsync(Actor.OrganizerB, HttpStatusCode.OK, (ReadTool, false));

        var seen = await _world.SessionOf(Actor.OrganizerA).Client.GetFromJsonAsync<McpSettingsResponse>("/api/mcp/settings");

        Assert.That(seen!.Tools.Single(tool => tool.Name == ReadTool).Enabled, Is.False, "the settings are the instance's, not the organizer's");
    }

    [Test]
    public async Task AnUnknownTool_IsRefused_AndNothingIsSaved()
    {
        var response = await SwitchAsync(Actor.OrganizerA, HttpStatusCode.BadRequest, (ReadTool, false), ("no_such_tool", false));

        Assert.That((await response.Content.ReadFromJsonAsync<ErrorBody>())!.Error, Is.EqualTo(McpInstanceSettingsService.UnknownToolText("no_such_tool")));
        Assert.That(await _world.WithDbAsync(db => db.McpToolSettings.AnyAsync(t => t.ToolName == "no_such_tool" || (t.ToolName == ReadTool && !t.Enabled))), Is.False);
    }

    [Test]
    public async Task MoreThan200Switches_AreRefused()
    {
        await SwitchAsync(Actor.OrganizerA, HttpStatusCode.BadRequest, [.. Enumerable.Range(0, 201).Select(_ => (ReadTool, false))]);
    }

    [TestCase(Actor.ParentA)]
    [TestCase(Actor.Admin)]
    public async Task OnlyAnOrganizer_SwitchesTools(Actor actor)
    {
        await SwitchAsync(actor, HttpStatusCode.Forbidden, (ReadTool, false));

        Assert.That(McpReadWorld.IsError(await _world.CallAsync(Actor.OrganizerA, ReadTool)), Is.False);
    }

    private sealed record ErrorBody(string Error);
}
