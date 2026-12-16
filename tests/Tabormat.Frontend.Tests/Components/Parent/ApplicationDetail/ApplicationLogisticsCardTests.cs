using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Parent.ApplicationDetail;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Components.Parent.ApplicationDetail;

/// <summary>
/// "Doprava a předání dítěte" (D-145, D-146): the parent chooses the transport there and back, writes the adults who may collect the child and, for a minor, gives the consent to a departure
/// without an adult. A save sends only what changed; the closed card shows the data as they are; the request to collect the child earlier is made for a day of the event.
/// </summary>
[TestFixture]
public class ApplicationLogisticsCardTests
{
    private static readonly Guid ApplicationId = Guid.NewGuid();
    private static readonly Guid CampId = Guid.NewGuid();
    private static readonly Guid BusThere = Guid.NewGuid();
    private static readonly Guid BusBack = Guid.NewGuid();

    private BunitContext _ctx = null!;
    private FakeApiClient _apiClient = null!;
    private FakeNotificationService _notifications = null!;
    private int _saved;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _apiClient = new FakeApiClient();
        _notifications = new FakeNotificationService();
        _saved = 0;
        _ctx.Services.AddSingleton<ITabormatApiClient>(_apiClient);
        _ctx.Services.AddSingleton<INotificationService>(_notifications);
        _ctx.Services.AddSingleton<TimeProvider>(TestClock.InPrague());
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<ApplicationLogisticsCard> Render(bool showEarlyPickup = false)
    {
        var cut = _ctx.Render<ApplicationLogisticsCard>(p => p
            .Add(x => x.ApplicationId, ApplicationId)
            .Add(x => x.CampId, CampId)
            .Add(x => x.CampStart, new DateTime(2026, 7, 20))
            .Add(x => x.CampEnd, new DateTime(2026, 7, 24))
            .Add(x => x.ShowEarlyPickup, showEarlyPickup)
            .Add(x => x.OnSaved, EventCallback.Factory.Create(this, () => _saved++)));
        cut.WaitForState(() => cut.FindAll("[data-save-logistics], [data-logistics-closed], [role='alert']").Count > 0, TimeSpan.FromSeconds(5));
        return cut;
    }

    private static IElement FieldOf(IRenderedComponent<ApplicationLogisticsCard> cut, string label)
    {
        var labelElement = cut.FindAll("label").First(l => l.TextContent.Replace("*", string.Empty).Trim().StartsWith(label, StringComparison.Ordinal));
        return cut.Find($"#{labelElement.GetAttribute("for")}");
    }

    private static ApplicationLogisticsResponse Logistics() => new()
    {
        ApplicationId = ApplicationId,
        CampOffersTransport = true,
        ChildIsMinor = true,
        CanEdit = true,
        CanRequestEarlyPickup = true,
        SelfDepartureConsentVersion = 0,
        SelfDepartureText = SelfDepartureText,
        SelfDepartureCurrentVersion = TextVersion,
    };

    /// <summary>The organizer's own text of the consent (Tabormat ships none) and its present version.</summary>
    private const string SelfDepartureText = "Ukázkový text samostatného odjezdu (bUnit).\nDruhý řádek – není právní vzor.";
    private const int TextVersion = 4;

    private static List<TransportOptionResponse> Options() =>
    [
        new() { Id = BusThere, CampId = CampId, Direction = TransportDirection.Outbound, Name = "Autobus z Prahy", Place = "Florenc", Time = new TimeOnly(7, 30) },
        new() { Id = BusBack, CampId = CampId, Direction = TransportDirection.Return, Name = "Autobus do Prahy", Time = new TimeOnly(16, 0) },
    ];

    [Test]
    public void TheSelects_OfferTheOptionsOfEachDirection_AndTheOwnTransport()
    {
        _apiClient.Logistics = Logistics();
        _apiClient.Options = Options();

        var cut = Render();

        var there = FieldOf(cut, "Doprava na akci").QuerySelectorAll("option").Select(o => o.TextContent.Trim()).ToList();
        var back = FieldOf(cut, "Doprava z akce domů").QuerySelectorAll("option").Select(o => o.TextContent.Trim()).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(there, Has.Some.Contains("Autobus z Prahy, 07:30 (Florenc)"));
            Assert.That(there, Has.None.Contains("Autobus do Prahy"));
            Assert.That(back, Has.Some.Contains("Autobus do Prahy, 16:00"));
            Assert.That(there.Concat(back).Count(t => t.StartsWith("Vlastní doprava", StringComparison.Ordinal)), Is.EqualTo(2));
        });
    }

    [Test]
    public void ACampWithoutTransport_ShowsNoSelects_ButStillTheHandover()
    {
        _apiClient.Logistics = Logistics();
        _apiClient.Logistics.CampOffersTransport = false;

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-logistics-transport]"), Is.Empty);
            Assert.That(cut.FindAll("[data-logistics-persons]"), Has.Count.EqualTo(1));
            Assert.That(_apiClient.OptionsLoaded, Is.False, "the options are not asked for when the event has none");
        });
    }

    [Test]
    public void Saving_SendsTheChoiceTheNoteAndTheAdults_Trimmed_AndTellsThePage()
    {
        _apiClient.Logistics = Logistics();
        _apiClient.Options = Options();
        var cut = Render();

        FieldOf(cut, "Doprava na akci").Change(BusThere.ToString());
        FieldOf(cut, "Doprava z akce domů").Change("own");
        FieldOf(cut, "Poznámka pro pořadatele").Input("  Jede s kamarádem.  ");
        cut.Find("[data-add-person]").Click();
        FieldOf(cut, "Jméno a příjmení").Input("  Marie Nováková ");
        FieldOf(cut, "Vztah k dítěti").Input("babička");
        FieldOf(cut, "Telefon").Input(" +420 777 123 456 ");
        cut.Find("[data-save-logistics]").Click();

        cut.WaitForAssertion(() => Assert.That(_apiClient.Updates, Has.Count.EqualTo(1)));
        var body = _apiClient.Updates.Single().Body;
        Assert.Multiple(() =>
        {
            Assert.That(body.OutboundOptionId, Is.EqualTo(BusThere));
            Assert.That(body.OutboundOwnTransport, Is.False);
            Assert.That(body.ReturnOptionId, Is.Null);
            Assert.That(body.ReturnOwnTransport, Is.True);
            Assert.That(body.Note, Is.EqualTo("Jede s kamarádem."));
            Assert.That(body.AuthorizedPersons, Has.Count.EqualTo(1));
            Assert.That(body.AuthorizedPersons.Single().Name, Is.EqualTo("Marie Nováková"));
            Assert.That(body.AuthorizedPersons.Single().Relationship, Is.EqualTo("babička"));
            Assert.That(body.AuthorizedPersons.Single().Phone, Is.EqualTo("+420 777 123 456"));
            Assert.That(_notifications.SuccessMessages, Is.EqualTo(new[] { "Doprava a předání jsou uložené." }));
            Assert.That(_saved, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task SavingWithoutAChange_SendsNothing()
    {
        _apiClient.Logistics = Logistics();
        _apiClient.Options = Options();
        var cut = Render();

        var saved = await cut.InvokeAsync(() => cut.Instance.SaveAsync());

        Assert.Multiple(() =>
        {
            Assert.That(saved, Is.True);
            Assert.That(_apiClient.Updates, Is.Empty);
            Assert.That(_saved, Is.EqualTo(0));
        });
    }

    [Test]
    public void ABlankAdultRow_IsNotSent()
    {
        _apiClient.Logistics = Logistics();
        var cut = Render();

        cut.Find("[data-add-person]").Click();
        FieldOf(cut, "Poznámka pro pořadatele").Input("Jen poznámka");
        cut.Find("[data-save-logistics]").Click();

        cut.WaitForAssertion(() => Assert.That(_apiClient.Updates, Has.Count.EqualTo(1)));
        Assert.That(_apiClient.Updates.Single().Body.AuthorizedPersons, Is.Empty);
    }

    [Test]
    public void TheAdultsAreLimited_AndOneCanBeRemoved()
    {
        _apiClient.Logistics = Logistics();
        var cut = Render();

        for (var i = 0; i < ApplicationLogisticsLimits.MaxPersons; i++)
        {
            cut.Find("[data-add-person]").Click();
        }

        Assert.That(cut.FindAll("[data-logistics-person]"), Has.Count.EqualTo(ApplicationLogisticsLimits.MaxPersons));
        Assert.That(cut.FindAll("[data-add-person]"), Is.Empty, "no more than the limit");

        cut.Find("[data-remove-person='0']").Click();

        Assert.That(cut.FindAll("[data-logistics-person]"), Has.Count.EqualTo(ApplicationLogisticsLimits.MaxPersons - 1));
        Assert.That(cut.FindAll("[data-add-person]"), Has.Count.EqualTo(1));
    }

    [Test]
    public void TheConsent_ForAMinor_IsSentWithTheVersionOfTheTextOnTheScreen()
    {
        _apiClient.Logistics = Logistics();
        var cut = Render();

        Assert.That(cut.Find("[data-logistics-consent-text]").TextContent, Is.EqualTo(SelfDepartureText), "the organizer's text, whole");
        Assert.That(cut.Find("[data-logistics-consent-text]").ClassList, Does.Contain("whitespace-pre-line"));
        cut.Find("[data-logistics-consent] input[type='checkbox']").Change(true);
        cut.Find("[data-save-logistics]").Click();

        cut.WaitForAssertion(() => Assert.That(_apiClient.Updates, Has.Count.EqualTo(1)));
        var body = _apiClient.Updates.Single().Body;
        Assert.Multiple(() =>
        {
            Assert.That(body.SelfDepartureConsent, Is.True);
            Assert.That(body.SelfDepartureConsentVersion, Is.EqualTo(TextVersion));
        });
    }

    // Without the organizer's text no consent can be given: the card says why and the box is off.
    [Test]
    public void WithoutTheOrganizersText_TheCardSaysSo_AndTheBoxIsOff()
    {
        _apiClient.Logistics = Logistics();
        _apiClient.Logistics.SelfDepartureText = null;
        _apiClient.Logistics.SelfDepartureCurrentVersion = 0;

        var cut = Render();

        Assert.That(cut.Find("[data-logistics-consent-text-missing]").TextContent,
            Is.EqualTo("Pořadatel zatím nevyplnil text souhlasu se samostatným odjezdem, souhlas proto zatím nejde udělit."));
        Assert.That(cut.Find("[data-logistics-consent] input[type='checkbox']").HasAttribute("disabled"), Is.True);
    }

    // A consent to the present text is not "to an earlier wording"; one kept from before the organizer's texts (no wording) is.
    [TestCase(true, false)]
    [TestCase(false, true)]
    public void AConsentToThePresentText_IsNotCalledOlder(bool withKeptWording, bool older)
    {
        _apiClient.Logistics = Logistics();
        _apiClient.Logistics.SelfDepartureConsent = true;
        _apiClient.Logistics.SelfDepartureConsentAt = new DateTime(2026, 5, 6, 7, 30, 0, DateTimeKind.Utc);
        _apiClient.Logistics.SelfDepartureConsentVersion = TextVersion;
        _apiClient.Logistics.SelfDepartureConsentGivenText = withKeptWording ? SelfDepartureText : null;

        var cut = Render();

        Assert.That(cut.Find("[data-logistics-consent-given]").TextContent.Contains("dřívějšímu znění"), Is.EqualTo(older));
    }

    [TestCase(false, Description = "an adult child")]
    [TestCase(null, Description = "the application has no date of birth")]
    public void ForAnAdultChild_OrOneOfUnknownAge_NoConsentIsOffered(bool? isMinor)
    {
        _apiClient.Logistics = Logistics();
        _apiClient.Logistics.ChildIsMinor = isMinor;

        var cut = Render();

        Assert.That(cut.FindAll("[data-logistics-consent]"), Is.Empty);
    }

    [Test]
    public void AConsentGivenBefore_IsSentAgainWithTheVersionItWasGivenTo_AndTheCardSaysItWasAnOlderText()
    {
        _apiClient.Logistics = Logistics();
        _apiClient.Logistics.SelfDepartureConsent = true;
        _apiClient.Logistics.SelfDepartureConsentAt = new DateTime(2026, 5, 6, 7, 30, 0, DateTimeKind.Utc);
        _apiClient.Logistics.SelfDepartureConsentVersion = TextVersion - 1;
        _apiClient.Logistics.SelfDepartureConsentGivenText = "Ukázkové starší znění.";
        var cut = Render();

        Assert.That(cut.Find("[data-logistics-consent-given]").TextContent, Does.Contain("dřívějšímu znění"));
        FieldOf(cut, "Poznámka pro pořadatele").Input("Změna poznámky");
        cut.Find("[data-save-logistics]").Click();

        cut.WaitForAssertion(() => Assert.That(_apiClient.Updates, Has.Count.EqualTo(1)));
        Assert.That(_apiClient.Updates.Single().Body.SelfDepartureConsentVersion, Is.EqualTo(TextVersion - 1), "the stored consent is not silently moved to a new text");
    }

    // The organizer saved a new text while the parent had the card open: the 409 brings the present wording, the box is unticked and the rest stays.
    [Test]
    public async Task AConflictOnTheConsent_ShowsTheNewWording_UnticksTheBox_AndKeepsTheOtherChoices()
    {
        _apiClient.Logistics = Logistics();
        _apiClient.UpdateException = ApiErrorResponses.ServiceError(409, "Text souhlasu se mezitím změnil. Přečtěte si ho znovu a potvrďte ho.");
        var cut = Render();
        FieldOf(cut, "Poznámka pro pořadatele").Input("Vyzvedne babička");
        cut.Find("[data-logistics-consent] input[type='checkbox']").Change(true);
        _apiClient.Logistics = Logistics();
        _apiClient.Logistics.SelfDepartureText = "Nové znění od pořadatele (bUnit).";
        _apiClient.Logistics.SelfDepartureCurrentVersion = TextVersion + 1;

        var saved = await cut.InvokeAsync(() => cut.Instance.SaveAsync());

        Assert.Multiple(() =>
        {
            Assert.That(saved, Is.False);
            Assert.That(cut.Find("[data-logistics-error]").TextContent, Does.Contain("Text souhlasu se mezitím změnil."));
            Assert.That(cut.Find("[data-logistics-consent-text]").TextContent, Is.EqualTo("Nové znění od pořadatele (bUnit)."));
            Assert.That(cut.Find("[data-logistics-consent] input[type='checkbox']").HasAttribute("checked"), Is.False, "the parent agrees again after reading");
        });

        _apiClient.UpdateException = null;
        cut.Find("[data-logistics-consent] input[type='checkbox']").Change(true);
        cut.Find("[data-save-logistics]").Click();
        cut.WaitForAssertion(() => Assert.That(_apiClient.Updates, Has.Count.EqualTo(2)));
        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.Updates[1].Body.SelfDepartureConsentVersion, Is.EqualTo(TextVersion + 1));
            Assert.That(_apiClient.Updates[1].Body.Note, Is.EqualTo("Vyzvedne babička"), "the note written before the conflict stays");
        });
    }

    [Test]
    public async Task ARefusedSave_ShowsTheReasonInTheCard_AndTheWizardIsToldItFailed()
    {
        _apiClient.Logistics = Logistics();
        _apiClient.UpdateException = ApiErrorResponses.ServiceError(400, "Telefon osoby není platný.");
        var cut = Render();
        FieldOf(cut, "Poznámka pro pořadatele").Input("x");

        var saved = await cut.InvokeAsync(() => cut.Instance.SaveAsync());

        Assert.Multiple(() =>
        {
            Assert.That(saved, Is.False);
            Assert.That(cut.Find("[data-logistics-error]").TextContent, Does.Contain("Telefon osoby není platný."));
            Assert.That(_notifications.SuccessMessages, Is.Empty);
        });
    }

    [Test]
    public void AfterTheDeadline_TheCardIsReadOnly_AndSaysWhoToWriteTo()
    {
        _apiClient.Logistics = Logistics();
        _apiClient.Logistics.CanEdit = false;
        _apiClient.Logistics.OutboundOptionId = BusThere;
        _apiClient.Logistics.ReturnOwnTransport = true;
        _apiClient.Logistics.Note = "Jede s kamarádem.";
        _apiClient.Logistics.AuthorizedPersons = [new AuthorizedPersonDto { Name = "Marie Nováková", Relationship = "babička", Phone = "+420777123456" }];
        _apiClient.Options = Options();

        var cut = Render();

        var summary = cut.Find("[data-logistics-summary]").TextContent;
        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-logistics-closed]").TextContent, Does.Contain("Změnu napište pořadateli"));
            Assert.That(cut.FindAll("[data-save-logistics]"), Is.Empty);
            Assert.That(summary, Does.Contain("Autobus z Prahy, 07:30").And.Contain("Vlastní doprava").And.Contain("Jede s kamarádem.").And.Contain("Marie Nováková (babička, +420777123456)"));
        });
    }

    [Test]
    public void TheEarlyPickupIsNotOffered_WhereThePageDoesNotAskForIt()
    {
        _apiClient.Logistics = Logistics();

        var cut = Render(showEarlyPickup: false);

        Assert.That(cut.FindAll("[data-early-pickup]"), Is.Empty);
    }

    [Test]
    public void TheEarlyPickupRequest_NeedsADayAndAnHour_AndSendsThemWithTheReason()
    {
        _apiClient.Logistics = Logistics();
        var cut = Render(showEarlyPickup: true);
        cut.Find("[data-open-early-pickup]").Click();

        cut.Find("[data-send-early-pickup]").Click();
        Assert.Multiple(() =>
        {
            Assert.That(cut.Markup, Does.Contain("Vyberte den.").And.Contain("Zadejte hodinu"));
            Assert.That(_apiClient.Pickups, Is.Empty);
        });

        FieldOf(cut, "Den vyzvednutí").Change("2026-07-22");
        FieldOf(cut, "Hodina vyzvednutí").Input("14:30");
        FieldOf(cut, "Důvod").Input("  Zubař.  ");
        cut.Find("[data-send-early-pickup]").Click();

        cut.WaitForAssertion(() => Assert.That(_apiClient.Pickups, Has.Count.EqualTo(1)));
        var body = _apiClient.Pickups.Single().Body;
        Assert.Multiple(() =>
        {
            Assert.That(body.Date.Date, Is.EqualTo(new DateTime(2026, 7, 22)));
            Assert.That(body.Time, Is.EqualTo(new TimeOnly(14, 30)));
            Assert.That(body.Reason, Is.EqualTo("Zubař."));
            Assert.That(_notifications.SuccessMessages, Has.Some.Contains("Žádost o vyzvednutí je odeslaná"));
            Assert.That(cut.Find("[data-early-pickup-status='Requested']").TextContent, Does.Contain("Čeká na potvrzení"));
            Assert.That(_saved, Is.EqualTo(1));
        });
    }

    [Test]
    public void TheDayOfTheEarlyPickup_IsLimitedToTheDaysOfTheEvent()
    {
        _apiClient.Logistics = Logistics();
        var cut = Render(showEarlyPickup: true);
        cut.Find("[data-open-early-pickup]").Click();

        var day = FieldOf(cut, "Den vyzvednutí");

        Assert.Multiple(() =>
        {
            Assert.That(day.GetAttribute("min"), Is.EqualTo("2026-07-20"));
            Assert.That(day.GetAttribute("max"), Is.EqualTo("2026-07-24"));
        });
    }

    [Test]
    public void AWaitingEarlyPickup_ShowsItsStatus_AndCanBeWithdrawn()
    {
        _apiClient.Logistics = Logistics();
        _apiClient.Logistics.EarlyPickupStatus = EarlyPickupStatus.Requested;
        _apiClient.Logistics.EarlyPickupDate = new DateTime(2026, 7, 22);
        _apiClient.Logistics.EarlyPickupTime = new TimeOnly(14, 30);
        _apiClient.Logistics.EarlyPickupReason = "Zubař.";
        var cut = Render(showEarlyPickup: true);

        Assert.That(cut.Find("[data-early-pickup-status]").TextContent, Does.Contain("Čeká na potvrzení").And.Contain("14:30").And.Contain("Zubař."));
        cut.Find("[data-withdraw-early-pickup]").Click();

        cut.WaitForAssertion(() => Assert.That(_apiClient.Withdrawn, Is.EqualTo(1)));
        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-early-pickup-status]"), Is.Empty);
            Assert.That(_notifications.SuccessMessages, Is.EqualTo(new[] { "Žádost o vyzvednutí je zrušená." }));
        });
    }

    [Test]
    public void AConfirmedEarlyPickup_IsShownAsConfirmed()
    {
        _apiClient.Logistics = Logistics();
        _apiClient.Logistics.EarlyPickupStatus = EarlyPickupStatus.Confirmed;
        _apiClient.Logistics.EarlyPickupDate = new DateTime(2026, 7, 22);
        _apiClient.Logistics.EarlyPickupTime = new TimeOnly(14, 30);

        var cut = Render(showEarlyPickup: true);

        Assert.That(cut.Find("[data-early-pickup-status='Confirmed']").TextContent, Does.Contain("Potvrzeno pořadatelem"));
    }

    [Test]
    public void AFailedLoad_ShowsTheError_AndNoForm()
    {
        _apiClient.LoadException = ApiErrorResponses.ServiceError(500, "Server selhal.");

        var cut = _ctx.Render<ApplicationLogisticsCard>(p => p.Add(x => x.ApplicationId, ApplicationId).Add(x => x.CampId, CampId));

        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("Server selhal.")));
        Assert.That(cut.FindAll("[data-save-logistics]"), Is.Empty);
    }

    private sealed class FakeApiClient : FakeTabormatApiClientBase
    {
        public ApplicationLogisticsResponse Logistics { get; set; } = new();
        public List<TransportOptionResponse> Options { get; set; } = [];
        public bool OptionsLoaded { get; private set; }
        public Exception? LoadException { get; set; }
        public Exception? UpdateException { get; set; }
        public List<(Guid ApplicationId, UpdateApplicationLogisticsRequest Body)> Updates { get; } = [];
        public List<(Guid ApplicationId, RequestEarlyPickupRequest Body)> Pickups { get; } = [];
        public int Withdrawn { get; private set; }

        public override Task<ApplicationLogisticsResponse> GetApplicationLogisticsAsync(Guid applicationId, CancellationToken cancellationToken = default) =>
            LoadException is null ? Task.FromResult(Logistics) : Task.FromException<ApplicationLogisticsResponse>(LoadException);

        public override Task<ICollection<TransportOptionResponse>> GetTransportOptionsAsync(Guid campId, CancellationToken cancellationToken = default)
        {
            OptionsLoaded = true;
            return Task.FromResult<ICollection<TransportOptionResponse>>(Options.ToList());
        }

        public override Task<ApplicationLogisticsResponse> UpdateApplicationLogisticsAsync(Guid applicationId, UpdateApplicationLogisticsRequest body, CancellationToken cancellationToken = default)
        {
            Updates.Add((applicationId, body));
            if (UpdateException is not null)
            {
                return Task.FromException<ApplicationLogisticsResponse>(UpdateException);
            }

            Logistics.OutboundOptionId = body.OutboundOptionId;
            Logistics.OutboundOwnTransport = body.OutboundOwnTransport;
            Logistics.ReturnOptionId = body.ReturnOptionId;
            Logistics.ReturnOwnTransport = body.ReturnOwnTransport;
            Logistics.Note = body.Note;
            Logistics.AuthorizedPersons = body.AuthorizedPersons;
            Logistics.SelfDepartureConsent = body.SelfDepartureConsent;
            return Task.FromResult(Logistics);
        }

        public override Task<ApplicationLogisticsResponse> RequestEarlyPickupAsync(Guid applicationId, RequestEarlyPickupRequest body, CancellationToken cancellationToken = default)
        {
            Pickups.Add((applicationId, body));
            Logistics.EarlyPickupStatus = EarlyPickupStatus.Requested;
            Logistics.EarlyPickupDate = body.Date;
            Logistics.EarlyPickupTime = body.Time;
            Logistics.EarlyPickupReason = body.Reason;
            return Task.FromResult(Logistics);
        }

        public override Task<ApplicationLogisticsResponse> WithdrawEarlyPickupAsync(Guid applicationId, CancellationToken cancellationToken = default)
        {
            Withdrawn++;
            Logistics.EarlyPickupStatus = EarlyPickupStatus.None;
            Logistics.EarlyPickupDate = null;
            Logistics.EarlyPickupTime = null;
            Logistics.EarlyPickupReason = null;
            return Task.FromResult(Logistics);
        }
    }
}
