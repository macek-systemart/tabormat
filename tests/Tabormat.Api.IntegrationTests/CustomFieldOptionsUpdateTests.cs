using System.Net;
using System.Net.Http.Json;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

/// <summary>
/// B-399: an edit of the options of an existing Select / MultiSelect question ended with <c>DbUpdateConcurrencyException</c> (a 409 "somebody else changed the record"):
/// the options are replaced as a whole, the new ones carry an <c>Id</c> of their own, and EF Core takes an entity with a key that is set and generated, found only through the
/// collection of a tracked parent, for one that is already in the database (it sends an UPDATE of a row that is not there). The tests run against the real PostgreSQL, the
/// way the organizer uses the question: the app and the AI tool call the same service.
/// </summary>
public class CustomFieldOptionsUpdateTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory();

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private static CustomFieldOptionDto Option(string value, string label, int sortOrder) => new() { Value = value, Label = label, SortOrder = sortOrder };

    private static async Task<CustomFieldResponse> CreateQuestionAsync(ApiSession organizer, Guid campId, CustomFieldType type, params CustomFieldOptionDto[] options)
    {
        var response = await organizer.Client.PostAsJsonAsync($"/api/camps/{campId}/custom-fields", new CreateCustomFieldRequest
        {
            FieldType = type, Label = "Velikost trička", Options = [.. options],
        });
        await CampFlow.EnsureAsync(response, HttpStatusCode.Created, "create the question");
        return (await response.Content.ReadFromJsonAsync<CustomFieldResponse>())!;
    }

    private static Task<HttpResponseMessage> PutOptionsAsync(ApiSession organizer, Guid campId, CustomFieldResponse field, params CustomFieldOptionDto[] options) =>
        organizer.Client.PutAsJsonAsync($"/api/camps/{campId}/custom-fields/{field.Id}", new UpdateCustomFieldRequest
        {
            Label = field.Label, SortOrder = field.SortOrder, Options = [.. options],
        });

    private static async Task<CustomFieldResponse> StoredAsync(ApiSession organizer, Guid campId, Guid fieldId) =>
        (await organizer.Client.GetFromJsonAsync<List<CustomFieldResponse>>($"/api/camps/{campId}/custom-fields"))!.Single(f => f.Id == fieldId);

    private static string[] Described(CustomFieldResponse field) =>
        [.. field.Options!.OrderBy(o => o.SortOrder).Select(o => $"{o.SortOrder}:{o.Value}={o.Label}")];

    [TestCase(CustomFieldType.Select)]
    [TestCase(CustomFieldType.MultiSelect)]
    public async Task Put_WithAnotherSetOfOptions_ReplacesThem(CustomFieldType type)
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var campId = await organizer.CreateCampAsync();
        var field = await CreateQuestionAsync(organizer, campId, type, Option("s", "S", 0), Option("m", "M", 1));

        var response = await PutOptionsAsync(organizer, campId, field, Option("xl", "XL", 0), Option("xxl", "XXL", 1), Option("xxxl", "XXXL", 2));

        await CampFlow.EnsureAsync(response, HttpStatusCode.OK, "replace the options");
        var returned = (await response.Content.ReadFromJsonAsync<CustomFieldResponse>())!;
        var stored = await StoredAsync(organizer, campId, field.Id);
        var expected = new[] { "0:xl=XL", "1:xxl=XXL", "2:xxxl=XXXL" };
        Assert.Multiple(() =>
        {
            Assert.That(Described(returned), Is.EqualTo(expected), "the answer of the update");
            Assert.That(Described(stored), Is.EqualTo(expected), "what is stored: the old options are gone, none is left over");
            Assert.That(returned.Options!.Select(o => o.Id), Has.None.EqualTo(Guid.Empty).And.Unique, "the new options got a key of their own");
            Assert.That(returned.Options!.Select(o => o.Id), Is.EqualTo(stored.Options!.Select(o => o.Id)), "the keys the answer names are the stored ones");
            Assert.That(returned.Options!.Select(o => o.Id).Intersect(field.Options!.Select(o => o.Id)), Is.Empty, "the old rows are replaced, not kept");
        });
    }

    [Test]
    public async Task Put_AddingAnOptionAndRemovingAnother_KeepsTheRest()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var campId = await organizer.CreateCampAsync();
        var field = await CreateQuestionAsync(organizer, campId, CustomFieldType.Select, Option("s", "S", 0), Option("m", "M", 1), Option("l", "L", 2));

        var response = await PutOptionsAsync(organizer, campId, field, Option("m", "M", 0), Option("l", "L", 1), Option("xl", "XL", 2));

        await CampFlow.EnsureAsync(response, HttpStatusCode.OK, "add one option, remove another");
        Assert.That(Described(await StoredAsync(organizer, campId, field.Id)), Is.EqualTo(new[] { "0:m=M", "1:l=L", "2:xl=XL" }));
    }

    [Test]
    public async Task Put_ChangingOnlyALabel_KeepsTheValueAndTheOtherOptions()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var campId = await organizer.CreateCampAsync();
        var field = await CreateQuestionAsync(organizer, campId, CustomFieldType.Select, Option("s", "S", 0), Option("m", "M", 1));

        var response = await PutOptionsAsync(organizer, campId, field, Option("s", "S", 0), Option("m", "Medium", 1));

        await CampFlow.EnsureAsync(response, HttpStatusCode.OK, "change a label");
        Assert.That(Described(await StoredAsync(organizer, campId, field.Id)), Is.EqualTo(new[] { "0:s=S", "1:m=Medium" }));
    }

    [Test]
    public async Task Put_WithTheSameValuesInAnotherOrder_KeepsEveryValueOnce()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var campId = await organizer.CreateCampAsync();
        var field = await CreateQuestionAsync(organizer, campId, CustomFieldType.MultiSelect, Option("a", "A", 0), Option("b", "B", 1), Option("c", "C", 2));

        var response = await PutOptionsAsync(organizer, campId, field, Option("c", "C", 0), Option("b", "B", 1), Option("a", "A", 2));

        await CampFlow.EnsureAsync(response, HttpStatusCode.OK, "the same values, a new order");
        Assert.That(Described(await StoredAsync(organizer, campId, field.Id)), Is.EqualTo(new[] { "0:c=C", "1:b=B", "2:a=A" }));
    }

    [Test]
    public async Task Put_TwiceInARow_WorksEachTime()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var campId = await organizer.CreateCampAsync();
        var field = await CreateQuestionAsync(organizer, campId, CustomFieldType.Select, Option("s", "S", 0));

        await CampFlow.EnsureAsync(await PutOptionsAsync(organizer, campId, field, Option("s", "S", 0), Option("m", "M", 1)), HttpStatusCode.OK, "the first edit");
        await CampFlow.EnsureAsync(await PutOptionsAsync(organizer, campId, field, Option("m", "M", 0)), HttpStatusCode.OK, "the second edit");

        Assert.That(Described(await StoredAsync(organizer, campId, field.Id)), Is.EqualTo(new[] { "0:m=M" }));
    }

    [Test]
    public async Task Put_WithOptionsThatReuseOrRepeatTheSortOrderOfTheOldOnes_SavesThemAll()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var campId = await organizer.CreateCampAsync();
        var field = await CreateQuestionAsync(organizer, campId, CustomFieldType.Select, Option("s", "S", 0), Option("m", "M", 1), Option("l", "L", 2));

        // The old rows hold the positions 0, 1, 2; the new ones take 2, 1, 1 and 0: the same positions while the old rows are deleted in the same save, and one position twice.
        var response = await PutOptionsAsync(organizer, campId, field, Option("a", "A", 2), Option("b", "B", 1), Option("c", "C", 1), Option("d", "D", 0));

        await CampFlow.EnsureAsync(response, HttpStatusCode.OK, "reuse the sort orders");
        var stored = await StoredAsync(organizer, campId, field.Id);
        Assert.Multiple(() =>
        {
            Assert.That(stored.Options!.Select(o => o.Value), Is.EquivalentTo(new[] { "a", "b", "c", "d" }), "all four are stored, none of the old ones");
            Assert.That(stored.Options!.Select(o => o.SortOrder), Is.EqualTo(new[] { 0, 1, 1, 2 }), "the response lists them by the sort order");
            Assert.That(stored.Options![0].Value, Is.EqualTo("d"));
            Assert.That(stored.Options![3].Value, Is.EqualTo("a"));
        });
    }

    [Test]
    public async Task Put_ByManyEditorsAtOnce_LeavesExactlyOneWholeSetOfOptions()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var campId = await organizer.CreateCampAsync();
        var field = await CreateQuestionAsync(organizer, campId, CustomFieldType.Select, Option("s", "S", 0), Option("m", "M", 1));
        var sets = Enumerable.Range(0, 6)
            .Select(i => Enumerable.Range(0, 2 + i % 3).Select(j => Option($"v{i}-{j}", $"Volba {i}.{j}", j)).ToArray())
            .ToArray();

        var responses = await Task.WhenAll(sets.Select(set => PutOptionsAsync(organizer, campId, field, set)));

        var statuses = responses.Select(r => r.StatusCode).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(statuses, Has.All.Matches<HttpStatusCode>(s => s is HttpStatusCode.OK or HttpStatusCode.Conflict), "an edit either wins or is told that somebody else changed the question");
            Assert.That(statuses, Has.Member(HttpStatusCode.OK), "one of them wins");
        });
        var stored = await StoredAsync(organizer, campId, field.Id);
        var storedValues = stored.Options!.OrderBy(o => o.SortOrder).Select(o => o.Value).ToArray();
        var wonSets = sets.Where((_, i) => responses[i].StatusCode == HttpStatusCode.OK).Select(set => set.Select(o => o.Value).ToArray());
        Assert.That(wonSets, Has.Some.EqualTo(storedValues), "the options are the whole set of an edit that was answered 200, never a mix, an edit that was refused, or the old ones");
    }

    // ===== answers that were given before the options changed =====

    private sealed record Answered(ApiSession Organizer, ApiSession Parent, Guid CampId, Guid ApplicationId, CustomFieldResponse Select, CustomFieldResponse Multi);

    /// <summary>A submitted application whose parent chose "m" in a Select question and "s" and "l" in a MultiSelect one.</summary>
    private async Task<Answered> SubmittedWithAnswersAsync()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var select = await CreateQuestionAsync(organizer, campId, CustomFieldType.Select, Option("s", "S", 0), Option("m", "M", 1), Option("l", "L", 2));
        var multi = await CreateQuestionAsync(organizer, campId, CustomFieldType.MultiSelect, Option("s", "S", 0), Option("m", "M", 1), Option("l", "L", 2));
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.CreateFilledDraftAsync(campId);

        var fill = await parent.Client.PutAsJsonAsync($"/api/applications/{applicationId}/custom-fields", new UpdateCustomFieldValuesRequest
        {
            Values =
            [
                new CustomFieldValueItemRequest { CustomFieldId = select.Id, Value = "m" },
                new CustomFieldValueItemRequest { CustomFieldId = multi.Id, Value = new[] { "s", "l" } },
            ],
        });
        await CampFlow.EnsureAsync(fill, HttpStatusCode.OK, "the parent answers");
        await CampFlow.EnsureAsync(await parent.SubmitResponseAsync(applicationId), HttpStatusCode.OK, "the parent submits");
        return new Answered(organizer, parent, campId, applicationId, select, multi);
    }

    private static async Task<(string[]? Select, string[]? Multi)> LabelsReadByAsync(ApiSession reader, Answered world)
    {
        var read = (await reader.Client.GetFromJsonAsync<GetApplicationCustomFieldValuesResponse>($"/api/applications/{world.ApplicationId}/custom-fields"))!;
        return (read.Values.Single(v => v.CustomFieldId == world.Select.Id).SelectedOptionLabels, read.Values.Single(v => v.CustomFieldId == world.Multi.Id).SelectedOptionLabels);
    }

    [Test]
    public async Task AnAnswerToAnOptionThatNoLongerExists_ShowsItsValue_AndOneToAnExistingOptionShowsTheLabel()
    {
        var world = await SubmittedWithAnswersAsync();
        foreach (var reader in new[] { world.Parent, world.Organizer })
        {
            var (select, multi) = await LabelsReadByAsync(reader, world);
            Assert.Multiple(() =>
            {
                Assert.That(select, Is.EqualTo(new[] { "M" }), "before the edit: the label of the option");
                Assert.That(multi, Is.EqualTo(new[] { "S", "L" }));
            });
        }

        // "m" gets another label, "s" disappears (the Select answer "m" and the MultiSelect answers "s" and "l" are already stored), "xl" is new.
        await CampFlow.EnsureAsync(await PutOptionsAsync(world.Organizer, world.CampId, world.Select, Option("m", "Medium", 0), Option("l", "L", 1), Option("xl", "XL", 2)), HttpStatusCode.OK, "edit the Select");
        await CampFlow.EnsureAsync(await PutOptionsAsync(world.Organizer, world.CampId, world.Multi, Option("m", "M", 0), Option("l", "Large", 1), Option("xl", "XL", 2)), HttpStatusCode.OK, "edit the MultiSelect");

        foreach (var reader in new[] { world.Parent, world.Organizer })
        {
            var (select, multi) = await LabelsReadByAsync(reader, world);
            Assert.Multiple(() =>
            {
                Assert.That(select, Is.EqualTo(new[] { "Medium" }), "the option exists with the same value: its new label");
                Assert.That(multi, Is.EqualTo(new[] { "s", "Large" }), "the removed option shows the stored value, the existing one its new label");
            });
        }

        // The edit changed no answer: the stored values are the same as before.
        var stored = (await world.Parent.Client.GetFromJsonAsync<GetApplicationCustomFieldValuesResponse>($"/api/applications/{world.ApplicationId}/custom-fields"))!;
        Assert.Multiple(() =>
        {
            Assert.That(stored.Values.Single(v => v.CustomFieldId == world.Select.Id).StringValue, Is.EqualTo("m"));
            Assert.That(stored.Values.Single(v => v.CustomFieldId == world.Multi.Id).MultiSelectValues, Is.EqualTo(new[] { "s", "l" }));
        });
    }

    [Test]
    public async Task AnAnswerToARemovedOption_StaysAndIsReadAsItsValue_WhileTheParentCannotChooseItAgain()
    {
        var world = await SubmittedWithAnswersAsync();
        await CampFlow.EnsureAsync(await PutOptionsAsync(world.Organizer, world.CampId, world.Select, Option("s", "S", 0), Option("l", "L", 1)), HttpStatusCode.OK, "remove \"m\"");

        var (select, _) = await LabelsReadByAsync(world.Parent, world);
        Assert.That(select, Is.EqualTo(new[] { "m" }), "the answer of the family is not lost with the option; it is shown as it was stored");

        var draftParent = await _factory.RegisterParentAsync();
        var draftId = await draftParent.CreateFilledDraftAsync(world.CampId);
        var again = await draftParent.Client.PutAsJsonAsync($"/api/applications/{draftId}/custom-fields", new UpdateCustomFieldValuesRequest
        {
            Values = [new CustomFieldValueItemRequest { CustomFieldId = world.Select.Id, Value = "m" }],
        });
        Assert.That(again.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), "a removed option is no choice for a new answer");
    }
}
