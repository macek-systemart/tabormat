using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Services;

/// <summary>
/// What the instance offers as the layout and the pages read it: an answer is kept for the session, and a failed read is an ordinary instance (MCP on,
/// no demo) without an exception, asked again next time.
/// </summary>
[TestFixture]
public class InstanceFeaturesTests
{
    private sealed class FeaturesClient : FakeTabormatApiClientBase
    {
        public InstanceFeaturesResponse Answer { get; set; } = new() { McpAvailable = true };
        public Exception? Failure { get; set; }
        public int Reads { get; private set; }

        public override Task<InstanceFeaturesResponse> GetInstanceFeaturesAsync(CancellationToken cancellationToken = default)
        {
            Reads++;
            return Failure is null ? Task.FromResult(Answer) : Task.FromException<InstanceFeaturesResponse>(Failure);
        }
    }

    private static InstanceFeaturesResponse DemoAnswer() => new()
    {
        McpAvailable = false,
        Demo = new DemoInfoResponse
        {
            Accounts = [new DemoAccountResponse { Label = "Pořadatel", Role = UserRole.Organizer, Email = "poradatel@tabormat.test", Password = "tabormat-demo" }],
        },
    };

    [Test]
    public async Task TheAnswerOfTheServer_IsGiven_AndKeptForTheSession()
    {
        var client = new FeaturesClient { Answer = DemoAnswer() };
        var features = new InstanceFeatures(client);

        var first = await features.GetAsync();
        client.Answer = new InstanceFeaturesResponse { McpAvailable = true };
        var second = await features.GetAsync();

        Assert.Multiple(() =>
        {
            Assert.That(first.McpAvailable, Is.False);
            Assert.That(first.Demo!.Accounts.Single().Email, Is.EqualTo("poradatel@tabormat.test"));
            Assert.That(second, Is.SameAs(first), "kept: the layout does not ask on every page");
            Assert.That(client.Reads, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task AfterInvalidate_TheServerIsAskedAgain()
    {
        var client = new FeaturesClient { Answer = new InstanceFeaturesResponse { McpAvailable = true } };
        var features = new InstanceFeatures(client);
        await features.GetAsync();

        client.Answer = new InstanceFeaturesResponse { McpAvailable = false };
        features.Invalidate();
        var fresh = await features.GetAsync();

        Assert.Multiple(() =>
        {
            Assert.That(fresh.McpAvailable, Is.False, "the owner turned the AI assistant off");
            Assert.That(client.Reads, Is.EqualTo(2));
        });
    }

    [Test]
    public async Task AFailedRead_IsAnOrdinaryInstance_WithoutAnException_AndIsAskedAgain()
    {
        var client = new FeaturesClient { Failure = new HttpRequestException("offline"), Answer = DemoAnswer() };
        var features = new InstanceFeatures(client);

        var failed = await features.GetAsync();
        client.Failure = null;
        var later = await features.GetAsync();

        Assert.Multiple(() =>
        {
            Assert.That(failed.McpAvailable, Is.True, "an ordinary instance has the AI assistant on");
            Assert.That(failed.Demo, Is.Null, "no banner and no demo accounts on a guess");
            Assert.That(later.Demo, Is.Not.Null, "the failure is not kept: the server is asked again");
            Assert.That(client.Reads, Is.EqualTo(2));
        });
    }
}
