using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Services;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using UglyToad.PdfPig;

namespace Tabormat.Api.IntegrationTests;

/// <summary>
/// The modes of the built-in fields of an application over the real API and PostgreSQL: the data of 1.0.0 after the migration, the settings as jsonb, an event that asks for nothing from its creation
/// to the invoice and the PDF, an event that says nothing about the fields, and a change of the settings under applications already sent.
/// </summary>
public class ApplicationFieldSettingsTests
{
    private const string LastMigrationOf100 = "20261214085544_DropLegalTextDetails";

    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory();

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    // ===== The migration =====

    [Test]
    public async Task TheDataOfVersion100_SurvivesTheMigration_AndMeansTheSame()
    {
        await using var database = new IsolatedDatabase("field_settings_migration");
        var options = new DbContextOptionsBuilder<TabormatDbContext>().UseNpgsql(database.ConnectionString).Options;
        var (requiring, notRequiring, applicationId) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await using (var old = new TabormatDbContext(options))
        {
            await old.GetService<IMigrator>().MigrateAsync(LastMigrationOf100);
            // The rows as 1.0.0 wrote them: SQL, because the model of today has columns that schema lacks. The owner of the events and the parent are left out (the foreign keys are off for the insert).
            await old.Database.ExecuteSqlRawAsync("""
                BEGIN;
                SET LOCAL session_replication_role = replica;
                INSERT INTO "Camps" ("Id", "OrganizerId", "Name", "EventType", "StartDate", "EndDate", "Capacity", "Price", "Currency", "IsRegistrationOpen", "ShowCapacity", "AllowWaitlist", "WaitlistOfferDays",
                                     "RequireBirthNumber", "TermsEnabled", "SendDocumentReceivedEmail", "CreatedAt", "UpdatedAt", "InvoiceSeriesEnabled")
                SELECT id, {2}, 'Letní tábor', 'Camp', '2026-07-01Z', '2026-07-10Z', 30, 3000, 'CZK', true, true, true, 3, required, false, false, '2026-01-01Z', '2026-01-01Z', false
                FROM (VALUES ({0}, true), ({1}, false)) AS camps (id, required);
                INSERT INTO "Applications" ("Id", "CampId", "ParentId", "Status", "RejectedFromWaitlist", "CreatedAt", "UpdatedAt", "SubmittedAt")
                VALUES ({3}, {0}, {2}, 'Approved', false, '2026-02-01Z', '2026-02-01Z', '2026-02-01Z');
                INSERT INTO "ChildInfos" ("Id", "ApplicationId", "FirstName", "LastName", "DateOfBirth", "Nationality", "CreatedAt", "UpdatedAt")
                VALUES ({4}, {3}, 'Eliška', 'Testová', '2016-05-10Z', 'CZ', '2026-02-01Z', '2026-02-01Z');
                INSERT INTO "PrimaryGuardians" ("Id", "ApplicationId", "FirstName", "LastName", "Relationship", "Email", "Phone", "CreatedAt", "UpdatedAt")
                VALUES ({4}, {3}, 'Jana', 'Testová', 'Mother', 'jana@example.com', '777123456', '2026-02-01Z', '2026-02-01Z');
                INSERT INTO "SecondaryGuardians" ("Id", "ApplicationId", "FirstName", "CreatedAt", "UpdatedAt")
                VALUES ({4}, {3}, 'Petr', '2026-02-01Z', '2026-02-01Z');
                COMMIT;
                """, requiring, notRequiring, Guid.NewGuid(), applicationId, Guid.NewGuid());
        }

        await using var db = new TabormatDbContext(options);
        await db.Database.MigrateAsync();

        var camps = await db.Camps.AsNoTracking().ToDictionaryAsync(c => c.Id);
        var child = await db.ChildInfos.AsNoTracking().SingleAsync();
        var primary = await db.PrimaryGuardians.AsNoTracking().SingleAsync();
        var secondary = await db.SecondaryGuardians.AsNoTracking().SingleAsync();
        Assert.Multiple(() =>
        {
            Assert.That(camps.Values.Select(c => c.FieldSettings), Is.All.Null, "an event of 1.0.0 set nothing");
            Assert.That(camps[requiring].FieldModes().ToDictionary(), Is.EquivalentTo(ApplicationFieldModes.FromResponse(null).ToDictionary()));
            Assert.That(camps[notRequiring].FieldModes()[ApplicationFieldCatalog.ChildBirthNumber], Is.EqualTo(ApplicationFieldMode.Hidden));
            Assert.That(child.DateOfBirth, Is.EqualTo(new DateTime(2016, 5, 10, 0, 0, 0, DateTimeKind.Utc)));
            Assert.That(primary.Relationship, Is.EqualTo(Relationship.Mother));
            Assert.That((secondary.FirstName, secondary.Address), Is.EqualTo(("Petr", (string?)null)));
        });
    }

    // ===== The settings in the database =====

    private static Dictionary<string, ApplicationFieldMode> All(ApplicationFieldMode mode) =>
        ApplicationFieldCatalog.All.Where(f => !f.IsLocked).ToDictionary(f => f.Key, _ => mode);

    private Task<string?> StoredJsonAsync(Guid campId) =>
        _factory.WithDbAsync(db => db.Database.SqlQuery<string?>($"""SELECT "FieldSettings"::text AS "Value" FROM "Camps" WHERE "Id" = {campId}""").SingleAsync());

    private static async Task<JsonElement> DetailAsync(ApiSession session, Guid campId)
    {
        var response = await session.Client.GetAsync($"/api/camps/{campId}");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();
    }

    private static async Task<UpdateCampRequest> UpdateOfAsync(ApiSession organizer, Guid campId, Action<UpdateCampRequest>? configure = null)
    {
        var camp = (await organizer.Client.GetFromJsonAsync<CampDetailResponse>($"/api/camps/{campId}"))!;
        var request = new UpdateCampRequest
        {
            Name = camp.Name, StartDate = camp.StartDate, EndDate = camp.EndDate, Capacity = camp.Capacity, Price = camp.Price, Currency = camp.Currency, RequireBirthNumber = camp.RequireBirthNumber,
        };
        configure?.Invoke(request);
        return request;
    }

    private static async Task UpdateAsync(ApiSession organizer, Guid campId, Action<UpdateCampRequest>? configure = null) =>
        await CampFlow.EnsureAsync(await organizer.Client.PutAsJsonAsync($"/api/camps/{campId}", await UpdateOfAsync(organizer, campId, configure)), HttpStatusCode.OK, "update camp");

    [Test]
    public async Task TheSettings_AreTextInJsonb_TheAnswersHaveEveryKey_AndAnUpdateThatSaysNothingKeepsThem()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var silent = await organizer.CreateCampAsync();
        var campId = await organizer.CreateCampAsync(c => c.FieldSettings = new()
        {
            [ApplicationFieldCatalog.ChildGender] = ApplicationFieldMode.Hidden, [ApplicationFieldCatalog.ChildBirthNumber] = ApplicationFieldMode.Optional,
        });

        Assert.That(await StoredJsonAsync(silent), Is.Null, "an event that sets nothing stores nothing");
        var stored = JsonDocument.Parse((await StoredJsonAsync(campId))!).RootElement;
        Assert.That(stored.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()),
            Is.EquivalentTo(new Dictionary<string, string?> { ["child.gender"] = "Hidden", ["child.birthNumber"] = "Optional" }));

        var settings = (await DetailAsync(organizer, campId)).GetProperty("fieldSettings");
        Assert.That(settings.EnumerateObject().Select(p => p.Name), Is.EquivalentTo(ApplicationFieldCatalog.All.Select(f => f.Key)));
        Assert.That((settings.GetProperty("child.gender").GetString(), settings.GetProperty("guardian1").GetString()), Is.EqualTo(("Hidden", "Required")));

        var before = await StoredJsonAsync(campId);
        await UpdateAsync(organizer, campId);
        Assert.That(await StoredJsonAsync(campId), Is.EqualTo(before));

        await UpdateAsync(organizer, campId, r => r.FieldSettings = new() { [ApplicationFieldCatalog.ChildGender] = ApplicationFieldMode.Required });
        var after = (await DetailAsync(organizer, campId)).GetProperty("fieldSettings");
        Assert.That((after.GetProperty("child.gender").GetString(), after.GetProperty("child.birthNumber").GetString()), Is.EqualTo(("Required", "Optional")), "one key changed, the other stayed");
    }

    [Test]
    public async Task ANewEvent_WithAWrongQuestion_LeavesNoEventBehind_AndWithGoodOnesHasThem()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        CreateCampRequest Request(string name, params CreateCustomFieldRequest[] questions) => new()
        {
            Name = name, StartDate = DateTime.UtcNow.Date.AddMonths(3), EndDate = DateTime.UtcNow.Date.AddMonths(3).AddDays(7), Capacity = 30, Price = 0m, CustomFields = [.. questions],
        };
        var swimmer = new CreateCustomFieldRequest { Label = "Umí plavat", FieldType = CustomFieldType.Checkbox };
        var (good, bad) = ($"IT dobrá {Guid.NewGuid():N}", $"IT špatná {Guid.NewGuid():N}");

        var refused = await organizer.Client.PostAsJsonAsync("/api/camps", Request(bad, swimmer, new CreateCustomFieldRequest { Label = "Tričko", FieldType = CustomFieldType.Select }));
        var created = await organizer.Client.PostAsJsonAsync("/api/camps", Request(good, swimmer, new CreateCustomFieldRequest { Label = "Přezdívka", FieldType = CustomFieldType.ShortText, IsRequired = true }));

        Assert.That(refused.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await refused.ErrorAsync(), Does.StartWith("Vlastní pole „Tričko“: "));
        Assert.That(await _factory.WithDbAsync(db => db.Camps.AnyAsync(c => c.Name == bad)), Is.False);
        await CampFlow.EnsureAsync(created, HttpStatusCode.Created, "create camp with questions");
        var campId = (await created.Content.ReadFromJsonAsync<CreateCampResponse>())!.CampId;
        var questions = await organizer.Client.GetFromJsonAsync<List<CustomFieldResponse>>($"/api/camps/{campId}/custom-fields");
        Assert.That(questions!.OrderBy(q => q.SortOrder).Select(q => (q.Label, q.IsRequired)), Is.EqualTo(new[] { ("Umí plavat", false), ("Přezdívka", true) }));
    }

    // ===== An event that asks for nothing =====

    private static string PdfText(byte[] pdf)
    {
        using var document = PdfDocument.Open(pdf);
        return string.Join(' ', document.GetPages().SelectMany(page => page.GetWords()).Select(word => word.Text));
    }

    /// <summary>What a missing name, date or guardian leaves behind when a text forgets about it.</summary>
    private static void AssertNoHoles(string text, string what) =>
        Assert.That(text, Does.Not.Match(@"\.\s?(0001|1900)\b").And.Not.Contain("„ “").And.Not.Contain("„“").And.Not.Contain(", ,").And.Not.Contain(",,").And.Not.Contain(" ,").And.Not.Contain("()")
            .And.Not.Contain("{{").And.Not.Contain("ákonný zástupce").And.Not.Contain("ákonného zástupce"), what);

    private static async Task<byte[]> BytesAsync(ApiSession session, string url)
    {
        var response = await session.Client.GetAsync(url);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), $"{url}: {response.StatusCode}");
        return await response.Content.ReadAsByteArrayAsync();
    }

    [Test]
    public async Task AnEventThatHidesEverything_GoesFromTheApplicationToTheInvoice_OnTheNameOfTheChildAndTheEmailOfTheAccount()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        await _factory.CompleteBillingAsync(organizer);
        var campId = await organizer.CreateOpenCampAsync(c => c.FieldSettings = All(ApplicationFieldMode.Hidden));
        var parent = await _factory.RegisterParentAsync();

        // The application: the two names, the consents, and nothing about a guardian.
        var applicationId = await parent.CreateDraftAsync(campId);
        await CampFlow.EnsureAsync(await parent.Client.PutAsJsonAsync($"/api/applications/{applicationId}/child", new { firstName = "Eliška", lastName = "Malá" }), HttpStatusCode.OK, "child");
        await parent.PutConsentsAsync(applicationId);
        await CampFlow.EnsureAsync(await parent.SubmitResponseAsync(applicationId), HttpStatusCode.OK, "submit");
        await CampFlow.EnsureAsync(await organizer.SetStatusResponseAsync(applicationId, ApplicationStatus.Approved), HttpStatusCode.OK, "approve");

        await _factory.WithDbAsync(async db =>
        {
            var child = await db.ChildInfos.AsNoTracking().SingleAsync(c => c.ApplicationId == applicationId);
            Assert.That((child.DateOfBirth, child.Gender, child.Nationality, child.BirthNumber), Is.EqualTo(((DateTime?)null, (Gender?)null, "CZ", (string?)null)));
            Assert.That(await db.PrimaryGuardians.AnyAsync(g => g.ApplicationId == applicationId) || await db.SecondaryGuardians.AnyAsync(g => g.ApplicationId == applicationId), Is.False);
        });

        // The invoice and its e-mail.
        var invoice = await organizer.GenerateInvoiceAsync(applicationId);
        await organizer.SendInvoiceAsync(invoice.InvoiceId);
        var invoiceText = PdfText(await BytesAsync(organizer, $"/api/invoices/{invoice.InvoiceId}/file"));
        Assert.That(invoiceText, Does.Contain("Eliška Malá"));
        Assert.That(invoiceText.Replace(" ", string.Empty), Does.Contain(parent.Email), "the long address is wrapped in the PDF");
        AssertNoHoles(invoiceText, "the invoice");

        // The application as a PDF.
        var form = PdfText(await BytesAsync(organizer, $"/api/applications/{applicationId}/print-form"));
        Assert.That(form, Does.Contain("Eliška Malá"));
        Assert.That(form.Replace(" ", string.Empty), Does.Contain(parent.Email));
        AssertNoHoles(form, "the printed application");
        Assert.That(form, Does.Not.Contain("Datum narození").And.Not.Contain("Státní občanství").And.Not.Contain("Pohlaví").And.Not.Contain("pojišťovna").And.Not.Contain("Telefon:"));

        // The lists, the table and the sheet for the entrance.
        var participant = (await organizer.Client.GetFromJsonAsync<PaginatedResponse<ParticipantListItemResponse>>($"/api/camps/{campId}/participants"))!.Items.Single();
        Assert.That((participant.Age, participant.Gender, participant.ParentEmail, participant.ParentPhone), Is.EqualTo(((int?)null, (Gender?)null, (string?)parent.Email, (string?)null)));
        var csv = Encoding.UTF8.GetString(await BytesAsync(organizer, $"/api/camps/{campId}/participants/export"));
        Assert.That(csv, Does.Contain("Eliška;Malá").And.Contain("E-mail účtu").And.Contain(parent.Email));
        Assert.That(csv, Does.Not.Contain("Datum narození").And.Not.Contain("Věk").And.Not.Contain("Pohlaví").And.Not.Contain("Rodné číslo").And.Not.Contain("zástupce"));
        Assert.That(await BytesAsync(organizer, $"/api/camps/{campId}/participants/export-excel"), Is.Not.Empty);
        AssertNoHoles(PdfText(await BytesAsync(organizer, $"/api/camps/{campId}/check-in/pdf")), "the entrance sheet");
        Assert.That((await DetailAsync(organizer, campId)).GetProperty("genderBreakdown").ValueKind, Is.EqualTo(JsonValueKind.Null));

        // The parent's side: no age to show, no consent to a departure alone, which is asked for by the age.
        var detail = (await parent.Client.GetFromJsonAsync<ApplicationDetailResponse>($"/api/applications/{applicationId}"))!;
        Assert.That((detail.ChildSummary!.FirstName, detail.ChildSummary.Age), Is.EqualTo(("Eliška", (int?)null)));
        Assert.That((await parent.Client.GetFromJsonAsync<ApplicationLogisticsResponse>($"/api/applications/{applicationId}/logistics"))!.ChildIsMinor, Is.Null);

        // A bulk e-mail with the greeting by name, and everything that was sent on the way.
        var preview = await organizer.Client.PostAsJsonAsync($"/api/camps/{campId}/participants/bulk-email/preview", new BulkEmailPreviewRequest
        {
            ApplicationId = applicationId, Subject = "{{childName}}", Body = "Dobrý den, {{guardianName}},\n\n{{childName}} jede.\n{{missingItems}}",
        });
        Assert.That((await preview.Content.ReadFromJsonAsync<BulkEmailPreviewResponse>())!.Body, Does.StartWith("Dobrý den,\n\nEliška Malá jede."));
        await organizer.CreateRequiredDocumentAsync(campId, submissionRequired: true);
        await CampFlow.EnsureAsync(await organizer.Client.PostAsJsonAsync($"/api/camps/{campId}/participants/missing-documents-reminder", new MissingDocumentsReminderRequest()), HttpStatusCode.Accepted, "reminder");
        var emails = _factory.EmailQueue.EmailsTo(parent.Email).ToList();
        Assert.That(emails.Select(e => e.TemplateCode), Is.SupersetOf(new[] { "application_confirmed", "application_approved", "invoice_sent", "document_missing_reminder" }));
        foreach (var email in emails)
        {
            AssertNoHoles($"{email.Subject}\n{WebUtility.HtmlDecode(Regex.Replace(email.Body, "<[^>]+>", string.Empty))}", email.TemplateCode);
        }
    }

    // ===== An event that says nothing =====

    [Test]
    public async Task AnEventWithoutSettings_TakesAndRefusesWhatVersion100Did()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.CreateDraftAsync(campId);

        async Task<string?> PutAsync(string part, object body)
        {
            var response = await parent.Client.PutAsJsonAsync($"/api/applications/{applicationId}/{part}", body);
            return response.IsSuccessStatusCode ? null : await response.ErrorAsync();
        }

        // Refused then and now.
        Assert.That(await PutAsync("child", new { firstName = "Eliška", lastName = "Malá", nationality = "CZ", healthInsuranceCompanyOther = "VZP" }), Does.Contain("rodné číslo"));
        Assert.That(await PutAsync("child", new { firstName = "Eliška", lastName = "Malá", nationality = "SK", healthInsuranceCompanyOther = "Union" }), Does.Contain("Datum narození"));
        Assert.That(await PutAsync("child", new { firstName = "Eliška", lastName = "Malá", nationality = "CZ", birthNumber = CampFlow.ValidBirthNumber }), Does.Contain("pojišťovn"));
        Assert.That(await PutAsync("guardians", new { primaryGuardian = new { firstName = "", lastName = "", email = parent.Email, relationship = "Mother" } }), Is.Not.Null);

        // What only the wizard of 1.0.0 refused, the server does now as well.
        Assert.That(await PutAsync("child", new { firstName = "Eliška", lastName = "Malá", nationality = "CZ", birthNumber = CampFlow.ValidBirthNumber, healthInsuranceCompanyOther = "VZP" }),
            Is.EqualTo("Pohlaví dítěte je povinné."));
        Assert.That(await PutAsync("guardians", new { primaryGuardian = new { firstName = "Jana", lastName = "Malá", email = parent.Email, relationship = "Mother", phone = "" } }),
            Is.EqualTo("Telefon zákonného zástupce je povinný."));

        Assert.That(await PutAsync("guardians", new
        {
            primaryGuardian = new { firstName = "Jana", lastName = "Malá", email = parent.Email, relationship = "Mother", phone = "777123456" },
            secondaryGuardian = new { phone = "777333444" },
        }), Is.EqualTo("E-mail druhého zákonného zástupce je povinný."));

        // The least a parent could send from it: no second guardian, no address, no note.
        Assert.That(await PutAsync("child", new { firstName = "Eliška", lastName = "Malá", nationality = "CZ", gender = "Female", birthNumber = CampFlow.ValidBirthNumber, healthInsuranceCompanyOther = "VZP" }), Is.Null);
        Assert.That(await PutAsync("guardians", new
        {
            primaryGuardian = new { firstName = "Jana", lastName = "Malá", email = parent.Email, relationship = "Mother", phone = "777123456" },
        }), Is.Null);
        await parent.PutConsentsAsync(applicationId);
        await CampFlow.EnsureAsync(await parent.SubmitResponseAsync(applicationId), HttpStatusCode.OK, "submit");
    }

    // The other event of 1.0.0: its organizer switched the birth number off with the only switch there was and set nothing else.
    [Test]
    public async Task AnEventOfVersion100WithoutTheBirthNumber_TakesTheDateFromTheForm_AndKeepsNoNumber()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        await _factory.WithDbAsync(db => db.Camps.Where(c => c.Id == campId)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.RequireBirthNumber, false).SetProperty(c => c.FieldSettings, (Dictionary<string, string>?)null)));
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.CreateDraftAsync(campId);
        var dateOfBirth = new DateTime(2015, 3, 4, 0, 0, 0, DateTimeKind.Utc);

        var saved = await parent.Client.PutAsJsonAsync($"/api/applications/{applicationId}/child",
            new { firstName = "Eliška", lastName = "Malá", nationality = "CZ", dateOfBirth, birthNumber = CampFlow.ValidBirthNumber, healthInsuranceCompanyOther = "VZP", gender = "Female" });
        await CampFlow.EnsureAsync(saved, HttpStatusCode.OK, "child");
        await CampFlow.EnsureAsync(await parent.Client.PutAsJsonAsync($"/api/applications/{applicationId}/guardians",
            new { primaryGuardian = new { firstName = "Jana", lastName = "Malá", email = parent.Email, relationship = "Mother", phone = "777123456" } }), HttpStatusCode.OK, "guardians");
        await parent.PutConsentsAsync(applicationId);
        await CampFlow.EnsureAsync(await parent.SubmitResponseAsync(applicationId), HttpStatusCode.OK, "submit");

        var child = await _factory.WithDbAsync(db => db.ChildInfos.AsNoTracking().SingleAsync(c => c.ApplicationId == applicationId));
        Assert.That((child.DateOfBirth, child.BirthNumber), Is.EqualTo(((DateTime?)dateOfBirth, (string?)null)));
    }

    // An application that came through the API of 1.0.0 without the three fields only its wizard asked for.
    [Test]
    public async Task AnOlderApplicationWithoutTheGenderTheRelationshipAndThePhone_GoesOn_AndOnlyADraftIsAskedForThem()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        await _factory.CompleteBillingAsync(organizer);
        var campId = await organizer.CreateOpenCampAsync();
        var parent = await _factory.RegisterParentAsync();
        var sent = await parent.SubmitNewApplicationAsync(campId);
        var draft = await parent.CreateFilledDraftAsync(campId, "Anežka");
        await _factory.WithDbAsync(async db =>
        {
            await db.ChildInfos.Where(c => c.ApplicationId == sent || c.ApplicationId == draft).ExecuteUpdateAsync(s => s.SetProperty(c => c.Gender, (Gender?)null));
            await db.PrimaryGuardians.Where(g => g.ApplicationId == sent || g.ApplicationId == draft)
                .ExecuteUpdateAsync(s => s.SetProperty(g => g.Relationship, (Relationship?)null).SetProperty(g => g.Phone, string.Empty));
        });

        // The parent changes the address, the organizer approves and bills: nobody asks for what was never asked for.
        await CampFlow.EnsureAsync(await parent.Client.PutAsJsonAsync($"/api/applications/{sent}/guardians",
            new { primaryGuardian = new { firstName = "Jana", lastName = "Testovací", email = parent.Email, phone = "", address = "Lipová 2, Tábor" } }), HttpStatusCode.OK, "guardians of the sent one");
        await CampFlow.EnsureAsync(await organizer.SetStatusResponseAsync(sent, ApplicationStatus.Approved), HttpStatusCode.OK, "approve");
        Assert.That((await organizer.GenerateInvoiceAsync(sent)).InvoiceId, Is.Not.EqualTo(Guid.Empty));
        Assert.That(PdfText(await BytesAsync(organizer, $"/api/applications/{sent}/print-form")), Does.Contain("Lipová 2, Tábor"));

        var refused = await parent.SubmitResponseAsync(draft);
        Assert.That((refused.StatusCode, await refused.ErrorAsync()), Is.EqualTo((HttpStatusCode.BadRequest,
            (string?)"Pohlaví dítěte je povinné. Vztah zákonného zástupce k dítěti je povinný. Telefon zákonného zástupce je povinný.")));
    }

    // ===== A change under applications already sent =====

    [Test]
    public async Task HidingFieldsLater_KeepsTheDataOfSentApplications_AndShowsThemToTheOrganizer()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var parent = await _factory.RegisterParentAsync();
        var older = await parent.SubmitNewApplicationAsync(campId);

        await UpdateAsync(organizer, campId, r => r.FieldSettings = All(ApplicationFieldMode.Hidden));
        var newer = await parent.CreateDraftAsync(campId);
        await CampFlow.EnsureAsync(await parent.Client.PutAsJsonAsync($"/api/applications/{newer}/child", new { firstName = "Anežka", lastName = "Malá", dateOfBirth = "2015-01-01T00:00:00Z", gender = "Female" }), HttpStatusCode.OK, "child");
        await parent.PutConsentsAsync(newer);
        await CampFlow.EnsureAsync(await parent.SubmitResponseAsync(newer), HttpStatusCode.OK, "submit");

        var guardians = (await organizer.Client.GetFromJsonAsync<GetGuardiansResponse>($"/api/applications/{older}/guardians"))!;
        var child = (await organizer.Client.GetFromJsonAsync<GetChildInfoResponse>($"/api/applications/{older}/child"))!;
        Assert.Multiple(() =>
        {
            Assert.That((guardians.PrimaryGuardian!.FirstName, guardians.PrimaryGuardian.Phone), Is.EqualTo(("Jana", "777123456")));
            Assert.That((child.Gender, child.DateOfBirth?.Date), Is.EqualTo(((Gender?)Gender.Male, (DateTime?)new DateTime(2014, 5, 10))));
            Assert.That(child.BirthNumber, Is.Null, "the organizer reads a birth number only at an event that asks for it");
        });
        Assert.That(await _factory.WithDbAsync(db => db.ChildInfos.Where(c => c.ApplicationId == older).Select(c => c.BirthNumber).SingleAsync()), Is.Not.Null, "hiding deletes nothing");

        // The child without a date of birth is last whichever way the table is sorted, and no filter of the age finds it.
        foreach (var direction in new[] { "asc", "desc" })
        {
            var sorted = (await organizer.Client.GetFromJsonAsync<PaginatedResponse<ParticipantListItemResponse>>($"/api/camps/{campId}/participants?sortBy=age&sortDirection={direction}"))!;
            Assert.That(sorted.Items.Select(i => i.ApplicationId), Is.EqualTo(new[] { older, newer }), direction);
        }

        var filtered = (await organizer.Client.GetFromJsonAsync<PaginatedResponse<ParticipantListItemResponse>>($"/api/camps/{campId}/participants?minAge=0&maxAge=99"))!;
        Assert.That(filtered.Items.Select(i => i.ApplicationId), Is.EqualTo(new[] { older }));
    }

    [Test]
    public async Task RequiringAFieldLater_IsAskedForOnlyWhenTheApplicationIsReturnedForCompletion()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.SubmitNewApplicationAsync(campId);

        await UpdateAsync(organizer, campId, r => r.FieldSettings = new() { [ApplicationFieldCatalog.SecondaryGuardian] = ApplicationFieldMode.Required });

        Assert.That(await _factory.WithDbAsync(db => db.Applications.Where(a => a.Id == applicationId).Select(a => a.Status).SingleAsync()), Is.EqualTo(ApplicationStatus.New), "a sent application stays as it was sent");
        var asked = await organizer.Client.PatchAsJsonAsync($"/api/applications/{applicationId}/status", new UpdateApplicationStatusRequest { NewStatus = ApplicationStatus.PendingCompletion, CompletionMessage = "Doplňte prosím." });
        await CampFlow.EnsureAsync(asked, HttpStatusCode.OK, "request completion");
        var refused = await parent.SubmitResponseAsync(applicationId);
        Assert.That((refused.StatusCode, await refused.ErrorAsync()), Is.EqualTo((HttpStatusCode.BadRequest,
            (string?)"Jméno, příjmení a vztah druhého zákonného zástupce k dítěti jsou povinné. Telefon druhého zákonného zástupce je povinný. E-mail druhého zákonného zástupce je povinný.")));

        await CampFlow.EnsureAsync(await parent.Client.PutAsJsonAsync($"/api/applications/{applicationId}/guardians", new
        {
            primaryGuardian = new { firstName = "Jana", lastName = "Testovací", relationship = "Mother", email = parent.Email, phone = "777123456" },
            secondaryGuardian = new { firstName = "Petr", lastName = "Testovací", relationship = "Father", phone = "777333444", email = "petr@rodic.test", address = "Lipová 2, Tábor" },
        }), HttpStatusCode.OK, "guardians");
        await CampFlow.EnsureAsync(await parent.SubmitResponseAsync(applicationId), HttpStatusCode.OK, "submit again");

        // The address of the second guardian used to be collected and thrown away.
        var guardians = (await organizer.Client.GetFromJsonAsync<GetGuardiansResponse>($"/api/applications/{applicationId}/guardians"))!;
        Assert.That(guardians.SecondaryGuardian!.Address, Is.EqualTo("Lipová 2, Tábor"));
        Assert.That(PdfText(await BytesAsync(organizer, $"/api/applications/{applicationId}/print-form")), Does.Contain("Lipová 2, Tábor"));
    }
}
