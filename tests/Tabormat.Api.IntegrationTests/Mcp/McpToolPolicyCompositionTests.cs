using System.Net;
using Tabormat.Api.IntegrationTests.Infrastructure;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// A tool may carry a scope policy and a role policy together (a write tool for organizers, the shape the tools of the later stages have). Both must hold,
/// a call the policies refuse must not run, and it must not spend the write budget of the grant either: the budget is spent only on what runs.
/// </summary>
[TestFixture]
public class McpToolPolicyCompositionTests
{
    private McpTestHost _host = null!;
    private OAuthClientHelper _oauth = null!;

    [OneTimeSetUp]
    public void SetUp()
    {
        _host = new McpTestHost(new Dictionary<string, string?> { ["Mcp:ReadPermitLimit"] = "100", ["Mcp:WritePermitLimit"] = "1" }, McpHostExtensions.WithTestTools());
        _oauth = new OAuthClientHelper(_host);
    }

    [OneTimeTearDown]
    public void TearDown() => _host.Dispose();

    private static bool IsRefused(RawMcp.Reply reply) =>
        reply.Status != HttpStatusCode.OK || reply.Json()?["error"] is not null || reply.Json()?["result"]?["isError"]?.GetValue<bool>() == true;

    [Test]
    public async Task AParentWithTheWriteScope_IsRefusedByTheRolePolicy_TheToolDoesNotRun_AndTheWriteBudgetIsNotSpent()
    {
        var parent = await _host.Factory.RegisterParentAsync();
        var write = await _oauth.ObtainTokensAsync(parent, "write");
        var refusedText = McpTestText.Unique("refused");
        var allowedText = McpTestText.Unique("allowed");

        var refused = await RawMcp.PostAsync(_host.NoRedirect, write.Access, RawMcp.CallTool("test_write_organizer", new { text = refusedText }));
        var allowed = await RawMcp.PostAsync(_host.NoRedirect, write.Access, RawMcp.CallTool("test_write", new { text = allowedText }));
        var overBudget = await RawMcp.PostAsync(_host.NoRedirect, write.Access, RawMcp.CallTool("test_write", new { text = allowedText + "-2" }));

        Assert.That(IsRefused(refused), Is.True, refused.Body);
        Assert.That(TestWriteTools.Calls, Does.Not.Contain(refusedText), "the tool of organizers did not run for a parent");
        Assert.That(IsRefused(allowed), Is.False, "the refused call did not spend the only write permit of the grant: " + allowed.Body);
        Assert.That(TestWriteTools.Calls, Does.Contain(allowedText));
        Assert.That(overBudget.Json()!["result"]!["isError"]!.GetValue<bool>(), Is.True, "the budget of one write is spent by the call that ran");
        Assert.That(TestWriteTools.Calls, Does.Not.Contain(allowedText + "-2"));
    }

    [Test]
    public async Task AnOrganizerWithTheWriteScope_PassesBothPolicies_AndTheToolRuns()
    {
        var organizer = await _host.Factory.RegisterOrganizerAsync();
        var write = await _oauth.ObtainTokensAsync(organizer, "write");
        var text = McpTestText.Unique("organizer");

        var reply = await RawMcp.PostAsync(_host.NoRedirect, write.Access, RawMcp.CallTool("test_write_organizer", new { text }));

        Assert.That(IsRefused(reply), Is.False, reply.Body);
        Assert.That(TestWriteTools.Calls, Does.Contain(text));
    }

    [Test]
    public async Task AnOrganizerWithTheReadScope_IsAnHttp403InsufficientScope_ForAToolThatNeedsTheWriteScopeAndTheOrganizerRole()
    {
        var organizer = await _host.Factory.RegisterOrganizerAsync();
        var read = await _oauth.ObtainTokensAsync(organizer, "read");
        var text = $"read-only-{Guid.NewGuid():N}";

        var reply = await RawMcp.PostAsync(_host.NoRedirect, read.Access, RawMcp.CallTool("test_write_organizer", new { text }));

        Assert.That(reply.Status, Is.EqualTo(HttpStatusCode.Forbidden), "IsWrite is true for a combination of policies, not only for the write policy alone");
        Assert.That(reply.Message.Headers.WwwAuthenticate.ToString(), Does.Contain("insufficient_scope"));
        Assert.That(TestWriteTools.Calls, Does.Not.Contain(text));
    }

    [Test]
    public async Task TheToolList_OfAParent_LeavesOutTheToolOfOrganizers()
    {
        var parent = await _host.Factory.RegisterParentAsync();
        var organizer = await _host.Factory.RegisterOrganizerAsync();

        var parentList = await RawMcp.PostAsync(_host.NoRedirect, (await _oauth.ObtainTokensAsync(parent, "write")).Access, RawMcp.Rpc("tools/list"));
        var organizerList = await RawMcp.PostAsync(_host.NoRedirect, (await _oauth.ObtainTokensAsync(organizer, "write")).Access, RawMcp.Rpc("tools/list"));

        // Only the tools of M1 (the account tool and the test tools): the read catalog has its own tests (McpReadToolMatrixTests).
        static string[] Names(RawMcp.Reply reply) => [.. reply.Json()!["result"]!["tools"]!.AsArray().Select(t => t!["name"]!.GetValue<string>())
            .Where(name => name == "get_current_user" || name.StartsWith("test_write", StringComparison.Ordinal)).Order()];
        Assert.That(Names(parentList), Is.EqualTo(new[] { "get_current_user", "test_write" }));
        Assert.That(Names(organizerList), Is.EqualTo(new[] { "get_current_user", "test_write", "test_write_organizer" }));
    }
}
