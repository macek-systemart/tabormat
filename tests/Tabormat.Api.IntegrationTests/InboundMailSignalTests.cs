using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.MailProcessing;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

/// <summary>
/// The background service of the inbound mail (E2c, D-096) as the API runs it: a message the download of a mailbox stores, followed by the signal
/// the download gives after the commit, wakes it at once. The poll
/// interval is the longest the settings allow (an hour), so a message that is processed within seconds was processed because of the
/// signal. This fixture has the service running; the other tests of the processing call the processor themselves.
/// </summary>
public class InboundMailSignalTests
{
    private readonly ScriptedSenderVerifier _verifier = new();

    private string _root = null!;
    private TabormatApiFactory _factory = null!;
    private ApiSession _organizer = null!;

    [OneTimeSetUp]
    public async Task SetUp()
    {
        _root = InboundMailTestDelivery.NewRoot();
        _factory = new TabormatApiFactory(
            InboundMailTestDelivery.Config(_root, new Dictionary<string, string?> { ["MailProcessing:PollIntervalSeconds"] = "3600" }),
            configureServices: services =>
            {
                services.Replace(ServiceDescriptor.Singleton<ISenderVerifier>(_verifier));
                // The factory takes this service out of every host; this one wants it.
                services.AddHostedService<InboundMailBackgroundService>();
            });
        _organizer = await _factory.RegisterOrganizerAsync();
    }

    [OneTimeTearDown]
    public void TearDown()
    {
        _factory.Dispose();
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    /// <summary>Stores a message and gives the signal, as the download of a mailbox does after its commit; returns the id of the queue row.</summary>
    private async Task<Guid> DeliverAsync()
    {
        var from = $"sender-{Guid.NewGuid():N}@sender.example.test";
        var raw = $"From: x <{from}>\r\nTo: tabor@poradatel.example.test\r\nSubject: signal\r\nMessage-ID: <{Guid.NewGuid():N}@mail.example.test>\r\n\r\ntext\r\n";
        var stored = await _factory.StoreInboundAsync(_organizer.OrganizerId!.Value, raw);
        _factory.Services.GetRequiredService<IInboundMailSignal>().Notify();
        return stored.Id;
    }

    private async Task AssertProcessedAsync(Guid id)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        InboundMessage? message;
        do
        {
            message = await _factory.WithDbAsync(db => db.InboundMessages.AsNoTracking().SingleAsync(m => m.Id == id));
            if (message.Status == InboundMessageStatus.Processed)
            {
                break;
            }

            await Task.Delay(100);
        }
        while (DateTime.UtcNow < deadline);

        Assert.That(message.Status, Is.EqualTo(InboundMessageStatus.Processed), "the poll is an hour away, so only the signal can have woken the service");
        Assert.That(await _factory.WithDbAsync(db => db.InboundEmails.CountAsync(e => e.InboundMessageId == message.Id)), Is.EqualTo(1));
    }

    [Test]
    public async Task AMessageThatTheDownloadStores_IsProcessedAtOnce()
    {
        await AssertProcessedAsync(await DeliverAsync());
    }

    [Test]
    public async Task SeveralMessagesInARow_AreAllProcessed_ThoughTheServiceWasBusyForTheLaterOnes()
    {
        var stored = new List<Guid>();
        for (var i = 0; i < 5; i++)
        {
            stored.Add(await DeliverAsync());
        }

        foreach (var id in stored)
        {
            await AssertProcessedAsync(id);
        }
    }
}
