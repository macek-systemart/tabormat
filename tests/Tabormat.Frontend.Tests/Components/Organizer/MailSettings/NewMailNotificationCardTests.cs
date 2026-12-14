using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Organizer.MailSettings;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Components.Organizer.MailSettings;

/// <summary>
/// The card of the notice about new mail on the mail settings (E3b-1, D-101): the switch saves at once, the request carries the saved
/// sending and reply settings with the one changed value, and a refused save leaves the switch where it was.
/// </summary>
[TestFixture]
public class NewMailNotificationCardTests
{
    private static readonly Guid OrganizerId = Guid.NewGuid();

    private BunitContext _ctx = null!;
    private FakeApiClient _apiClient = null!;
    private FakeNotificationService _notifications = null!;
    private List<MailSettingsResponse> _saved = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _apiClient = new FakeApiClient();
        _notifications = new FakeNotificationService();
        _saved = new List<MailSettingsResponse>();
        _ctx.Services.AddSingleton<ITabormatApiClient>(_apiClient);
        _ctx.Services.AddSingleton<INotificationService>(_notifications);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private static MailSettingsResponse Settings(bool notify, bool ownSmtpAvailable = true) => new()
    {
        OwnSmtpAvailable = ownSmtpAvailable,
        Host = "smtp.orlici.example",
        Port = 587,
        Security = OwnSmtpSecurity.SslOnConnect,
        Username = "tabor@orlici.example",
        HasPassword = true,
        OwnFromEmail = "tabor@orlici.example",
        OwnFromName = "Orlíci",
        ReplyMode = MailReplyMode.OwnMailbox,
        OwnMailboxAddress = "tabor@orlici.example",
        NotifyOnNewMail = notify
    };

    private IRenderedComponent<NewMailNotificationCard> Render(MailSettingsResponse settings) =>
        _ctx.Render<NewMailNotificationCard>(p => p
            .Add(x => x.OrganizerId, OrganizerId)
            .Add(x => x.Settings, settings)
            .Add(x => x.OnSaved, EventCallback.Factory.Create<MailSettingsResponse>(this, saved => _saved.Add(saved))));

    private static AngleSharp.Dom.IElement Switch(IRenderedComponent<NewMailNotificationCard> cut) =>
        cut.Find("[data-mail-notify-card] input[role='switch']");

    [TestCase(true, "true")]
    [TestCase(false, "false")]
    public void TheSwitch_ShowsWhatTheServerHas(bool notify, string expected)
    {
        var cut = Render(Settings(notify));

        Assert.Multiple(() =>
        {
            Assert.That(Switch(cut).GetAttribute("aria-checked"), Is.EqualTo(expected));
            Assert.That(cut.Find("[data-toggle-label]").TextContent, Is.EqualTo("Upozorňovat na novou poštu"));
            Assert.That(cut.Find("h2").TextContent, Is.EqualTo("Upozornění na novou poštu"));
            Assert.That(cut.Find("section").GetAttribute("aria-labelledby"), Is.EqualTo(cut.Find("h2").Id));
        });
    }

    [Test]
    public void TheCard_SaysWhatTheNoticeIs_AndLinksToTheMailbox()
    {
        var cut = Render(Settings(true));

        var text = cut.Find("section p").TextContent;
        Assert.Multiple(() =>
        {
            Assert.That(text, Does.Contain("kontaktní e-mail"));
            Assert.That(text, Does.Contain("nejvýš jednou za 30 minut"));
            Assert.That(text, Does.Contain("automatické zprávy"));
            Assert.That(cut.Find("section p a").GetAttribute("href"), Is.EqualTo("/organizer/inbox"));
        });
    }

    [Test]
    public void SwitchingOff_SavesOnlyTheNotice_AndKeepsTheOtherSettings()
    {
        var cut = Render(Settings(notify: true));

        Switch(cut).Change(false);

        cut.WaitForAssertion(() => Assert.That(_saved, Has.Count.EqualTo(1)));
        var request = _apiClient.Updates.Single();
        Assert.Multiple(() =>
        {
            Assert.That(request.NotifyOnNewMail, Is.False);
            Assert.That(request.Host, Is.EqualTo("smtp.orlici.example"));
            Assert.That(request.Port, Is.EqualTo(587));
            Assert.That(request.Security, Is.EqualTo(OwnSmtpSecurity.SslOnConnect));
            Assert.That(request.Username, Is.EqualTo("tabor@orlici.example"));
            Assert.That(request.Password, Is.Null, "the stored password is left alone");
            Assert.That(request.OwnFromEmail, Is.EqualTo("tabor@orlici.example"));
            Assert.That(request.OwnFromName, Is.EqualTo("Orlíci"));
            Assert.That(request.ReplyMode, Is.EqualTo(MailReplyMode.OwnMailbox));
            Assert.That(_saved.Single().NotifyOnNewMail, Is.False, "the page gets what the server answered");
            Assert.That(_notifications.SuccessMessages, Is.EqualTo(new[] { "Upozornění na novou poštu jsou vypnutá." }));
            Assert.That(cut.FindAll("[data-mail-notify-error]"), Is.Empty);
        });
    }

    [Test]
    public void SwitchingOn_SaysSo()
    {
        var cut = Render(Settings(notify: false));

        Switch(cut).Change(true);

        cut.WaitForAssertion(() => Assert.That(_saved, Has.Count.EqualTo(1)));
        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.Updates.Single().NotifyOnNewMail, Is.True);
            Assert.That(_notifications.SuccessMessages, Is.EqualTo(new[] { "Upozornění na novou poštu jsou zapnutá." }));
        });
    }

    [Test]
    public void WithoutTheKeyOnThisInstallation_TheRequestStillCarriesTheSavedServerUnchanged()
    {
        var cut = Render(Settings(notify: true, ownSmtpAvailable: false));

        Switch(cut).Change(false);

        cut.WaitForAssertion(() => Assert.That(_apiClient.Updates, Has.Count.EqualTo(1)));
        var request = _apiClient.Updates.Single();
        Assert.Multiple(() =>
        {
            Assert.That(request.NotifyOnNewMail, Is.False);
            Assert.That(request.Host, Is.EqualTo("smtp.orlici.example"), "the server decides, the card does not drop the saved server");
            Assert.That(request.Password, Is.Null);
        });
    }

    [Test]
    public void ARefusedSave_IsShownInTheCard_AndTheSwitchStaysWhereItWas()
    {
        _apiClient.UpdateException = ApiErrorResponses.ServiceError(403, "Nemáte oprávnění.");
        var cut = Render(Settings(notify: true));

        Switch(cut).Change(false);

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-mail-notify-error]").TextContent, Is.EqualTo("Nemáte oprávnění.")));
        Assert.Multiple(() =>
        {
            Assert.That(Switch(cut).GetAttribute("aria-checked"), Is.EqualTo("true"), "the page was not told, so the switch shows the saved value");
            Assert.That(_saved, Is.Empty);
            Assert.That(_notifications.History, Is.Empty, "the error stands in the card, not in a toast");
        });
    }

    [Test]
    public void ASuccessfulSave_ClearsTheErrorOfThePreviousTry()
    {
        _apiClient.UpdateException = ApiErrorResponses.ServiceError(500, "Server selhal.");
        var cut = Render(Settings(notify: true));
        Switch(cut).Change(false);
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-mail-notify-error]"), Has.Count.EqualTo(1)));

        _apiClient.UpdateException = null;
        Switch(cut).Change(false);

        cut.WaitForAssertion(() => Assert.That(_saved, Has.Count.EqualTo(1)));
        Assert.That(cut.FindAll("[data-mail-notify-error]"), Is.Empty);
    }

    private sealed class FakeApiClient : FakeTabormatApiClientBase
    {
        public List<UpdateMailSettingsRequest> Updates { get; } = new();
        public Exception? UpdateException { get; set; }

        public override Task<MailSettingsResponse> UpdateOrganizerMailSettingsAsync(Guid organizerId, UpdateMailSettingsRequest body, CancellationToken cancellationToken = default)
        {
            Updates.Add(body);
            if (UpdateException is not null)
            {
                return Task.FromException<MailSettingsResponse>(UpdateException);
            }

            return Task.FromResult(new MailSettingsResponse
            {
                OwnSmtpAvailable = true,
                Host = body.Host,
                Port = body.Port,
                Security = body.Security,
                Username = body.Username,
                OwnFromEmail = body.OwnFromEmail,
                OwnFromName = body.OwnFromName,
                ReplyMode = body.ReplyMode,
                NotifyOnNewMail = body.NotifyOnNewMail ?? true
            });
        }
    }
}
