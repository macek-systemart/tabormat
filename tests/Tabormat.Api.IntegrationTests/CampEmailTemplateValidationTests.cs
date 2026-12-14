using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Tabormat.Api.IntegrationTests.Infrastructure;

namespace Tabormat.Api.IntegrationTests;

/// <summary>
/// Uložení e-mailové šablony tábora (průzkum 2026-11, O5 a O18): šablona s proměnnou, kterou e-mail neumí doplnit, se
/// dřív uložila a rodič pak dostal holý náhradní e-mail; prázdný předmět vrátil jen anglický titulek validace.
/// </summary>
public class CampEmailTemplateValidationTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory();

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private static string TemplateUrl(Guid campId) => $"/api/camps/{campId}/email-templates/application_approved";

    [Test]
    public async Task Put_UnknownVariable_Returns400WithTheReason_AndKeepsTheDefaultTemplate()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var campId = await organizer.CreateCampAsync();

        var response = await organizer.Client.PutAsJsonAsync(TemplateUrl(campId), new
        {
            subject = "Předmět {{neexistujici_promenna}}",
            body = "Dobrý den, {{childName}}.",
        });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await response.ErrorAsync(), Does.StartWith("Šablona obsahuje neznámé proměnné: {{neexistujici_promenna}}."));
        var stored = await organizer.Client.GetFromJsonAsync<JsonElement>(TemplateUrl(campId));
        Assert.That(stored.GetProperty("hasCustomVersion").GetBoolean(), Is.False, "nothing was saved");
    }

    [Test]
    public async Task Put_OfferedVariables_IsSaved()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var campId = await organizer.CreateCampAsync();

        var response = await organizer.Client.PutAsJsonAsync(TemplateUrl(campId), new
        {
            subject = "Schváleno: {{campName}}",
            body = "Dobrý den, přihláška na {{campName}} byla schválena.",
        });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
    }

    // Zdrojem hlášky je [Required] na DTO: česky, u pole, ne anglický titulek „One or more validation errors occurred.“.
    [TestCase("", "Dobrý den", "Subject", "Předmět je povinný.")]
    [TestCase("Předmět", "", "Body", "Text e-mailu je povinný.")]
    public async Task Put_EmptySubjectOrBody_Returns400WithTheCzechFieldMessage(string subject, string body, string field, string message)
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var campId = await organizer.CreateCampAsync();

        var response = await organizer.Client.PutAsJsonAsync(TemplateUrl(campId), new { subject, body });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        var errors = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors");
        Assert.That(errors.GetProperty(field).EnumerateArray().Select(m => m.GetString()), Does.Contain(message));
    }
}
