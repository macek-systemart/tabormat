using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Tests.Services;

/// <summary>
/// The status of the first-run setup as the login, the home page and the setup page read it: an answer is kept for the session, a failed read is
/// "not open" without a word and is asked again, the setup page can force a new read (and sees the failure), and a completed setup closes it at once.
/// </summary>
[TestFixture]
public class SetupAvailabilityTests
{
    private sealed class StatusClient : FakeTabormatApiClientBase
    {
        public bool Available { get; set; } = true;
        public Exception? Failure { get; set; }
        public int Reads { get; private set; }

        public override Task<SetupStatusResponse> GetSetupStatusAsync(CancellationToken cancellationToken = default)
        {
            Reads++;
            return Failure is null ? Task.FromResult(new SetupStatusResponse { Available = Available }) : Task.FromException<SetupStatusResponse>(Failure);
        }
    }

    [Test]
    public async Task AnAnswer_IsKeptForTheSession()
    {
        var client = new StatusClient();
        var availability = new SetupAvailability(client);

        var first = await availability.IsOpenAsync();
        client.Available = false;
        var second = await availability.IsOpenAsync();

        Assert.Multiple(() =>
        {
            Assert.That(first, Is.True);
            Assert.That(second, Is.True, "kept: the page does not ask on every visit of the login");
            Assert.That(client.Reads, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task AClosedAnswer_IsKeptToo()
    {
        var client = new StatusClient { Available = false };
        var availability = new SetupAvailability(client);

        await availability.IsOpenAsync();
        await availability.IsOpenAsync();

        Assert.That(client.Reads, Is.EqualTo(1));
    }

    [Test]
    public async Task AFailedRead_IsNotOpen_WithoutAnException_AndIsAskedAgain()
    {
        var client = new StatusClient { Failure = new HttpRequestException("offline") };
        var availability = new SetupAvailability(client);

        var failed = await availability.IsOpenAsync();
        client.Failure = null;
        var later = await availability.IsOpenAsync();

        Assert.Multiple(() =>
        {
            Assert.That(failed, Is.False);
            Assert.That(later, Is.True);
            Assert.That(client.Reads, Is.EqualTo(2));
        });
    }

    [Test]
    public async Task Refresh_AsksAgain_KeepsTheAnswer_AndThrowsTheFailure()
    {
        var client = new StatusClient();
        var availability = new SetupAvailability(client);
        await availability.IsOpenAsync();
        client.Available = false;

        var refreshed = await availability.RefreshAsync();
        var kept = await availability.IsOpenAsync();

        Assert.Multiple(() =>
        {
            Assert.That(refreshed, Is.False);
            Assert.That(kept, Is.False);
            Assert.That(client.Reads, Is.EqualTo(2));
        });

        client.Failure = new HttpRequestException("offline");
        Assert.That(async () => await availability.RefreshAsync(), Throws.TypeOf<HttpRequestException>());
    }

    [Test]
    public async Task MarkClosed_ClosesAtOnce_WithoutAskingTheServer()
    {
        var client = new StatusClient();
        var availability = new SetupAvailability(client);
        await availability.IsOpenAsync();

        availability.MarkClosed();

        Assert.Multiple(async () =>
        {
            Assert.That(await availability.IsOpenAsync(), Is.False);
            Assert.That(client.Reads, Is.EqualTo(1));
        });
    }
}
