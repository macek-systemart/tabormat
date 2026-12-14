using System.Security.Claims;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Server;
using Moq;
using Tabormat.Api.Mcp;
using Tabormat.Application.Demo;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;

namespace Tabormat.Tests.OAuth;

/// <summary>
/// The guard in front of the SDK (D-108), alone: a <c>DefaultHttpContext</c> and a <c>next</c> that records whether it was called. What the guard refuses must
/// never reach <c>next</c> (the SDK parser behind it), what it lets through must reach it with the body rewound and unchanged, and every refusal costs a
/// permit of the read budget. The pipeline around it (authentication, the SDK, the real HTTP answers) is <c>McpServerTests</c>.
/// </summary>
[TestFixture]
public class McpGuardMiddlewareTests
{
    private const string WriteToolName = "guard_write";
    private const string ReadToolName = "guard_read";

    private sealed class GuardTools
    {
        [McpServerTool(Name = WriteToolName)]
        [Authorize(Policy = McpPolicies.Write)]
        public static string Write() => "w";

        [McpServerTool(Name = ReadToolName)]
        [Authorize(Policy = McpPolicies.Read)]
        public static string Read() => "r";
    }

    private static McpServerOptions Tools()
    {
        var options = new McpServerOptions { ToolCollection = [] };
        foreach (var method in new[] { nameof(GuardTools.Write), nameof(GuardTools.Read) })
        {
            options.ToolCollection.Add(McpServerTool.Create(typeof(GuardTools).GetMethod(method)!));
        }

        return options;
    }

    private sealed class Harness : IDisposable
    {
        private readonly McpRateLimiter _limiter;
        public Mock<IAuthenticationService> Authentication { get; } = new();
        public bool NextCalled { get; private set; }
        public byte[]? BodySeenByNext { get; private set; }
        public long? PositionSeenByNext { get; private set; }
        public McpGuardMiddleware Guard { get; }

        public Harness(int readPermitLimit = 1000, params string[] disabledTools)
        {
            _limiter = new McpRateLimiter(Options.Create(new McpSettings { ReadPermitLimit = readPermitLimit }));
            Authentication.Setup(a => a.ForbidAsync(It.IsAny<HttpContext>(), It.IsAny<string?>(), It.IsAny<AuthenticationProperties?>())).Returns(Task.CompletedTask);
            Guard = new McpGuardMiddleware(async context =>
            {
                NextCalled = true;
                PositionSeenByNext = context.Request.Body.Position;
                using var copy = new MemoryStream();
                await context.Request.Body.CopyToAsync(copy);
                BodySeenByNext = copy.ToArray();
            }, Options.Create(Tools()), _limiter, StateWith(disabledTools));
        }

        /// <summary>The state of the instance with the tools the owner turned off.</summary>
        private static McpInstanceState StateWith(string[] disabledTools)
        {
            var repository = new Mock<IMcpInstanceSettingsRepository>();
            repository.Setup(r => r.ListToolsAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(() => [.. disabledTools.Select(name => new McpToolSetting { ToolName = name, Enabled = false })]);
            var services = new ServiceCollection().AddScoped(_ => repository.Object).BuildServiceProvider();
            return new McpInstanceState(Options.Create(new McpSettings()), Mock.Of<IDemoMode>(), services.GetRequiredService<IServiceScopeFactory>(), TimeProvider.System);
        }

        public DefaultHttpContext Context(byte[]? body, string method = "POST", string path = "/mcp", bool authenticated = true, bool withContentLength = true,
            string[]? scopes = null, Guid? grant = null)
        {
            var services = new ServiceCollection().AddSingleton(Authentication.Object).BuildServiceProvider();
            var context = new DefaultHttpContext { RequestServices = services };
            context.Request.Method = method;
            context.Request.Path = path;
            context.Request.ContentType = "application/json";
            if (body is not null)
            {
                context.Request.Body = new MemoryStream(body);
                if (withContentLength)
                {
                    context.Request.ContentLength = body.Length;
                }
            }

            context.Response.Body = new MemoryStream();
            if (authenticated)
            {
                var claims = new List<Claim> { new(McpAuth.GrantIdClaim, (grant ?? Guid.NewGuid()).ToString()) };
                claims.AddRange((scopes ?? ["tabormat.read", "tabormat.write"]).Select(scope => new Claim(McpAuth.ScopeClaim, scope)));
                context.User = new ClaimsPrincipal(new ClaimsIdentity(claims, McpAuth.Scheme));
            }

            return context;
        }

        public void Dispose() => _limiter.Dispose();
    }

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    private static string Call(string tool) => "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"" + tool + "\",\"arguments\":{}}}";

    /// <summary>A valid message one byte or more over the limit of the body.</summary>
    private static byte[] OversizedMessage() =>
        Bytes("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"x\",\"params\":{\"pad\":\"" + new string('x', McpGuardMiddleware.MaxBodyBytes) + "\"}}");

    private static JsonNode? ResponseJson(DefaultHttpContext context)
    {
        context.Response.Body.Position = 0;
        return JsonNode.Parse(context.Response.Body);
    }

    // --- what is refused, and never passed on ---------------------------------------------------------------------------------

    private static IEnumerable<TestCaseData> RefusedBodies()
    {
        yield return new TestCaseData(Bytes($"[{Call(WriteToolName)},{Call(ReadToolName)}]"), 400, McpGuardMiddleware.JsonRpcInvalidRequest).SetName("Refuses_AnArray_AsABatchMcpDoesNotHave");
        yield return new TestCaseData(Bytes("[" + string.Join(",", Enumerable.Range(1, 150).Select(_ => Call(WriteToolName))) + "]"), 400, McpGuardMiddleware.JsonRpcInvalidRequest)
            .SetName("Refuses_AnArrayOf150Messages_NotJustTheFirstHundred");
        yield return new TestCaseData(Bytes("42"), 400, McpGuardMiddleware.JsonRpcInvalidRequest).SetName("Refuses_AScalar");
        yield return new TestCaseData(Bytes("\"tools/call\""), 400, McpGuardMiddleware.JsonRpcInvalidRequest).SetName("Refuses_AString");
        yield return new TestCaseData(Bytes("null"), 400, McpGuardMiddleware.JsonRpcInvalidRequest).SetName("Refuses_ANull");
        yield return new TestCaseData(Bytes("{not json"), 400, McpGuardMiddleware.JsonRpcParseError).SetName("Refuses_BrokenJson");
        yield return new TestCaseData(Bytes(""), 400, McpGuardMiddleware.JsonRpcParseError).SetName("Refuses_AnEmptyBody");
        yield return new TestCaseData(Bytes("""{"jsonrpc":"2.0","id":1,"method":"tools/call",}"""), 400, McpGuardMiddleware.JsonRpcParseError).SetName("Refuses_ATrailingComma");
        yield return new TestCaseData(Bytes("""{"jsonrpc":"2.0",/*c*/"id":1,"method":"tools/call"}"""), 400, McpGuardMiddleware.JsonRpcParseError).SetName("Refuses_AComment");
        yield return new TestCaseData(Bytes(Call(WriteToolName) + " " + Call(WriteToolName)), 400, McpGuardMiddleware.JsonRpcParseError).SetName("Refuses_ContentAfterTheMessage");
        yield return new TestCaseData(Bytes(string.Concat(Enumerable.Repeat("{\"a\":", 70)) + "1" + new string('}', 70)), 400, McpGuardMiddleware.JsonRpcParseError)
            .SetName("Refuses_70LevelsOfNesting");
    }

    [TestCaseSource(nameof(RefusedBodies))]
    public async Task ABodyThatIsNotOneJsonRpcMessage_IsAnswered400_AndNextIsNotCalled(byte[] body, int status, int jsonRpcCode)
    {
        using var harness = new Harness();
        var context = harness.Context(body);

        await harness.Guard.InvokeAsync(context);

        Assert.That(harness.NextCalled, Is.False, "nothing the guard could not read is handed to the parser behind it");
        Assert.That(context.Response.StatusCode, Is.EqualTo(status));
        Assert.That(ResponseJson(context)!["error"]!["code"]!.GetValue<int>(), Is.EqualTo(jsonRpcCode));
    }

    [Test]
    public async Task ABodyOver1MiB_WithAContentLength_Is413_WithoutBeingRead()
    {
        using var harness = new Harness();
        var context = harness.Context(OversizedMessage());

        await harness.Guard.InvokeAsync(context);

        Assert.That(harness.NextCalled, Is.False);
        Assert.That(context.Response.StatusCode, Is.EqualTo(StatusCodes.Status413PayloadTooLarge));
        Assert.That(context.Request.Body.Position, Is.Zero, "the declared length was enough, the body was not read");
    }

    [Test]
    public async Task ABodyOver1MiB_WithoutAContentLength_Is413_WhileItIsRead()
    {
        using var harness = new Harness();
        var context = harness.Context(OversizedMessage(), withContentLength: false);

        await harness.Guard.InvokeAsync(context);

        Assert.That(harness.NextCalled, Is.False, "a chunked body has no length to look at, the limit counts the bytes as they are read");
        Assert.That(context.Response.StatusCode, Is.EqualTo(StatusCodes.Status413PayloadTooLarge));
    }

    // --- what is let through ---------------------------------------------------------------------------------------------------

    [TestCase(ReadToolName, TestName = "LetsThrough_AReadToolCall")]
    [TestCase(WriteToolName, TestName = "LetsThrough_AWriteToolCall_OfAWriteGrant")]
    [TestCase("no_such_tool", TestName = "LetsThrough_ACallOfAToolItDoesNotKnow_SoTheSdkAnswers")]
    public async Task AnOkBody_ReachesNext_RewoundToTheStart_WithTheSameBytes(string tool)
    {
        using var harness = new Harness();
        var body = Bytes(Call(tool));
        var context = harness.Context(body);

        await harness.Guard.InvokeAsync(context);

        Assert.That(harness.NextCalled, Is.True);
        Assert.That(harness.PositionSeenByNext, Is.Zero, "the SDK reads the body from its start");
        Assert.That(harness.BodySeenByNext, Is.EqualTo(body), "byte for byte what the client sent");
    }

    [Test]
    public async Task AMessageThatIsNotAToolCall_ReachesNext()
    {
        using var harness = new Harness();
        var body = Bytes("""{"jsonrpc":"2.0","id":1,"method":"tools/list","params":{}}""");
        var context = harness.Context(body);

        await harness.Guard.InvokeAsync(context);

        Assert.That(harness.NextCalled, Is.True);
        Assert.That(harness.BodySeenByNext, Is.EqualTo(body));
    }

    [Test]
    public async Task AWriteToolCall_OfAReadGrant_IsForbiddenForTheScope_AndNextIsNotCalled()
    {
        using var harness = new Harness();
        var context = harness.Context(Bytes(Call(WriteToolName)), scopes: ["tabormat.read"]);

        await harness.Guard.InvokeAsync(context);

        Assert.That(harness.NextCalled, Is.False);
        Assert.That(context.Items[McpAuth.RequiredScopeItem], Is.EqualTo("tabormat.write"), "the challenge says which scope to ask for");
        harness.Authentication.Verify(a => a.ForbidAsync(context, McpAuth.Scheme, It.IsAny<AuthenticationProperties?>()), Times.Once);
    }

    [Test]
    public async Task AWriteToolCall_OfAReadGrant_OfAToolTheOwnerTurnedOff_IsAnsweredThatItIsOff_NotForTheScope()
    {
        using var harness = new Harness(disabledTools: WriteToolName);
        var context = harness.Context(Bytes(Call(WriteToolName)), scopes: ["tabormat.read"]);

        await harness.Guard.InvokeAsync(context);

        var answer = ResponseJson(context)!;
        Assert.Multiple(() =>
        {
            Assert.That(harness.NextCalled, Is.False);
            Assert.That(context.Response.StatusCode, Is.EqualTo(StatusCodes.Status200OK), "a result of the tool, not a refusal of the access: asking for more access would not help");
            Assert.That(context.Items.ContainsKey(McpAuth.RequiredScopeItem), Is.False);
            Assert.That(answer["id"]!.GetValue<int>(), Is.EqualTo(1), "the answer belongs to the request");
            Assert.That(answer["result"]!["isError"]!.GetValue<bool>(), Is.True);
            Assert.That(answer["result"]!["content"]![0]!["text"]!.GetValue<string>(), Is.EqualTo(McpToolSwitches.DisabledText(WriteToolName)));
        });
        harness.Authentication.Verify(a => a.ForbidAsync(It.IsAny<HttpContext>(), It.IsAny<string?>(), It.IsAny<AuthenticationProperties?>()), Times.Never);
    }

    [Test]
    public async Task AWriteToolCall_OfAWriteGrant_OfAToolTheOwnerTurnedOff_ReachesNext_WhereTheFilterOfTheSwitchesAnswersIt()
    {
        using var harness = new Harness(disabledTools: WriteToolName);
        var context = harness.Context(Bytes(Call(WriteToolName)));

        await harness.Guard.InvokeAsync(context);

        Assert.That(harness.NextCalled, Is.True);
    }

    [Test]
    public async Task AReadToolCall_OfAReadGrant_ReachesNext()
    {
        using var harness = new Harness();
        var context = harness.Context(Bytes(Call(ReadToolName)), scopes: ["tabormat.read"]);

        await harness.Guard.InvokeAsync(context);

        Assert.That(harness.NextCalled, Is.True);
    }

    // --- what the guard does not touch ------------------------------------------------------------------------------------------

    [Test]
    public async Task ARequestOutsideMcp_AnUnauthenticatedOne_AndAGetWithoutABody_PassThroughUntouched()
    {
        using var harness = new Harness();

        foreach (var context in new[]
                 {
                     harness.Context(Bytes("not even json"), path: "/api/camps"),
                     harness.Context(Bytes("not even json"), authenticated: false),
                     harness.Context(null, method: "GET"),
                 })
        {
            await harness.Guard.InvokeAsync(context);
        }

        Assert.That(harness.NextCalled, Is.True);
        Assert.That(harness.BodySeenByNext, Is.Empty.Or.Null);
    }

    // --- the read budget ---------------------------------------------------------------------------------------------------------

    [Test]
    public async Task EveryRequest_CostsAPermitBeforeItsBodyIsLookedAt_SoARefusedBodyIsPaidFor()
    {
        using var harness = new Harness(readPermitLimit: 2);
        var grant = Guid.NewGuid();

        var first = harness.Context(Bytes("{broken"), grant: grant);
        var second = harness.Context(Bytes("{broken"), grant: grant);
        var third = harness.Context(Bytes(Call(ReadToolName)), grant: grant);
        await harness.Guard.InvokeAsync(first);
        await harness.Guard.InvokeAsync(second);
        await harness.Guard.InvokeAsync(third);

        Assert.That(first.Response.StatusCode, Is.EqualTo(StatusCodes.Status400BadRequest));
        Assert.That(second.Response.StatusCode, Is.EqualTo(StatusCodes.Status400BadRequest));
        Assert.That(third.Response.StatusCode, Is.EqualTo(StatusCodes.Status429TooManyRequests), "two garbage bodies used the budget up");
        Assert.That(third.Response.Headers.RetryAfter.ToString(), Is.Not.Empty);
        Assert.That(harness.NextCalled, Is.False);
    }
}
