using System.Buffers;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.MailProcessing;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests.Infrastructure;

/// <summary>
/// How a test puts a received message into the queue of the processing (D-100): the way the download of an organizer's own mailbox stores
/// it (<see cref="InboundMessageWriter"/>), without a mailbox server. The processing itself is called by the test.
/// </summary>
public static class InboundMailTestDelivery
{
    /// <summary>A folder of a test under the temporary directory: its <c>uploads</c> is the file storage of the host (<see cref="Config"/>).</summary>
    public static string NewRoot() => Path.Combine(Path.GetTempPath(), "tabormat-mail-" + Guid.NewGuid().ToString("N"));

    /// <summary>The configuration of a host whose files are under <paramref name="root"/>, with <paramref name="extra"/> set or replaced.</summary>
    public static Dictionary<string, string?> Config(string root, Dictionary<string, string?>? extra = null)
    {
        var settings = new Dictionary<string, string?> { ["FileStorage:BasePath"] = Path.Combine(root, "uploads") };
        foreach (var (key, value) in extra ?? [])
        {
            settings[key] = value;
        }

        return settings;
    }

    /// <summary>Stores the raw message as downloaded from the mailbox of <paramref name="organizerId"/> and returns the row of the queue.</summary>
    public static Task<InboundMessage> StoreInboundAsync(
        this TabormatApiFactory factory, Guid organizerId, string raw, InboundMessageSource source = InboundMessageSource.Imap) =>
        factory.StoreInboundAsync(organizerId, Encoding.UTF8.GetBytes(raw), source);

    /// <inheritdoc cref="StoreInboundAsync(TabormatApiFactory, Guid, string, InboundMessageSource)"/>
    public static Task<InboundMessage> StoreInboundAsync(
        this TabormatApiFactory factory, Guid organizerId, byte[] raw, InboundMessageSource source = InboundMessageSource.Imap) =>
        factory.Services.GetRequiredService<InboundMessageWriter>().SaveAsync(
            new InboundMessageDraft { OrganizerId = organizerId, Source = source },
            new ReadOnlySequence<byte>(raw),
            inTransaction: null,
            CancellationToken.None);

    /// <summary>Processes the queue until nothing is due, and fails the test when it does not get empty.</summary>
    public static async Task DrainInboundAsync(this TabormatApiFactory factory)
    {
        var processor = factory.Services.GetRequiredService<IInboundMailProcessor>();
        for (var round = 0; round < 100; round++)
        {
            if (await processor.ProcessPendingAsync() == 0)
            {
                return;
            }
        }

        Assert.Fail("the queue of the inbound mail does not get empty");
    }
}
