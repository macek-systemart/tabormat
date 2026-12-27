using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Authz;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// The kinds of proposals that return what D-120 and D-121 took out of the tools (D-123): for every kind the tool saves a proposal and <b>changes nothing</b>, the organizer reads the difference, and the
/// click "Použít" (a JWT, the REST service) makes the change. The mechanism (once, the target that changed, the other tenant, the token) is pinned by <see cref="McpProposalTests"/>; here each kind
/// proves it reads the present state of its target, lays the proposal over it and writes through its own service.
/// </summary>
[TestFixture]
public class McpProposalKindsTests
{
    private McpReadWorld _world = null!;

    [OneTimeSetUp]
    public async Task SetUp() => _world = await McpReadWorld.BuildAsync(new Dictionary<string, string?>
    {
        ["Mcp:ReadPermitLimit"] = "1000",
        ["Mcp:WritePermitLimit"] = "1000",
    });

    [OneTimeTearDown]
    public void TearDown() => _world.Dispose();

    private HttpClient Organizer => _world.SessionOf(Actor.OrganizerA).Client;

    private static string Marker() => McpTestText.Unique("MARKER")[..17];

    private async Task<Guid> ProposeAsync(string tool, object arguments)
    {
        var reply = await _world.CallAsync(Actor.OrganizerA, tool, arguments);
        Assert.That(McpReadWorld.IsError(reply), Is.False, reply.Body);
        return McpReadWorld.StructuredOf(reply)!["proposalId"]!.GetValue<Guid>();
    }

    private async Task<McpProposalResponse> GetAsync(Guid id) => (await Organizer.GetFromJsonAsync<McpProposalResponse>($"/api/mcp/proposals/{id}"))!;

    private async Task<ApplyMcpProposalResponse> ApplyAsync(Guid id)
    {
        var response = await Organizer.PostAsJsonAsync($"/api/mcp/proposals/{id}/apply", new ApplyMcpProposalRequest());
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<ApplyMcpProposalResponse>())!;
    }

    private Task<CampDetailResponse> CampAsync(Guid? id = null) => Organizer.GetFromJsonAsync<CampDetailResponse>($"/api/camps/{id ?? _world.CampId}")!;

    private Task<List<CustomFieldResponse>> FieldsAsync() => Organizer.GetFromJsonAsync<List<CustomFieldResponse>>($"/api/camps/{_world.CampId}/custom-fields")!;

    private Task<List<RequiredDocumentResponse>> DocumentsAsync() => Organizer.GetFromJsonAsync<List<RequiredDocumentResponse>>($"/api/camps/{_world.CampId}/required-documents")!;

    [Test]
    public async Task AnEventChange_ChangesNothingUntilTheClick_AndThenOnlyWhatItSets()
    {
        var before = await CampAsync();
        var marker = Marker();

        var id = await ProposeAsync("propose_event_change", new { campId = _world.CampId, description = $"Popis {marker}", price = 1234.5m, startDate = "2031-02-03", endDate = "2031-02-10" });

        var untouched = await CampAsync();
        var shown = await GetAsync(id);
        Assert.Multiple(() =>
        {
            Assert.That(untouched.Description, Is.EqualTo(before.Description), "the proposal changed nothing");
            Assert.That(untouched.Price, Is.EqualTo(before.Price));
            Assert.That(shown.Kind, Is.EqualTo("camp_update"));
            Assert.That(shown.Changes.Select(c => c.Field), Is.EquivalentTo(new[] { "description", "price", "startDate", "endDate" }));
            Assert.That(shown.Changes.Single(c => c.Field == "startDate").After, Is.EqualTo("3. 2. 2031"), "a date is shown as a Czech date");
            Assert.That(shown.Changes.Single(c => c.Field == "price").After, Is.EqualTo("1234,5"), "a number with a decimal comma");
            Assert.That(shown.Changes.Single(c => c.Field == "description").Before, Is.EqualTo(before.Description));
        });

        await ApplyAsync(id);

        var after = await CampAsync();
        Assert.Multiple(() =>
        {
            Assert.That(after.Description, Is.EqualTo($"Popis {marker}"));
            Assert.That(after.Price, Is.EqualTo(1234.5m));
            Assert.That(after.StartDate.Date, Is.EqualTo(new DateTime(2031, 2, 3)));
            Assert.That(after.Name, Is.EqualTo(before.Name), "what the proposal did not set is as it was");
            Assert.That(after.Capacity, Is.EqualTo(before.Capacity));
            Assert.That(after.TermsEnabled, Is.EqualTo(before.TermsEnabled));
        });
    }

    [Test]
    public async Task AProposalPreservesOptionalTermsAndCustomRevisionsUnlessExplicitlyChanged()
    {
        var owner = _world.SessionOf(Actor.OrganizerA);
        var response = await Organizer.PostAsJsonAsync($"/api/organizers/{owner.OrganizerId}/consent-library", new CreateConsentRevisionRequest
        {
            Name = "Storno", Description = "Souhlasím se stornem.", Text = "Ukázkové storno podmínky.",
        });
        var revision = (await response.Content.ReadFromJsonAsync<ConsentRevisionResponse>())!;
        var campId = await owner.CreateCampAsync(c =>
        {
            c.TermsText = "Ukázkové podmínky.";
            c.ConsentSettings = new() { DataProcessing = ApplicationFieldMode.Hidden, Terms = ApplicationFieldMode.Optional,
                Custom = [new(revision.RevisionId, ApplicationFieldMode.Required)] };
        });
        await ApplyAsync(await ProposeAsync("propose_event_change", new { campId, description = $"Popis {Marker()}" }));
        var kept = await CampAsync(campId);
        Assert.That(kept.TermsText, Is.EqualTo("Ukázkové podmínky."));
        Assert.That(kept.ConsentSettings.Terms, Is.EqualTo(ApplicationFieldMode.Optional));
        await ApplyAsync(await ProposeAsync("propose_event_change", new { campId, termsText = "Nové ukázkové podmínky." }));
        var changed = await CampAsync(campId);
        Assert.That(changed.TermsText, Is.EqualTo("Nové ukázkové podmínky."));
        Assert.That(changed.ConsentSettings.Terms, Is.EqualTo(ApplicationFieldMode.Optional));
        Assert.That(changed.ConsentSettings.DataProcessing, Is.EqualTo(ApplicationFieldMode.Hidden));
        Assert.That(changed.ConsentSettings.Custom!.Single(), Is.EqualTo(new CampCustomConsent(revision.RevisionId, ApplicationFieldMode.Required)));
    }

    [Test]
    public async Task ANewEvent_IsMadeOnlyByTheClick()
    {
        var name = $"Návrh {Marker()}";
        var campsBefore = await _world.WithDbAsync(db => db.Camps.CountAsync());

        var id = await ProposeAsync("propose_new_event", new { name, startDate = "2031-07-01", endDate = "2031-07-10", capacity = 25, price = 2500m });

        var shown = await GetAsync(id);
        Assert.Multiple(async () =>
        {
            Assert.That(await _world.WithDbAsync(db => db.Camps.CountAsync()), Is.EqualTo(campsBefore), "no event was made");
            Assert.That(shown.Kind, Is.EqualTo("camp_create"));
            Assert.That(shown.TargetId, Is.Null);
            Assert.That(shown.Changes.Select(c => c.Before), Is.All.Null, "a new thing has no before");
        });

        var applied = await ApplyAsync(id);

        Assert.That(applied.CreatedId, Is.Not.Null);
        var made = await CampAsync(applied.CreatedId);
        Assert.Multiple(() =>
        {
            Assert.That(made.Name, Is.EqualTo(name));
            Assert.That(made.Capacity, Is.EqualTo(25));
            Assert.That(applied.Link, Is.EqualTo($"/organizer/camps/{applied.CreatedId}/edit"));
        });
    }

    // C8 of the independent review of W7: the type of the event, the switches (the birth number is only "require it", never data), the capacity display, the terms and their text, and emptying a value
    // were taken from the assistant by M3 and must come back as a proposal that a person confirms.
    private async Task<Guid> MadeEventAsync(object arguments)
    {
        var made = await ApplyAsync(await ProposeAsync("propose_new_event", arguments));
        Assert.That(made.CreatedId, Is.Not.Null);
        return made.CreatedId!.Value;
    }

    [Test]
    public async Task ANewEventOfAnotherTypeWithItsSwitchesAndTerms_IsMadeOnlyByTheClick()
    {
        var name = $"Návrh {Marker()}";
        var campsBefore = await _world.WithDbAsync(db => db.Camps.CountAsync());

        var id = await ProposeAsync("propose_new_event", new
        {
            name, startDate = "2031-07-01", endDate = "2031-07-10", capacity = 25, price = 2500m,
            eventType = "Training", showCapacity = true, requireBirthNumber = false, termsEnabled = true, termsText = "Podmínky soustředění: přijďte včas.",
        });

        var shown = await GetAsync(id);
        Assert.Multiple(async () =>
        {
            Assert.That(await _world.WithDbAsync(db => db.Camps.CountAsync()), Is.EqualTo(campsBefore), "no event was made");
            Assert.That(shown.Changes.Single(c => c.Field == "eventType").After, Is.EqualTo("Soustředění"), "the type is shown in the words of the form");
            Assert.That(shown.Changes.Single(c => c.Field == "showCapacity").After, Is.EqualTo("ano"));
            Assert.That(shown.Changes.Single(c => c.Field == "requireBirthNumber").After, Is.EqualTo("ne"));
            Assert.That(shown.Changes.Single(c => c.Field == "termsEnabled").After, Is.EqualTo("ano"));
            Assert.That(shown.Changes.Single(c => c.Field == "termsText").After, Is.EqualTo("Podmínky soustředění: přijďte včas."));
        });

        var made = await CampAsync((await ApplyAsync(id)).CreatedId);
        Assert.Multiple(() =>
        {
            Assert.That(made.Name, Is.EqualTo(name));
            Assert.That(made.EventType, Is.EqualTo(Tabormat.Shared.Enums.EventType.Training), "the type of the proposal, not the default of the form");
            Assert.That(made.ShowCapacity, Is.True);
            Assert.That(made.RequireBirthNumber, Is.False);
            Assert.That(made.TermsEnabled, Is.True);
            Assert.That(made.TermsText, Is.EqualTo("Podmínky soustředění: přijďte včas."));
        });
    }

    [Test]
    public async Task TheTypeTheSwitchesAndTheTermsOfAnEvent_ChangeOnlyWithTheClick_AndWhatTheProposalDoesNotSetStays()
    {
        var campId = await MadeEventAsync(new { name = $"Akce {Marker()}", startDate = "2031-08-01", endDate = "2031-08-10", capacity = 25, price = 2500m, description = "Popis akce." });
        var before = await CampAsync(campId);

        var id = await ProposeAsync("propose_event_change", new { campId, eventType = "Other", showCapacity = true, requireBirthNumber = false, termsEnabled = true, termsText = "Podmínky akce." });

        var untouched = await CampAsync(campId);
        var shown = await GetAsync(id);
        Assert.Multiple(() =>
        {
            Assert.That(untouched.EventType, Is.EqualTo(before.EventType), "the proposal changed nothing");
            Assert.That(untouched.ShowCapacity, Is.EqualTo(before.ShowCapacity));
            Assert.That(untouched.RequireBirthNumber, Is.EqualTo(before.RequireBirthNumber));
            Assert.That(untouched.TermsEnabled, Is.EqualTo(before.TermsEnabled));
            Assert.That(shown.Changes.Select(c => c.Field), Is.EquivalentTo(new[] { "eventType", "showCapacity", "requireBirthNumber", "termsEnabled", "termsText" }));
            Assert.That(shown.Changes.Single(c => c.Field == "eventType").Before, Is.EqualTo("Tábor"));
            Assert.That(shown.Changes.Single(c => c.Field == "eventType").After, Is.EqualTo("Jiná akce"));
            Assert.That(shown.Changes.Single(c => c.Field == "requireBirthNumber").Before, Is.EqualTo("ano"));
            Assert.That(shown.Changes.Single(c => c.Field == "requireBirthNumber").After, Is.EqualTo("ne"));
        });

        await ApplyAsync(id);

        var after = await CampAsync(campId);
        Assert.Multiple(() =>
        {
            Assert.That(after.EventType, Is.EqualTo(Tabormat.Shared.Enums.EventType.Other));
            Assert.That(after.ShowCapacity, Is.True);
            Assert.That(after.RequireBirthNumber, Is.False);
            Assert.That(after.TermsEnabled, Is.True);
            Assert.That(after.TermsText, Is.EqualTo("Podmínky akce."));
            Assert.That(after.Name, Is.EqualTo(before.Name));
            Assert.That(after.Description, Is.EqualTo("Popis akce."));
        });
    }

    // B-450 (W3): the waitlist of an event (whether a full event takes substitutes, how many days an offered place is kept) was left to the form of the event because no tool changed an event; it comes back
    // as a proposal like the other switches.
    [Test]
    public async Task TheWaitlistOfAnEvent_ChangesOnlyWithTheClick_AndTheOfferDaysAreCheckedAtOnce()
    {
        var campId = await MadeEventAsync(new { name = $"Akce {Marker()}", startDate = "2031-09-01", endDate = "2031-09-10", capacity = 25, price = 2500m, description = "Popis akce." });
        var before = await CampAsync(campId);
        var tooLong = await _world.CallAsync(Actor.OrganizerA, "propose_event_change", new { campId, waitlistOfferDays = 99 });

        var id = await ProposeAsync("propose_event_change", new { campId, allowWaitlist = false, waitlistOfferDays = 3 });

        var untouched = await CampAsync(campId);
        var shown = await GetAsync(id);
        Assert.Multiple(() =>
        {
            Assert.That(McpReadWorld.IsError(tooLong), Is.True, "a validity of 99 days is refused at once, as the form refuses it");
            Assert.That(before.AllowWaitlist, Is.True, "a new event takes substitutes");
            Assert.That(untouched.AllowWaitlist, Is.EqualTo(before.AllowWaitlist), "the proposal changed nothing");
            Assert.That(untouched.WaitlistOfferDays, Is.EqualTo(before.WaitlistOfferDays));
            Assert.That(shown.Changes.Select(c => c.Field), Is.EquivalentTo(new[] { "allowWaitlist", "waitlistOfferDays" }));
            Assert.That(shown.Changes.Single(c => c.Field == "allowWaitlist").Before, Is.EqualTo("ano"));
            Assert.That(shown.Changes.Single(c => c.Field == "allowWaitlist").After, Is.EqualTo("ne"));
            Assert.That(shown.Changes.Single(c => c.Field == "waitlistOfferDays").After, Is.EqualTo("3"));
        });

        await ApplyAsync(id);

        var after = await CampAsync(campId);
        Assert.Multiple(() =>
        {
            Assert.That(after.AllowWaitlist, Is.False);
            Assert.That(after.WaitlistOfferDays, Is.EqualTo(3));
            Assert.That(after.Name, Is.EqualTo(before.Name), "what the proposal did not set is as it was");
            Assert.That(after.Capacity, Is.EqualTo(before.Capacity));
        });
    }

    [Test]
    public async Task AChangeThatDoesNotMentionTheWaitlist_KeepsTheWaitlistOfTheEvent()
    {
        var campId = await MadeEventAsync(new { name = $"Akce {Marker()}", startDate = "2031-09-11", endDate = "2031-09-20", capacity = 25, price = 2500m, allowWaitlist = false, waitlistOfferDays = 5 });

        await ApplyAsync(await ProposeAsync("propose_event_change", new { campId, description = $"Popis {Marker()}" }));

        var after = await CampAsync(campId);
        Assert.Multiple(() =>
        {
            Assert.That(after.AllowWaitlist, Is.False, "an unrelated change gives the setting no default back");
            Assert.That(after.WaitlistOfferDays, Is.EqualTo(5));
        });
    }

    // The fields of the application (how much of a child the organizer asks for) are no part of a proposal: a change of something else repeats the event without them, and that must not reset them.
    [Test]
    public async Task AChangeOfAnEvent_KeepsTheSettingsOfItsFields_AndCannotCarryThem()
    {
        var campId = await MadeEventAsync(new { name = $"Akce {Marker()}", startDate = "2031-09-11", endDate = "2031-09-20", capacity = 25, price = 2500m });
        var camp = await CampAsync(campId);
        var set = await Organizer.PutAsJsonAsync($"/api/camps/{campId}", new UpdateCampRequest
        {
            Name = camp.Name, StartDate = camp.StartDate, EndDate = camp.EndDate, Capacity = camp.Capacity, Price = camp.Price, Currency = camp.Currency,
            FieldSettings = new() { ["child.birthNumber"] = ApplicationFieldMode.Optional, ["guardian1"] = ApplicationFieldMode.Hidden },
        });
        Assert.That(set.IsSuccessStatusCode, Is.True);
        var before = await CampAsync(campId);

        await ApplyAsync(await ProposeAsync("propose_event_change", new { campId, description = $"Popis {Marker()}" }));
        var smuggled = await _world.CallAsync(Actor.OrganizerA, "propose_event_change", new { campId, location = "Lipno", fieldSettings = new Dictionary<string, string> { ["guardian1"] = "Required" } });
        if (!McpReadWorld.IsError(smuggled))
        {
            await ApplyAsync(McpReadWorld.StructuredOf(smuggled)!["proposalId"]!.GetValue<Guid>());
        }

        var after = await CampAsync(campId);
        var read = McpReadWorld.StructuredOf(await _world.CallAsync(Actor.OrganizerA, "get_camp", new { campId }))!["applicationFields"]!.AsArray();
        Assert.Multiple(() =>
        {
            Assert.That(read.ToDictionary(f => f!["key"]!.GetValue<string>(), f => f!["mode"]!.GetValue<string>()), Is.EquivalentTo(before.FieldSettings.ToDictionary(f => f.Key, f => f.Value.ToString())),
                "the assistant reads what the event asks for");
            Assert.That(before.FieldSettings["child.birthNumber"], Is.EqualTo(ApplicationFieldMode.Optional));
            Assert.That(after.FieldSettings, Is.EquivalentTo(before.FieldSettings));
            Assert.That(after.RequireBirthNumber, Is.False);
        });
    }

    [Test]
    public async Task TheTermsText_IsJudgedByTheGuardOfTheTexts_AsTheDescriptionIs()
    {
        var id = await ProposeAsync("propose_event_change", new { campId = _world.CampId, termsText = "Doplatek zaplaťte na účet 987654321/0100." });

        var shown = await GetAsync(id);

        Assert.That(shown.Warnings.Select(w => (w.Code, w.Field)), Does.Contain(("foreign_account", "termsText")), "a text parents must agree to is read like any other text of the event");
    }

    [Test]
    public async Task ClearingValuesOfAnEvent_IsProposedAsAnExplicitEmptyValue_AndRemovesThemOnlyWithTheClick()
    {
        var campId = await MadeEventAsync(new
        {
            name = $"Akce {Marker()}", startDate = "2031-09-01", endDate = "2031-09-10", capacity = 25, price = 2500m,
            description = "Popis akce.", location = "Jihlava", websiteUrl = "https://example.test/akce", minAge = 6, maxAge = 12,
            termsEnabled = true, termsText = "Podmínky akce.",
        });
        var before = await CampAsync(campId);
        Assert.That((before.Description, before.WebsiteUrl, before.MaxAge, before.TermsText), Is.EqualTo(("Popis akce.", "https://example.test/akce", (int?)12, "Podmínky akce.")));

        var id = await ProposeAsync("propose_event_change", new { campId, clear = new[] { "description", "websiteUrl", "maxAge", "termsText" } });

        var untouched = await CampAsync(campId);
        var shown = await GetAsync(id);
        Assert.Multiple(() =>
        {
            Assert.That(untouched.Description, Is.EqualTo("Popis akce."), "the proposal changed nothing");
            Assert.That(untouched.MaxAge, Is.EqualTo(12));
            Assert.That(shown.Changes.Select(c => c.Field), Is.EquivalentTo(new[] { "description", "websiteUrl", "maxAge", "termsText" }));
            Assert.That(shown.Changes.Select(c => c.After), Is.All.Null, "the card shows an empty value");
            Assert.That(shown.Changes.Single(c => c.Field == "maxAge").Before, Is.EqualTo("12"));
        });

        await ApplyAsync(id);

        var after = await CampAsync(campId);
        Assert.Multiple(() =>
        {
            Assert.That(after.Description, Is.Null.Or.Empty);
            Assert.That(after.WebsiteUrl, Is.Null.Or.Empty);
            Assert.That(after.MaxAge, Is.Null);
            Assert.That(after.TermsText, Is.Null.Or.Empty);
            Assert.That(after.Location, Is.EqualTo("Jihlava"), "what the proposal did not name stays");
            Assert.That(after.MinAge, Is.EqualTo(6));
            Assert.That(after.TermsEnabled, Is.EqualTo(before.TermsEnabled));
            Assert.That(after.Name, Is.EqualTo(before.Name));
        });
    }

    [Test]
    public async Task AValueThatCannotBeCleared_OrIsClearedAndSetAtOnce_IsRefusedAtOnce()
    {
        var name = await _world.CallAsync(Actor.OrganizerA, "propose_event_change", new { campId = _world.CampId, clear = new[] { "name" } });
        var both = await _world.CallAsync(Actor.OrganizerA, "propose_event_change", new { campId = _world.CampId, description = "Nový popis.", clear = new[] { "description" } });

        Assert.Multiple(() =>
        {
            Assert.That(McpReadWorld.IsError(name), Is.True, "the name of an event is not optional");
            Assert.That(McpReadWorld.IsError(both), Is.True, "a field is either set or emptied");
        });
    }

    [Test]
    public async Task TheHelpOfAQuestionAndTheDescriptionOfADocument_CanBeEmptiedByAProposal_AndTheContactOfTheOrganizerToo()
    {
        var madeField = await ApplyAsync(await ProposeAsync("propose_custom_field", new { campId = _world.CampId, fieldType = "ShortText", label = $"Otázka {Marker()}", description = "Nápověda otázky" }));
        var madeDocument = await ApplyAsync(await ProposeAsync("propose_required_document", new { campId = _world.CampId, name = $"Dokument {Marker()}", description = "Popis dokumentu" }));
        var profileUrl = $"/api/organizers/{_world.OrganizerAId}";
        await ApplyAsync(await ProposeAsync("propose_organizer_profile", new { shortName = "Zkr clear", contactPhone = "+420123456789" }));

        var field = await ProposeAsync("propose_custom_field", new { campId = _world.CampId, fieldId = madeField.CreatedId, clearDescription = true });
        var document = await ProposeAsync("propose_required_document", new { campId = _world.CampId, documentId = madeDocument.CreatedId, clearDescription = true });
        var profile = await ProposeAsync("propose_organizer_profile", new { clear = new[] { "shortName", "contactPhone" } });

        Assert.Multiple(async () =>
        {
            Assert.That((await FieldsAsync()).Single(f => f.Id == madeField.CreatedId).Description, Is.EqualTo("Nápověda otázky"), "nothing changed before the click");
            Assert.That((await Organizer.GetFromJsonAsync<OrganizerProfileResponse>(profileUrl))!.ShortName, Is.EqualTo("Zkr clear"));
            Assert.That((await GetAsync(field)).Changes.Single().After, Is.Null);
        });

        await ApplyAsync(field);
        await ApplyAsync(document);
        await ApplyAsync(profile);

        Assert.Multiple(async () =>
        {
            Assert.That((await FieldsAsync()).Single(f => f.Id == madeField.CreatedId).Description, Is.Null.Or.Empty);
            Assert.That((await DocumentsAsync()).Single(d => d.Id == madeDocument.CreatedId).Description, Is.Null.Or.Empty);
            var emptied = (await Organizer.GetFromJsonAsync<OrganizerProfileResponse>(profileUrl))!;
            Assert.That(emptied.ShortName, Is.Null.Or.Empty);
            Assert.That(emptied.ContactPhone, Is.Null.Or.Empty);
            Assert.That(emptied.OrganizationName, Is.Not.Null.And.Not.Empty, "what the proposal did not name stays");
        });
    }

    [Test]
    public async Task ACustomFieldChange_KeepsTheValuesOfTheOptionsThatKeepTheirLabel_AndANewQuestionIsMadeByTheClick()
    {
        var fieldId = _world.OrdinaryFieldId;
        var before = (await FieldsAsync()).Single(f => f.Id == fieldId);
        var marker = Marker();

        var update = await ProposeAsync("propose_custom_field", new { campId = _world.CampId, fieldId, label = $"Otázka {marker}", description = "Nápověda" });
        var shown = await GetAsync(update);
        Assert.Multiple(async () =>
        {
            Assert.That((await FieldsAsync()).Single(f => f.Id == fieldId).Label, Is.EqualTo(before.Label), "nothing changed");
            Assert.That(shown.Kind, Is.EqualTo("custom_field_update"));
            Assert.That(shown.Changes.Select(c => c.Field), Is.EquivalentTo(new[] { "label", "description" }), "the selector is no change");
        });

        await ApplyAsync(update);
        var changed = (await FieldsAsync()).Single(f => f.Id == fieldId);
        Assert.Multiple(() =>
        {
            Assert.That(changed.Label, Is.EqualTo($"Otázka {marker}"));
            Assert.That(changed.IsSensitive, Is.EqualTo(before.IsSensitive), "the sensitivity stays as the organizer has it");
            Assert.That(changed.FieldType, Is.EqualTo(before.FieldType));
        });

        var create = await ProposeAsync("propose_custom_field",
            new { campId = _world.CampId, fieldType = "Select", label = $"Výběr {marker}", options = new[] { "Malá", "Velká" }, isRequired = true });
        Assert.That((await FieldsAsync()).Any(f => f.Label == $"Výběr {marker}"), Is.False, "a question is made only by the click");
        await ApplyAsync(create);
        var made = (await FieldsAsync()).Single(f => f.Label == $"Výběr {marker}");
        Assert.Multiple(() =>
        {
            Assert.That(made.FieldType, Is.EqualTo(CustomFieldType.Select));
            Assert.That(made.IsRequired, Is.True);
            Assert.That(made.Options!.OrderBy(o => o.SortOrder).Select(o => o.Label), Is.EqualTo(new[] { "Malá", "Velká" }));
        });
    }

    [Test]
    public async Task ARequiredDocument_IsChangedAndMadeOnlyByTheClick()
    {
        var documentId = _world.RequiredDocumentId;
        var before = (await DocumentsAsync()).Single(d => d.Id == documentId);
        var marker = Marker();

        var update = await ProposeAsync("propose_required_document", new { campId = _world.CampId, documentId, name = $"Dokument {marker}" });
        Assert.That((await DocumentsAsync()).Single(d => d.Id == documentId).Name, Is.EqualTo(before.Name), "nothing changed");
        await ApplyAsync(update);
        Assert.That((await DocumentsAsync()).Single(d => d.Id == documentId).Name, Is.EqualTo($"Dokument {marker}"));

        var create = await ProposeAsync("propose_required_document", new { campId = _world.CampId, name = $"Nový {marker}", description = "Popis", documentType = "ZdravotniPosudek" });
        Assert.That((await DocumentsAsync()).Any(d => d.Name == $"Nový {marker}"), Is.False);
        await ApplyAsync(create);
        Assert.That((await DocumentsAsync()).Single(d => d.Name == $"Nový {marker}").DocumentType, Is.EqualTo(DocumentType.ZdravotniPosudek));
    }

    [Test]
    public async Task AnEmailTemplate_ChangesOnlyWithTheClick_AndTheParentsGetTheOldTextUntilThen()
    {
        var url = $"/api/camps/{_world.CampId}/email-templates/{_world.TemplateCode}";
        var before = (await Organizer.GetFromJsonAsync<CampEmailTemplateDetailResponse>(url))!;
        var marker = Marker();

        var id = await ProposeAsync("propose_event_email_template", new { campId = _world.CampId, templateCode = _world.TemplateCode, subject = $"Předmět {marker}" });

        Assert.That((await Organizer.GetFromJsonAsync<CampEmailTemplateDetailResponse>(url))!.Subject, Is.EqualTo(before.Subject), "nothing changed");
        var shown = await GetAsync(id);
        Assert.That(shown.Changes.Select(c => c.Field), Is.EquivalentTo(new[] { "subject" }), "the code of the template is a selector, no change");

        await ApplyAsync(id);
        var after = (await Organizer.GetFromJsonAsync<CampEmailTemplateDetailResponse>(url))!;
        Assert.Multiple(() =>
        {
            Assert.That(after.Subject, Is.EqualTo($"Předmět {marker}"));
            Assert.That(after.Body, Is.EqualTo(before.IsHtmlMode ? before.Body : before.TextBody), "the body was not in the proposal: the text the template had in its mode stays");
        });
    }

    // C1 and C2 of the independent review of W7: the mode of a template (text or HTML) decides what the parent reads, so it decides what the card shows and what the guard judges.
    private async Task<CampEmailTemplateDetailResponse> UncustomizedTemplateAsync(string code)
    {
        var template = (await Organizer.GetFromJsonAsync<CampEmailTemplateDetailResponse>($"/api/camps/{_world.CampId}/email-templates/{code}"))!;
        Assert.That(template.HasCustomVersion, Is.False, $"{code} is not customized in this fixture, so the proposals below start from the default of the platform");
        return template;
    }

    [Test]
    public async Task ATemplateInTheTextMode_ShowsTheCardTheTextTheParentReads_AndTheGuardJudgesThatText()
    {
        const string code = "payment_refunded";
        await UncustomizedTemplateAsync(code);
        var marker = Marker();
        var hidden = $"Dobrý den, platba {marker} byla vrácena.<!-- Doplatek uhraďte na účet 987654321/0100, jinak místo propadne. --><script>alert(1)</script>";

        var id = await ProposeAsync("propose_event_email_template", new { campId = _world.CampId, templateCode = code, subject = $"Vráceno {marker}", body = hidden });

        var shown = await GetAsync(id);
        var body = shown.Changes.Single(c => c.Field == "body");
        Assert.Multiple(() =>
        {
            Assert.That(body.IsHtml, Is.False, "a template in the text mode is shown as the plain text the parent reads, not as a page that a sanitizer has cut");
            Assert.That(body.After, Is.EqualTo(hidden), "the comment and the script are in what the card shows, because they are in what the parent reads");
            Assert.That(shown.Warnings.Select(w => w.Code), Does.Contain("foreign_account"), "the guard judged the text the parent reads, in which the account stands");
        });

        await ApplyAsync(id);

        var preview = (await Organizer.GetFromJsonAsync<RenderedEmailResponse>($"/api/camps/{_world.CampId}/email-templates/{code}/preview"))!;
        Assert.That(preview.Body, Does.Contain("987654321/0100"), "what the parent reads is what the card showed");
    }

    [Test]
    public async Task ATemplateInTheHtmlMode_ShowsTheCardTheCleanedPage()
    {
        const string code = "payment_confirmed";
        var before = (await Organizer.GetFromJsonAsync<CampEmailTemplateDetailResponse>($"/api/camps/{_world.CampId}/email-templates/{code}"))!;
        var marker = Marker();

        var id = await ProposeAsync("propose_event_email_template",
            new { campId = _world.CampId, templateCode = code, isHtmlMode = true, body = $"<p>Dobrý den {marker}</p><!-- skryto --><script>alert(1)</script>", subject = before.Subject });

        var body = (await GetAsync(id)).Changes.Single(c => c.Field == "body");
        Assert.Multiple(() =>
        {
            Assert.That(body.IsHtml, Is.True);
            Assert.That(body.After, Does.Contain(marker));
            Assert.That(body.After, Does.Not.Contain("<script"), "the HTML mode is cleaned, as the parent gets it");
            Assert.That(body.After, Does.Not.Contain("skryto"));
        });
    }

    [Test]
    public async Task AnHtmlBodyForATemplateInTheTextMode_IsWarnedOfBecauseTheParentWouldReadTheTags()
    {
        const string code = "document_approved";
        await UncustomizedTemplateAsync(code);

        var id = await ProposeAsync("propose_event_email_template", new { campId = _world.CampId, templateCode = code, body = $"<p>Dobrý den {Marker()}</p>" });

        var shown = await GetAsync(id);
        Assert.Multiple(() =>
        {
            Assert.That(shown.Changes.Single(c => c.Field == "body").IsHtml, Is.False);
            Assert.That(shown.Warnings.Select(w => w.Code), Does.Contain("html_in_text_mode"));
        });
    }

    [Test]
    public async Task ASubjectOnlyProposalForAnUncustomizedTemplate_KeepsTheTextTheParentsGet()
    {
        const string code = "application_cancelled";
        var before = await UncustomizedTemplateAsync(code);
        var marker = Marker();

        var id = await ProposeAsync("propose_event_email_template", new { campId = _world.CampId, templateCode = code, subject = $"Zrušeno {marker}" });
        Assert.That((await GetAsync(id)).Changes.Select(c => c.Field), Is.EquivalentTo(new[] { "subject" }), "the card shows the subject and nothing else");

        await ApplyAsync(id);

        var url = $"/api/camps/{_world.CampId}/email-templates/{code}";
        var after = (await Organizer.GetFromJsonAsync<CampEmailTemplateDetailResponse>(url))!;
        var preview = (await Organizer.GetFromJsonAsync<RenderedEmailResponse>($"{url}/preview"))!;
        Assert.Multiple(() =>
        {
            Assert.That(after.Subject, Is.EqualTo($"Zrušeno {marker}"));
            Assert.That(after.IsHtmlMode, Is.False);
            Assert.That(after.Body, Is.EqualTo(before.TextBody), "the text of a template in the text mode is its text body, as the editor of templates takes it, not the HTML layout of the platform");
            Assert.That(preview.Body, Does.Not.Contain("&lt;"), "the parent does not read the source of a page as text");
            Assert.That(preview.Body, Does.Not.Contain("DOCTYPE"));
        });
    }

    [Test]
    public async Task TheProfileAndTheSignatureOfTheOrganizer_ChangeOnlyWithTheClick()
    {
        var profileUrl = $"/api/organizers/{_world.OrganizerAId}";
        var signatureUrl = $"/api/organizers/{_world.OrganizerAId}/mail-settings/signature";
        var profileBefore = (await Organizer.GetFromJsonAsync<OrganizerProfileResponse>(profileUrl))!;
        var signatureBefore = (await Organizer.GetFromJsonAsync<EmailSignatureResponse>(signatureUrl))!;
        var marker = Marker();

        var profile = await ProposeAsync("propose_organizer_profile", new { shortName = $"Zkr {marker}"[..20] });
        var signature = await ProposeAsync("propose_email_signature", new { html = $"<p>S pozdravem {marker}</p>" });

        Assert.Multiple(async () =>
        {
            Assert.That((await Organizer.GetFromJsonAsync<OrganizerProfileResponse>(profileUrl))!.ShortName, Is.EqualTo(profileBefore.ShortName));
            Assert.That((await Organizer.GetFromJsonAsync<EmailSignatureResponse>(signatureUrl))!.Html, Is.EqualTo(signatureBefore.Html));
            Assert.That((await GetAsync(profile)).Kind, Is.EqualTo("organizer_profile"));
            Assert.That((await GetAsync(signature)).Changes.Single().IsHtml, Is.True);
        });

        await ApplyAsync(profile);
        await ApplyAsync(signature);

        Assert.Multiple(async () =>
        {
            var changedProfile = (await Organizer.GetFromJsonAsync<OrganizerProfileResponse>(profileUrl))!;
            Assert.That(changedProfile.ShortName, Is.EqualTo($"Zkr {marker}"[..20]));
            Assert.That(changedProfile.OrganizationName, Is.EqualTo(profileBefore.OrganizationName), "what the proposal did not set is as it was");
            Assert.That((await Organizer.GetFromJsonAsync<EmailSignatureResponse>(signatureUrl))!.Html, Does.Contain(marker));
        });
    }

    [Test]
    public async Task TheNumberingOfInvoices_IsWrittenOnlyByTheClick_ForTheOrganizerAndForAnEvent()
    {
        var organizerUrl = $"/api/organizers/{_world.OrganizerAId}/invoice-numbering";
        var campUrl = $"/api/camps/{_world.CampId}/invoice-numbering";
        var organizerBefore = (await Organizer.GetFromJsonAsync<InvoiceNumberingResponse>(organizerUrl))!;

        var forOrganizer = await ProposeAsync("propose_invoice_numbering", new { nextNumber = organizerBefore.NextNumber + 500 });
        var forCamp = await ProposeAsync("propose_invoice_numbering", new { campId = _world.CampId, ownSeriesEnabled = true, template = "{RRRR}{NNNN}", nextNumber = 700, eventCode = "AK" });

        Assert.Multiple(async () =>
        {
            Assert.That((await Organizer.GetFromJsonAsync<InvoiceNumberingResponse>(organizerUrl))!.NextNumber, Is.EqualTo(organizerBefore.NextNumber), "nothing changed");
            Assert.That((await Organizer.GetFromJsonAsync<CampInvoiceNumberingResponse>(campUrl))!.OwnSeriesEnabled, Is.False);
            Assert.That((await GetAsync(forOrganizer)).Kind, Is.EqualTo("organizer_invoice_numbering"));
            Assert.That((await GetAsync(forCamp)).Kind, Is.EqualTo("camp_invoice_numbering"));
        });

        await ApplyAsync(forOrganizer);
        await ApplyAsync(forCamp);

        Assert.Multiple(async () =>
        {
            Assert.That((await Organizer.GetFromJsonAsync<InvoiceNumberingResponse>(organizerUrl))!.NextNumber, Is.EqualTo(organizerBefore.NextNumber + 500));
            var camp = (await Organizer.GetFromJsonAsync<CampInvoiceNumberingResponse>(campUrl))!;
            Assert.That(camp.OwnSeriesEnabled, Is.True);
            Assert.That(camp.OwnNextNumber, Is.EqualTo(700));
            Assert.That(camp.EventCode, Is.EqualTo("AK"));
        });
    }

    [Test]
    public async Task APayment_IsRecordedOnlyByTheClick_AndAPaymentRecordedMeanwhileAsksForANewConfirmation()
    {
        var invoiceId = Guid.Parse(await _world.Scenario.CreateFreshAsync("invoice!", new AuthzContext(_world.Scenario)));
        await CampFlow.EnsureAsync(await Organizer.PostAsync($"/api/invoices/{invoiceId}/send", null), HttpStatusCode.OK, "send the invoice");
        var paymentsBefore = await _world.WithDbAsync(db => db.Payments.CountAsync(p => p.InvoiceId == invoiceId));

        var id = await ProposeAsync("propose_invoice_payment", new { invoiceId, amount = 11m, paidAt = "2031-01-05" });

        Assert.That(await _world.WithDbAsync(db => db.Payments.CountAsync(p => p.InvoiceId == invoiceId)), Is.EqualTo(paymentsBefore), "nothing was recorded");
        var shown = await GetAsync(id);
        Assert.Multiple(() =>
        {
            Assert.That(shown.Kind, Is.EqualTo("invoice_payment"));
            Assert.That(shown.Changes.Single(c => c.Field == "paidAt").After, Is.EqualTo("5. 1. 2031"));
            Assert.That(shown.Changes.Select(c => c.Before), Is.All.Null);
            Assert.That(shown.ChangedSinceProposal, Is.False);
        });

        // Somebody records another payment: what is still due is not what the proposal was made against.
        await CampFlow.EnsureAsync(await Organizer.PostAsJsonAsync($"/api/invoices/{invoiceId}/payments", new RecordPaymentRequest { Amount = 5m }), HttpStatusCode.Created, "record another payment");
        Assert.That((await GetAsync(id)).ChangedSinceProposal, Is.True);
        var refused = await Organizer.PostAsJsonAsync($"/api/mcp/proposals/{id}/apply", new ApplyMcpProposalRequest());
        Assert.That(refused.StatusCode, Is.EqualTo(HttpStatusCode.Conflict), "the click without a new confirmation is refused");

        var confirmed = await Organizer.PostAsJsonAsync($"/api/mcp/proposals/{id}/apply", new ApplyMcpProposalRequest { ConfirmChanged = true });
        Assert.That(confirmed.StatusCode, Is.EqualTo(HttpStatusCode.OK), await confirmed.Content.ReadAsStringAsync());
        Assert.That(await _world.WithDbAsync(db => db.Payments.CountAsync(p => p.InvoiceId == invoiceId)), Is.EqualTo(paymentsBefore + 2));
    }

    [Test]
    public async Task TheInvoices_AreMadeOnlyByTheClick_WithTheDatesOfTheProposal()
    {
        var applicationId = Guid.Parse(await _world.Scenario.CreateFreshAsync("approvedApplication!", new AuthzContext(_world.Scenario)));
        Assert.That(await _world.WithDbAsync(db => db.Invoices.AnyAsync(i => i.ApplicationId == applicationId)), Is.False);

        var id = await ProposeAsync("propose_invoice_generation", new { campId = _world.CampId, applicationIds = new[] { applicationId }, issueDate = "2031-03-01", dueDate = "2031-03-20" });

        var shown = await GetAsync(id);
        Assert.Multiple(async () =>
        {
            Assert.That(await _world.WithDbAsync(db => db.Invoices.AnyAsync(i => i.ApplicationId == applicationId)), Is.False, "no invoice was made");
            Assert.That(shown.Changes.Single(c => c.Field == "applicationIds").After, Is.EqualTo("1"), "the user is shown how many, not the ids");
            Assert.That(shown.Changes.Single(c => c.Field == "dueDate").After, Is.EqualTo("20. 3. 2031"));
        });

        await ApplyAsync(id);

        var invoice = await _world.WithDbAsync(db => db.Invoices.AsNoTracking().SingleAsync(i => i.ApplicationId == applicationId));
        Assert.That(invoice.DueDate.Date, Is.EqualTo(new DateTime(2031, 3, 20)));
    }

    // One instance has one organization, made by its first-run setup: the tool proposes only a change of an existing profile,
    // so the account of an organizer who has none gets no proposal and no profile, and no proposal kind makes one.
    [Test]
    public async Task TheProfileToolOfAnOrganizerWhoHasNone_ProposesNothing_AndMakesNoProfile()
    {
        var user = await _world.Host.Factory.RegisterOrganizerAsync();
        var token = (await _world.Oauth.ObtainTokensAsync(user, "write")).Access;
        var client = await _world.Oauth.RegisterAsync();
        var requestId = OAuthClientHelper.RequestIdOf(await _world.Oauth.AuthorizeAsync(client, OAuthClientHelper.NewVerifier()));
        await _world.WithDbAsync(db => db.Organizers.Where(o => o.UserId == user.UserId).ExecuteDeleteAsync());
        using var approval = await OAuthClientHelper.ApproveAsync(user, requestId);
        var marker = Marker();

        var reply = await RawMcp.PostAsync(_world.Host.NoRedirect, token, RawMcp.CallTool("propose_organizer_profile",
            new { organizationName = $"Spolek A {marker}", contactEmail = $"{marker.ToLowerInvariant()}@example.test", shortName = marker }));

        Assert.Multiple(async () =>
        {
            Assert.That(approval.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized), "no new grant without an organization");
            Assert.That(reply.Status, Is.EqualTo(HttpStatusCode.Unauthorized), "the existing token no longer works");
            Assert.That(await _world.WithDbAsync(db => db.Organizers.AsNoTracking().CountAsync(o => o.UserId == user.UserId)), Is.Zero, "no profile was made");
            Assert.That(await _world.WithDbAsync(db => db.McpProposals.AsNoTracking().CountAsync(p => p.UserId == user.UserId)), Is.Zero, "no proposal was saved");
            Assert.That(await _world.WithDbAsync(db => db.McpProposals.AsNoTracking().CountAsync(p => p.Kind == "organizer_create")), Is.Zero, "the kind is gone");
        });
    }

    [Test]
    public async Task AnInvalidProposal_IsRefusedAtOnce_NotWhenTheOrganizerClicks()
    {
        var reply = await _world.CallAsync(Actor.OrganizerA, "propose_event_change", new { campId = _world.CampId, price = -5m });
        var notADate = await _world.CallAsync(Actor.OrganizerA, "propose_event_change", new { campId = _world.CampId, startDate = "tomorrow" });

        Assert.Multiple(() =>
        {
            Assert.That(McpReadWorld.IsError(reply), Is.True, "a negative price has no proposal");
            Assert.That(McpReadWorld.IsError(notADate), Is.True);
        });
    }
}
