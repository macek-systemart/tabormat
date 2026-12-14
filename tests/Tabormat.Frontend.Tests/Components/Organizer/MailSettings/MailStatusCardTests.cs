using System.Text.RegularExpressions;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Organizer.MailSettings;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Tests.Components.Organizer.MailSettings;

/// <summary>
/// The card "Stav pošty" on the mail settings of the organizer (the API is D-098): the counts of the mailbox, the processing of the incoming mail and the
/// e-mails to parents that did not go out, in the organizer's own words. A failed load stays in the card with its own retry.
/// </summary>
[TestFixture]
public class MailStatusCardTests
{
    private static readonly Guid OrganizerId = Guid.NewGuid();
    private static readonly DateTime Received = new(2026, 12, 2, 9, 15, 0, DateTimeKind.Utc);

    private BunitContext _ctx = null!;
    private FakeApiClient _api = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _api = new FakeApiClient();
        _ctx.Services.AddSingleton<ITabormatApiClient>(_api);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<MailStatusCard> Render()
    {
        var cut = _ctx.Render<MailStatusCard>(p => p.Add(x => x.OrganizerId, OrganizerId));
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-mail-status]"), Is.Not.Empty));
        return cut;
    }

    private static string Text(IRenderedComponent<MailStatusCard> cut, string kind) =>
        Regex.Replace(cut.Find($"[data-mail-status='{kind}']").TextContent, @"\s+", " ").Trim();

    [Test]
    public void ShowsTheCountsOfTheMailbox_WhenTheLastMessageCame_AndTheFailedDeliveries()
    {
        _api.Status = new OrganizerMailStatusResponse
        {
            MessageCount = 12, UnreadCount = 4, UnassignedCount = 2, ArchivedCount = 5, LastReceivedAt = Received, FailedDeliveryCount = 3,
        };

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(_api.LastOrganizerId, Is.EqualTo(OrganizerId));
            Assert.That(cut.Find("h2").TextContent, Is.EqualTo("Stav pošty"));
            Assert.That(cut.Find("section").GetAttribute("aria-labelledby"), Is.EqualTo(cut.Find("h2").Id));
            Assert.That(Text(cut, "messages"), Is.EqualTo("Zprávy ve schránce 12 (4 nepřečtené · 2 nepřiřazené · 5 v archivu)"));
            Assert.That(Text(cut, "last-received"), Is.EqualTo("Poslední příchozí zpráva 02.12.2026 10:15"), "Prague time");
            Assert.That(Text(cut, "failed-deliveries"), Is.EqualTo("Neodeslané e-maily rodičům za 30 dní 3"));
            Assert.That(cut.Find("[data-mail-status='failed-deliveries'] dd").ClassList, Does.Contain("text-status-error-text"));
        });
    }

    [Test]
    public void AnEmptyMailbox_SaysSo_AndNothingIsWrong()
    {
        _api.Status = new OrganizerMailStatusResponse();

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(Text(cut, "last-received"), Does.EndWith("Zatím žádná"));
            Assert.That(Text(cut, "processing"), Does.EndWith("Bez potíží"));
            Assert.That(cut.Find("[data-mail-status='processing']").GetAttribute("data-mail-status-state"), Is.EqualTo("ok"));
            Assert.That(cut.Find("[data-mail-status='failed-deliveries'] dd").ClassList, Does.Not.Contain("text-status-error-text"));
        });
    }

    [Test]
    public void MessagesTheProcessingGaveUpOn_AreNotBlamedOnTheOrganizer()
    {
        _api.Status = new OrganizerMailStatusResponse { FailedMessageCount = 2, PendingMessageCount = 1 };

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-mail-status-failed]").TextContent.Trim(), Is.EqualTo("2 zprávy se nezpracovaly"));
            Assert.That(cut.Find("[data-mail-status-pending]").TextContent.Trim(), Is.EqualTo("1 zpráva čeká na zpracování"));
            Assert.That(cut.Find("[data-mail-status='processing']").GetAttribute("data-mail-status-state"), Is.EqualTo("failed"), "failure wins over waiting");
            Assert.That(Text(cut, "processing"), Does.Contain("ne vašeho nastavení").And.Not.Contain("Bez potíží"));
        });
    }

    [Test]
    public void WaitingMessages_AreNotAFailure()
    {
        _api.Status = new OrganizerMailStatusResponse { PendingMessageCount = 5 };

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-mail-status-pending]").TextContent.Trim(), Is.EqualTo("5 zpráv čeká na zpracování"));
            Assert.That(cut.FindAll("[data-mail-status-failed]"), Is.Empty);
            Assert.That(cut.Find("[data-mail-status='processing']").GetAttribute("data-mail-status-state"), Is.EqualTo("pending"));
        });
    }

    [Test]
    public void TheCard_NeverSpeaksOfThePlatformAdmin()
    {
        _api.Status = new OrganizerMailStatusResponse { MessageCount = 1 };

        var cut = Render();

        Assert.That(cut.Markup, Does.Not.Contain("správce platformy").And.Not.Contain("administrátor"));
    }

    [Test]
    public void AFailedLoad_StaysInTheCard_AndRetryLoadsIt()
    {
        _api.Failure = new HttpRequestException("offline");
        var cut = _ctx.Render<MailStatusCard>(p => p.Add(x => x.OrganizerId, OrganizerId));
        cut.WaitForElement("[data-error-state]");
        Assert.That(cut.FindAll("[data-mail-status]"), Is.Empty);

        _api.Failure = null;
        _api.Status = new OrganizerMailStatusResponse { MessageCount = 1 };
        cut.Find("[data-retry-button]").Click();

        cut.WaitForAssertion(() => Assert.That(Text(cut, "messages"), Does.StartWith("Zprávy ve schránce 1 (")));
        Assert.Multiple(() =>
        {
            Assert.That(_api.Calls, Is.EqualTo(2));
            Assert.That(cut.FindAll("[data-retry-button]"), Is.Empty);
        });
    }

    private sealed class FakeApiClient : FakeTabormatApiClientBase
    {
        public OrganizerMailStatusResponse Status { get; set; } = new();
        public Exception? Failure { get; set; }
        public Guid? LastOrganizerId { get; private set; }
        public int Calls { get; private set; }

        public override Task<OrganizerMailStatusResponse> GetMailStatusAsync(Guid organizerId, CancellationToken cancellationToken = default)
        {
            Calls++;
            LastOrganizerId = organizerId;
            return Failure is null ? Task.FromResult(Status) : Task.FromException<OrganizerMailStatusResponse>(Failure);
        }
    }
}
