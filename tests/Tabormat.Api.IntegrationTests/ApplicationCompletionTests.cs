using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

// B-022, B-056, B-100: what the organizer writes when asking for completion went only into the parent's e-mail and the
// rejection reason was nowhere in the detail. Both are in GET api/applications/{id} for the parent and the organizer;
// the parent edits the application while it waits for completion and resubmits it, the organizer still sees the request.
public class ApplicationCompletionTests
{
    private const string Message = "Doplňte prosím kartičku pojišťovny.";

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

    private static Task<HttpResponseMessage> RequestCompletionAsync(ApiSession organizer, Guid applicationId, string? message) =>
        organizer.Client.PatchAsJsonAsync($"/api/applications/{applicationId}/status", new UpdateApplicationStatusRequest
        {
            NewStatus = ApplicationStatus.PendingCompletion,
            CompletionMessage = message,
        });

    private static async Task<ApplicationDetailResponse> DetailAsync(ApiSession session, Guid applicationId)
    {
        var response = await session.Client.GetAsync($"/api/applications/{applicationId}");
        await CampFlow.EnsureAsync(response, HttpStatusCode.OK, "detail");
        return (await response.Content.ReadFromJsonAsync<ApplicationDetailResponse>())!;
    }

    private async Task<(ApiSession Parent, Guid ApplicationId)> PendingCompletionAsync(string? message = Message)
    {
        var campId = await _organizer.CreateOpenCampAsync();
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.SubmitNewApplicationAsync(campId);
        await CampFlow.EnsureAsync(await RequestCompletionAsync(_organizer, applicationId, message), HttpStatusCode.OK, "request completion");
        return (parent, applicationId);
    }

    [Test]
    public async Task CompletionRequest_IsInTheDetailForTheParentAndTheOrganizer()
    {
        var (parent, applicationId) = await PendingCompletionAsync();

        foreach (var session in new[] { parent, _organizer })
        {
            var detail = await DetailAsync(session, applicationId);
            Assert.Multiple(() =>
            {
                Assert.That(detail.Status, Is.EqualTo(ApplicationStatus.PendingCompletion), session.Role);
                Assert.That(detail.CompletionMessage, Is.EqualTo(Message), session.Role);
                Assert.That(detail.CompletionRequestedAt, Is.Not.Null, session.Role);
                Assert.That(detail.ResubmittedAt, Is.Null, session.Role);
                Assert.That(detail.RejectionReason, Is.Null, session.Role);
            });
        }
    }

    // The flow of the wizard's completion mode: the parent edits the child, the guardians and the consents and resubmits;
    // the application is New again (its place and first submission date unchanged), the parent gets the confirmation as
    // on a first submission, the organizer no e-mail (none on a first submission either) but the request and the
    // resubmission in the detail, and approves.
    [Test]
    public async Task Resubmission_ReturnsTheApplicationToNew_KeepsTheRequest_AndTheOrganizerApproves()
    {
        var (parent, applicationId) = await PendingCompletionAsync();
        var before = await DetailAsync(_organizer, applicationId);
        var organizerEmails = _factory.EmailQueue.EmailsTo(_organizer.Email).Count();
        int NotToTheParent() => _factory.EmailQueue.Emails.Count(e =>
            e.CorrelationId == applicationId && !string.Equals(e.To, parent.Email, StringComparison.OrdinalIgnoreCase));
        var notToTheParent = NotToTheParent();
        var confirmations = _factory.EmailQueue.EmailsTo(parent.Email).Count(e => e.TemplateCode == "application_confirmed");

        await parent.PutChildAsync(applicationId, firstName: "Tomášek");
        await parent.PutGuardianAsync(applicationId);
        await parent.PutConsentsAsync(applicationId);
        var resubmit = await parent.SubmitResponseAsync(applicationId);

        Assert.That(resubmit.StatusCode, Is.EqualTo(HttpStatusCode.OK), await resubmit.Content.ReadAsStringAsync());
        var after = await DetailAsync(_organizer, applicationId);
        Assert.Multiple(() =>
        {
            Assert.That(after.Status, Is.EqualTo(ApplicationStatus.New));
            Assert.That(after.SubmittedAt, Is.EqualTo(before.SubmittedAt), "the first submission date stays");
            Assert.That(after.ResubmittedAt, Is.Not.Null);
            Assert.That(after.ResubmittedAt, Is.GreaterThanOrEqualTo(after.CompletionRequestedAt!.Value));
            Assert.That(after.CompletionMessage, Is.EqualTo(Message), "the organizer still sees what was asked");
            Assert.That(after.CompletionRequestedAt, Is.EqualTo(before.CompletionRequestedAt));
            Assert.That(after.ChildSummary!.FirstName, Is.EqualTo("Tomášek"));
            Assert.That(_factory.EmailQueue.EmailsTo(parent.Email).Count(e => e.TemplateCode == "application_confirmed"),
                Is.EqualTo(confirmations + 1));
            Assert.That(_factory.EmailQueue.EmailsTo(_organizer.Email).Count(), Is.EqualTo(organizerEmails),
                "the organizer gets no e-mail on a resubmission, as on a first submission");
            Assert.That(NotToTheParent(), Is.EqualTo(notToTheParent), "no e-mail about the application to anybody else");
        });

        var approve = await _organizer.SetStatusResponseAsync(applicationId, ApplicationStatus.Approved);

        Assert.That(approve.StatusCode, Is.EqualTo(HttpStatusCode.OK), await approve.Content.ReadAsStringAsync());
        var approved = await DetailAsync(parent, applicationId);
        Assert.That(approved.Status, Is.EqualTo(ApplicationStatus.Approved));
        Assert.That(approved.CompletionMessage, Is.EqualTo(Message));
    }

    // D-024: the consents are given again at the resubmission, to the organizer's policy as it stands then.
    [Test]
    public async Task Resubmission_AfterThePolicyChanged_RequiresConsentToTheCurrentPolicy()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.SubmitNewApplicationAsync(campId);
        await CampFlow.EnsureAsync(await RequestCompletionAsync(organizer, applicationId, Message), HttpStatusCode.OK, "request completion");
        var policy = await organizer.Client.PutAsJsonAsync($"/api/organizers/{organizer.OrganizerId}/privacy-policy",
            new UpdateOrganizerPrivacyPolicyRequest { Content = new string('Y', 150) });
        await CampFlow.EnsureAsync(policy, HttpStatusCode.OK, "new policy version");

        var stale = await parent.SubmitResponseAsync(applicationId);

        Assert.That(stale.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await stale.ErrorAsync(), Does.Contain("se mezitím změnily"));

        var consents = await parent.Client.PutAsJsonAsync($"/api/applications/{applicationId}/consents", new UpsertConsentsRequest
        {
            DataProcessingConsent = true,
            ConsentFingerprint = (await parent.Client.ConsentRequestAsync(campId)).ConsentFingerprint,
            OrganizerPrivacyPolicyConsent = true,
            OrganizerPrivacyPolicyVersion = 2,
            DataProcessingVersion = 1,
            PrivacyPolicyConsentTextVersion = 1,
        });
        await CampFlow.EnsureAsync(consents, HttpStatusCode.OK, "consents to version 2");
        var resubmit = await parent.SubmitResponseAsync(applicationId);
        Assert.That(resubmit.StatusCode, Is.EqualTo(HttpStatusCode.OK), await resubmit.Content.ReadAsStringAsync());
    }

    // While the application waits for completion, only the parent who owns it edits the child and the guardians.
    [Test]
    public async Task PendingCompletion_OnlyTheOwningParentEditsTheChildAndTheGuardians()
    {
        var (_, applicationId) = await PendingCompletionAsync();
        var otherParent = await _factory.RegisterParentAsync();
        var admin = await _factory.LoginAdminAsync();
        var child = new UpsertChildInfoRequest
        {
            FirstName = "Cizí", LastName = "Zápis", Nationality = "CZ", BirthNumber = CampFlow.ValidBirthNumber, Gender = Gender.Male,
        };
        var guardians = new UpsertGuardiansRequest
        {
            PrimaryGuardian = new PrimaryGuardianRequest
            {
                FirstName = "Cizí", LastName = "Zápis", Relationship = Relationship.Father, Email = "cizi@tabormat.test", Phone = "777000111",
            },
        };

        foreach (var session in new[] { otherParent, _organizer, admin })
        {
            var putChild = await session.Client.PutAsJsonAsync($"/api/applications/{applicationId}/child", child);
            var putGuardians = await session.Client.PutAsJsonAsync($"/api/applications/{applicationId}/guardians", guardians);
            Assert.Multiple(() =>
            {
                Assert.That(putChild.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden), $"child as {session.Role}");
                Assert.That(putGuardians.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden), $"guardians as {session.Role}");
            });
        }

        var detail = await DetailAsync(_organizer, applicationId);
        Assert.That(detail.ChildSummary!.FirstName, Is.EqualTo("Tomáš"), "nothing changed");
    }

    [Test]
    public async Task PendingCompletion_TheOwningParentEditsTheChildAndTheGuardians()
    {
        var (parent, applicationId) = await PendingCompletionAsync();

        await parent.PutChildAsync(applicationId, firstName: "Tomášek");
        await parent.PutGuardianAsync(applicationId);

        Assert.That((await DetailAsync(parent, applicationId)).ChildSummary!.FirstName, Is.EqualTo("Tomášek"));
    }

    // After the organizer's decision the core of the child is the organizer's record: the parent asks for a correction (D-144) and no longer writes it; the contacts of the guardians
    // he still changes until the deadline of the event (D-143, ApplicationEditAfterSubmitTests), so the same call that was refused before is accepted now.
    [Test]
    public async Task Approved_TheParentCanNoLongerEditTheChild_ButTheGuardiansUntilTheDeadline()
    {
        var (parent, applicationId) = await PendingCompletionAsync();
        await CampFlow.EnsureAsync(await _organizer.SetStatusResponseAsync(applicationId, ApplicationStatus.Approved),
            HttpStatusCode.OK, "approve");

        var putChild = await parent.Client.PutAsJsonAsync($"/api/applications/{applicationId}/child", new UpsertChildInfoRequest
        {
            FirstName = "Pozdní", LastName = "Změna", Nationality = "CZ", BirthNumber = CampFlow.ValidBirthNumber, Gender = Gender.Male,
        });
        var putGuardians = await parent.Client.PutAsJsonAsync($"/api/applications/{applicationId}/guardians", new UpsertGuardiansRequest
        {
            PrimaryGuardian = new PrimaryGuardianRequest
            {
                FirstName = "Pozdní", LastName = "Změna", Relationship = Relationship.Mother, Email = parent.Email, Phone = "777123456",
            },
        });

        Assert.Multiple(() =>
        {
            Assert.That(putChild.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(putGuardians.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        });
    }

    // A repeated request without a message leaves no older text under the new date.
    [Test]
    public async Task CompletionRequestAgainWithoutMessage_ClearsTheOlderMessage()
    {
        var (parent, applicationId) = await PendingCompletionAsync();
        var first = await DetailAsync(parent, applicationId);

        await CampFlow.EnsureAsync(await RequestCompletionAsync(_organizer, applicationId, null), HttpStatusCode.OK, "ask again");

        var again = await DetailAsync(parent, applicationId);
        Assert.That(again.CompletionMessage, Is.Null);
        Assert.That(again.CompletionRequestedAt, Is.GreaterThanOrEqualTo(first.CompletionRequestedAt!.Value));
    }

    [Test]
    public async Task BulkCompletionRequest_StoresTheMessageOnEachApplication()
    {
        var campId = await _organizer.CreateOpenCampAsync();
        var parent = await _factory.RegisterParentAsync();
        var first = await parent.SubmitNewApplicationAsync(campId);
        var second = await parent.SubmitNewApplicationAsync(campId, "Anička");

        var bulk = await _organizer.Client.PostAsJsonAsync($"/api/camps/{campId}/participants/bulk-status", new BulkStatusChangeRequest
        {
            ApplicationIds = [first, second],
            NewStatus = ApplicationStatus.PendingCompletion,
            CompletionMessage = Message,
        });

        await CampFlow.EnsureAsync(bulk, HttpStatusCode.OK, "bulk completion request");
        foreach (var applicationId in new[] { first, second })
        {
            var detail = await DetailAsync(parent, applicationId);
            Assert.That(detail.CompletionMessage, Is.EqualTo(Message));
            Assert.That(detail.CompletionRequestedAt, Is.Not.Null);
        }
    }

    [Test]
    public async Task RejectionReason_IsInTheDetailForTheParentAndTheOrganizer_UntilTheApplicationIsReopened()
    {
        var campId = await _organizer.CreateOpenCampAsync();
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.SubmitNewApplicationAsync(campId);
        await CampFlow.EnsureAsync(
            await _organizer.SetStatusResponseAsync(applicationId, ApplicationStatus.Rejected, "Tábor je pro starší děti."),
            HttpStatusCode.OK, "reject");

        foreach (var session in new[] { parent, _organizer })
        {
            Assert.That((await DetailAsync(session, applicationId)).RejectionReason, Is.EqualTo("Tábor je pro starší děti."), session.Role);
        }

        await CampFlow.EnsureAsync(await RequestCompletionAsync(_organizer, applicationId, Message), HttpStatusCode.OK, "reopen");
        var reopened = await DetailAsync(parent, applicationId);
        Assert.That(reopened.RejectionReason, Is.Null);
        Assert.That(reopened.CompletionMessage, Is.EqualTo(Message));
    }

    // The wizard's completion mode against the server (B-056): the organizer rejected the required document and asked for
    // completion; the parent resubmits the answers without the File field (as the wizard does, the file is on the server)
    // and is refused until the rejected document is uploaded again; the file answer survives the resubmission.
    [Test]
    public async Task Resubmission_NeedsTheRejectedDocumentAgain_AndKeepsTheCustomFieldFile()
    {
        var campId = await _organizer.CreateOpenCampAsync();
        var requiredDocumentId = await _organizer.CreateRequiredDocumentAsync(campId, submissionRequired: true, "Potvrzení od lékaře");
        var fileFieldId = await CreateCustomFieldAsync(campId, CustomFieldType.File, "Očkovací průkaz");
        var textFieldId = await CreateCustomFieldAsync(campId, CustomFieldType.ShortText, "Přezdívka");
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.CreateFilledDraftAsync(campId);
        var upload = await parent.UploadDocumentAsync(applicationId, requiredDocumentId);
        await CampFlow.EnsureAsync(upload, HttpStatusCode.Created, "document");
        var documentId = (await upload.Content.ReadFromJsonAsync<UploadApplicationDocumentResponse>())!.DocumentId;
        await CampFlow.EnsureAsync(await UploadCustomFieldFileAsync(parent, applicationId, fileFieldId), HttpStatusCode.OK, "custom field file");
        await CampFlow.EnsureAsync(await parent.SubmitResponseAsync(applicationId), HttpStatusCode.OK, "submit");
        var review = await _organizer.Client.PatchAsJsonAsync($"/api/applications/{applicationId}/documents/{documentId}/review",
            new ReviewDocumentRequest { NewStatus = ApplicationDocumentStatus.Rejected, Comment = "Chybí podpis." });
        await CampFlow.EnsureAsync(review, HttpStatusCode.OK, "reject the document");
        await CampFlow.EnsureAsync(await RequestCompletionAsync(_organizer, applicationId, Message), HttpStatusCode.OK, "request completion");

        await parent.PutChildAsync(applicationId, firstName: "Tomášek");
        await parent.PutGuardianAsync(applicationId);
        await parent.PutConsentsAsync(applicationId);
        var answers = await parent.Client.PutAsJsonAsync($"/api/applications/{applicationId}/custom-fields", new UpdateCustomFieldValuesRequest
        {
            Values = [new CustomFieldValueItemRequest { CustomFieldId = textFieldId, Value = "Tom" }],
        });
        await CampFlow.EnsureAsync(answers, HttpStatusCode.OK, "answers without the File field");
        var refused = await parent.SubmitResponseAsync(applicationId);

        Assert.That(refused.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await refused.ErrorAsync(), Does.Contain("Potvrzení od lékaře"));

        await CampFlow.EnsureAsync(await parent.UploadDocumentAsync(applicationId, requiredDocumentId), HttpStatusCode.Created, "upload again");
        var resubmit = await parent.SubmitResponseAsync(applicationId);

        Assert.That(resubmit.StatusCode, Is.EqualTo(HttpStatusCode.OK), await resubmit.Content.ReadAsStringAsync());
        var file = await _organizer.Client.GetAsync($"/api/applications/{applicationId}/custom-fields/{fileFieldId}/file");
        Assert.That(file.StatusCode, Is.EqualTo(HttpStatusCode.OK), "the File answer the wizard did not send again stays");
        Assert.That(await file.Content.ReadAsByteArrayAsync(), Is.EqualTo(Pdf));
        var documents = await parent.Client.GetFromJsonAsync<List<ApplicationDocumentListItemResponse>>($"/api/applications/{applicationId}/documents");
        Assert.That(documents!.Where(d => d.RequiredDocumentId == requiredDocumentId).Select(d => d.Status),
            Is.EquivalentTo(new[] { ApplicationDocumentStatus.Rejected, ApplicationDocumentStatus.PendingReview }), "the rejected upload stays next to the new one (the wizard takes the newest)");
        Assert.That((await DetailAsync(_organizer, applicationId)).Status, Is.EqualTo(ApplicationStatus.New));
    }

    // Uploaded documents of a submitted application stay with the organizer: while it waits for completion the parent can
    // neither remove one nor replace one the organizer has not rejected (the wizard hides both).
    [Test]
    public async Task PendingCompletion_KeepsTheDocumentsTheOrganizerHas()
    {
        var campId = await _organizer.CreateOpenCampAsync();
        var requiredDocumentId = await _organizer.CreateRequiredDocumentAsync(campId, submissionRequired: false, "Kartička pojištěnce");
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.CreateFilledDraftAsync(campId);
        var upload = await parent.UploadDocumentAsync(applicationId, requiredDocumentId);
        await CampFlow.EnsureAsync(upload, HttpStatusCode.Created, "document");
        var documentId = (await upload.Content.ReadFromJsonAsync<UploadApplicationDocumentResponse>())!.DocumentId;
        await CampFlow.EnsureAsync(await parent.SubmitResponseAsync(applicationId), HttpStatusCode.OK, "submit");
        await CampFlow.EnsureAsync(await RequestCompletionAsync(_organizer, applicationId, Message), HttpStatusCode.OK, "request completion");

        var remove = await parent.Client.DeleteAsync($"/api/applications/{applicationId}/documents/{documentId}");
        var replace = await parent.UploadDocumentAsync(applicationId, requiredDocumentId);

        Assert.Multiple(() =>
        {
            Assert.That(remove.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(replace.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        });
    }

    private async Task<Guid> CreateCustomFieldAsync(Guid campId, CustomFieldType fieldType, string label)
    {
        var response = await _organizer.Client.PostAsJsonAsync($"/api/camps/{campId}/custom-fields",
            new CreateCustomFieldRequest { FieldType = fieldType, Label = label });
        await CampFlow.EnsureAsync(response, HttpStatusCode.Created, $"custom field {fieldType}");
        return (await response.Content.ReadFromJsonAsync<CustomFieldResponse>())!.Id;
    }

    private static readonly byte[] Pdf = "%PDF-1.4 ockovaci prukaz"u8.ToArray();

    private static Task<HttpResponseMessage> UploadCustomFieldFileAsync(ApiSession parent, Guid applicationId, Guid fieldId)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(Pdf);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(file, "file", "prukaz.pdf");
        return parent.Client.PostAsync($"/api/applications/{applicationId}/custom-fields/{fieldId}/file", form);
    }

    // The messages ride on the existing detail: a foreign parent or organizer gets 403, the organizer no draft at all.
    [Test]
    public async Task Detail_WithTheMessages_IsRefusedToOthers_AndADraftIsNotFoundForTheOrganizer()
    {
        var (_, applicationId) = await PendingCompletionAsync();
        var otherParent = await _factory.RegisterParentAsync();
        var otherOrganizer = await _factory.RegisterReadyOrganizerAsync();

        Assert.That((await otherParent.Client.GetAsync($"/api/applications/{applicationId}")).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That((await otherOrganizer.Client.GetAsync($"/api/applications/{applicationId}")).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

        var campId = await _organizer.CreateOpenCampAsync();
        var draftParent = await _factory.RegisterParentAsync();
        var draftId = await draftParent.CreateFilledDraftAsync(campId);
        Assert.That((await _organizer.Client.GetAsync($"/api/applications/{draftId}")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }
}
