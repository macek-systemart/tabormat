using AngleSharp.Dom;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Organizer.ApplicationDetail;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Components.Organizer.ApplicationDetail;

/// <summary>
/// "Doprava a předání" in the organizer's application (D-145, D-146): the organizer chooses the options for the parent (and sends only that choice), reads the adults who may collect the child
/// and the consent, and confirms an early pickup with one click.
/// </summary>
[TestFixture]
public class ApplicationLogisticsTabTests
{
    private static readonly Guid ApplicationId = Guid.NewGuid();
    private static readonly Guid CampId = Guid.NewGuid();
    private static readonly Guid BusThere = Guid.NewGuid();

    private BunitContext _ctx = null!;
    private FakeApiClient _apiClient = null!;
    private FakeNotificationService _notifications = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _apiClient = new FakeApiClient();
        _notifications = new FakeNotificationService();
        _ctx.Services.AddSingleton<ITabormatApiClient>(_apiClient);
        _ctx.Services.AddSingleton<INotificationService>(_notifications);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<ApplicationLogisticsTab> Render()
    {
        var cut = _ctx.Render<ApplicationLogisticsTab>(p => p.Add(x => x.ApplicationId, ApplicationId).Add(x => x.CampId, CampId));
        cut.WaitForState(() => cut.FindAll("[data-tab='logistics'], [role='alert']").Count > 0, TimeSpan.FromSeconds(5));
        return cut;
    }

    private static ApplicationLogisticsResponse Logistics() => new()
    {
        ApplicationId = ApplicationId,
        CampOffersTransport = true,
        ChildIsMinor = true,
        CanEdit = true,
    };

    private static IElement FieldOf(IRenderedComponent<ApplicationLogisticsTab> cut, string label)
    {
        var labelElement = cut.FindAll("label").First(l => l.TextContent.Replace("*", string.Empty).Trim().StartsWith(label, StringComparison.Ordinal));
        return cut.Find($"#{labelElement.GetAttribute("for")}");
    }

    [Test]
    public void ACampWithoutTransport_SaysSo_AndOffersNoChoice()
    {
        _apiClient.Logistics = Logistics();
        _apiClient.Logistics.CampOffersTransport = false;

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-logistics-transport]").TextContent, Does.Contain("Akce nenabízí žádnou dopravu"));
            Assert.That(cut.FindAll("[data-save-transport-choice]"), Is.Empty);
        });
    }

    [Test]
    public void SavingTheChoice_SendsOnlyTheOptions_NeverTheParentsOwnWords()
    {
        _apiClient.Logistics = Logistics();
        _apiClient.Logistics.Note = "Poznámka rodiče";
        _apiClient.Logistics.SelfDepartureConsent = true;
        _apiClient.Logistics.SelfDepartureConsentVersion = 1;
        _apiClient.Logistics.AuthorizedPersons = [new AuthorizedPersonDto { Name = "Marie Nováková", Relationship = "babička", Phone = "+420777123456" }];
        _apiClient.Options = [new TransportOptionResponse { Id = BusThere, CampId = CampId, Direction = TransportDirection.Outbound, Name = "Autobus z Prahy", Time = new TimeOnly(7, 30) }];
        var cut = Render();

        FieldOf(cut, "Doprava na akci").Change(BusThere.ToString());
        FieldOf(cut, "Doprava z akce domů").Change("own");
        cut.Find("[data-save-transport-choice]").Click();

        cut.WaitForAssertion(() => Assert.That(_apiClient.Updates, Has.Count.EqualTo(1)));
        var body = _apiClient.Updates.Single();
        Assert.Multiple(() =>
        {
            Assert.That(body.OutboundOptionId, Is.EqualTo(BusThere));
            Assert.That(body.ReturnOwnTransport, Is.True);
            Assert.That(body.Note, Is.Null, "the note is the parent's");
            Assert.That(body.AuthorizedPersons, Is.Empty, "the adults are the parent's");
            Assert.That(body.SelfDepartureConsent, Is.False, "the consent is the parent's");
            Assert.That(_notifications.SuccessMessages, Is.EqualTo(new[] { "Doprava je uložená." }));
        });
    }

    [Test]
    public void TheAdultsTheConsentAndTheNote_AreShown_WithAPhoneLink()
    {
        _apiClient.Logistics = Logistics();
        _apiClient.Logistics.Note = "Jede s kamarádem.";
        _apiClient.Logistics.SelfDepartureConsent = true;
        _apiClient.Logistics.SelfDepartureConsentAt = new DateTime(2026, 5, 6, 7, 30, 0, DateTimeKind.Utc);
        _apiClient.Logistics.SelfDepartureConsentVersion = 1;
        _apiClient.Logistics.AuthorizedPersons = [new AuthorizedPersonDto { Name = "Marie Nováková", Relationship = "babička", Phone = "+420777123456" }];

        var cut = Render();

        var person = cut.Find("[data-logistics-person]");
        var handover = cut.Find("[data-logistics-handover]").TextContent;
        Assert.Multiple(() =>
        {
            Assert.That(person.TextContent, Does.Contain("Marie Nováková").And.Contain("babička"));
            Assert.That(person.QuerySelector("a")!.GetAttribute("href"), Is.EqualTo("tel:+420777123456"));
            Assert.That(handover, Does.Contain("Jede s kamarádem.").And.Contain("Souhlas udělen").And.Contain("verze textu 1"));
        });
    }

    // The organizer sees the wording the parent agreed to, kept with the consent (it may have changed its text since).
    [Test]
    public void TheWordingTheParentAgreedTo_IsShownWithTheConsent()
    {
        _apiClient.Logistics = Logistics();
        _apiClient.Logistics.SelfDepartureConsent = true;
        _apiClient.Logistics.SelfDepartureConsentAt = new DateTime(2026, 5, 6, 7, 30, 0, DateTimeKind.Utc);
        _apiClient.Logistics.SelfDepartureConsentVersion = 2;
        _apiClient.Logistics.SelfDepartureConsentGivenText = "Ukázkové odsouhlasené znění – není právní vzor.";

        var cut = Render();

        Assert.That(cut.Find("[data-logistics-consent-given-text]").TextContent, Does.Contain("Ukázkové odsouhlasené znění – není právní vzor."));
        Assert.That(cut.Find("[data-logistics-handover]").TextContent, Does.Contain("(verze textu 2)"));
    }

    [Test]
    public void WithoutAdults_SaysNoneWasWritten()
    {
        _apiClient.Logistics = Logistics();

        var cut = Render();

        Assert.That(cut.Find("[data-logistics-no-persons]").TextContent, Does.Contain("neuvedl žádnou další osobu"));
    }

    [Test]
    public void AnAdultChild_NeedsNoConsent()
    {
        _apiClient.Logistics = Logistics();
        _apiClient.Logistics.ChildIsMinor = false;

        var cut = Render();

        Assert.That(cut.Find("[data-logistics-handover]").TextContent, Does.Contain("Dítě je zletilé, souhlas se nedává."));
    }

    [Test]
    public void AChildWithoutADateOfBirth_HasNoConsent_AndTheReasonIsSaid()
    {
        _apiClient.Logistics = Logistics();
        _apiClient.Logistics.ChildIsMinor = null;

        var cut = Render();

        Assert.That(cut.Find("[data-logistics-handover]").TextContent, Does.Contain("V přihlášce není datum narození, souhlas se nedává."));
    }

    [Test]
    public void AWaitingEarlyPickup_CanBeConfirmedWithOneClick()
    {
        _apiClient.Logistics = Logistics();
        _apiClient.Logistics.EarlyPickupStatus = EarlyPickupStatus.Requested;
        _apiClient.Logistics.EarlyPickupDate = new DateTime(2026, 7, 22);
        _apiClient.Logistics.EarlyPickupTime = new TimeOnly(14, 30);
        _apiClient.Logistics.EarlyPickupReason = "Zubař.";
        var cut = Render();

        Assert.That(cut.Find("[data-early-pickup-when]").TextContent, Does.Contain("22. 7. 2026").And.Contain("14:30"));
        cut.Find("[data-confirm-early-pickup]").Click();

        cut.WaitForAssertion(() => Assert.That(_apiClient.Confirmed, Is.EqualTo(1)));
        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-early-pickup]").GetAttribute("data-early-pickup-status"), Is.EqualTo("Confirmed"));
            Assert.That(cut.FindAll("[data-confirm-early-pickup]"), Is.Empty);
            Assert.That(_notifications.SuccessMessages, Is.EqualTo(new[] { "Vyzvednutí je potvrzené, rodič dostal e-mail." }));
        });
    }

    [Test]
    public void WithoutARequest_NoEarlyPickupSectionIsShown()
    {
        _apiClient.Logistics = Logistics();

        var cut = Render();

        Assert.That(cut.FindAll("[data-early-pickup]"), Is.Empty);
    }

    [Test]
    public void AFailedConfirmation_ShowsTheServersSentence()
    {
        _apiClient.Logistics = Logistics();
        _apiClient.Logistics.EarlyPickupStatus = EarlyPickupStatus.Requested;
        _apiClient.ConfirmException = ApiErrorResponses.ServiceError(409, "Rodič žádost mezitím zrušil.");
        var cut = Render();

        cut.Find("[data-confirm-early-pickup]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-early-pickup-error]").TextContent, Does.Contain("mezitím zrušil")));
    }

    [Test]
    public void AFailedLoad_ShowsTheError()
    {
        _apiClient.LoadException = ApiErrorResponses.ServiceError(403, "Administrátor nemá přístup k údajům o dopravě a předání dítěte.");

        var cut = _ctx.Render<ApplicationLogisticsTab>(p => p.Add(x => x.ApplicationId, ApplicationId).Add(x => x.CampId, CampId));

        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("Administrátor nemá přístup")));
    }

    private sealed class FakeApiClient : FakeTabormatApiClientBase
    {
        public ApplicationLogisticsResponse Logistics { get; set; } = new();
        public List<TransportOptionResponse> Options { get; set; } = [];
        public Exception? LoadException { get; set; }
        public Exception? ConfirmException { get; set; }
        public List<UpdateApplicationLogisticsRequest> Updates { get; } = [];
        public int Confirmed { get; private set; }

        public override Task<ApplicationLogisticsResponse> GetApplicationLogisticsAsync(Guid applicationId, CancellationToken cancellationToken = default) =>
            LoadException is null ? Task.FromResult(Logistics) : Task.FromException<ApplicationLogisticsResponse>(LoadException);

        public override Task<ICollection<TransportOptionResponse>> GetTransportOptionsAsync(Guid campId, CancellationToken cancellationToken = default) =>
            Task.FromResult<ICollection<TransportOptionResponse>>(Options.ToList());

        public override Task<ApplicationLogisticsResponse> UpdateApplicationLogisticsAsync(Guid applicationId, UpdateApplicationLogisticsRequest body, CancellationToken cancellationToken = default)
        {
            Updates.Add(body);
            Logistics.OutboundOptionId = body.OutboundOptionId;
            Logistics.OutboundOwnTransport = body.OutboundOwnTransport;
            Logistics.ReturnOptionId = body.ReturnOptionId;
            Logistics.ReturnOwnTransport = body.ReturnOwnTransport;
            return Task.FromResult(Logistics);
        }

        public override Task<ApplicationLogisticsResponse> ConfirmEarlyPickupAsync(Guid applicationId, CancellationToken cancellationToken = default)
        {
            if (ConfirmException is not null)
            {
                return Task.FromException<ApplicationLogisticsResponse>(ConfirmException);
            }

            Confirmed++;
            Logistics.EarlyPickupStatus = EarlyPickupStatus.Confirmed;
            return Task.FromResult(Logistics);
        }
    }
}
