using System.Net;
using System.Net.Http.Json;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.IntegrationTests;

// Regrese: náhled e-mailové šablony v editoru pořadatele posílá jen kód šablony (bez applicationId); API vázalo
// chybějící parametr jako Guid.Empty a odpovídalo 404 „Přihláška … nenalezena“, takže náhled nikdy nefungoval.
// Bez přihlášky se teď vykreslí ukázková data tábora a pořadatele.
public class EmailTemplatePreviewTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory();

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    [Test]
    public async Task Preview_WithoutApplication_RendersCampSampleData()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var campName = $"IT náhled {Guid.NewGuid():N}";
        var campId = await organizer.CreateCampAsync(c => c.Name = campName);

        var response = await organizer.Client.GetAsync($"/api/camps/{campId}/email-templates/application_confirmed/preview");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        var preview = (await response.Content.ReadFromJsonAsync<RenderedEmailResponse>())!;
        Assert.Multiple(() =>
        {
            Assert.That(preview.Subject, Is.EqualTo($"Přihláška přijata ke zpracování – {campName}"));
            Assert.That(preview.Body, Does.Contain(campName));
            Assert.That(preview.Body, Does.Contain("IT Tábory z.s."));
            Assert.That(preview.Body, Does.Not.Contain("{{"));
        });
    }

    [Test]
    public async Task Preview_AnotherOrganizersCamp_Returns403()
    {
        var owner = await _factory.RegisterOrganizerAsync();
        var campId = await owner.CreateCampAsync();
        var other = await _factory.RegisterOrganizerAsync();

        var response = await other.Client.GetAsync($"/api/camps/{campId}/email-templates/application_confirmed/preview");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
    }

    [Test]
    public async Task Preview_Anonymous_Returns401()
    {
        var owner = await _factory.RegisterOrganizerAsync();
        var campId = await owner.CreateCampAsync();

        var response = await _factory.CreateClient().GetAsync($"/api/camps/{campId}/email-templates/application_confirmed/preview");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    [Test]
    public async Task Preview_UnknownTemplate_Returns404()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var campId = await organizer.CreateCampAsync();

        var response = await organizer.Client.GetAsync($"/api/camps/{campId}/email-templates/no_such_template/preview");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That(await response.ErrorAsync(), Is.EqualTo("E-mailová šablona s kódem 'no_such_template' nenalezena."));
    }
}
