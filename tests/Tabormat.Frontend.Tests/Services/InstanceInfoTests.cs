using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;

namespace Tabormat.Frontend.Tests.Services;

/// <summary>
/// The public facts of the instance for the session: read once, a failed read leaves them unknown without a word and is read again by the next call, callers
/// that come while the read runs share it, and a refresh reads again and tells the pages (Changed).
/// </summary>
[TestFixture]
public class InstanceInfoTests
{
    [Test]
    public async Task TheFacts_AreReadOnce()
    {
        var client = new FakeInstanceApiClient { Answer = FakeInstanceApiClient.Instance("Orlíci z.s.", "Orlíci") };
        var info = new InstanceInfo(client);

        await info.LoadAsync();
        await info.LoadAsync();

        Assert.Multiple(() =>
        {
            Assert.That(info.Current, Is.SameAs(client.Answer));
            Assert.That(client.Reads, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task AFailedRead_LeavesThemUnknown_WithoutAnException_AndIsReadAgain()
    {
        var client = new FakeInstanceApiClient { Failure = new HttpRequestException("offline") };
        var info = new InstanceInfo(client);
        var changes = 0;
        info.Changed += () => changes++;

        await info.LoadAsync();
        var afterFailure = info.Current;
        client.Failure = null;
        await info.LoadAsync();

        Assert.Multiple(() =>
        {
            Assert.That(afterFailure, Is.Null);
            Assert.That(info.Current, Is.SameAs(client.Answer));
            Assert.That(client.Reads, Is.EqualTo(2));
            Assert.That(changes, Is.EqualTo(1), "only an answer is a change");
        });
    }

    [Test]
    public async Task CallersDuringTheRead_ShareIt()
    {
        var client = new FakeInstanceApiClient { Gate = new TaskCompletionSource() };
        var info = new InstanceInfo(client);

        var first = info.LoadAsync();
        var second = info.LoadAsync();
        client.Gate.SetResult();
        await Task.WhenAll(first, second);

        Assert.Multiple(() =>
        {
            Assert.That(client.Reads, Is.EqualTo(1));
            Assert.That(info.Current, Is.Not.Null);
        });
    }

    // On the demo the answer depends on who is signed in: the slow answer of the start must not replace the one read after the sign-in.
    [Test]
    public async Task AnOlderAnswerThatComesLater_IsDropped()
    {
        var start = new TaskCompletionSource();
        var client = new FakeInstanceApiClient { Gate = start };
        var info = new InstanceInfo(client);
        var loading = info.LoadAsync();
        client.Gate = null;
        client.Answer = FakeInstanceApiClient.Instance("Skauti");
        await info.RefreshAsync();

        client.Answer = FakeInstanceApiClient.Instance("Táborníci");
        start.SetResult();
        await loading;

        Assert.That(info.Current!.OrganizationName, Is.EqualTo("Skauti"));
    }

    [Test]
    public async Task Refresh_ReadsAgain_AndTellsThePages()
    {
        var client = new FakeInstanceApiClient { Answer = FakeInstanceApiClient.Instance("Orlíci z.s.") };
        var info = new InstanceInfo(client);
        await info.LoadAsync();
        var changes = 0;
        info.Changed += () => changes++;
        client.Answer = FakeInstanceApiClient.Instance("Sokoli z.s.");

        await info.RefreshAsync();

        Assert.Multiple(() =>
        {
            Assert.That(info.Current!.OrganizationName, Is.EqualTo("Sokoli z.s."));
            Assert.That(client.Reads, Is.EqualTo(2));
            Assert.That(changes, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task AFailedRefresh_KeepsWhatIsKnown()
    {
        var client = new FakeInstanceApiClient { Answer = FakeInstanceApiClient.Instance("Orlíci z.s.") };
        var info = new InstanceInfo(client);
        await info.LoadAsync();
        client.Failure = new HttpRequestException("offline");

        await info.RefreshAsync();

        Assert.That(info.Current!.OrganizationName, Is.EqualTo("Orlíci z.s."));
    }
}
