using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

// Regrese (domain#0, domain#12, domain#15): odeslání přihlášky vyžadovalo souhlas s podmínkami i u táborů bez
// podmínek a naopak neověřovalo dítě, zákonného zástupce, povinná vlastní pole, povinné dokumenty, otevřenou
// registraci ani opakované odeslání. Opětovné odeslání z PendingCompletion nechalo přihlášku v PendingCompletion.
public class ApplicationSubmitTests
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

    [Test]
    public async Task CampWithoutTerms_CanBeSubmitted_WithoutTermsConsent()
    {
        var campId = await _organizer.CreateOpenCampAsync(c => c.TermsEnabled = false);
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.CreateDraftAsync(campId);
        await parent.PutChildAsync(applicationId);
        await parent.PutGuardianAsync(applicationId);
        await parent.PutConsentsAsync(applicationId, campTerms: false);

        var submit = await parent.SubmitResponseAsync(applicationId);

        Assert.That(submit.StatusCode, Is.EqualTo(HttpStatusCode.OK), await submit.Content.ReadAsStringAsync());
    }

    [Test]
    public async Task CampWithTerms_StillRequiresTermsConsent()
    {
        var campId = await _organizer.CreateOpenCampAsync(c =>
        {
            c.TermsEnabled = true;
            c.TermsText = "Podmínky tábora";
        });
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.CreateDraftAsync(campId);
        await parent.PutChildAsync(applicationId);
        await parent.PutGuardianAsync(applicationId);
        await parent.PutConsentsAsync(applicationId, campTerms: false);

        var submit = await parent.SubmitResponseAsync(applicationId);

        Assert.That(submit.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task Submit_WithoutChild_IsRejected()
    {
        var campId = await _organizer.CreateOpenCampAsync();
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.CreateDraftAsync(campId);
        await parent.PutGuardianAsync(applicationId);
        await parent.PutConsentsAsync(applicationId);

        var submit = await parent.SubmitResponseAsync(applicationId);

        Assert.That(submit.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await submit.ErrorAsync(), Does.Contain("dítěti"));
    }

    [Test]
    public async Task Submit_WithoutGuardian_IsRejected()
    {
        var campId = await _organizer.CreateOpenCampAsync();
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.CreateDraftAsync(campId);
        await parent.PutChildAsync(applicationId);
        await parent.PutConsentsAsync(applicationId);

        var submit = await parent.SubmitResponseAsync(applicationId);

        Assert.That(submit.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await submit.ErrorAsync(), Does.Contain("zástupce"));
    }

    [Test]
    public async Task Submit_WithoutRequiredCustomField_IsRejected_AndSucceedsOnceFilled()
    {
        var campId = await _organizer.CreateOpenCampAsync();
        var create = await _organizer.Client.PostAsJsonAsync($"/api/camps/{campId}/custom-fields", new CreateCustomFieldRequest
        {
            FieldType = CustomFieldType.ShortText,
            Label = "Velikost trička",
            IsRequired = true,
        });
        Assert.That(create.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var fieldId = (await create.Content.ReadFromJsonAsync<CustomFieldResponse>())!.Id;

        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.CreateFilledDraftAsync(campId);

        var missing = await parent.SubmitResponseAsync(applicationId);
        Assert.That(missing.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await missing.ErrorAsync(), Does.Contain("Velikost trička"));

        var fill = await parent.Client.PutAsJsonAsync($"/api/applications/{applicationId}/custom-fields", new UpdateCustomFieldValuesRequest
        {
            Values = [new CustomFieldValueItemRequest { CustomFieldId = fieldId, Value = "M" }],
        });
        Assert.That(fill.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var submit = await parent.SubmitResponseAsync(applicationId);
        Assert.That(submit.StatusCode, Is.EqualTo(HttpStatusCode.OK), await submit.Content.ReadAsStringAsync());
    }

    [Test]
    public async Task Submit_WithoutRequiredDocument_IsRejected_AndSucceedsOnceUploaded()
    {
        var campId = await _organizer.CreateOpenCampAsync();
        var create = await _organizer.Client.PostAsJsonAsync($"/api/camps/{campId}/required-documents", new CreateRequiredDocumentRequest
        {
            Name = "Potvrzení od lékaře",
            SubmissionRequired = true,
        });
        Assert.That(create.StatusCode, Is.EqualTo(HttpStatusCode.Created), await create.Content.ReadAsStringAsync());
        var documentId = (await create.Content.ReadFromJsonAsync<RequiredDocumentResponse>())!.Id;

        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.CreateFilledDraftAsync(campId);

        var missing = await parent.SubmitResponseAsync(applicationId);
        Assert.That(missing.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await missing.ErrorAsync(), Does.Contain("Potvrzení od lékaře"));

        var upload = await parent.UploadDocumentAsync(applicationId, documentId);
        Assert.That(upload.StatusCode, Is.EqualTo(HttpStatusCode.Created), await upload.Content.ReadAsStringAsync());
        var submit = await parent.SubmitResponseAsync(applicationId);
        Assert.That(submit.StatusCode, Is.EqualTo(HttpStatusCode.OK), await submit.Content.ReadAsStringAsync());
    }

    [Test]
    public async Task Submit_AfterRegistrationClosed_IsRejected()
    {
        var campId = await _organizer.CreateOpenCampAsync();
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.CreateFilledDraftAsync(campId);
        Assert.That((await _organizer.SetRegistrationAsync(campId, false)).StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var submit = await parent.SubmitResponseAsync(applicationId);

        Assert.That(submit.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task RepeatedSubmit_IsRejected_AndDoesNotSendAnotherConfirmation()
    {
        var campId = await _organizer.CreateOpenCampAsync();
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.SubmitNewApplicationAsync(campId);
        var submittedAt = await _factory.WithDbAsync(db =>
            db.Applications.Where(a => a.Id == applicationId).Select(a => a.SubmittedAt).SingleAsync());

        var again = await parent.SubmitResponseAsync(applicationId);

        Assert.That(again.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(_factory.EmailQueue.EmailsTo(parent.Email).Count(e => e.TemplateCode == "application_confirmed"), Is.EqualTo(1));
        var submittedAtAfter = await _factory.WithDbAsync(db =>
            db.Applications.Where(a => a.Id == applicationId).Select(a => a.SubmittedAt).SingleAsync());
        Assert.That(submittedAtAfter, Is.EqualTo(submittedAt));
    }

    [Test]
    public async Task ResubmitFromPendingCompletion_ReturnsApplicationToNew_EvenWhenRegistrationClosed()
    {
        var campId = await _organizer.CreateOpenCampAsync();
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.SubmitNewApplicationAsync(campId);
        var pending = await _organizer.SetStatusResponseAsync(applicationId, ApplicationStatus.PendingCompletion);
        Assert.That(pending.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await _organizer.SetRegistrationAsync(campId, false)).StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var resubmit = await parent.SubmitResponseAsync(applicationId);

        Assert.That(resubmit.StatusCode, Is.EqualTo(HttpStatusCode.OK), await resubmit.Content.ReadAsStringAsync());
        var status = await _factory.WithDbAsync(db =>
            db.Applications.Where(a => a.Id == applicationId).Select(a => a.Status).SingleAsync());
        Assert.That(status, Is.EqualTo(ApplicationStatus.New));
    }
}

public static class DocumentUploads
{
    /// <summary>Uploads a small PDF; <paramref name="issuedOn"/> is the day written on the document (D-138), sent as the query parameter the endpoint takes, e.g. "2026-01-15T00:00:00".</summary>
    public static Task<HttpResponseMessage> UploadDocumentAsync(this ApiSession parent, Guid applicationId, Guid requiredDocumentId, string? issuedOn = null, Guid? draftProfileId = null, bool draftOnly = false)
    {
        var content = new MultipartFormDataContent();
        if (draftOnly) content.Add(new StringContent("true"), "draftOnly");
        if (draftProfileId is { } id) content.Add(new StringContent(id.ToString()), "draftProfileId");
        content.Add(new StringContent(requiredDocumentId.ToString()), "requiredDocumentId");
        var file = new ByteArrayContent("%PDF-1.4 test"u8.ToArray());
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        content.Add(file, "file", "potvrzeni.pdf");
        var query = issuedOn is null ? "" : $"?issuedOn={Uri.EscapeDataString(issuedOn)}";
        return parent.Client.PostAsync($"/api/applications/{applicationId}/documents{query}", content);
    }
}
