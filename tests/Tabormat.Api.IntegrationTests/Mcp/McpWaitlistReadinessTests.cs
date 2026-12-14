using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// What <c>get_event_readiness</c> and <c>get_application_readiness</c> say of an event with a substitute (D-127, B-432): the substitute holds no place and lacks nothing, so he is counted apart
/// and never among the applications that are or are not ready; while a place is free and somebody waits without an offer the answer names that as an issue.
/// </summary>
[TestFixture]
public class McpWaitlistReadinessTests
{
    private McpTestHost _host = null!;
    private ApiSession _organizer = null!;
    private string _organizerToken = null!;

    [OneTimeSetUp]
    public async Task SetUp()
    {
        _host = new McpTestHost(new Dictionary<string, string?> { ["Mcp:ReadPermitLimit"] = "500", ["Mcp:WritePermitLimit"] = "500" });
        _organizer = await _host.Factory.RegisterReadyOrganizerAsync();
        _organizerToken = (await new OAuthClientHelper(_host).ObtainTokensAsync(_organizer, "read", "Organizer assistant")).Access;
    }

    [OneTimeTearDown]
    public void TearDown() => _host.Dispose();

    private async Task<JsonNode> CallAsync(string token, string tool, object arguments)
    {
        var reply = await RawMcp.PostAsync(_host.NoRedirect, token, RawMcp.CallTool(tool, arguments));
        Assert.That(McpReadWorld.IsError(reply), Is.False, reply.Body);
        return McpReadWorld.StructuredOf(reply)!;
    }

    [Test]
    public async Task ASubstitute_IsCountedApart_AndTheFreePlaceNobodyWasOfferedIsAnIssue_OnlyOnceItIsFree()
    {
        var campId = await _organizer.CreateOpenCampAsync(c => c.Capacity = 1);
        var holder = await _host.Factory.RegisterParentAsync();
        var holderApplicationId = await holder.SubmitNewApplicationAsync(campId);
        var substitute = await _host.Factory.RegisterParentAsync();
        var substituteApplicationId = await substitute.CreateFilledDraftAsync(campId);
        var submit = await substitute.SubmitResponseAsync(substituteApplicationId);
        Assert.That((await submit.Content.ReadFromJsonAsync<SubmitApplicationResponse>())!.Status, Is.EqualTo(ApplicationStatus.Waitlisted));
        var substituteToken = (await new OAuthClientHelper(_host).ObtainTokensAsync(substitute, "read", "Parent assistant")).Access;

        var full = await CallAsync(_organizerToken, "get_event_readiness", new { campId });
        var ofTheSubstitute = await CallAsync(substituteToken, "get_application_readiness", new { applicationId = substituteApplicationId });
        await CampFlow.EnsureAsync(await holder.Client.PostAsync($"/api/applications/{holderApplicationId}/cancel", null), HttpStatusCode.OK, "free the place");
        var freed = await CallAsync(_organizerToken, "get_event_readiness", new { campId });

        static IEnumerable<string> Codes(JsonNode readiness) => readiness["issues"]!.AsArray().Select(i => i!["code"]!.GetValue<string>());
        Assert.Multiple(() =>
        {
            Assert.That(full["applicationsOnWaitlist"]!.GetValue<int>(), Is.EqualTo(1));
            Assert.That(full["applicationsReady"]!.GetValue<int>() + full["applicationsNotReady"]!.GetValue<int>(), Is.EqualTo(1), "only the holder is an application the readiness applies to");
            Assert.That(Codes(full), Does.Not.Contain("substitutes_wait_for_a_free_place"), "no place is free yet");
            Assert.That(ofTheSubstitute["status"]!.GetValue<string>(), Is.EqualTo("Waitlisted"));
            Assert.That(ofTheSubstitute["isApplicable"]!.GetValue<bool>(), Is.False);
            Assert.That(ofTheSubstitute["isReady"]!.GetValue<bool>(), Is.False);
            Assert.That(ofTheSubstitute["missingCount"]!.GetValue<int>(), Is.Zero);
            Assert.That(freed["applicationsOnWaitlist"]!.GetValue<int>(), Is.EqualTo(1));
            Assert.That(freed["applicationsReady"]!.GetValue<int>() + freed["applicationsNotReady"]!.GetValue<int>(), Is.Zero, "the holder left and the substitute is no application the readiness counts");
            var issue = freed["issues"]!.AsArray().Single(i => i!["code"]!.GetValue<string>() == "substitutes_wait_for_a_free_place")!;
            Assert.That(issue["count"]!.GetValue<int>(), Is.EqualTo(1), "a place is free and somebody waits without an offer");
        });
    }
}
