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
/// The card of the notice about changes of sent applications on the mail settings (D-144): a daily digest, at once or not at all; the choice
/// saves at once, the request carries the saved sending and reply settings with the one changed value, and a refused save leaves the choice
/// where it was.
/// </summary>
[TestFixture]
public class ChangeNotificationCardTests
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

    private static MailSettingsResponse Settings(ChangeNotificationMode mode, bool ownSmtpAvailable = true) => new()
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
        ChangeNotification = mode
    };

    private IRenderedComponent<ChangeNotificationCard> Render(MailSettingsResponse settings) =>
        _ctx.Render<ChangeNotificationCard>(p => p
            .Add(x => x.OrganizerId, OrganizerId)
            .Add(x => x.Settings, settings)
            .Add(x => x.OnSaved, EventCallback.Factory.Create<MailSettingsResponse>(this, saved => _saved.Add(saved))));

    private static AngleSharp.Dom.IElement Choice(IRenderedComponent<ChangeNotificationCard> cut) => cut.Find("[data-change-notification-card] select");

    [TestCase(ChangeNotificationMode.Digest)]
    [TestCase(ChangeNotificationMode.Immediate)]
    [TestCase(ChangeNotificationMode.Off)]
    public void TheChoice_ShowsWhatTheServerHas(ChangeNotificationMode mode)
    {
        var cut = Render(Settings(mode));

        Assert.Multiple(() =>
        {
            Assert.That(Choice(cut).GetAttribute("value"), Is.EqualTo(mode.ToString()));
            Assert.That(cut.Find("h2").TextContent, Is.EqualTo("Upozornění na změny přihlášek"));
            Assert.That(cut.Find("section").GetAttribute("aria-labelledby"), Is.EqualTo(cut.Find("h2").Id));
        });
    }

    [Test]
    public void TheCard_SaysThatTheEmailNamesTheFieldsAndNeverAValue()
    {
        var cut = Render(Settings(ChangeNotificationMode.Digest));

        Assert.That(cut.Find("section p").TextContent, Does.Contain("názvy změněných údajů").And.Contain("hodnoty v něm nejsou"));
    }

    [Test]
    public void TheDefaultOffered_IsTheDailyDigest()
    {
        var cut = Render(Settings(ChangeNotificationMode.Digest));

        var options = cut.FindAll("option").Select(o => (Value: o.GetAttribute("value"), Text: o.TextContent)).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(options.Select(o => o.Value), Is.EqualTo(new[] { "Digest", "Immediate", "Off" }));
            Assert.That(options[0].Text, Does.Contain("doporučeno"));
        });
    }

    [Test]
    public void AChoice_SavesOnlyTheNotice_AndKeepsTheOtherSettings()
    {
        var cut = Render(Settings(ChangeNotificationMode.Digest));

        Choice(cut).Change(nameof(ChangeNotificationMode.Immediate));

        cut.WaitForAssertion(() => Assert.That(_saved, Has.Count.EqualTo(1)));
        var request = _apiClient.Updates.Single();
        Assert.Multiple(() =>
        {
            Assert.That(request.ChangeNotification, Is.EqualTo(ChangeNotificationMode.Immediate));
            Assert.That(request.NotifyOnNewMail, Is.Null, "the other switches stay as the server has them");
            Assert.That(request.Host, Is.EqualTo("smtp.orlici.example"));
            Assert.That(request.Password, Is.Null, "the stored password is left alone");
            Assert.That(request.ReplyMode, Is.EqualTo(MailReplyMode.OwnMailbox));
            Assert.That(_saved.Single().ChangeNotification, Is.EqualTo(ChangeNotificationMode.Immediate), "the page gets what the server answered");
            Assert.That(_notifications.SuccessMessages, Is.EqualTo(new[] { "Nastavení upozornění na změny je uložené." }));
        });
    }

    [Test]
    public void ChoosingWhatIsAlreadySaved_SavesNothing()
    {
        var cut = Render(Settings(ChangeNotificationMode.Digest));

        Choice(cut).Change(nameof(ChangeNotificationMode.Digest));

        Assert.That(_apiClient.Updates, Is.Empty);
    }

    [Test]
    public void WithoutTheKeyOnThisInstallation_TheRequestStillCarriesTheSavedServerUnchanged()
    {
        var cut = Render(Settings(ChangeNotificationMode.Digest, ownSmtpAvailable: false));

        Choice(cut).Change(nameof(ChangeNotificationMode.Off));

        cut.WaitForAssertion(() => Assert.That(_apiClient.Updates, Has.Count.EqualTo(1)));
        var request = _apiClient.Updates.Single();
        Assert.Multiple(() =>
        {
            Assert.That(request.ChangeNotification, Is.EqualTo(ChangeNotificationMode.Off));
            Assert.That(request.Host, Is.EqualTo("smtp.orlici.example"), "the server decides, the card does not drop the saved server");
            Assert.That(request.Password, Is.Null);
        });
    }

    [Test]
    public void ARefusedSave_IsShownInTheCard_AndNothingIsReportedAsSaved()
    {
        _apiClient.UpdateException = ApiErrorResponses.ServiceError(403, "Nemáte oprávnění.");
        var cut = Render(Settings(ChangeNotificationMode.Digest));

        Choice(cut).Change(nameof(ChangeNotificationMode.Off));

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-change-notification-error]").TextContent, Is.EqualTo("Nemáte oprávnění.")));
        Assert.Multiple(() =>
        {
            Assert.That(_saved, Is.Empty);
            Assert.That(_notifications.History, Is.Empty, "the error stands in the card, not in a toast");
        });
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
                ChangeNotification = body.ChangeNotification ?? ChangeNotificationMode.Digest
            });
        }
    }
}
