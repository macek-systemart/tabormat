using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using ClosedXML.Excel;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

// B6: soubor nahraný do vlastního pole typu Soubor pořadatel nikdy nestáhl, UI i exporty ukazovaly interní cestu
// úložiště a pole bez vlastní validace přijalo libovolný typ souboru.
public class CustomFieldFileTests
{
    private const string Label = "Lékařský posudek";
    private static readonly byte[] Pdf = "%PDF-1.4 posudek"u8.ToArray();

    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory(new Dictionary<string, string?>
    {
        ["FileStorage:BasePath"] = Path.Combine(Path.GetTempPath(), "tabormat-it-uploads"),
    });

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    /// <summary>Tábor se souborovým polem; rodič má odeslanou přihlášku i neodeslaný draft, každou s nahraným souborem.</summary>
    private sealed record Scenario(
        ApiSession Organizer, ApiSession Parent, ApiSession Admin, Guid CampId, Guid FieldId, Guid SubmittedId, Guid DraftId);

    private async Task<Scenario> CreateScenarioAsync(Action<CreateCustomFieldRequest>? configureField = null)
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var fieldId = await CreateFileFieldAsync(organizer, campId, configureField);
        var parent = await _factory.RegisterParentAsync();
        // A parent uploads a file only while the application is a draft (or returned for completion, D-143), so the application is sent after its file is there.
        var submittedId = await parent.CreateFilledDraftAsync(campId, "Odeslaný");
        var draftId = await parent.CreateFilledDraftAsync(campId, "Rozpracovaný");
        foreach (var applicationId in new[] { submittedId, draftId })
        {
            await CampFlow.EnsureAsync(await UploadAsync(parent, applicationId, fieldId, "posudek-dite.pdf", Pdf), HttpStatusCode.OK, "upload file");
        }

        await CampFlow.EnsureAsync(await parent.SubmitResponseAsync(submittedId), HttpStatusCode.OK, "submit");
        return new Scenario(organizer, parent, await _factory.LoginAdminAsync(), campId, fieldId, submittedId, draftId);
    }

    private static async Task<Guid> CreateFileFieldAsync(ApiSession organizer, Guid campId, Action<CreateCustomFieldRequest>? configure = null)
    {
        var request = new CreateCustomFieldRequest { FieldType = CustomFieldType.File, Label = Label };
        configure?.Invoke(request);
        var response = await organizer.Client.PostAsJsonAsync($"/api/camps/{campId}/custom-fields", request);
        await CampFlow.EnsureAsync(response, HttpStatusCode.Created, "create file field");
        return (await response.Content.ReadFromJsonAsync<CustomFieldResponse>())!.Id;
    }

    private static Task<HttpResponseMessage> UploadAsync(ApiSession parent, Guid applicationId, Guid fieldId, string fileName, byte[] bytes)
    {
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        return parent.Client.PostAsync($"/api/applications/{applicationId}/custom-fields/{fieldId}/file",
            new MultipartFormDataContent { { file, "file", fileName } });
    }

    private static string FileUrl(Guid applicationId, Guid fieldId) => $"/api/applications/{applicationId}/custom-fields/{fieldId}/file";

    private static async Task AssertDownloadAsync(HttpResponseMessage response)
    {
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        Assert.That(await response.Content.ReadAsByteArrayAsync(), Is.EqualTo(Pdf));
        Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/pdf"));
        Assert.That(response.Content.Headers.ContentDisposition?.DispositionType, Is.EqualTo("attachment"));
        var fileName = response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"');
        Assert.That(fileName, Is.EqualTo(Label + ".pdf"));
        Assert.That(response.Headers.GetValues("X-Content-Type-Options"), Has.Member("nosniff"));
    }

    [Test]
    public async Task Organizer_DownloadsTheFileOfASubmittedApplication_AsAnAttachment()
    {
        var s = await CreateScenarioAsync();

        await AssertDownloadAsync(await s.Organizer.Client.GetAsync(FileUrl(s.SubmittedId, s.FieldId)));
    }

    [Test]
    public async Task ParentOwner_AndAdmin_DownloadTheFile()
    {
        var s = await CreateScenarioAsync();

        await AssertDownloadAsync(await s.Parent.Client.GetAsync(FileUrl(s.SubmittedId, s.FieldId)));
        await AssertDownloadAsync(await s.Admin.Client.GetAsync(FileUrl(s.SubmittedId, s.FieldId)));
    }

    [Test]
    public async Task Anonymous_IsUnauthorized()
    {
        var s = await CreateScenarioAsync();

        var response = await _factory.CreateClient().GetAsync(FileUrl(s.SubmittedId, s.FieldId));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    [Test]
    public async Task ForeignParent_AndForeignOrganizer_AreForbidden()
    {
        var s = await CreateScenarioAsync();
        var foreignParent = await _factory.RegisterParentAsync();
        var foreignOrganizer = await _factory.RegisterReadyOrganizerAsync();

        foreach (var foreigner in new[] { foreignParent, foreignOrganizer })
        {
            var response = await foreigner.Client.GetAsync(FileUrl(s.SubmittedId, s.FieldId));
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden), $"{foreigner.Role}: {await response.Content.ReadAsStringAsync()}");
        }
    }

    [Test]
    public async Task DraftFile_IsNotFoundForOrganizer_ButDownloadableByParentAndAdmin()
    {
        var s = await CreateScenarioAsync();

        var organizer = await s.Organizer.Client.GetAsync(FileUrl(s.DraftId, s.FieldId));
        Assert.That(organizer.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), await organizer.Content.ReadAsStringAsync());

        await AssertDownloadAsync(await s.Parent.Client.GetAsync(FileUrl(s.DraftId, s.FieldId)));
        await AssertDownloadAsync(await s.Admin.Client.GetAsync(FileUrl(s.DraftId, s.FieldId)));
    }

    [Test]
    public async Task FieldWithoutAnUploadedFile_IsNotFound()
    {
        var s = await CreateScenarioAsync();
        var emptyFieldId = await CreateFileFieldAsync(s.Organizer, s.CampId);

        var response = await s.Organizer.Client.GetAsync(FileUrl(s.SubmittedId, emptyFieldId));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), await response.Content.ReadAsStringAsync());
    }

    [Test]
    public async Task FileOfAFieldType_OtherThanFile_IsNotFound()
    {
        var s = await CreateScenarioAsync();
        var textField = await s.Organizer.Client.PostAsJsonAsync($"/api/camps/{s.CampId}/custom-fields",
            new CreateCustomFieldRequest { FieldType = CustomFieldType.ShortText, Label = "Poznámka" });
        await CampFlow.EnsureAsync(textField, HttpStatusCode.Created, "create text field");
        var textFieldId = (await textField.Content.ReadFromJsonAsync<CustomFieldResponse>())!.Id;

        var response = await s.Organizer.Client.GetAsync(FileUrl(s.SubmittedId, textFieldId));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), await response.Content.ReadAsStringAsync());
    }

    // Klient dostane jen název souboru a odkaz na stažení si sestaví sám; cesta v úložišti se nevydává nikde.
    [Test]
    public async Task ApplicationCustomFields_ExposeTheFileNameInsteadOfTheStoragePath()
    {
        var s = await CreateScenarioAsync();

        var response = await s.Organizer.Client.GetAsync($"/api/applications/{s.SubmittedId}/custom-fields");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var body = await response.Content.ReadAsStringAsync();
        Assert.That(body, Does.Not.Contain("custom-fields/").And.Not.Contain("fileValue"));
        var item = (await response.Content.ReadFromJsonAsync<GetApplicationCustomFieldValuesResponse>())!.Values.Single(v => v.CustomFieldId == s.FieldId);
        Assert.That(item.FileName, Is.EqualTo(Label + ".pdf"));
    }

    [Test]
    public async Task Uploads_ToAFieldWithoutOwnValidation_AreLimitedToTheDefaultWhitelist()
    {
        var s = await CreateScenarioAsync();

        // The draft: a sent application takes no upload from the parent any more (D-143).
        var executable = await UploadAsync(s.Parent, s.DraftId, s.FieldId, "skodlivy.exe", Pdf);
        Assert.That(executable.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), await executable.Content.ReadAsStringAsync());
        Assert.That(await executable.ErrorAsync(), Does.StartWith("Typ souboru 'exe' není povolen. Povolené typy: pdf, jpg"));

        var oversized = await UploadAsync(s.Parent, s.DraftId, s.FieldId, "obrovsky.pdf", new byte[10 * 1024 * 1024 + 1]);
        Assert.That(oversized.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), await oversized.Content.ReadAsStringAsync());
        Assert.That(await oversized.ErrorAsync(), Is.EqualTo("Soubor překračuje maximální povolenou velikost 10 MB."));

        // Odmítnuté nahrání nepřepsalo původní soubor.
        await AssertDownloadAsync(await s.Parent.Client.GetAsync(FileUrl(s.DraftId, s.FieldId)));
    }

    [Test]
    public async Task Uploads_ToAFieldWithOwnValidation_FollowTheFieldRules()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var fieldId = await CreateFileFieldAsync(organizer, campId, f => f.ValidationAllowedFileTypes = ["zip"]);
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.CreateFilledDraftAsync(campId);

        var zip = await UploadAsync(parent, applicationId, fieldId, "prilohy.zip", Pdf);
        Assert.That(zip.StatusCode, Is.EqualTo(HttpStatusCode.OK), await zip.Content.ReadAsStringAsync());

        var pdf = await UploadAsync(parent, applicationId, fieldId, "posudek.pdf", Pdf);
        Assert.That(pdf.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), await pdf.Content.ReadAsStringAsync());

        // The organizer reads the file once the application is sent (a draft is not found for him).
        await CampFlow.EnsureAsync(await parent.SubmitResponseAsync(applicationId), HttpStatusCode.OK, "submit");

        // Neznámý typ se nikdy nevydá pod vlastním aktivním typem.
        var download = await organizer.Client.GetAsync(FileUrl(applicationId, fieldId));
        Assert.That(download.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(download.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/octet-stream"));
        Assert.That(download.Content.Headers.ContentDisposition?.DispositionType, Is.EqualTo("attachment"));
    }

    [Test]
    public async Task Exports_ShowTheFileName_NotTheStoragePath()
    {
        var s = await CreateScenarioAsync();

        var csv = await s.Organizer.Client.GetStringAsync($"/api/camps/{s.CampId}/participants/export");
        Assert.That(csv, Does.Contain(Label + ".pdf"));
        Assert.That(csv, Does.Not.Contain("custom-fields/"));

        var excel = await s.Organizer.Client.GetByteArrayAsync($"/api/camps/{s.CampId}/participants/export-excel");
        using var workbook = new XLWorkbook(new MemoryStream(excel));
        var cells = workbook.Worksheet(1).CellsUsed().Select(c => c.GetString()).ToList();
        Assert.That(cells, Does.Contain(Label + ".pdf"));
        Assert.That(cells.Any(c => c.Contains("custom-fields/")), Is.False);
    }
}
