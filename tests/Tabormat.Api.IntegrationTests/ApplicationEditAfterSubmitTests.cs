using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Services;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

// D-143, D-144: what a parent may change in a sent application and until when, the history of the changes and the deadline of an event.
public class ApplicationEditAfterSubmitTests
{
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

    private async Task<(ApiSession Parent, Guid CampId, Guid ApplicationId)> ApprovedApplicationAsync(Action<CreateCampRequest>? configure = null)
    {
        var campId = await _organizer.CreateOpenCampAsync(configure);
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.SubmitNewApplicationAsync(campId);
        await CampFlow.EnsureAsync(await _organizer.SetStatusResponseAsync(applicationId, ApplicationStatus.Approved), HttpStatusCode.OK, "approve");
        return (parent, campId, applicationId);
    }

    private static Task<HttpResponseMessage> PutGuardianPhoneAsync(ApiSession parent, Guid applicationId, string phone) =>
        parent.Client.PutAsJsonAsync($"/api/applications/{applicationId}/guardians", new UpsertGuardiansRequest
        {
            PrimaryGuardian = new PrimaryGuardianRequest
            {
                FirstName = "Jana",
                LastName = "Testovací",
                Relationship = Relationship.Mother,
                Email = parent.Email,
                Phone = phone,
                Address = "Testovací 1, Praha",
            },
        });

    private static async Task<T> GetAsync<T>(ApiSession session, string url)
    {
        var response = await session.Client.GetAsync(url);
        await CampFlow.EnsureAsync(response, HttpStatusCode.OK, url);
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private Task SetDeadlineAsync(Guid campId, DateTime? day) =>
        _organizer.Client.PutAsJsonAsync($"/api/camps/{campId}/parent-edit-deadline", new UpdateParentEditDeadlineRequest { Deadline = day })
            .ContinueWith(t => CampFlow.EnsureAsync(t.Result, HttpStatusCode.OK, "deadline")).Unwrap();

    [Test]
    public async Task AParentChangesTheContactOfASentApplicationBeforeTheDeadline_AndTheHistoryNamesTheField()
    {
        var (parent, _, applicationId) = await ApprovedApplicationAsync();

        var response = await PutGuardianPhoneAsync(parent, applicationId, "777999888");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        foreach (var session in new[] { parent, _organizer })
        {
            var log = await GetAsync<List<ApplicationChangeLogItemResponse>>(session, $"/api/applications/{applicationId}/change-log");
            var phone = log.Single(l => l.FieldLabel == "Telefon zástupce");
            Assert.Multiple(() =>
            {
                Assert.That(phone.Actor, Is.EqualTo(ChangeActor.Parent), session.Role);
                Assert.That(phone.OldValue, Is.EqualTo("777123456"), session.Role);
                Assert.That(phone.NewValue, Is.EqualTo("777999888"), session.Role);
                Assert.That(phone.ValuesHidden, Is.False, session.Role);
            });
        }
    }

    [Test]
    public async Task ASaveThatChangesNothing_LeavesNoHistory()
    {
        var (parent, _, applicationId) = await ApprovedApplicationAsync();

        await CampFlow.EnsureAsync(await PutGuardianPhoneAsync(parent, applicationId, "777123456"), HttpStatusCode.OK, "same guardian");

        Assert.That(await GetAsync<List<ApplicationChangeLogItemResponse>>(parent, $"/api/applications/{applicationId}/change-log"), Is.Empty);
    }

    [Test]
    public async Task ADraft_HasNoHistory()
    {
        var campId = await _organizer.CreateOpenCampAsync();
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.CreateFilledDraftAsync(campId);

        await CampFlow.EnsureAsync(await PutGuardianPhoneAsync(parent, applicationId, "777999888"), HttpStatusCode.OK, "draft guardian");

        Assert.That(await GetAsync<List<ApplicationChangeLogItemResponse>>(parent, $"/api/applications/{applicationId}/change-log"), Is.Empty);
    }

    [Test]
    public async Task AfterTheDeadline_TheParentCannotChangeTheContact_AndTheErrorSaysWhy()
    {
        var (parent, campId, applicationId) = await ApprovedApplicationAsync();
        await SetDeadlineAsync(campId, DateTime.UtcNow.Date.AddDays(-1));

        var response = await PutGuardianPhoneAsync(parent, applicationId, "777999888");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await response.ErrorAsync(), Is.EqualTo(ParentEditWindow.DeadlinePassedError));
        var state = await GetAsync<ApplicationEditStateResponse>(parent, $"/api/applications/{applicationId}/edit-state");
        Assert.That(state.Mode, Is.EqualTo(ApplicationEditMode.Closed));
        Assert.That(state.ClosedReason, Is.EqualTo(ParentEditWindow.DeadlinePassedError));
    }

    [Test]
    public async Task TheDeadlineIsTheWholeDay_SoADeadlineOfTodayStillOpens()
    {
        var (parent, campId, applicationId) = await ApprovedApplicationAsync();
        await SetDeadlineAsync(campId, PragueTime.ToPragueDate(DateTime.UtcNow));

        var response = await PutGuardianPhoneAsync(parent, applicationId, "777999888");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
    }

    [Test]
    public async Task TheEditState_SaysWhatTheParentMayChangeNow()
    {
        var (parent, campId, applicationId) = await ApprovedApplicationAsync();

        var state = await GetAsync<ApplicationEditStateResponse>(parent, $"/api/applications/{applicationId}/edit-state");
        var deadline = await GetAsync<ParentEditDeadlineResponse>(_organizer, $"/api/camps/{campId}/parent-edit-deadline");

        Assert.Multiple(() =>
        {
            Assert.That(state.Mode, Is.EqualTo(ApplicationEditMode.AfterSubmit));
            Assert.That(state.Deadline, Is.EqualTo(deadline.EffectiveDeadline));
            Assert.That(state.ChildIsMinor, Is.True);
            Assert.That(deadline.IsDefault, Is.True);
            Assert.That(deadline.EffectiveDeadline.Date, Is.EqualTo(DateTime.UtcNow.Date.AddMonths(3).AddDays(-3)));
        });
    }

    [Test]
    public async Task TheEditState_IsNotGivenToAnotherParentOrAnotherOrganizer()
    {
        var (_, _, applicationId) = await ApprovedApplicationAsync();
        var strangerParent = await _factory.RegisterParentAsync();
        var strangerOrganizer = await _factory.RegisterReadyOrganizerAsync();

        foreach (var stranger in new[] { strangerParent, strangerOrganizer })
        {
            foreach (var url in new[] { $"/api/applications/{applicationId}/edit-state", $"/api/applications/{applicationId}/change-log" })
            {
                var response = await stranger.Client.GetAsync(url);
                Assert.That(response.StatusCode, Is.AnyOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound), $"{stranger.Role} {url}");
            }
        }
    }

    [Test]
    public async Task TheCore_ChangesOnlyByARequest_SoAParentCannotWriteTheNameOfASentApplication()
    {
        var (parent, _, applicationId) = await ApprovedApplicationAsync();

        var response = await parent.Client.PutAsJsonAsync($"/api/applications/{applicationId}/child", new UpsertChildInfoRequest
        {
            FirstName = "Jiný",
            LastName = "Testovací",
            Nationality = "CZ",
            BirthNumber = CampFlow.ValidBirthNumber,
            Gender = Gender.Male,
            HealthInsuranceCompanyOther = "VZP",
        });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await response.ErrorAsync(), Is.EqualTo(ChildInfoService.CoreByRequestError));
    }

    [Test]
    public async Task OnlyTheQuestionsTheOrganizerMarked_AreOpenAfterSubmit_AndTheHistoryKeepsASensitiveOneWithoutItsValue()
    {
        var campId = await _organizer.CreateOpenCampAsync();
        var plain = await CreateFieldAsync(campId, "Alergie na ořechy", editableAfterSubmit: true, sensitive: false);
        var sensitive = await CreateFieldAsync(campId, "Poznámka k léčbě", editableAfterSubmit: true, sensitive: true);
        var locked = await CreateFieldAsync(campId, "Velikost trička", editableAfterSubmit: false, sensitive: false);
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.SubmitNewApplicationAsync(campId);
        await CampFlow.EnsureAsync(await PutAnswerAsync(parent, applicationId, (plain, "ne")), HttpStatusCode.OK, "answer before approval");

        var refused = await PutAnswerAsync(parent, applicationId, (locked, "XL"));
        var changed = await PutAnswerAsync(parent, applicationId, (plain, "ano"), (sensitive, "SENSITIVE-ANSWER-1"));

        Assert.That(refused.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await refused.ErrorAsync(), Does.Contain("Velikost trička").And.Contain("po odeslání"));
        Assert.That(changed.StatusCode, Is.EqualTo(HttpStatusCode.OK), await changed.Content.ReadAsStringAsync());
        var log = await GetAsync<List<ApplicationChangeLogItemResponse>>(_organizer, $"/api/applications/{applicationId}/change-log");
        var plainRow = log.First(l => l.FieldLabel == "Alergie na ořechy");
        var sensitiveRow = log.Single(l => l.FieldLabel == "Poznámka k léčbě");
        Assert.Multiple(() =>
        {
            Assert.That(plainRow.OldValue, Is.EqualTo("ne"));
            Assert.That(plainRow.NewValue, Is.EqualTo("ano"));
            Assert.That(sensitiveRow.ValuesHidden, Is.True);
            Assert.That(sensitiveRow.OldValue, Is.Null);
            Assert.That(sensitiveRow.NewValue, Is.Null);
        });
        var stored = await _factory.WithDbAsync(db => db.ApplicationChangeLogs.Where(l => l.ApplicationId == applicationId).ToListAsync());
        Assert.That(stored.SelectMany(l => new[] { l.OldValue, l.NewValue, l.FieldLabel, l.FieldKey }).Where(v => v is not null), Has.None.Contains("SENSITIVE-ANSWER-1"));
    }

    [Test]
    public async Task AFileQuestion_CannotBeMarkedChangeableAfterSubmit()
    {
        var campId = await _organizer.CreateOpenCampAsync();

        var response = await _organizer.Client.PostAsJsonAsync($"/api/camps/{campId}/custom-fields", new CreateCustomFieldRequest
        {
            FieldType = CustomFieldType.File,
            Label = "Potvrzení",
            EditableAfterSubmit = true,
        });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task TheBirthNumberAndTheHealthText_NeverReachTheHistoryNorTheDatabaseRowsOfIt()
    {
        var campId = await _organizer.CreateOpenCampAsync();
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.SubmitNewApplicationAsync(campId);
        await CampFlow.EnsureAsync(await _organizer.SetStatusResponseAsync(applicationId, ApplicationStatus.PendingCompletion), HttpStatusCode.OK, "ask for completion");

        var response = await parent.Client.PutAsJsonAsync($"/api/applications/{applicationId}/child", new UpsertChildInfoRequest
        {
            FirstName = "Tomáš",
            LastName = "Testovací",
            Nationality = "SK",
            BirthNumber = "HIDDEN-NUMBER-TEXT-1",
            DateOfBirth = DateTime.UtcNow.Date.AddYears(-9),
            Gender = Gender.Male,
            HealthInsuranceCompanyOther = "HIDDEN-INSURER-1",
            HealthRestrictions = "HIDDEN-HEALTH-TEXT-1",
        });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        var log = await GetAsync<List<ApplicationChangeLogItemResponse>>(_organizer, $"/api/applications/{applicationId}/change-log");
        var body = System.Text.Json.JsonSerializer.Serialize(log);
        Assert.That(body, Does.Not.Contain("HIDDEN-").And.Not.Contain(CampFlow.ValidBirthNumber).And.Not.Contain(CampFlow.ValidBirthNumber.Replace("/", "")));
        Assert.That(log.Where(l => l.FieldLabel is "Rodné číslo" or "Zdravotní pojišťovna" or "Zdravotní omezení").Select(l => l.ValuesHidden), Is.All.True);
        Assert.That(log.Select(l => l.FieldLabel), Does.Contain("Rodné číslo").And.Contain("Zdravotní omezení"));
        var stored = await _factory.WithDbAsync(db => db.ApplicationChangeLogs.Where(l => l.ApplicationId == applicationId).ToListAsync());
        Assert.That(stored.SelectMany(l => new[] { l.OldValue, l.NewValue }).Where(v => v is not null), Has.None.Contains("HIDDEN-"));
    }

    [Test]
    public async Task TheDeadline_IsSetAndRestoredByItsOrganizerOnly_AndNotAfterTheEnd()
    {
        var campId = await _organizer.CreateOpenCampAsync();
        var day = DateTime.UtcNow.Date.AddMonths(2);

        var set = await _organizer.Client.PutAsJsonAsync($"/api/camps/{campId}/parent-edit-deadline", new UpdateParentEditDeadlineRequest { Deadline = day });
        var tooLate = await _organizer.Client.PutAsJsonAsync($"/api/camps/{campId}/parent-edit-deadline", new UpdateParentEditDeadlineRequest { Deadline = DateTime.UtcNow.Date.AddMonths(4) });
        var stranger = await _factory.RegisterReadyOrganizerAsync();
        var foreign = await stranger.Client.PutAsJsonAsync($"/api/camps/{campId}/parent-edit-deadline", new UpdateParentEditDeadlineRequest { Deadline = day });

        Assert.That(set.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var saved = await GetAsync<ParentEditDeadlineResponse>(_organizer, $"/api/camps/{campId}/parent-edit-deadline");
        Assert.That(saved.IsDefault, Is.False);
        Assert.That(saved.EffectiveDeadline.Date, Is.EqualTo(day));
        Assert.That(tooLate.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await tooLate.ErrorAsync(), Is.EqualTo(ApplicationEditService.DeadlineAfterEndError));
        Assert.That(foreign.StatusCode, Is.AnyOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound));

        await SetDeadlineAsync(campId, null);
        var restored = await GetAsync<ParentEditDeadlineResponse>(_organizer, $"/api/camps/{campId}/parent-edit-deadline");
        Assert.That(restored.IsDefault, Is.True);
    }

    [Test]
    public async Task TheOrganizerNotificationSetting_DefaultsToTheDigest_AndKeepsWhatIsSaved()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var url = $"/api/organizers/{organizer.OrganizerId}/mail-settings";

        var initial = await GetAsync<MailSettingsResponse>(organizer, url);
        var current = await GetAsync<MailSettingsResponse>(organizer, url);
        var save = await organizer.Client.PutAsJsonAsync(url, new UpdateMailSettingsRequest
        {
            Security = current.Security,
            ReplyMode = current.ReplyMode,
            ChangeNotification = ChangeNotificationMode.Immediate,
        });
        var afterSave = await GetAsync<MailSettingsResponse>(organizer, url);
        var otherSwitch = await organizer.Client.PutAsJsonAsync(url, new UpdateMailSettingsRequest
        {
            Security = current.Security,
            ReplyMode = current.ReplyMode,
            NotifyOnNewMail = false,
        });
        var afterOther = await GetAsync<MailSettingsResponse>(organizer, url);

        Assert.That(initial.ChangeNotification, Is.EqualTo(ChangeNotificationMode.Digest));
        Assert.That(save.StatusCode, Is.EqualTo(HttpStatusCode.OK), await save.Content.ReadAsStringAsync());
        Assert.That(afterSave.ChangeNotification, Is.EqualTo(ChangeNotificationMode.Immediate));
        Assert.That(otherSwitch.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(afterOther.ChangeNotification, Is.EqualTo(ChangeNotificationMode.Immediate), "a form that does not know the setting leaves it as it is");
    }

    private async Task<Guid> CreateFieldAsync(Guid campId, string label, bool editableAfterSubmit, bool sensitive)
    {
        var response = await _organizer.Client.PostAsJsonAsync($"/api/camps/{campId}/custom-fields", new CreateCustomFieldRequest
        {
            FieldType = CustomFieldType.ShortText,
            Label = label,
            EditableAfterSubmit = editableAfterSubmit,
            IsSensitive = sensitive,
        });
        await CampFlow.EnsureAsync(response, HttpStatusCode.Created, "custom field");
        return (await response.Content.ReadFromJsonAsync<CustomFieldResponse>())!.Id;
    }

    private static Task<HttpResponseMessage> PutAnswerAsync(ApiSession parent, Guid applicationId, params (Guid FieldId, string Value)[] answers) =>
        parent.Client.PutAsJsonAsync($"/api/applications/{applicationId}/custom-fields", new UpdateCustomFieldValuesRequest
        {
            Values = answers.Select(a => new CustomFieldValueItemRequest
            {
                CustomFieldId = a.FieldId,
                Value = System.Text.Json.JsonSerializer.SerializeToElement(a.Value),
            }).ToList(),
        });
}
