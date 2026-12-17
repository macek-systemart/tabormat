using System.Net;
using System.Text.RegularExpressions;
using Tabormat.Api.IntegrationTests.Authz;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Api.Mcp;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// What the log of the read tools holds (D-113): the tool, the grant, the duration and how it ended, and not one byte of the arguments or of the answers, which are
/// the data of the user (names of children, text of mail); and that the read tools spend the read budget of the grant the tools of the connection already spend.
/// </summary>
[TestFixture]
public partial class McpReadToolLogsAndLimitsTests
{
    [GeneratedRegex(@"^MCP tool ""(?<tool>[a-z_]+)"" of grant (?<grant>[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}) finished ""(?<outcome>ok|error)"" in (?<ms>\d+) ms\.$")]
    private static partial Regex CallLine();

    [Test]
    public async Task TheLog_OfTheReadTools_HoldsTheToolTheGrantTheDurationAndTheOutcome_NeverAnArgumentOrAnAnswer()
    {
        using var world = await McpReadWorld.BuildAsync();
        var argument = $"ARGUMENT-{Guid.NewGuid():N}";
        var before = world.Sink.Events.Count;

        // Calls whose arguments and answers are the data a log must never hold: a name searched for, an answer of a parent, the text of a mail, the child of an application.
        var calls = new (Actor Actor, string Tool, object Arguments)[]
        {
            (Actor.OrganizerA, "find_application", new { query = argument }),
            (Actor.OrganizerA, "find_application", new { query = McpReadWorld.MarkedChildLastName }),
            (Actor.ParentA, "get_application_custom_fields", new { applicationId = world.MarkedApplicationId }),
            (Actor.ParentA, "get_application_child", new { applicationId = world.MarkedApplicationId }),
            (Actor.ParentA, "get_application_guardians", new { applicationId = world.MarkedApplicationId }),
            (Actor.OrganizerA, "get_inbox_message", new { emailId = world.InboxEmailId, detail = "full" }),
            (Actor.OrganizerA, "get_mail_thread", new { threadId = world.MarkedMailId, detail = "full" }),
            (Actor.OrganizerA, "list_application_emails", new { applicationId = world.MarkedApplicationId, detail = "full" }),
            (Actor.OrganizerA, "triage_inbox", new { }),
            (Actor.ParentA, "get_invoice_document_link", new { invoiceId = world.InvoiceId }),
            (Actor.OrganizerB, "get_application_child", new { applicationId = world.MarkedApplicationId }),
        };
        var answers = new List<string>();
        foreach (var (actor, tool, arguments) in calls)
        {
            answers.Add(McpReadWorld.Searchable(await world.CallAsync(actor, tool, arguments)));
        }

        var events = world.Sink.Events.Skip(before).ToList();
        var texts = events.Select(e => e.RenderMessage() + "\n" + string.Join("\n", e.Properties.Select(p => $"{p.Key}={p.Value}")) + "\n" + e.Exception).ToList();
        var lines = events.Select(e => e.RenderMessage()).Where(m => m.StartsWith("MCP tool ", StringComparison.Ordinal)).ToList();

        Assert.That(texts, Has.Count.GreaterThan(calls.Length), "the host did log the session: a sink that saw nothing would prove nothing");
        Assert.That(lines, Has.Count.EqualTo(calls.Length), "one line per call, nothing else about it");
        Assert.That(lines, Has.All.Matches(CallLine()), "a line holds the tool, the grant, how it ended and how long it took, in a fixed form");
        Assert.That(lines.Select(l => CallLine().Match(l).Groups["tool"].Value), Is.EqualTo(calls.Select(c => c.Tool)), "in the order of the calls");
        Assert.That(lines.Select(l => CallLine().Match(l).Groups["outcome"].Value), Is.EqualTo(new[] { "ok", "ok", "ok", "ok", "ok", "ok", "ok", "ok", "ok", "ok", "error" }),
            "the stranger's call ends as error");

        string[] data =
        [
            argument, McpReadWorld.MarkedChildLastName, McpReadWorld.MarkedChildFirstName, McpReadWorld.OrdinaryAnswerMarker, "Testovací", "posílám doklad", "jana@example.test",
            "Jana Nováková", world.MarkedApplicationId.ToString(), world.InboxEmailId.ToString(), world.InvoiceId.ToString(), world.SessionOf(Actor.ParentA).Email,
        ];
        foreach (var marker in data.Concat(McpReadWorld.ForbiddenMarkers))
        {
            Assert.That(texts.Where(t => t.Contains(marker, StringComparison.Ordinal)), Is.Empty, $"the log holds '{marker}', which is an argument or a part of an answer");
        }

        var url = answers[9];
        var token = Regex.Match(url, "tmatl_[A-Za-z0-9_-]{43}").Value;
        Assert.That(token, Is.Not.Empty, "the answer carried a link token");
        Assert.That(texts.Where(t => t.Contains(token, StringComparison.Ordinal)), Is.Empty, "the log holds a link token");
        Assert.That(texts.Where(t => t.Contains("tmatl_", StringComparison.Ordinal)), Is.Empty);
    }

    [Test]
    public async Task TheReadTools_SpendTheReadBudgetOfTheGrant_TogetherWithTheToolsOfTheConnection()
    {
        using var host = new McpTestHost(new Dictionary<string, string?> { ["Mcp:ReadPermitLimit"] = "4" });
        var oauth = new OAuthClientHelper(host);
        var organizer = await host.Factory.RegisterOrganizerAsync();
        var tokens = await oauth.ObtainTokensAsync(organizer);

        foreach (var (tool, arguments) in new (string, object)[] { ("get_current_user", new { }), ("list_reply_snippets", new { }), ("list_organizer_camps", new { }), ("search_public_camps", new { }) })
        {
            var reply = await RawMcp.PostAsync(host.NoRedirect, tokens.Access, RawMcp.CallTool(tool, arguments));
            Assert.That(reply.Status, Is.EqualTo(HttpStatusCode.OK), tool);
            Assert.That(McpReadWorld.IsError(reply), Is.False, $"{tool} ran as a read tool, not a refusal or a protocol error: {McpReadWorld.TextOf(reply)}");
        }

        var refused = await RawMcp.PostAsync(host.NoRedirect, tokens.Access, RawMcp.CallTool("get_organizer_profile"));

        Assert.That(refused.Status, Is.EqualTo(HttpStatusCode.TooManyRequests), "the fifth call of one grant, whichever tool it names");
        Assert.That(refused.Message.Headers.RetryAfter, Is.Not.Null);
        Assert.That(refused.Body, Does.Contain("příliš mnoho"), "in Czech, and it tells the user what happened");
    }

    [Test]
    public async Task ACostlyTool_SpendsMoreOfTheReadBudget_AndIsRefusedAsAToolResult_WhenWhatIsLeftDoesNotPayIt()
    {
        // triage_inbox costs 10 permits (the one of its request and 9 more); the budget of the minute is 12.
        using var host = new McpTestHost(new Dictionary<string, string?> { ["Mcp:ReadPermitLimit"] = "12" });
        var organizer = await host.Factory.RegisterOrganizerAsync();
        var tokens = await new OAuthClientHelper(host).ObtainTokensAsync(organizer);

        var first = await RawMcp.PostAsync(host.NoRedirect, tokens.Access, RawMcp.CallTool("triage_inbox"));
        var second = await RawMcp.PostAsync(host.NoRedirect, tokens.Access, RawMcp.CallTool("triage_inbox"));
        var cheap = await RawMcp.PostAsync(host.NoRedirect, tokens.Access, RawMcp.CallTool("get_current_user"));
        var over = await RawMcp.PostAsync(host.NoRedirect, tokens.Access, RawMcp.CallTool("get_current_user"));

        Assert.That(first.Status, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(McpReadWorld.IsError(first), Is.False, McpReadWorld.Searchable(first));
        Assert.That(second.Status, Is.EqualTo(HttpStatusCode.OK), "the request got through the guard, only the call is refused");
        Assert.That(McpReadWorld.IsError(second), Is.True);
        Assert.That(McpReadWorld.TextOf(second), Is.EqualTo(McpReadCost.RefusedText), "a tool result a model can read, not a failure of the transport");
        Assert.That(cheap.Status, Is.EqualTo(HttpStatusCode.OK), "the refused call took only the permit of its request: a cheap tool still goes through");
        Assert.That(McpReadWorld.IsError(cheap), Is.False);
        Assert.That(over.Status, Is.EqualTo(HttpStatusCode.TooManyRequests), "and then the 12 permits of the minute are spent");
    }
}
