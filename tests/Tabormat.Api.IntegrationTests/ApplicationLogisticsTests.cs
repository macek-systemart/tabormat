using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Services;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

// D-145, D-146: the transport options of an event, the choice of a parent, the adults who may collect the child, the consent to a departure without an adult and the earlier collection.
public class ApplicationLogisticsTests
{
    private const string PersonName = "Marie Testovací-Vyzvedávací";
    private const string PersonPhone = "+420 601 234 567";
    private const string EarlyReason = "Zubař-v-poledne";

    private TabormatApiFactory _factory = null!;
    private ApiSession _organizer = null!;

    [OneTimeSetUp]
    public async Task SetUp()
    {
        _factory = new TabormatApiFactory(new Dictionary<string, string?>
        {
            ["FileStorage:BasePath"] = Path.Combine(Path.GetTempPath(), "tabormat-it-uploads"),
        });
        _organizer = await _factory.RegisterReadyOrganizerAsync();
    }

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private async Task<(ApiSession Parent, Guid CampId, Guid ApplicationId)> SentApplicationAsync(ApplicationStatus status = ApplicationStatus.New)
    {
        var campId = await _organizer.CreateOpenCampAsync();
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.SubmitNewApplicationAsync(campId);
        if (status == ApplicationStatus.Approved)
        {
            await CampFlow.EnsureAsync(await _organizer.SetStatusResponseAsync(applicationId, ApplicationStatus.Approved), HttpStatusCode.OK, "approve");
        }

        return (parent, campId, applicationId);
    }

    private static async Task<T> GetAsync<T>(ApiSession session, string url)
    {
        var response = await session.Client.GetAsync(url);
        await CampFlow.EnsureAsync(response, HttpStatusCode.OK, url);
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private async Task<TransportOptionResponse> CreateOptionAsync(Guid campId, TransportDirection direction = TransportDirection.Outbound, string name = "Autobus z Prahy")
    {
        var response = await _organizer.Client.PostAsJsonAsync($"/api/camps/{campId}/transport-options",
            new CreateTransportOptionRequest { Direction = direction, Name = name, Place = "Florenc", Time = new TimeOnly(7, 30) });
        await CampFlow.EnsureAsync(response, HttpStatusCode.Created, "transport option");
        return (await response.Content.ReadFromJsonAsync<TransportOptionResponse>())!;
    }

    private static Task<HttpResponseMessage> PutLogisticsAsync(ApiSession session, Guid applicationId, UpdateApplicationLogisticsRequest request) =>
        session.Client.PutAsJsonAsync($"/api/applications/{applicationId}/logistics", request);

    private static UpdateApplicationLogisticsRequest WithPerson(Guid? outbound = null) => new()
    {
        OutboundOptionId = outbound,
        Note = "Jede s kamarádem.",
        AuthorizedPersons = [new AuthorizedPersonDto { Name = PersonName, Relationship = "babička", Phone = PersonPhone }],
    };

    private async Task SetDeadlineAsync(Guid campId, DateTime day) =>
        await CampFlow.EnsureAsync(
            await _organizer.Client.PutAsJsonAsync($"/api/camps/{campId}/parent-edit-deadline", new UpdateParentEditDeadlineRequest { Deadline = day }), HttpStatusCode.OK, "deadline");

    // The transport options

    [Test]
    public async Task TheOrganizerKeepsTheOptions_AndAParentWithAnApplicationReadsThemWithoutTheCountOfThoseWhoChoseThem()
    {
        var (parent, campId, applicationId) = await SentApplicationAsync();
        var option = await CreateOptionAsync(campId);
        await CampFlow.EnsureAsync(await PutLogisticsAsync(parent, applicationId, new UpdateApplicationLogisticsRequest { OutboundOptionId = option.Id }), HttpStatusCode.OK, "choose");

        var forOrganizer = await GetAsync<List<TransportOptionResponse>>(_organizer, $"/api/camps/{campId}/transport-options");
        var forParent = await GetAsync<List<TransportOptionResponse>>(parent, $"/api/camps/{campId}/transport-options");

        Assert.Multiple(() =>
        {
            Assert.That(forOrganizer.Single().Chosen, Is.EqualTo(1));
            Assert.That(forParent.Single().Name, Is.EqualTo("Autobus z Prahy"));
            Assert.That(forParent.Single().Chosen, Is.Null, "a parent does not learn how many other children ride the bus");
        });
    }

    [Test]
    public async Task AnOptionThatSomebodyChose_IsNotDeleted_AndOneNobodyChoseIs()
    {
        var (parent, campId, applicationId) = await SentApplicationAsync();
        var chosen = await CreateOptionAsync(campId);
        var unused = await CreateOptionAsync(campId, TransportDirection.Return, "Autobus do Prahy");
        await CampFlow.EnsureAsync(await PutLogisticsAsync(parent, applicationId, new UpdateApplicationLogisticsRequest { OutboundOptionId = chosen.Id }), HttpStatusCode.OK, "choose");

        var refused = await _organizer.Client.DeleteAsync($"/api/camps/{campId}/transport-options/{chosen.Id}");
        var deleted = await _organizer.Client.DeleteAsync($"/api/camps/{campId}/transport-options/{unused.Id}");

        Assert.Multiple(() =>
        {
            Assert.That(refused.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(deleted.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        });
        Assert.That(await refused.ErrorAsync(), Is.EqualTo(CampTransportService.ChosenError));
    }

    [Test]
    public async Task AForeignOrganizer_AndAForeignParent_ManageAndReadNothing()
    {
        var (parent, campId, _) = await SentApplicationAsync();
        var option = await CreateOptionAsync(campId);
        var foreignOrganizer = await _factory.RegisterReadyOrganizerAsync();
        var foreignParent = await _factory.RegisterParentAsync();

        var create = await foreignOrganizer.Client.PostAsJsonAsync($"/api/camps/{campId}/transport-options",
            new CreateTransportOptionRequest { Direction = TransportDirection.Outbound, Name = "Cizí autobus", Time = new TimeOnly(7, 0) });
        var delete = await foreignOrganizer.Client.DeleteAsync($"/api/camps/{campId}/transport-options/{option.Id}");
        var parentCreate = await parent.Client.PostAsJsonAsync($"/api/camps/{campId}/transport-options",
            new CreateTransportOptionRequest { Direction = TransportDirection.Outbound, Name = "Rodičův autobus", Time = new TimeOnly(7, 0) });

        Assert.Multiple(() =>
        {
            Assert.That(create.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(delete.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(parentCreate.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        });

        // The registration is open here, so a signed-in stranger reads what the public form shows; once it is closed the event does not exist for him.
        await CampFlow.EnsureAsync(await _organizer.SetRegistrationAsync(campId, false), HttpStatusCode.OK, "close registration");
        var closed = await foreignParent.Client.GetAsync($"/api/camps/{campId}/transport-options");
        Assert.That(closed.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    // The choice of a parent

    [Test]
    public async Task TheParentChoosesAnOption_AndTheHistoryNamesIt()
    {
        var (parent, campId, applicationId) = await SentApplicationAsync(ApplicationStatus.Approved);
        var option = await CreateOptionAsync(campId);

        var response = await PutLogisticsAsync(parent, applicationId, new UpdateApplicationLogisticsRequest { OutboundOptionId = option.Id, ReturnOwnTransport = true });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        var saved = (await response.Content.ReadFromJsonAsync<ApplicationLogisticsResponse>())!;
        Assert.Multiple(() =>
        {
            Assert.That(saved.OutboundOptionId, Is.EqualTo(option.Id));
            Assert.That(saved.ReturnOwnTransport, Is.True);
            Assert.That(saved.CampOffersTransport, Is.True);
            Assert.That(saved.CanEdit, Is.True);
        });
        var log = await GetAsync<List<ApplicationChangeLogItemResponse>>(parent, $"/api/applications/{applicationId}/change-log");
        Assert.Multiple(() =>
        {
            Assert.That(log.Single(l => l.FieldLabel == "Doprava tam").NewValue, Is.EqualTo("Autobus z Prahy, 07:30"));
            Assert.That(log.Single(l => l.FieldLabel == "Doprava zpět").NewValue, Is.EqualTo("vlastní doprava"));
        });
    }

    [Test]
    public async Task AnOptionOfAnotherEvent_OrOfTheOtherDirection_IsRefused()
    {
        var (parent, campId, applicationId) = await SentApplicationAsync();
        var otherCamp = await _organizer.CreateOpenCampAsync();
        var foreign = await CreateOptionAsync(otherCamp);
        var returnOption = await CreateOptionAsync(campId, TransportDirection.Return, "Autobus do Prahy");

        var foreignResponse = await PutLogisticsAsync(parent, applicationId, new UpdateApplicationLogisticsRequest { OutboundOptionId = foreign.Id });
        var wrongWay = await PutLogisticsAsync(parent, applicationId, new UpdateApplicationLogisticsRequest { OutboundOptionId = returnOption.Id });
        var both = await PutLogisticsAsync(parent, applicationId, new UpdateApplicationLogisticsRequest { OutboundOptionId = (await CreateOptionAsync(campId)).Id, OutboundOwnTransport = true });

        Assert.Multiple(() =>
        {
            Assert.That(foreignResponse.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(wrongWay.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(both.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        });
        Assert.That(await foreignResponse.ErrorAsync(), Is.EqualTo(ApplicationLogisticsService.OptionNotOfCampError));
    }

    [Test]
    public async Task AfterTheDeadline_TheParentCannotChangeTheTransport_ButTheOrganizerCan()
    {
        var (parent, campId, applicationId) = await SentApplicationAsync();
        var option = await CreateOptionAsync(campId);
        await SetDeadlineAsync(campId, DateTime.UtcNow.Date.AddDays(-1));

        var parentResponse = await PutLogisticsAsync(parent, applicationId, new UpdateApplicationLogisticsRequest { OutboundOptionId = option.Id });
        var organizerResponse = await PutLogisticsAsync(_organizer, applicationId, new UpdateApplicationLogisticsRequest { OutboundOptionId = option.Id });

        Assert.Multiple(() =>
        {
            Assert.That(parentResponse.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(organizerResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        });
        Assert.That(await parentResponse.ErrorAsync(), Is.EqualTo(ParentEditWindow.DeadlinePassedError));
        var read = await GetAsync<ApplicationLogisticsResponse>(parent, $"/api/applications/{applicationId}/logistics");
        Assert.That(read.CanEdit, Is.False, "the card of the parent turns read-only");
    }

    [Test]
    public async Task TheOrganizer_ChoosesTheTransport_ButNeverWritesTheParentsWords()
    {
        var (_, campId, applicationId) = await SentApplicationAsync();
        var option = await CreateOptionAsync(campId);

        var words = await PutLogisticsAsync(_organizer, applicationId, WithPerson(option.Id));
        var consent = await PutLogisticsAsync(_organizer, applicationId, new UpdateApplicationLogisticsRequest { SelfDepartureConsent = true, SelfDepartureConsentVersion = 1 });

        Assert.Multiple(() =>
        {
            Assert.That(words.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(consent.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        });
        Assert.That(await words.ErrorAsync(), Is.EqualTo(ApplicationLogisticsService.OrganizerOnlyChoiceError));
    }

    // The adults and the consent

    [Test]
    public async Task TheAdults_AreReadOnlyByTheOrganizerOfTheEventAndTheOwningParent_NeverByTheAdminOrAStranger()
    {
        var (parent, _, applicationId) = await SentApplicationAsync();
        await CampFlow.EnsureAsync(await PutLogisticsAsync(parent, applicationId, WithPerson()), HttpStatusCode.OK, "persons");
        var admin = await _factory.LoginAdminAsync();
        var foreignParent = await _factory.RegisterParentAsync();
        var foreignOrganizer = await _factory.RegisterReadyOrganizerAsync();

        foreach (var session in new[] { parent, _organizer })
        {
            var read = await GetAsync<ApplicationLogisticsResponse>(session, $"/api/applications/{applicationId}/logistics");
            Assert.Multiple(() =>
            {
                Assert.That(read.AuthorizedPersons.Single().Name, Is.EqualTo(PersonName), session.Role);
                Assert.That(read.AuthorizedPersons.Single().Phone, Is.EqualTo(PersonPhone), session.Role);
                Assert.That(read.Note, Is.EqualTo("Jede s kamarádem."), session.Role);
            });
        }

        foreach (var session in new[] { admin, foreignParent, foreignOrganizer })
        {
            var response = await session.Client.GetAsync($"/api/applications/{applicationId}/logistics");
            var body = await response.Content.ReadAsStringAsync();
            Assert.Multiple(() =>
            {
                Assert.That(response.StatusCode, Is.AnyOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound), session.Role);
                Assert.That(body, Does.Not.Contain(PersonName).And.Not.Contain(PersonPhone), session.Role);
            });
        }
    }

    [Test]
    public async Task TheNamesAndPhonesOfTheAdults_AreNotInTheHistoryOrItsRowsInTheDatabase()
    {
        var (parent, _, applicationId) = await SentApplicationAsync();
        await CampFlow.EnsureAsync(await PutLogisticsAsync(parent, applicationId, WithPerson()), HttpStatusCode.OK, "persons");

        foreach (var session in new[] { parent, _organizer })
        {
            var log = await GetAsync<List<ApplicationChangeLogItemResponse>>(session, $"/api/applications/{applicationId}/change-log");
            var row = log.Single(l => l.FieldLabel == "Osoby k vyzvednutí");
            Assert.Multiple(() =>
            {
                Assert.That(row.ValuesHidden, Is.True, session.Role);
                Assert.That(row.OldValue, Is.Null, session.Role);
                Assert.That(row.NewValue, Is.Null, session.Role);
            });
        }

        var stored = await _factory.WithDbAsync(db => db.ApplicationChangeLogs.Where(l => l.ApplicationId == applicationId).ToListAsync());
        var dump = string.Join("|", stored.Select(l => $"{l.FieldKey};{l.FieldLabel};{l.OldValue};{l.NewValue}"));
        Assert.That(dump, Does.Not.Contain(PersonName).And.Not.Contain(PersonPhone).And.Not.Contain("Jede s kamarádem."), "the rows keep neither the persons nor the note");
    }

    [Test]
    public async Task AnInvalidPhoneOrTooManyAdults_IsRefused()
    {
        var (parent, _, applicationId) = await SentApplicationAsync();

        var badPhone = await PutLogisticsAsync(parent, applicationId, new UpdateApplicationLogisticsRequest
        {
            AuthorizedPersons = [new AuthorizedPersonDto { Name = PersonName, Relationship = "babička", Phone = "není telefon" }],
        });
        var tooMany = await PutLogisticsAsync(parent, applicationId, new UpdateApplicationLogisticsRequest
        {
            AuthorizedPersons = Enumerable.Range(0, ApplicationLogisticsLimits.MaxPersons + 1)
                .Select(i => new AuthorizedPersonDto { Name = $"Osoba {i}", Relationship = "teta", Phone = PersonPhone }).ToList(),
        });

        Assert.Multiple(() =>
        {
            Assert.That(badPhone.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(tooMany.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        });
        Assert.That(await tooMany.ErrorAsync(), Is.EqualTo(ApplicationLogisticsService.TooManyPersonsError));
    }

    [Test]
    public async Task TheConsentIsStoredWithTheTimeAndTheVersionOfTheText_AndAnOtherVersionIsRefused()
    {
        var (parent, _, applicationId) = await SentApplicationAsync();

        var stale = await PutLogisticsAsync(parent, applicationId, new UpdateApplicationLogisticsRequest { SelfDepartureConsent = true, SelfDepartureConsentVersion = 2 });
        var given = await PutLogisticsAsync(parent, applicationId, new UpdateApplicationLogisticsRequest { SelfDepartureConsent = true, SelfDepartureConsentVersion = 1 });

        Assert.That(stale.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That(await stale.ErrorAsync(), Is.EqualTo(ApplicationLogisticsService.ConsentVersionError));
        Assert.That(given.StatusCode, Is.EqualTo(HttpStatusCode.OK), await given.Content.ReadAsStringAsync());
        var read = await GetAsync<ApplicationLogisticsResponse>(_organizer, $"/api/applications/{applicationId}/logistics");
        Assert.Multiple(() =>
        {
            Assert.That(read.ChildIsMinor, Is.True);
            Assert.That(read.SelfDepartureConsent, Is.True);
            Assert.That(read.SelfDepartureConsentVersion, Is.EqualTo(1), "the version of the organizer's text");
            Assert.That(read.SelfDepartureConsentGivenText, Is.EqualTo(CampFlow.ConsentTexts.SelfDepartureText), "the consent keeps the organizer's wording");
            Assert.That((read.SelfDepartureText, read.SelfDepartureCurrentVersion), Is.EqualTo((CampFlow.ConsentTexts.SelfDepartureText, 1)));
            Assert.That(read.SelfDepartureConsentAt, Is.Not.Null.And.EqualTo(DateTime.UtcNow).Within(TimeSpan.FromMinutes(5)));
        });

        var withdrawn = await PutLogisticsAsync(parent, applicationId, new UpdateApplicationLogisticsRequest());
        Assert.That(withdrawn.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var after = await GetAsync<ApplicationLogisticsResponse>(_organizer, $"/api/applications/{applicationId}/logistics");
        Assert.Multiple(() =>
        {
            Assert.That(after.SelfDepartureConsent, Is.False);
            Assert.That(after.SelfDepartureConsentAt, Is.Null);
        });
        var log = await GetAsync<List<ApplicationChangeLogItemResponse>>(parent, $"/api/applications/{applicationId}/change-log");
        Assert.That(log.Where(l => l.FieldLabel == "Souhlas se samostatným odjezdem").Select(l => l.NewValue), Is.EquivalentTo(new[] { "ano (verze 1)", "ne" }));
    }

    // The earlier collection

    [Test]
    public async Task TheEarlyPickup_IsRequestedByTheParent_ConfirmedByTheOrganizer_AndTheParentGetsAnEmailWithoutTheReason()
    {
        var (parent, campId, applicationId) = await SentApplicationAsync(ApplicationStatus.Approved);
        var camp = await GetAsync<CampDetailResponse>(_organizer, $"/api/camps/{campId}");
        var day = camp.StartDate.Date.AddDays(1);

        var request = await parent.Client.PostAsJsonAsync($"/api/applications/{applicationId}/early-pickup",
            new RequestEarlyPickupRequest { Date = day, Time = new TimeOnly(14, 30), Reason = EarlyReason });
        Assert.That(request.StatusCode, Is.EqualTo(HttpStatusCode.OK), await request.Content.ReadAsStringAsync());

        var waiting = await GetAsync<ApplicationLogisticsResponse>(_organizer, $"/api/applications/{applicationId}/logistics");
        Assert.Multiple(() =>
        {
            Assert.That(waiting.EarlyPickupStatus, Is.EqualTo(EarlyPickupStatus.Requested));
            Assert.That(waiting.EarlyPickupReason, Is.EqualTo(EarlyReason));
            Assert.That(waiting.EarlyPickupTime, Is.EqualTo(new TimeOnly(14, 30)));
        });

        var confirm = await _organizer.Client.PostAsync($"/api/applications/{applicationId}/early-pickup/confirm", null);
        Assert.That(confirm.StatusCode, Is.EqualTo(HttpStatusCode.OK), await confirm.Content.ReadAsStringAsync());

        var mail = _factory.EmailQueue.EmailsTo(parent.Email).Single(m => m.TemplateCode == ApplicationLogisticsService.ConfirmedTemplateCode);
        Assert.Multiple(() =>
        {
            Assert.That(mail.Body, Does.Contain("14:30"));
            Assert.That(mail.Subject + mail.Body, Does.Not.Contain(EarlyReason), "the reason may say why a child is ill: it stays with the organizer");
        });
        var log = await GetAsync<List<ApplicationChangeLogItemResponse>>(parent, $"/api/applications/{applicationId}/change-log");
        Assert.That(string.Join("|", log.Select(l => $"{l.OldValue}{l.NewValue}")), Does.Not.Contain(EarlyReason));

        var again = await _organizer.Client.PostAsync($"/api/applications/{applicationId}/early-pickup/confirm", null);
        Assert.That(again.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task TheEarlyPickup_IsRefusedForADayOutsideTheEvent_AndForTheOrganizersRequest_AndTheParentMayTakeItBack()
    {
        var (parent, campId, applicationId) = await SentApplicationAsync();
        var camp = await GetAsync<CampDetailResponse>(_organizer, $"/api/camps/{campId}");

        var outside = await parent.Client.PostAsJsonAsync($"/api/applications/{applicationId}/early-pickup",
            new RequestEarlyPickupRequest { Date = camp.EndDate.Date.AddDays(1), Time = new TimeOnly(14, 0) });
        var organizerAsks = await _organizer.Client.PostAsJsonAsync($"/api/applications/{applicationId}/early-pickup",
            new RequestEarlyPickupRequest { Date = camp.StartDate.Date, Time = new TimeOnly(14, 0) });
        var nothingToConfirm = await _organizer.Client.PostAsync($"/api/applications/{applicationId}/early-pickup/confirm", null);

        Assert.Multiple(() =>
        {
            Assert.That(outside.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(organizerAsks.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(nothingToConfirm.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        });

        await CampFlow.EnsureAsync(await parent.Client.PostAsJsonAsync($"/api/applications/{applicationId}/early-pickup",
            new RequestEarlyPickupRequest { Date = camp.StartDate.Date, Time = new TimeOnly(14, 0) }), HttpStatusCode.OK, "request");
        var withdraw = await parent.Client.DeleteAsync($"/api/applications/{applicationId}/early-pickup");

        Assert.That(withdraw.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var read = await GetAsync<ApplicationLogisticsResponse>(parent, $"/api/applications/{applicationId}/logistics");
        Assert.That(read.EarlyPickupStatus, Is.EqualTo(EarlyPickupStatus.None));
    }

    [Test]
    public async Task AParentOfAnotherApplication_CannotRequestOrWithdrawAnEarlyPickup()
    {
        var (_, campId, applicationId) = await SentApplicationAsync();
        var camp = await GetAsync<CampDetailResponse>(_organizer, $"/api/camps/{campId}");
        var stranger = await _factory.RegisterParentAsync();

        var request = await stranger.Client.PostAsJsonAsync($"/api/applications/{applicationId}/early-pickup",
            new RequestEarlyPickupRequest { Date = camp.StartDate.Date, Time = new TimeOnly(14, 0) });
        var withdraw = await stranger.Client.DeleteAsync($"/api/applications/{applicationId}/early-pickup");

        Assert.Multiple(() =>
        {
            Assert.That(request.StatusCode, Is.AnyOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound));
            Assert.That(withdraw.StatusCode, Is.AnyOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound));
        });
    }

    // The storage

    [Test]
    public async Task ADraftKeepsItsLogisticsInTheWizard_WithoutAHistory()
    {
        var campId = await _organizer.CreateOpenCampAsync();
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.CreateFilledDraftAsync(campId);
        var option = await CreateOptionAsync(campId);

        var response = await PutLogisticsAsync(parent, applicationId, WithPerson(option.Id));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        Assert.That(await GetAsync<List<ApplicationChangeLogItemResponse>>(parent, $"/api/applications/{applicationId}/change-log"), Is.Empty, "a draft has no history");
        var read = await GetAsync<ApplicationLogisticsResponse>(parent, $"/api/applications/{applicationId}/logistics");
        Assert.That(read.AuthorizedPersons, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task DeletingTheEvent_WithAChosenOption_RemovesTheOptionsTheLogisticsAndTheAdults()
    {
        var (parent, campId, applicationId) = await SentApplicationAsync();
        var option = await CreateOptionAsync(campId);
        await CampFlow.EnsureAsync(await PutLogisticsAsync(parent, applicationId, WithPerson(option.Id)), HttpStatusCode.OK, "logistics");

        var logisticsId = await _factory.WithDbAsync(db => db.ApplicationLogistics.Where(l => l.ApplicationId == applicationId).Select(l => l.Id).SingleAsync());

        // The foreign key of a chosen option is NoAction: one statement that removes the event removes the options and the applications with their logistics together.
        await _factory.WithDbAsync(db => db.Camps.Where(c => c.Id == campId).ExecuteDeleteAsync());

        Assert.That(await _factory.WithDbAsync(db => db.CampTransportOptions.AnyAsync(o => o.CampId == campId)), Is.False);
        Assert.That(await _factory.WithDbAsync(db => db.ApplicationLogistics.AnyAsync(l => l.ApplicationId == applicationId)), Is.False);
        Assert.That(await _factory.WithDbAsync(db => db.AuthorizedPickupPersons.AnyAsync(p => p.ApplicationLogisticsId == logisticsId)), Is.False);
    }

    [Test]
    public async Task ADeletedParentAccount_TakesTheDraftsLogisticsAndAdultsWithIt()
    {
        var campId = await _organizer.CreateOpenCampAsync();
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.CreateFilledDraftAsync(campId);
        await CampFlow.EnsureAsync(await PutLogisticsAsync(parent, applicationId, WithPerson()), HttpStatusCode.OK, "logistics");

        var deletion = await parent.Client.SendAsync(new HttpRequestMessage(HttpMethod.Delete, "/api/account")
        {
            Content = JsonContent.Create(new DeleteAccountRequest { Password = Sessions.Password }),
        });

        Assert.That(deletion.StatusCode, Is.EqualTo(HttpStatusCode.NoContent), await deletion.Content.ReadAsStringAsync());
        Assert.That(await _factory.WithDbAsync(db => db.ApplicationLogistics.AnyAsync(l => l.ApplicationId == applicationId)), Is.False);
    }
}
