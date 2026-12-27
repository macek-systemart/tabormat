using Microsoft.Extensions.Time.Testing;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Services;

/// <summary>
/// What the instance offers as the layout and the pages read it: an answer is kept for the session, a failed read is repeated, and when the server does
/// not answer at all, it is an ordinary instance (MCP on, no demo) without an exception, asked again next time.
/// </summary>
[TestFixture]
public class InstanceFeaturesTests
{
    private sealed class FeaturesClient : FakeTabormatApiClientBase
    {
        public InstanceFeaturesResponse Answer { get; set; } = new() { McpAvailable = true };
        public Exception? Failure { get; set; }
        /// <summary>How many reads fail before the server answers (besides <see cref="Failure"/>, which fails every one).</summary>
        public int FailuresLeft { get; set; }
        public TaskCompletionSource<InstanceFeaturesResponse>? Pending { get; set; }
        public int Reads { get; private set; }

        public override Task<InstanceFeaturesResponse> GetInstanceFeaturesAsync(CancellationToken cancellationToken = default)
        {
            Reads++;
            if (Pending is { } pending)
                return pending.Task;
            if (FailuresLeft > 0)
            {
                FailuresLeft--;
                return Task.FromException<InstanceFeaturesResponse>(new HttpRequestException("offline"));
            }

            return Failure is null ? Task.FromResult(Answer) : Task.FromException<InstanceFeaturesResponse>(Failure);
        }
    }

    private FakeTimeProvider _clock = null!;

    [SetUp]
    public void SetUp() => _clock = new FakeTimeProvider();

    /// <summary>Waits out the repeated reads of a server that does not answer.</summary>
    private async Task<InstanceFeaturesResponse> AfterTheRetriesAsync(Task<InstanceFeaturesResponse> read)
    {
        foreach (var delay in InstanceFeatures.RetryDelays)
        {
            Assert.That(read.IsCompleted, Is.False, "the read waits for its repetition");
            _clock.Advance(delay);
        }

        return await read;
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
        var features = new InstanceFeatures(client, _clock);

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
        var features = new InstanceFeatures(client, _clock);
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

    // One failed read used to hide the accounts and the strip of the demo without a word: the read is repeated before anybody is told anything.
    [Test]
    public async Task AFailedRead_IsRepeated_AndTheDemoIsThere()
    {
        var client = new FeaturesClient { FailuresLeft = InstanceFeatures.RetryDelays.Count, Answer = DemoAnswer() };
        var features = new InstanceFeatures(client, _clock);

        var answer = await AfterTheRetriesAsync(features.GetAsync());
        var kept = await features.GetAsync();

        Assert.Multiple(() =>
        {
            Assert.That(answer.Demo, Is.Not.Null);
            Assert.That(kept, Is.SameAs(answer), "the answer of the repeated read is kept");
            Assert.That(client.Reads, Is.EqualTo(1 + InstanceFeatures.RetryDelays.Count));
        });
    }

    [Test]
    public async Task AServerThatDoesNotAnswer_IsAnOrdinaryInstance_WithoutAnException_AndIsAskedAgain()
    {
        var client = new FeaturesClient { Failure = new HttpRequestException("offline"), Answer = DemoAnswer() };
        var features = new InstanceFeatures(client, _clock);

        var failed = await AfterTheRetriesAsync(features.GetAsync());
        client.Failure = null;
        var later = await features.GetAsync();

        Assert.Multiple(() =>
        {
            Assert.That(failed.McpAvailable, Is.True, "an ordinary instance has the AI assistant on");
            Assert.That(failed.Demo, Is.Null, "no banner and no demo accounts on a guess");
            Assert.That(failed.AiReadsAllData, Is.True, "nobody is promised that the AI does not see the sensitive values on a guess");
            Assert.That(failed.GoogleSignIn, Is.False, "no button of a sign-in with Google that may be off");
            Assert.That(failed.RegistrationNoticeRequired, Is.True, "registration must not skip an unknown requirement");
            Assert.That(later.Demo, Is.Not.Null, "the failure is not kept: the server is asked again");
            Assert.That(client.Reads, Is.EqualTo(2 + InstanceFeatures.RetryDelays.Count));
        });
    }

    // The strip, the card and the page ask at the same moment: one request answers them all, also when it has to be repeated.
    [Test]
    public async Task ReadsAtTheSameTime_ShareOneRequest()
    {
        var client = new FeaturesClient { Pending = new TaskCompletionSource<InstanceFeaturesResponse>() };
        var features = new InstanceFeatures(client, _clock);

        var first = features.GetAsync();
        var second = features.GetAsync();
        client.Pending.SetResult(DemoAnswer());

        Assert.That(await second, Is.SameAs(await first));
        Assert.That(client.Reads, Is.EqualTo(1));
    }

    // The owner turned the AI assistant off while a read was on its way: the older answer must not stay for the session.
    [Test]
    public async Task AnAnswerOlderThanInvalidate_IsNotKept()
    {
        var client = new FeaturesClient { Pending = new TaskCompletionSource<InstanceFeaturesResponse>() };
        var features = new InstanceFeatures(client, _clock);
        var old = features.GetAsync();

        features.Invalidate();
        client.Pending.SetResult(new InstanceFeaturesResponse { McpAvailable = true });
        await old;
        client.Pending = null;
        client.Answer = new InstanceFeaturesResponse { McpAvailable = false };

        Assert.That((await features.GetAsync()).McpAvailable, Is.False);
    }
}
