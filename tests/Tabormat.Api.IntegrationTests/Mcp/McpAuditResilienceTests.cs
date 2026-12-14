using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ModelContextProtocol.Server;
using Microsoft.AspNetCore.Authorization;
using Serilog.Core;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Api.Mcp;
using Tabormat.Application.Interfaces;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>A tool that writes and fails with an exception whose text is a secret: what the audit and the answer do with a tool that blows up (D-114, D-120).</summary>
[McpServerToolType]
public sealed class TestThrowingWriteTools
{
    public const string Secret = "TAJNY-TEXT-VYJIMKY-ZAPISU-4712";

    [McpServerTool(Name = "test_write_throw", Title = "Test write that throws", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [System.ComponentModel.Description("A tool of the tests that writes and fails.")]
    [Authorize(Policy = McpPolicies.Write)]
    public static string TestWriteThrow([System.ComponentModel.Description("Any text.")] string text) => throw new InvalidOperationException(Secret + " " + text);
}

/// <summary>An audit that cannot be written, as when the database is down at the moment the entry is saved.</summary>
public sealed class ThrowingAuditService : IMcpAuditService
{
    public const string Secret = "TAJNY-TEXT-DATABAZE-4713";

    public Task RecordAsync(McpAuditRecord record, CancellationToken cancellationToken) => throw new InvalidOperationException(Secret);

    public Task<string> ClientNameAsync(Guid? grantId, CancellationToken cancellationToken) => Task.FromResult(string.Empty);

    public Task<PaginatedResponse<McpAuditEntryResponse>> ListAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken) => throw new NotSupportedException();
}

/// <summary>
/// The audit never decides the answer of a call (D-120, T9): an entry that cannot be written leaves the answer of a tool that ran as it was and says so in the log (the type of the
/// exception only), and a tool that throws is an error in the audit with the status 500 and nothing of the exception in what the client gets.
/// </summary>
[TestFixture]
public class McpAuditResilienceTests
{
    private static Action<IServiceCollection> Services(CapturingSink sink, bool brokenAudit) => services =>
    {
        services.AddMcpServer().WithTools<TestWriteTools>().WithTools<TestThrowingWriteTools>();
        services.AddSingleton<ILogEventSink>(sink);
        if (brokenAudit)
        {
            services.RemoveAll<IMcpAuditService>();
            services.AddScoped<IMcpAuditService, ThrowingAuditService>();
        }
    };

    [Test]
    public async Task AnAuditThatCannotBeWritten_LeavesTheAnswerOfTheCallAsItWas_AndTheLogHoldsTheTypeOnly()
    {
        var sink = new CapturingSink();
        using var host = new McpTestHost(new Dictionary<string, string?> { ["Mcp:WritePermitLimit"] = "50" }, Services(sink, brokenAudit: true));
        var parent = await host.Factory.RegisterParentAsync();
        var write = await new OAuthClientHelper(host).ObtainTokensAsync(parent, "write", "Resilient assistant");
        var text = McpTestText.Unique("resilience");

        var reply = await RawMcp.PostAsync(host.NoRedirect, write.Access, RawMcp.CallTool("test_write", new { text }));

        Assert.That(McpReadWorld.IsError(reply), Is.False, reply.Body);
        Assert.That(McpReadWorld.StructuredOf(reply)!["status"]!.GetValue<string>(), Is.EqualTo("done"), "the tool ran and its answer is the answer");
        Assert.That(TestWriteTools.Calls, Does.Contain(text));
        var log = string.Join("\n", sink.Texts());
        Assert.That(log, Does.Contain("could not be written").And.Contain(nameof(InvalidOperationException)));
        Assert.That(log, Does.Not.Contain(ThrowingAuditService.Secret), "the text of the exception stays out of the log");
    }

    [Test]
    public async Task AToolThatThrows_IsAnErrorInTheAudit_AndTheClientGetsNothingOfTheException()
    {
        var sink = new CapturingSink();
        using var host = new McpTestHost(new Dictionary<string, string?> { ["Mcp:WritePermitLimit"] = "50" }, Services(sink, brokenAudit: false));
        var parent = await host.Factory.RegisterParentAsync();
        var write = await new OAuthClientHelper(host).ObtainTokensAsync(parent, "write", "Throwing assistant");

        var reply = await RawMcp.PostAsync(host.NoRedirect, write.Access, RawMcp.CallTool("test_write_throw", new { text = "x" }));

        Assert.That(McpReadWorld.IsError(reply), Is.True, reply.Body);
        Assert.That(reply.Body, Does.Not.Contain(TestThrowingWriteTools.Secret), "the exception is not for the client");
        await using var scope = host.Services.CreateAsyncScope();
        var entry = await scope.ServiceProvider.GetRequiredService<TabormatDbContext>().McpAuditEntries.AsNoTracking().SingleAsync(e => e.UserId == parent.UserId);
        Assert.Multiple(() =>
        {
            Assert.That(entry.Tool, Is.EqualTo("test_write_throw"));
            Assert.That(entry.Outcome, Is.EqualTo(McpAuditOutcome.Error));
            Assert.That(entry.StatusCode, Is.EqualTo(500));
            Assert.That(entry.Affected, Is.Zero);
        });
    }
}
