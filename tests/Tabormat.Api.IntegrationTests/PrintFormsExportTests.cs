using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.IntegrationTests;

// Regrese (domain#24): ZIP tiskových přihlášek načítal data každé přihlášky zvlášť (~7 dotazů na PDF). Dávkové
// načtení (Contains + Include vlastních polí) tu běží nad PostgreSQL; neodeslaný draft se do ZIPu nedostane.
public class PrintFormsExportTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory();

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    [Test]
    public async Task ExportPrintForms_SubmittedApplications_ReturnsOnePdfPerChild()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var parent = await _factory.RegisterParentAsync();
        var first = await parent.SubmitNewApplicationAsync(campId, "Tomáš");
        var second = await parent.SubmitNewApplicationAsync(campId, "Jakub");
        var draft = await parent.CreateDraftAsync(campId);
        await parent.PutChildAsync(draft, "Rozpracovaný");

        var response = await organizer.Client.PostAsJsonAsync(
            $"/api/camps/{campId}/participants/export-print-forms",
            new ExportPrintFormsRequest { ApplicationIds = new List<Guid> { first, second, draft } });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/zip"));
        using var archive = new ZipArchive(await response.Content.ReadAsStreamAsync(), ZipArchiveMode.Read);
        var names = archive.Entries.Select(e => e.Name).ToList();
        Assert.That(names, Has.Count.EqualTo(2));
        Assert.That(names, Has.One.EqualTo($"prihlaska_Tomáš_Testovací_{first:N}.pdf"));
        Assert.That(names, Has.One.EqualTo($"prihlaska_Jakub_Testovací_{second:N}.pdf"));
        foreach (var entry in archive.Entries)
        {
            using var pdf = entry.Open();
            var header = new byte[4];
            await pdf.ReadExactlyAsync(header);
            Assert.That(header, Is.EqualTo("%PDF"u8.ToArray()), entry.Name);
        }
    }

    [Test]
    public async Task ExportPrintForms_OtherOrganizersCamp_Returns403()
    {
        var owner = await _factory.RegisterReadyOrganizerAsync();
        var campId = await owner.CreateOpenCampAsync();
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.SubmitNewApplicationAsync(campId);
        var stranger = await _factory.RegisterReadyOrganizerAsync();

        var response = await stranger.Client.PostAsJsonAsync(
            $"/api/camps/{campId}/participants/export-print-forms",
            new ExportPrintFormsRequest { ApplicationIds = new List<Guid> { applicationId } });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
    }
}
