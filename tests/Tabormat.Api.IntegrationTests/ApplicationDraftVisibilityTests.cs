using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Authorization;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

// Regrese (domain#4, gdpr-email#7, gdpr-email#16): neodeslané drafty (bez souhlasů rodiče) se pořadateli ukazovaly
// v seznamu účastníků, šly schválit a dostávaly hromadné e-maily; sourozenci dostávali stejný e-mail vícekrát.
public class ApplicationDraftVisibilityTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory(new Dictionary<string, string?>
    {
        ["FileStorage:BasePath"] = Path.Combine(Path.GetTempPath(), "tabormat-it-uploads"),
    });

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    [Test]
    public async Task Organizer_DoesNotSeeOrProcessUnsubmittedDrafts()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var submittingParent = await _factory.RegisterParentAsync();
        var submittedId = await submittingParent.SubmitNewApplicationAsync(campId);
        var draftParent = await _factory.RegisterParentAsync();
        var draftId = await draftParent.CreateDraftAsync(campId);
        await draftParent.PutChildAsync(draftId, "Rozpracovaný");

        var participants = await organizer.Client.GetFromJsonAsync<PaginatedResponse<ParticipantListItemResponse>>(
            $"/api/camps/{campId}/participants?page=1&pageSize=100");
        Assert.That(participants!.Items.Select(p => p.ApplicationId), Is.EqualTo(new[] { submittedId }));
        Assert.That(participants.TotalCount, Is.EqualTo(1));

        var approveDraft = await organizer.SetStatusResponseAsync(draftId, ApplicationStatus.Approved);
        Assert.That(approveDraft.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

        var draftDetail = await organizer.Client.GetAsync($"/api/applications/{draftId}");
        Assert.That(draftDetail.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

        var export = await organizer.Client.GetStringAsync($"/api/camps/{campId}/participants/export");
        Assert.That(export, Does.Not.Contain("Rozpracovaný"));

        var bulkEmail = await organizer.Client.PostAsync($"/api/camps/{campId}/participants/bulk-email",
            new MultipartFormDataContent
            {
                { new StringContent("Informace k táboru"), "Subject" },
                { new StringContent("Dobrý den, posíláme informace."), "Body" },
            });
        Assert.That(bulkEmail.StatusCode, Is.EqualTo(HttpStatusCode.Accepted), await bulkEmail.Content.ReadAsStringAsync());
        Assert.That(_factory.EmailQueue.EmailsTo(submittingParent.Email).Count(e => e.TemplateCode == "bulk_email"), Is.EqualTo(1));
        Assert.That(_factory.EmailQueue.EmailsTo(draftParent.Email).Count(e => e.TemplateCode == "bulk_email"), Is.EqualTo(0));
    }

    /// <summary>
    /// Pořadatel s táborem a nepovinným dokumentem; rodič má na táboře neodeslaný draft (dítě, zástupce, souhlasy
    /// a nahraný dokument) a jednu odeslanou přihlášku se stejnými podzdroji.
    /// </summary>
    private sealed record DraftScenario(
        ApiSession Organizer, ApiSession Parent, ApiSession Admin, Guid CampId,
        Guid DraftId, Guid DraftDocumentId, Guid SubmittedId, Guid SubmittedDocumentId);

    private async Task<DraftScenario> CreateDraftScenarioAsync()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var requiredDocumentId = await organizer.CreateRequiredDocumentAsync(campId, submissionRequired: false);
        var parent = await _factory.RegisterParentAsync();
        var draftId = await parent.CreateFilledDraftAsync(campId, "Rozpracovaný");
        var draftDocumentId = await UploadAsync(parent, draftId, requiredDocumentId);
        var submittedId = await parent.SubmitNewApplicationAsync(campId, "Odeslaný");
        var submittedDocumentId = await UploadAsync(parent, submittedId, requiredDocumentId);
        return new DraftScenario(organizer, parent, await _factory.LoginAdminAsync(), campId,
            draftId, draftDocumentId, submittedId, submittedDocumentId);
    }

    private static async Task<Guid> UploadAsync(ApiSession parent, Guid applicationId, Guid requiredDocumentId)
    {
        var upload = await parent.UploadDocumentAsync(applicationId, requiredDocumentId);
        await CampFlow.EnsureAsync(upload, HttpStatusCode.Created, "upload document");
        return (await upload.Content.ReadFromJsonAsync<UploadApplicationDocumentResponse>())!.DocumentId;
    }

    private static async Task AssertHiddenFromOrganizerOnlyAsync(
        DraftScenario s, string draftUrl, string submittedUrl, string expectedError)
    {
        var organizerDraft = await s.Organizer.Client.GetAsync(draftUrl);
        Assert.That(organizerDraft.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), await organizerDraft.Content.ReadAsStringAsync());
        Assert.That(await organizerDraft.ErrorAsync(), Is.EqualTo(expectedError));

        // Stejný podzdroj odeslané přihlášky pořadatel vidí — 404 výše způsobuje jen neodeslaný stav.
        var organizerSubmitted = await s.Organizer.Client.GetAsync(submittedUrl);
        Assert.That(organizerSubmitted.StatusCode, Is.EqualTo(HttpStatusCode.OK), await organizerSubmitted.Content.ReadAsStringAsync());

        var parentDraft = await s.Parent.Client.GetAsync(draftUrl);
        Assert.That(parentDraft.StatusCode, Is.EqualTo(HttpStatusCode.OK), await parentDraft.Content.ReadAsStringAsync());

        var adminDraft = await s.Admin.Client.GetAsync(draftUrl);
        Assert.That(adminDraft.StatusCode, Is.EqualTo(HttpStatusCode.OK), await adminDraft.Content.ReadAsStringAsync());
    }

    // Regrese (domain#4, gdpr-email#7): podzdroje přihlášky podle ID (dítě s RČ a zdravotními omezeními, zástupci,
    // souhlasy, vlastní pole, dokumenty) vydávaly pořadateli neodeslaný draft, který mu jinak neexistuje.
    [TestCase("child")]
    [TestCase("guardians")]
    [TestCase("consents")]
    [TestCase("custom-fields")]
    [TestCase("documents")]
    public async Task DraftSubResource_IsNotFoundForOrganizer_ButVisibleToParentAndAdmin(string subResource)
    {
        var s = await CreateDraftScenarioAsync();

        await AssertHiddenFromOrganizerOnlyAsync(s,
            $"/api/applications/{s.DraftId}/{subResource}",
            $"/api/applications/{s.SubmittedId}/{subResource}",
            "Přihláška nenalezena.");
    }

    [Test]
    public async Task DraftDocumentFile_IsNotFoundForOrganizer_ButDownloadableByParentAndAdmin()
    {
        var s = await CreateDraftScenarioAsync();

        await AssertHiddenFromOrganizerOnlyAsync(s,
            $"/api/applications/{s.DraftId}/documents/{s.DraftDocumentId}/file",
            $"/api/applications/{s.SubmittedId}/documents/{s.SubmittedDocumentId}/file",
            "Dokument nenalezen.");
    }

    private const string DraftNotFound = "Přihláška nenalezena.";

    /// <summary>
    /// GET endpointy běžícího API pod <c>api/applications/{applicationId}</c> (detail i podzdroje). Bere je ze směrování,
    /// takže nový podzdroj přihlášky test zahrne sám. <c>ParentOnly</c> jsou trasy s politikou <c>RequireParent</c> (např. dokumenty k znovupoužití,
    /// D-140): pořadatel je nevidí ani u odeslané přihlášky, takže u nich platí 403 místo rozlišení draftu.
    /// </summary>
    private List<(string Route, bool ParentOnly)> ApplicationGetRoutes() =>
        _factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods.Contains("GET") == true)
            .Where(e => (e.RoutePattern.RawText ?? "").StartsWith("api/applications/{applicationId}", StringComparison.OrdinalIgnoreCase))
            .Select(e => (Route: e.RoutePattern.RawText ?? "", ParentOnly: e.Metadata.GetOrderedMetadata<IAuthorizeData>().Any(a => a.Policy == PolicyNames.RequireParent)))
            .Distinct()
            .OrderBy(r => r.Route, StringComparer.Ordinal)
            .ToList();

    // Audit A5: každý GET přihlášky a jejích podzdrojů odpovídá pořadateli u neodeslaného draftu 404 (D-019, D-031) a u
    // odeslané přihlášky téhož tábora 200 — 404 tedy způsobuje jen neodeslaný stav, ne chybějící data. Trasy čte ze
    // směrování: nový GET podzdroj se otestuje sám, s neznámým parametrem trasy test selže, dokud ho sem někdo nedoplní.
    [Test]
    public async Task EveryApplicationGet_IsNotFoundForOrganizerWhileDraft_AndAnsweredOnceSubmitted()
    {
        // A file is uploaded to a draft only (D-143), so the question comes first and the second application gets its file before it is sent.
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var fieldId = await CreateFileFieldAsync(organizer, campId);
        var requiredDocumentId = await organizer.CreateRequiredDocumentAsync(campId, submissionRequired: false);
        var parent = await _factory.RegisterParentAsync();
        var draftId = await parent.CreateFilledDraftAsync(campId, "Rozpracovaný");
        var draftDocumentId = await UploadAsync(parent, draftId, requiredDocumentId);
        var submittedId = await parent.CreateFilledDraftAsync(campId, "Odeslaný");
        var submittedDocumentId = await UploadAsync(parent, submittedId, requiredDocumentId);
        foreach (var applicationId in new[] { draftId, submittedId })
        {
            await CampFlow.EnsureAsync(await UploadFieldFileAsync(parent, applicationId, fieldId), HttpStatusCode.OK, "upload field file");
        }

        await CampFlow.EnsureAsync(await parent.SubmitResponseAsync(submittedId), HttpStatusCode.OK, "submit");
        var s = new DraftScenario(organizer, parent, await _factory.LoginAdminAsync(), campId, draftId, draftDocumentId, submittedId, submittedDocumentId);

        var routes = ApplicationGetRoutes();
        Assert.That(routes, Has.Count.GreaterThanOrEqualTo(10), "the sweep must see the application GET actions:\n" + string.Join("\n", routes.Select(r => r.Route)));

        var failures = new List<string>();
        foreach (var (route, parentOnly) in routes)
        {
            var draftUrl = Resolve(route, s.DraftId, s.DraftDocumentId, fieldId);
            var submittedUrl = Resolve(route, s.SubmittedId, s.SubmittedDocumentId, fieldId);
            if (draftUrl.Contains('{') || submittedUrl.Contains('{'))
            {
                failures.Add($"{route}: unknown route parameter, extend Resolve");
                continue;
            }

            if (parentOnly)
            {
                foreach (var (stage, url) in new[] { ("draft", draftUrl), ("submitted", submittedUrl) })
                {
                    var forbidden = await s.Organizer.Client.GetAsync(url);
                    if (forbidden.StatusCode != HttpStatusCode.Forbidden)
                    {
                        failures.Add($"{route} ({stage}, parent only): expected 403 for the organizer, got {(int)forbidden.StatusCode} {await forbidden.ErrorAsync()}");
                    }
                }

                continue;
            }

            // Dokument draftu hlásí „Dokument nenalezen.“ (D-031), všechno ostatní „Přihláška nenalezena.“.
            var expectedError = route.Contains("{documentId}", StringComparison.OrdinalIgnoreCase) ? "Dokument nenalezen." : DraftNotFound;
            var draft = await s.Organizer.Client.GetAsync(draftUrl);
            var draftError = await draft.ErrorAsync();
            if (draft.StatusCode != HttpStatusCode.NotFound || draftError != expectedError)
            {
                failures.Add($"{route} (draft): expected 404 '{expectedError}', got {(int)draft.StatusCode} {draftError}");
            }

            var submitted = await s.Organizer.Client.GetAsync(submittedUrl);
            if (submitted.StatusCode != HttpStatusCode.OK)
            {
                failures.Add($"{route} (submitted): expected 200, got {(int)submitted.StatusCode} {await submitted.ErrorAsync()}");
            }
        }

        Assert.That(failures, Is.Empty, string.Join("\n", failures));
    }

    private static string Resolve(string route, Guid applicationId, Guid documentId, Guid customFieldId) =>
        "/" + RouteParameter("applicationId").Replace(
            RouteParameter("documentId").Replace(
                RouteParameter("customFieldId").Replace(route, customFieldId.ToString()),
                documentId.ToString()),
            applicationId.ToString());

    private static Regex RouteParameter(string name) => new(@"\{" + name + @"(:[^}]*)?\}", RegexOptions.IgnoreCase);

    private static async Task<Guid> CreateFileFieldAsync(ApiSession organizer, Guid campId)
    {
        var response = await organizer.Client.PostAsJsonAsync($"/api/camps/{campId}/custom-fields",
            new CreateCustomFieldRequest { FieldType = CustomFieldType.File, Label = "Lékařský posudek" });
        await CampFlow.EnsureAsync(response, HttpStatusCode.Created, "create file field");
        return (await response.Content.ReadFromJsonAsync<CustomFieldResponse>())!.Id;
    }

    private static Task<HttpResponseMessage> UploadFieldFileAsync(ApiSession parent, Guid applicationId, Guid fieldId)
    {
        var file = new ByteArrayContent("%PDF-1.4 posudek"u8.ToArray());
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        return parent.Client.PostAsync($"/api/applications/{applicationId}/custom-fields/{fieldId}/file",
            new MultipartFormDataContent { { file, "file", "posudek.pdf" } });
    }

    /// <summary>Scénář, ve kterém pořadatel může fakturovat: fakturační údaje s IČO a schválená odeslaná přihláška.</summary>
    private async Task<DraftScenario> CreateInvoiceableDraftScenarioAsync()
    {
        var s = await CreateDraftScenarioAsync();
        await _factory.CompleteBillingAsync(s.Organizer);
        await CampFlow.EnsureAsync(await s.Organizer.SetStatusResponseAsync(s.SubmittedId, ApplicationStatus.Approved), HttpStatusCode.OK, "approve");
        return s;
    }

    private static async Task AssertDraftNotFoundAsync(HttpResponseMessage response)
    {
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), await response.Content.ReadAsStringAsync());
        Assert.That(await response.ErrorAsync(), Is.EqualTo(DraftNotFound));
    }

    private static Task<HttpResponseMessage> ReviewAsync(ApiSession session, Guid applicationId, Guid documentId) =>
        session.Client.PatchAsJsonAsync($"/api/applications/{applicationId}/documents/{documentId}/review",
            new ReviewDocumentRequest { NewStatus = ApplicationDocumentStatus.Approved });

    private static Task<HttpResponseMessage> GenerateAsync(ApiSession session, Guid applicationId) =>
        session.Client.PostAsJsonAsync($"/api/applications/{applicationId}/invoices/generate", new GenerateInvoiceRequest());

    private Task<int> InvoiceCountAsync(Guid applicationId) =>
        _factory.WithDbAsync(db => db.Invoices.CountAsync(i => i.ApplicationId == applicationId));

    // Regrese I7a-backend#1: drafty byly pořadateli skryté jen na čtecích cestách (I3); dokument neodeslaného draftu
    // šel přesto schválit/zamítnout (a rodič dostal e-mail o kontrole přihlášky, kterou ještě neodeslal).
    // D-050: admin draft vidí, ale dokument nekontroluje (za pořadatele nejedná).
    [Test]
    public async Task DraftDocumentReview_IsNotFoundForOrganizer_AndRefusedToAdmin()
    {
        var s = await CreateDraftScenarioAsync();

        await AssertDraftNotFoundAsync(await ReviewAsync(s.Organizer, s.DraftId, s.DraftDocumentId));

        var submitted = await ReviewAsync(s.Organizer, s.SubmittedId, s.SubmittedDocumentId);
        Assert.That(submitted.StatusCode, Is.EqualTo(HttpStatusCode.OK), await submitted.Content.ReadAsStringAsync());
        await AssertAdminRefusedAsync(await ReviewAsync(s.Admin, s.DraftId, s.DraftDocumentId));
    }

    private static async Task AssertAdminRefusedAsync(HttpResponseMessage response)
    {
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden), await response.Content.ReadAsStringAsync());
        Assert.That(await response.ErrorAsync(), Is.EqualTo("Administrátor nemůže jednat za rodiče ani pořadatele."));
    }

    // Regrese I7a-backend#1: historie e-mailů přihlášky vydávala pořadateli i neodeslaný draft.
    [Test]
    public async Task DraftEmailHistory_IsNotFoundForOrganizer_ButVisibleToAdmin()
    {
        var s = await CreateDraftScenarioAsync();

        await AssertDraftNotFoundAsync(await s.Organizer.Client.GetAsync($"/api/applications/{s.DraftId}/emails"));

        var submitted = await s.Organizer.Client.GetAsync($"/api/applications/{s.SubmittedId}/emails");
        Assert.That(submitted.StatusCode, Is.EqualTo(HttpStatusCode.OK), await submitted.Content.ReadAsStringAsync());
        var admin = await s.Admin.Client.GetAsync($"/api/applications/{s.DraftId}/emails");
        Assert.That(admin.StatusCode, Is.EqualTo(HttpStatusCode.OK), await admin.Content.ReadAsStringAsync());
    }

    // Regrese I7a-backend#1: generování faktury odpovídalo pro draft „lze jen pro schválené přihlášky“, tedy
    // prozradilo, že přihláška existuje; pořadateli draft neexistuje ani na zapisujících cestách.
    [Test]
    public async Task DraftInvoiceGenerate_IsNotFoundForOrganizer()
    {
        var s = await CreateInvoiceableDraftScenarioAsync();

        await AssertDraftNotFoundAsync(await GenerateAsync(s.Organizer, s.DraftId));

        var submitted = await GenerateAsync(s.Organizer, s.SubmittedId);
        Assert.That(submitted.StatusCode, Is.EqualTo(HttpStatusCode.Created), await submitted.Content.ReadAsStringAsync());
        // Admin draft vidí, ale fakturu negeneruje (D-050: za pořadatele nejedná).
        await AssertAdminRefusedAsync(await GenerateAsync(s.Admin, s.DraftId));
        Assert.That(await InvoiceCountAsync(s.DraftId), Is.Zero);
    }

    [Test]
    public async Task DraftInvoiceUpload_IsNotFoundForOrganizer()
    {
        var s = await CreateInvoiceableDraftScenarioAsync();

        await AssertDraftNotFoundAsync(await s.Organizer.UploadInvoiceAsync(s.DraftId, 3000));

        var submitted = await s.Organizer.UploadInvoiceAsync(s.SubmittedId, 3000);
        Assert.That(submitted.StatusCode, Is.EqualTo(HttpStatusCode.Created), await submitted.Content.ReadAsStringAsync());
        // D-050: admin fakturu nenahrává.
        await AssertAdminRefusedAsync(await s.Admin.UploadInvoiceAsync(s.DraftId, 3000));
        Assert.That(await InvoiceCountAsync(s.DraftId), Is.Zero);
    }

    // Hromadné generování draft přeskočí stejně jako jednotlivé: položka neuspěje s „Přihláška nenalezena.“.
    [Test]
    public async Task BulkInvoiceGenerate_SkipsDraftAsNotFound()
    {
        var s = await CreateInvoiceableDraftScenarioAsync();

        var response = await s.Organizer.Client.PostAsJsonAsync($"/api/camps/{s.CampId}/invoices/generate-bulk",
            new BulkGenerateInvoiceRequest { ApplicationIds = [s.DraftId, s.SubmittedId] });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        var body = (await response.Content.ReadFromJsonAsync<BulkGenerateInvoiceResponse>())!;
        Assert.That(body.SuccessCount, Is.EqualTo(1));
        Assert.That(body.FailureCount, Is.EqualTo(1));
        var draft = body.Results.Single(r => r.ApplicationId == s.DraftId);
        Assert.That(draft.Success, Is.False);
        Assert.That(draft.Error, Is.EqualTo(DraftNotFound));
        Assert.That(body.Results.Single(r => r.ApplicationId == s.SubmittedId).Success, Is.True);
        Assert.That(await InvoiceCountAsync(s.DraftId), Is.Zero);
    }

    [Test]
    public async Task BulkEmail_ToSiblings_IsSentOncePerParent()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var parent = await _factory.RegisterParentAsync();
        var first = await parent.SubmitNewApplicationAsync(campId, "Tomáš");
        var second = await parent.SubmitNewApplicationAsync(campId, "Anna");

        var content = new MultipartFormDataContent
        {
            { new StringContent("Informace k táboru"), "Subject" },
            { new StringContent("Dobrý den."), "Body" },
            { new StringContent(first.ToString()), "ApplicationIds" },
            { new StringContent(second.ToString()), "ApplicationIds" },
        };
        var response = await organizer.Client.PostAsync($"/api/camps/{campId}/participants/bulk-email", content);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Accepted), await response.Content.ReadAsStringAsync());
        var body = await response.Content.ReadFromJsonAsync<BulkEmailResponse>();
        Assert.That(body!.RecipientCount, Is.EqualTo(1));
        Assert.That(_factory.EmailQueue.EmailsTo(parent.Email).Count(e => e.TemplateCode == "bulk_email"), Is.EqualTo(1));
    }
}
