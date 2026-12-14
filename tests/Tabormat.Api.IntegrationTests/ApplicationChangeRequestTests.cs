using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Serilog.Core;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Api.IntegrationTests.Mcp;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

// D-144: a parent cannot write the core of a sent application (name, date of birth, birth number, health insurance company); he asks, the organizer decides.
public class ApplicationChangeRequestTests
{
    private TabormatApiFactory _factory = null!;
    private ApiSession _organizer = null!;
    private readonly CapturingSink _sink = new();

    [OneTimeSetUp]
    public async Task SetUp()
    {
        _factory = new TabormatApiFactory(new Dictionary<string, string?>
        {
            ["FileStorage:BasePath"] = Path.Combine(Path.GetTempPath(), "tabormat-it-uploads"),
        }, services => services.AddSingleton<ILogEventSink>(_sink));
        _organizer = await _factory.RegisterReadyOrganizerAsync();
    }

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    /// <summary>A valid Czech birth number (YYMMDD + 4 digits, divisible by 11) of a boy born on the given day, as the form writes it.</summary>
    private static string BirthNumberFor(DateTime dateOfBirth)
    {
        var datePart = long.Parse(dateOfBirth.ToString("yyMMdd", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture) * 10000;
        var suffix = Enumerable.Range(1000, 9000).First(s => (datePart + s) % 11 == 0);
        var digits = (datePart + suffix).ToString("D10", CultureInfo.InvariantCulture);
        return $"{digits[..6]}/{digits[6..]}";
    }

    private static readonly DateTime AnotherDay = new(2014, 5, 11);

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

    private static Task<HttpResponseMessage> AskAsync(ApiSession parent, Guid applicationId, CreateChangeRequestRequest request) =>
        parent.Client.PostAsJsonAsync($"/api/applications/{applicationId}/change-requests", request);

    private static async Task<ChangeRequestResponse> AskOkAsync(ApiSession parent, Guid applicationId, CreateChangeRequestRequest request)
    {
        var response = await AskAsync(parent, applicationId, request);
        await CampFlow.EnsureAsync(response, HttpStatusCode.Created, "change request");
        return (await response.Content.ReadFromJsonAsync<ChangeRequestResponse>())!;
    }

    private static Task<GetChildInfoResponse> ChildAsync(ApiSession session, Guid applicationId) =>
        GetAsync<GetChildInfoResponse>(session, $"/api/applications/{applicationId}/child");

    [Test]
    public async Task AParentAsksForACorrection_TheChildStaysAsItWas_AndBothSidesSeeTheRequest()
    {
        var (parent, _, applicationId) = await SentApplicationAsync();

        var created = await AskOkAsync(parent, applicationId, new CreateChangeRequestRequest { FirstName = "Tadeáš", Note = "Překlep ve jménu." });

        Assert.Multiple(() =>
        {
            Assert.That(created.Status, Is.EqualTo(ChangeRequestStatus.Pending));
            Assert.That(created.Fields.Select(f => f.Key), Is.EqualTo(new[] { "firstName" }));
            Assert.That(created.Fields.Single().RequestedValue, Is.EqualTo("Tadeáš"));
            Assert.That(created.Note, Is.EqualTo("Překlep ve jménu."));
        });
        Assert.That((await ChildAsync(_organizer, applicationId)).FirstName, Is.EqualTo("Tomáš"), "nothing changes until the organizer decides");
        foreach (var session in new[] { parent, _organizer })
        {
            var list = await GetAsync<List<ChangeRequestResponse>>(session, $"/api/applications/{applicationId}/change-requests");
            Assert.That(list.Single().Id, Is.EqualTo(created.Id), session.Role);
        }

        var history = await GetAsync<List<ApplicationChangeLogItemResponse>>(_organizer, $"/api/applications/{applicationId}/change-log");
        Assert.That(history.Select(h => h.FieldLabel), Has.Some.Contain("Žádost o opravu").And.Some.Contain("jméno"));
    }

    [Test]
    public async Task TheCoreOfASentApplication_StillCannotBeWrittenByTheParent()
    {
        var (parent, _, applicationId) = await SentApplicationAsync();

        var response = await parent.Client.PutAsJsonAsync($"/api/applications/{applicationId}/child", new UpsertChildInfoRequest
        {
            FirstName = "Tadeáš", LastName = "Testovací", Nationality = "CZ", BirthNumber = CampFlow.ValidBirthNumber, HealthInsuranceCompanyOther = "VZP",
        });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That((await ChildAsync(_organizer, applicationId)).FirstName, Is.EqualTo("Tomáš"));
    }

    [Test]
    public async Task TheOrganizerApproves_TheValuesGoToTheApplication_AndTheParentIsToldWithoutAnyValue()
    {
        var (parent, _, applicationId) = await SentApplicationAsync(ApplicationStatus.Approved);
        var created = await AskOkAsync(parent, applicationId, new CreateChangeRequestRequest { FirstName = "Tadeáš", LastName = "Novotný" });

        var response = await _organizer.Client.PostAsync($"/api/changerequests/{created.Id}/approve", null);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        var decided = (await response.Content.ReadFromJsonAsync<ChangeRequestResponse>())!;
        var child = await ChildAsync(_organizer, applicationId);
        var history = await GetAsync<List<ApplicationChangeLogItemResponse>>(parent, $"/api/applications/{applicationId}/change-log");
        var mailMessage = _factory.EmailQueue.EmailsTo(parent.Email).Single(m => m.TemplateCode == "application_change_request_approved");
        var mail = mailMessage.Body;
        Assert.Multiple(() =>
        {
            Assert.That(decided.Status, Is.EqualTo(ChangeRequestStatus.Approved));
            Assert.That(child.FirstName, Is.EqualTo("Tadeáš"));
            Assert.That(child.LastName, Is.EqualTo("Novotný"));
            var first = history.Single(h => h.FieldLabel == "Jméno dítěte");
            Assert.That(first.Actor, Is.EqualTo(ChangeActor.Correction));
            Assert.That((first.OldValue, first.NewValue), Is.EqualTo(("Tomáš", "Tadeáš")));
            Assert.That(mail, Does.Contain("schválil").And.Contain("jméno, příjmení"));
            Assert.That(mail, Does.Contain("Opraveno: jméno, příjmení."), "the e-mail names the fields that were corrected");
            Assert.That(mailMessage.To, Is.EqualTo(parent.Email));
        });
    }

    [Test]
    public async Task ABirthNumberRequest_IsShownToTheOrganizerOnlyWhileItWaits_AndLeavesNoTraceAfterTheDecision()
    {
        var (parent, _, applicationId) = await SentApplicationAsync();
        var newNumber = BirthNumberFor(AnotherDay);
        var created = await AskOkAsync(parent, applicationId, new CreateChangeRequestRequest { BirthNumber = newNumber, Note = "Špatně opsané číslo." });

        var forParent = (await GetAsync<List<ChangeRequestResponse>>(parent, $"/api/applications/{applicationId}/change-requests")).Single();
        var forOrganizer = (await GetAsync<List<ChangeRequestResponse>>(_organizer, $"/api/applications/{applicationId}/change-requests")).Single();
        var parentField = forParent.Fields.Single(f => f.Key == "birthNumber");
        var organizerField = forOrganizer.Fields.Single(f => f.Key == "birthNumber");
        Assert.Multiple(() =>
        {
            Assert.That(created.Fields.Single(f => f.Key == "birthNumber").ValuesHidden, Is.True, "the answer to the parent hides it");
            Assert.That(parentField.ValuesHidden, Is.True);
            Assert.That(parentField.RequestedValue, Is.Null);
            Assert.That(parentField.CurrentValue, Is.Null);
            Assert.That(organizerField.ValuesHidden, Is.False, "the organizer compares it with the document");
            Assert.That(organizerField.RequestedValue, Is.EqualTo(newNumber));
            Assert.That(forOrganizer.Fields.Select(f => f.Key), Does.Contain("dateOfBirth"), "the date of birth follows from the number");
        });

        var approved = await _organizer.Client.PostAsync($"/api/changerequests/{created.Id}/approve", null);
        Assert.That(approved.StatusCode, Is.EqualTo(HttpStatusCode.OK), await approved.Content.ReadAsStringAsync());

        var child = await ChildAsync(_organizer, applicationId);
        var afterwards = (await GetAsync<List<ChangeRequestResponse>>(_organizer, $"/api/applications/{applicationId}/change-requests")).Single();
        var history = await GetAsync<List<ApplicationChangeLogItemResponse>>(_organizer, $"/api/applications/{applicationId}/change-log");
        var rows = await _factory.WithDbAsync(async db => (
            Requests: await db.ApplicationChangeRequests.AsNoTracking().Where(r => r.ApplicationId == applicationId).ToListAsync(),
            Logs: await db.ApplicationChangeLogs.AsNoTracking().Where(l => l.ApplicationId == applicationId).ToListAsync()));
        var mails = _factory.EmailQueue.EmailsTo(parent.Email).Select(m => m.Subject + m.Body).ToList();
        var digits = newNumber.Replace("/", string.Empty, StringComparison.Ordinal);
        Assert.Multiple(() =>
        {
            Assert.That(child.BirthNumber, Is.EqualTo(newNumber));
            Assert.That(child.DateOfBirth!.Value.Date, Is.EqualTo(AnotherDay));
            Assert.That(afterwards.Fields.Single(f => f.Key == "birthNumber").ValuesHidden, Is.True, "decided: hidden for the organizer too");
            Assert.That(afterwards.Fields.Single(f => f.Key == "birthNumber").RequestedValue, Is.Null);
            Assert.That(rows.Requests.Single().BirthNumber, Is.Null, "the decided row does not keep the number");
            Assert.That(rows.Requests.Single().BirthNumberRequested, Is.True);
            var birthNumberRow = history.Single(h => h.FieldLabel == "Rodné číslo");
            Assert.That(birthNumberRow.ValuesHidden, Is.True);
            Assert.That(birthNumberRow.OldValue, Is.Null);
            Assert.That(birthNumberRow.NewValue, Is.Null);
            Assert.That(rows.Logs.SelectMany(l => new[] { l.OldValue, l.NewValue, l.FieldLabel }).Where(v => v is not null),
                Has.None.Contain(newNumber).And.None.Contain(digits).And.None.Contain(CampFlow.ValidBirthNumber));
            Assert.That(mails, Has.None.Contain(newNumber).And.None.Contain(digits).And.None.Contain(CampFlow.ValidBirthNumber.Replace("/", string.Empty, StringComparison.Ordinal)));
        });
    }

    // L5 (review of W2): a list of requests across the applications of an event or of all events is a list the organizer scrolls through; it names the fields and never carries the birth number
    // (D-144). The request of one application, where he decides, still shows it to him.
    [Test]
    public async Task TheListsAcrossApplications_NameTheFieldsOfABirthNumberRequest_ButNeverCarryTheNumber()
    {
        var (parent, campId, applicationId) = await SentApplicationAsync();
        var newNumber = BirthNumberFor(AnotherDay);
        var digits = newNumber.Replace("/", string.Empty, StringComparison.Ordinal);
        var created = await AskOkAsync(parent, applicationId, new CreateChangeRequestRequest { BirthNumber = newNumber, FirstName = "Tadeáš" });
        var organizerId = _organizer.OrganizerId!.Value;

        var ofTheEvent = await _organizer.Client.GetStringAsync($"/api/camps/{campId}/change-requests");
        var ofTheOrganizer = await _organizer.Client.GetStringAsync($"/api/organizers/{organizerId}/change-requests?campId={campId}");
        var ofTheApplication = await _organizer.Client.GetStringAsync($"/api/applications/{applicationId}/change-requests");

        Assert.Multiple(() =>
        {
            foreach (var (name, body) in new[] { ("the list of the event", ofTheEvent), ("the list of the organizer", ofTheOrganizer) })
            {
                Assert.That(body, Does.Contain(created.Id.ToString()).And.Contain("birthNumber"), $"{name} still names the field");
                Assert.That(body, Does.Not.Contain(newNumber).And.Not.Contain(digits).And.Not.Contain(CampFlow.ValidBirthNumber), name);
                Assert.That(body, Does.Contain("Tadeáš"), $"{name}: the other fields keep their values");
            }

            Assert.That(ofTheApplication, Does.Contain(newNumber), "the organizer reads the number in the request of one application, where he decides");
        });
    }

    // L20 (review of W2): the birth number is in the request only until it is decided; no step of the way (ask, approve, reject, take back) writes it into the log.
    [Test]
    public async Task TheBirthNumberOfARequest_IsNeverWrittenToTheLog_AtAnyStepOfTheWay()
    {
        var (parent, _, applicationId) = await SentApplicationAsync(ApplicationStatus.Approved);
        var numbers = new[] { BirthNumberFor(AnotherDay), BirthNumberFor(AnotherDay.AddDays(40)), BirthNumberFor(AnotherDay.AddDays(90)) };

        var approved = await AskOkAsync(parent, applicationId, new CreateChangeRequestRequest { BirthNumber = numbers[0] });
        await CampFlow.EnsureAsync(await _organizer.Client.PostAsync($"/api/changerequests/{approved.Id}/approve", null), HttpStatusCode.OK, "approve");
        var rejected = await AskOkAsync(parent, applicationId, new CreateChangeRequestRequest { BirthNumber = numbers[1] });
        await CampFlow.EnsureAsync(await _organizer.Client.PostAsJsonAsync($"/api/changerequests/{rejected.Id}/reject", new RejectChangeRequestRequest { Note = "Nesedí." }), HttpStatusCode.OK, "reject");
        var withdrawn = await AskOkAsync(parent, applicationId, new CreateChangeRequestRequest { BirthNumber = numbers[2] });
        await CampFlow.EnsureAsync(await parent.Client.PostAsync($"/api/changerequests/{withdrawn.Id}/withdraw", null), HttpStatusCode.OK, "withdraw");

        var everythingLogged = string.Join("\n", _sink.Texts());
        Assert.That(everythingLogged, Is.Not.Empty, "control: the sink sees the log of the host");
        foreach (var number in numbers.Append(CampFlow.ValidBirthNumber))
        {
            Assert.That(everythingLogged, Does.Not.Contain(number).And.Not.Contain(number.Replace("/", string.Empty, StringComparison.Ordinal)), "no number reaches the log");
        }
    }

    [Test]
    public async Task ARejectedRequest_ChangesNothing_KeepsNoNumber_AndTheParentReadsTheNote()
    {
        var (parent, _, applicationId) = await SentApplicationAsync();
        var newNumber = BirthNumberFor(AnotherDay);
        var created = await AskOkAsync(parent, applicationId, new CreateChangeRequestRequest { BirthNumber = newNumber });

        var response = await _organizer.Client.PostAsJsonAsync($"/api/changerequests/{created.Id}/reject", new RejectChangeRequestRequest { Note = "Nesedí s kartou pojišťovny." });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        var child = await ChildAsync(_organizer, applicationId);
        var row = await _factory.WithDbAsync(db => db.ApplicationChangeRequests.AsNoTracking().SingleAsync(r => r.Id == created.Id));
        var mail = _factory.EmailQueue.EmailsTo(parent.Email).Single(m => m.TemplateCode == "application_change_request_rejected");
        Assert.Multiple(() =>
        {
            Assert.That(child.BirthNumber, Is.EqualTo(CampFlow.ValidBirthNumber));
            Assert.That(row.Status, Is.EqualTo(ChangeRequestStatus.Rejected));
            Assert.That(row.BirthNumber, Is.Null, "a rejected number is not kept");
            Assert.That(row.DecisionNote, Is.EqualTo("Nesedí s kartou pojišťovny."));
            Assert.That(mail.TemplateCode, Is.EqualTo("application_change_request_rejected"));
            Assert.That(mail.Body, Does.Contain("Nesedí s kartou pojišťovny.").And.Not.Contain(newNumber));
        });
    }

    [Test]
    public async Task OnlyOneRequestWaits_AndTheParentCanTakeItBack()
    {
        var (parent, _, applicationId) = await SentApplicationAsync();
        var first = await AskOkAsync(parent, applicationId, new CreateChangeRequestRequest { FirstName = "Tadeáš" });

        var second = await AskAsync(parent, applicationId, new CreateChangeRequestRequest { LastName = "Novotný" });
        Assert.Multiple(async () =>
        {
            Assert.That(second.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await second.ErrorAsync(), Does.Contain("už čeká"));
        });

        var withdrawn = await parent.Client.PostAsync($"/api/changerequests/{first.Id}/withdraw", null);
        Assert.That(withdrawn.StatusCode, Is.EqualTo(HttpStatusCode.OK), await withdrawn.Content.ReadAsStringAsync());
        Assert.That((await withdrawn.Content.ReadFromJsonAsync<ChangeRequestResponse>())!.Status, Is.EqualTo(ChangeRequestStatus.Withdrawn));

        await AskOkAsync(parent, applicationId, new CreateChangeRequestRequest { LastName = "Novotný" });
        var decided = await _organizer.Client.PostAsync($"/api/changerequests/{first.Id}/approve", null);
        Assert.That(decided.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), "a withdrawn request is not decided");
    }

    [Test]
    public async Task ADecidedRequest_CannotBeDecidedAgain()
    {
        var (parent, _, applicationId) = await SentApplicationAsync();
        var created = await AskOkAsync(parent, applicationId, new CreateChangeRequestRequest { FirstName = "Tadeáš" });
        await CampFlow.EnsureAsync(await _organizer.Client.PostAsync($"/api/changerequests/{created.Id}/approve", null), HttpStatusCode.OK, "approve");

        var again = await _organizer.Client.PostAsJsonAsync($"/api/changerequests/{created.Id}/reject", new RejectChangeRequestRequest());
        var withdraw = await parent.Client.PostAsync($"/api/changerequests/{created.Id}/withdraw", null);

        Assert.Multiple(() =>
        {
            Assert.That(again.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(withdraw.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        });
    }

    [Test]
    public async Task ARequestWithNoChange_AndAnInvalidOne_AreRefusedWithAReason()
    {
        var (parent, _, applicationId) = await SentApplicationAsync();

        var same = await AskAsync(parent, applicationId, new CreateChangeRequestRequest { FirstName = "Tomáš" });
        var empty = await AskAsync(parent, applicationId, new CreateChangeRequestRequest { Note = "Něco je špatně." });
        var badNumber = await AskAsync(parent, applicationId, new CreateChangeRequestRequest { BirthNumber = "123456/7890" });
        var shortName = await AskAsync(parent, applicationId, new CreateChangeRequestRequest { FirstName = "T" });
        var dateOfCzechChild = await AskAsync(parent, applicationId, new CreateChangeRequestRequest { DateOfBirth = new DateTime(2014, 6, 1) });

        Assert.Multiple(async () =>
        {
            foreach (var response in new[] { same, empty, badNumber, shortName, dateOfCzechChild })
            {
                Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            }

            Assert.That(await same.ErrorAsync(), Does.Contain("žádná změna"));
            Assert.That(await dateOfCzechChild.ErrorAsync(), Does.Contain("vychází z jeho rodného čísla"));
        });
        Assert.That(await _factory.WithDbAsync(db => db.ApplicationChangeRequests.CountAsync(r => r.ApplicationId == applicationId)), Is.Zero);
    }

    [Test]
    public async Task ARequestCanStillBeMadeAfterTheDeadlineOfTheChangesAParentMakesHimself()
    {
        var (parent, campId, applicationId) = await SentApplicationAsync();
        await CampFlow.EnsureAsync(
            await _organizer.Client.PutAsJsonAsync($"/api/camps/{campId}/parent-edit-deadline", new UpdateParentEditDeadlineRequest { Deadline = DateTime.UtcNow.Date.AddDays(-10) }),
            HttpStatusCode.OK, "deadline");

        var response = await AskAsync(parent, applicationId, new CreateChangeRequestRequest { FirstName = "Tadeáš" });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created), "the organizer approves every request, so the deadline does not bind it");
    }

    [Test]
    public async Task ADraftARefusedApplicationAndACompletion_HaveNoRequests()
    {
        var campId = await _organizer.CreateOpenCampAsync();
        var parent = await _factory.RegisterParentAsync();
        var draftId = await parent.CreateFilledDraftAsync(campId);
        var refusedId = await parent.SubmitNewApplicationAsync(campId);
        await CampFlow.EnsureAsync(await _organizer.SetStatusResponseAsync(refusedId, ApplicationStatus.Rejected, "Plno."), HttpStatusCode.OK, "reject");
        var completionId = await parent.SubmitNewApplicationAsync(campId);
        await CampFlow.EnsureAsync(
            await _organizer.Client.PatchAsJsonAsync($"/api/applications/{completionId}/status",
                new UpdateApplicationStatusRequest { NewStatus = ApplicationStatus.PendingCompletion, CompletionMessage = "Doplňte." }),
            HttpStatusCode.OK, "completion");

        var draft = await AskAsync(parent, draftId, new CreateChangeRequestRequest { FirstName = "Tadeáš" });
        var refused = await AskAsync(parent, refusedId, new CreateChangeRequestRequest { FirstName = "Tadeáš" });
        var completion = await AskAsync(parent, completionId, new CreateChangeRequestRequest { FirstName = "Tadeáš" });

        Assert.Multiple(async () =>
        {
            Assert.That(draft.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await draft.ErrorAsync(), Does.Contain("ještě není odeslaná"));
            Assert.That(refused.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(completion.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await completion.ErrorAsync(), Does.Contain("čeká na doplnění"));
        });
    }

    [Test]
    public async Task AnotherParentAnotherOrganizerAndTheAdmin_CannotAskOrDecide()
    {
        var (parent, campId, applicationId) = await SentApplicationAsync();
        var created = await AskOkAsync(parent, applicationId, new CreateChangeRequestRequest { FirstName = "Tadeáš" });
        var foreignParent = await _factory.RegisterParentAsync();
        var foreignOrganizer = await _factory.RegisterReadyOrganizerAsync();

        var results = new Dictionary<string, HttpStatusCode>
        {
            ["foreign parent asks"] = (await AskAsync(foreignParent, applicationId, new CreateChangeRequestRequest { LastName = "Cizí" })).StatusCode,
            ["foreign parent withdraws"] = (await foreignParent.Client.PostAsync($"/api/changerequests/{created.Id}/withdraw", null)).StatusCode,
            ["foreign parent reads"] = (await foreignParent.Client.GetAsync($"/api/applications/{applicationId}/change-requests")).StatusCode,
            ["foreign organizer approves"] = (await foreignOrganizer.Client.PostAsync($"/api/changerequests/{created.Id}/approve", null)).StatusCode,
            ["foreign organizer reads the event"] = (await foreignOrganizer.Client.GetAsync($"/api/camps/{campId}/change-requests")).StatusCode,
            ["organizer withdraws"] = (await _organizer.Client.PostAsync($"/api/changerequests/{created.Id}/withdraw", null)).StatusCode,
            ["parent approves"] = (await parent.Client.PostAsync($"/api/changerequests/{created.Id}/approve", null)).StatusCode,
        };

        Assert.Multiple(() =>
        {
            foreach (var (what, status) in results)
            {
                Assert.That(status, Is.EqualTo(HttpStatusCode.Forbidden), what);
            }
        });
        Assert.That((await ChildAsync(_organizer, applicationId)).FirstName, Is.EqualTo("Tomáš"));
    }

    [Test]
    public async Task TheRequestsOfAnEventAndTheWaitingOnesOfTheOrganizer_AreListedForTheOrganizerOnly()
    {
        var (parent, campId, applicationId) = await SentApplicationAsync();
        var created = await AskOkAsync(parent, applicationId, new CreateChangeRequestRequest { FirstName = "Tadeáš" });

        var ofTheEvent = await GetAsync<PaginatedResponse<ChangeRequestResponse>>(_organizer, $"/api/camps/{campId}/change-requests?status=Pending");
        var waiting = await GetAsync<PaginatedResponse<ChangeRequestResponse>>(_organizer, $"/api/organizers/{_organizer.OrganizerId}/change-requests?campId={campId}");
        var byParent = await parent.Client.GetAsync($"/api/camps/{campId}/change-requests");

        Assert.Multiple(() =>
        {
            Assert.That(ofTheEvent.Items.Select(i => i.Id), Is.EqualTo(new[] { created.Id }));
            Assert.That(waiting.Items.Select(i => i.Id), Is.EqualTo(new[] { created.Id }));
            Assert.That(waiting.Items.Single().ChildName, Is.EqualTo("Tomáš Testovací"));
            Assert.That(byParent.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        });
    }

    [Test]
    public async Task AnInsuranceCompanyRequest_ChangesTheCompany_AndTheHistorySaysOnlyThatItChanged()
    {
        var (parent, _, applicationId) = await SentApplicationAsync();
        var created = await AskOkAsync(parent, applicationId, new CreateChangeRequestRequest { HealthInsuranceCompanyOther = "Zaměstnanecká pojišťovna Škoda" });
        await CampFlow.EnsureAsync(await _organizer.Client.PostAsync($"/api/changerequests/{created.Id}/approve", null), HttpStatusCode.OK, "approve");

        var child = await ChildAsync(_organizer, applicationId);
        var history = await GetAsync<List<ApplicationChangeLogItemResponse>>(_organizer, $"/api/applications/{applicationId}/change-log");

        Assert.Multiple(() =>
        {
            Assert.That(child.HealthInsuranceCompany?.Name ?? child.HealthInsuranceCompanyOther, Is.EqualTo("Zaměstnanecká pojišťovna Škoda"));
            var row = history.Single(h => h.FieldLabel == "Zdravotní pojišťovna");
            Assert.That(row.ValuesHidden, Is.True);
            Assert.That(row.NewValue, Is.Null);
        });
    }
}
