using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Serilog.Core;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Api.Mcp;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// What the log holds when a call goes wrong (D-114): the tool, the grant, the type of an exception and how long it took, and never the text of an exception, the value
/// of an argument that could not be read or the name a caller made up for a tool. Checked against the real SDK, because what it logs on its own (and at which level) is
/// not ours to guess.
/// </summary>
[TestFixture]
public class McpToolFailureLogTests
{
    private McpTestHost _host = null!;
    private CapturingSink _sink = null!;
    private string _access = null!;

    [OneTimeSetUp]
    public async Task SetUp()
    {
        _sink = new CapturingSink();
        _host = new McpTestHost(null, services =>
        {
            services.AddSingleton<ILogEventSink>(_sink);
            services.AddMcpServer().WithTools<TestThrowingTools>();
        });
        var organizer = await _host.Factory.RegisterOrganizerAsync();
        _access = (await new OAuthClientHelper(_host).ObtainTokensAsync(organizer)).Access;
    }

    [OneTimeTearDown]
    public void TearDown() => _host.Dispose();

    private async Task<(RawMcp.Reply Reply, List<string> Texts, List<string> Lines)> CallAsync(string tool, object arguments)
    {
        var before = _sink.Events.Count;
        var reply = await RawMcp.PostAsync(_host.NoRedirect, _access, RawMcp.CallTool(tool, arguments));
        var events = _sink.Events.Skip(before).ToList();
        var texts = events.Select(e => e.RenderMessage() + "\n" + string.Join("\n", e.Properties.Select(p => $"{p.Key}={p.Value}")) + "\n" + e.Exception).ToList();
        return (reply, texts, [.. events.Select(e => e.RenderMessage()).Where(m => m.StartsWith("MCP tool ", StringComparison.Ordinal))]);
    }

    [Test]
    public async Task AnExceptionOfATool_IsAnsweredWithTheCzechFailureText_AndLoggedByItsTypeAlone()
    {
        var (reply, texts, lines) = await CallAsync("test_throw", new { id = Guid.NewGuid() });

        Assert.That(reply.Status, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(reply.Json()!["result"]!["isError"]!.GetValue<bool>(), Is.True);
        Assert.That(McpReadWorld.TextOf(reply), Is.EqualTo(McpToolResult.FailedText), "the person is told in Czech, not with an English line of the SDK");
        Assert.That(lines, Has.Count.EqualTo(1), string.Join("\n", texts));
        Assert.That(lines[0], Does.Contain("test_throw").And.Contain("InvalidOperationException"));
        Assert.That(texts.Where(t => t.Contains(TestThrowingTools.Secret, StringComparison.Ordinal)), Is.Empty, "the text of an exception is not for a log: " + string.Join("\n---\n", texts));
    }

    [Test]
    public async Task AnArgumentThatCannotBeRead_NeverReachesTheLog()
    {
        var marker = $"ARGUMENT-MARKER-{Guid.NewGuid():N}";

        var (reply, texts, _) = await CallAsync("test_throw", new { id = marker });

        Assert.That(McpReadWorld.IsError(reply), Is.True);
        Assert.That(texts.Where(t => t.Contains(marker, StringComparison.Ordinal)), Is.Empty, string.Join("\n---\n", texts));
    }

    [Test]
    public async Task AToolThatDoesNotExist_IsLoggedAsUnknown_NeverUnderTheNameTheCallerMadeUp()
    {
        var marker = $"TOOL-MARKER-{Guid.NewGuid():N}";

        var (reply, texts, lines) = await CallAsync("no_such_tool_" + marker, new { });

        Assert.That(McpReadWorld.IsError(reply), Is.True);
        Assert.That(texts.Where(t => t.Contains(marker, StringComparison.Ordinal)), Is.Empty, string.Join("\n---\n", texts));
        Assert.That(lines.All(l => l.Contains("\"unknown\"", StringComparison.Ordinal)), Is.True, string.Join("\n", lines));
    }
}
