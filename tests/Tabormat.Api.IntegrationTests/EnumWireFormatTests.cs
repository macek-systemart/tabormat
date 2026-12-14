using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.IntegrationTests;

// D-085: the enums of the DTOs go over the wire as their names, a number in a request body is still read (an older
// client, a stored payload). No endpoint takes an enum in its query string any more (the subscription filters were the last).
public class EnumWireFormatTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory();

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private static StringContent CampBody(string eventType) => new(
        $$"""
        {"name":"IT tábor {{Guid.NewGuid():N}}","eventType":{{eventType}},"startDate":"{{DateTime.UtcNow.Date.AddMonths(3):s}}",
         "endDate":"{{DateTime.UtcNow.Date.AddMonths(3).AddDays(2):s}}","capacity":30,"price":3000,"requireBirthNumber":true}
        """,
        Encoding.UTF8, "application/json");

    private static async Task<string?> EventTypeOfAsync(ApiSession organizer, Guid campId)
    {
        var response = await organizer.Client.GetAsync($"/api/camps/{campId}");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("eventType").GetString();
    }

    [TestCase("2", "Other")]
    [TestCase("1", "Training")]
    [TestCase("\"Training\"", "Training")]
    [TestCase("\"training\"", "Training")]
    public async Task CreateCamp_EnumAsNumberOrName_IsReadAndAnsweredAsTheName(string eventType, string expectedName)
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();

        var response = await organizer.Client.PostAsync("/api/camps", CampBody(eventType));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created), await response.Content.ReadAsStringAsync());
        var created = (await response.Content.ReadFromJsonAsync<CreateCampResponse>())!;
        Assert.That(await EventTypeOfAsync(organizer, created.CampId), Is.EqualTo(expectedName));
    }

    [Test]
    public async Task CreateCamp_UnknownEnumName_Is400()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();

        var response = await organizer.Client.PostAsync("/api/camps", CampBody("\"Bogus\""));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), await response.Content.ReadAsStringAsync());
    }

    private static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    private async Task<(ApiSession Organizer, Guid CampId, Guid ApplicationId)> SubmittedApplicationAsync()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var parent = await _factory.RegisterParentAsync();
        return (organizer, campId, await parent.SubmitNewApplicationAsync(campId));
    }

    [TestCase("\"PendingCompletion\"")]
    [TestCase("\"pendingcompletion\"")]
    [TestCase("1")]
    public async Task UpdateApplicationStatus_NameOrNumber_IsReadAndAnsweredAsTheName(string newStatus)
    {
        var (organizer, _, applicationId) = await SubmittedApplicationAsync();

        var response = await organizer.Client.PatchAsync($"/api/applications/{applicationId}/status", Json($$"""{"newStatus":{{newStatus}}}"""));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.That(json.RootElement.GetProperty("status").GetString(), Is.EqualTo("PendingCompletion"));
    }

    // An invalid status is a model error now (ProblemDetails with the field), not the service's { "error" }: an unknown
    // name fails in the JSON binding, a number outside the enum in [EnumDataType].
    [TestCase("\"Bogus\"")]
    [TestCase("99")]
    [TestCase("-1")]
    public async Task UpdateApplicationStatus_InvalidStatus_IsAModelError(string newStatus)
    {
        var (organizer, _, applicationId) = await SubmittedApplicationAsync();

        var response = await organizer.Client.PatchAsync($"/api/applications/{applicationId}/status", Json($$"""{"newStatus":{{newStatus}}}"""));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), await response.Content.ReadAsStringAsync());
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.That(json.RootElement.GetProperty("errors").EnumerateObject().Select(e => e.Name),
            Has.Some.Contains("newStatus").IgnoreCase);
    }

    // An omitted status is the default value (New), which is no target: the service refuses it.
    [TestCase("{}")]
    [TestCase("""{"newStatus":0}""")]
    public async Task UpdateApplicationStatus_MissingOrNewStatus_IsRefusedByTheService(string body)
    {
        var (organizer, _, applicationId) = await SubmittedApplicationAsync();

        var response = await organizer.Client.PatchAsync($"/api/applications/{applicationId}/status", Json(body));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), await response.Content.ReadAsStringAsync());
        Assert.That(await response.ErrorAsync(), Does.StartWith("Neplatná hodnota stavu."));
    }

    [TestCase("\"Bogus\"")]
    [TestCase("99")]
    public async Task BulkStatusChange_InvalidStatus_IsAModelError(string newStatus)
    {
        var (organizer, campId, applicationId) = await SubmittedApplicationAsync();

        var response = await organizer.Client.PostAsync($"/api/camps/{campId}/participants/bulk-status",
            Json($$"""{"applicationIds":["{{applicationId}}"],"newStatus":{{newStatus}}}"""));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), await response.Content.ReadAsStringAsync());
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.That(json.RootElement.GetProperty("errors").EnumerateObject().Select(e => e.Name),
            Has.Some.Contains("newStatus").IgnoreCase);
    }

    [TestCase("\"ShortText\"")]
    [TestCase("\"shorttext\"")]
    [TestCase("0")]
    public async Task CreateCustomField_NameOrNumber_IsReadAndAnsweredAsTheName(string fieldType)
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateCampAsync();

        var response = await organizer.Client.PostAsync($"/api/camps/{campId}/custom-fields",
            Json($$"""{"fieldType":{{fieldType}},"label":"Přezdívka"}"""));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created), await response.Content.ReadAsStringAsync());
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.That(json.RootElement.GetProperty("fieldType").GetString(), Is.EqualTo("ShortText"));
    }

    // A required enum is nullable in the request, so an omitted or null type is refused instead of becoming the value 0.
    [TestCase("""{"label":"Přezdívka"}""")]
    [TestCase("""{"fieldType":null,"label":"Přezdívka"}""")]
    [TestCase("""{"fieldType":"Bogus","label":"Přezdívka"}""")]
    [TestCase("""{"fieldType":99,"label":"Přezdívka"}""")]
    public async Task CreateCustomField_MissingOrInvalidType_IsAModelError(string body)
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateCampAsync();

        var response = await organizer.Client.PostAsync($"/api/camps/{campId}/custom-fields", Json(body));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), await response.Content.ReadAsStringAsync());
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.That(json.RootElement.GetProperty("errors").EnumerateObject().Select(e => e.Name),
            Has.Some.Contains("fieldType").IgnoreCase);
    }
}
