using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using UglyToad.PdfPig;

namespace Tabormat.Api.IntegrationTests;

// D-141: the entry check over HTTP and the real database: who is on the list, the ticks of the originals with the clock of the server, the printed lists and what never leaves them.
// The rules and the shape are in CampCheckInServiceTests, who may call the endpoints at all in Authz/AuthzMatrix.
public class CampCheckInApiTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory(new Dictionary<string, string?>
    {
        ["FileStorage:BasePath"] = Path.Combine(Path.GetTempPath(), "tabormat-it-uploads-checkin"),
    });

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private sealed record Scenario(ApiSession Organizer, ApiSession Parent, Guid CampId, Guid ApplicationId, Guid RequiredDocumentId, Guid DocumentId);

    // An event with a certificate whose original the organizer checks, one child with an approved application who uploaded it.
    private async Task<Scenario> ScenarioAsync(bool requiresOriginal = true, bool approve = true)
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var create = await organizer.Client.PostAsJsonAsync($"/api/camps/{campId}/required-documents", new CreateRequiredDocumentRequest
        {
            Name = "Posudek",
            DocumentType = DocumentType.ZdravotniPosudek,
            SubmissionRequired = false, // the application is submitted before the document is uploaded
            RequiresOriginal = requiresOriginal,
        });
        await CampFlow.EnsureAsync(create, HttpStatusCode.Created, "required document with an original");
        var requiredDocumentId = (await create.Content.ReadFromJsonAsync<RequiredDocumentResponse>())!.Id;

        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.SubmitNewApplicationAsync(campId);
        var upload = await parent.UploadDocumentAsync(applicationId, requiredDocumentId, null);
        Assert.That(upload.StatusCode, Is.EqualTo(HttpStatusCode.Created), await upload.Content.ReadAsStringAsync());
        var documentId = (await upload.Content.ReadFromJsonAsync<UploadApplicationDocumentResponse>())!.DocumentId;
        if (approve)
        {
            await CampFlow.EnsureAsync(await organizer.SetStatusResponseAsync(applicationId, ApplicationStatus.Approved), HttpStatusCode.OK, "approve");
        }

        return new Scenario(organizer, parent, campId, applicationId, requiredDocumentId, documentId);
    }

    private static async Task<CampCheckInResponse> CheckInAsync(Scenario s)
    {
        var response = await s.Organizer.Client.GetAsync($"/api/camps/{s.CampId}/check-in");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<CampCheckInResponse>())!;
    }

    private static Task<HttpResponseMessage> SetOriginalAsync(Scenario s, DocumentOriginalState state, ApiSession? caller = null) =>
        (caller ?? s.Organizer).Client.PutAsJsonAsync($"/api/applications/{s.ApplicationId}/documents/{s.DocumentId}/original", new SetDocumentOriginalRequest { State = state });

    private static string PdfText(byte[] pdf)
    {
        using var document = PdfDocument.Open(pdf);
        return string.Join(' ', document.GetPages().SelectMany(page => page.GetWords()).Select(word => word.Text));
    }

    [Test]
    public async Task TheList_HasTheApprovedChild_WithTheOriginalNotPresentedYet()
    {
        var s = await ScenarioAsync();

        var check = await CheckInAsync(s);

        var row = check.Rows.Single();
        Assert.Multiple(() =>
        {
            Assert.That(row.ApplicationId, Is.EqualTo(s.ApplicationId));
            Assert.That(row.ChildLastName, Is.Not.Empty);
            Assert.That(row.Payment, Is.EqualTo(CheckInPaymentState.NoInvoice), "approved, the invoice is not issued yet");
            var document = row.Documents.Single();
            Assert.That(document.Name, Is.EqualTo("Posudek"));
            Assert.That(document.RequiresOriginal, Is.True);
            Assert.That(document.OriginalState, Is.EqualTo(DocumentOriginalState.None));
            Assert.That(check.OriginalsExpected, Is.EqualTo(1));
            Assert.That(check.OriginalsPresented, Is.Zero);
        });
    }

    [Test]
    public async Task AnApplicationThatIsNotApproved_IsNotOnTheList()
    {
        var s = await ScenarioAsync(approve: false);

        var check = await CheckInAsync(s);

        Assert.That(check.Rows, Is.Empty);
    }

    [Test]
    public async Task Ticking_RecordsThePresentationAndTheReturn_WithTheClockOfTheServer()
    {
        var s = await ScenarioAsync();
        var before = DateTime.UtcNow.AddSeconds(-1);

        var presented = await SetOriginalAsync(s, DocumentOriginalState.Presented);
        var afterPresented = DateTime.UtcNow.AddSeconds(1);
        var returned = await SetOriginalAsync(s, DocumentOriginalState.Returned);

        Assert.That(presented.StatusCode, Is.EqualTo(HttpStatusCode.OK), await presented.Content.ReadAsStringAsync());
        Assert.That(returned.StatusCode, Is.EqualTo(HttpStatusCode.OK), await returned.Content.ReadAsStringAsync());
        var stored = await _factory.WithDbAsync(db => db.ApplicationDocuments.AsNoTracking().SingleAsync(d => d.Id == s.DocumentId));
        Assert.Multiple(() =>
        {
            Assert.That(stored.OriginalPresentedAt, Is.InRange(before, afterPresented));
            Assert.That(stored.OriginalReturnedAt, Is.GreaterThanOrEqualTo(stored.OriginalPresentedAt!.Value));
        });
        var check = await CheckInAsync(s);
        Assert.That(check.Rows.Single().Documents.Single().OriginalState, Is.EqualTo(DocumentOriginalState.Returned));
        Assert.That(check.OriginalsReturned, Is.EqualTo(1));
        Assert.That(check.OriginalsToReturn, Is.Zero);
    }

    [Test]
    public async Task APresentedOriginal_IsToReturn_UntilItIsGivenBack_AndATickCanBeTakenBack()
    {
        var s = await ScenarioAsync();
        await SetOriginalAsync(s, DocumentOriginalState.Presented);
        var waiting = await CheckInAsync(s);

        var takenBack = await SetOriginalAsync(s, DocumentOriginalState.None);
        var after = await CheckInAsync(s);

        Assert.That(waiting.OriginalsToReturn, Is.EqualTo(1));
        Assert.That(takenBack.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(after.OriginalsPresented, Is.Zero);
        Assert.That(after.Rows.Single().Documents.Single().OriginalPresentedAt, Is.Null);
    }

    [Test]
    public async Task AnOriginalOfAnOlderUpload_StaysToReturn_WhenANewDocumentIsUploaded_AndIsGivenBackByItsOwnId()
    {
        var s = await ScenarioAsync();
        await CampFlow.EnsureAsync(await SetOriginalAsync(s, DocumentOriginalState.Presented), HttpStatusCode.OK, "present the original");
        await CampFlow.EnsureAsync(
            await s.Organizer.Client.PatchAsJsonAsync($"/api/applications/{s.ApplicationId}/documents/{s.DocumentId}/review",
                new ReviewDocumentRequest { NewStatus = ApplicationDocumentStatus.Rejected, Comment = "Nečitelné." }),
            HttpStatusCode.OK, "reject the document");
        var reupload = await s.Parent.UploadDocumentAsync(s.ApplicationId, s.RequiredDocumentId, null);
        Assert.That(reupload.StatusCode, Is.EqualTo(HttpStatusCode.Created), await reupload.Content.ReadAsStringAsync());
        var newDocumentId = (await reupload.Content.ReadFromJsonAsync<UploadApplicationDocumentResponse>())!.DocumentId;

        var check = await CheckInAsync(s);
        var returns = await s.Organizer.Client.GetAsync($"/api/camps/{s.CampId}/check-in/pdf?mode=return");
        var returnsText = PdfText(await returns.Content.ReadAsByteArrayAsync());

        var row = check.Rows.Single();
        Assert.Multiple(() =>
        {
            Assert.That(row.Documents.Single().DocumentId, Is.EqualTo(newDocumentId), "the row shows the newest upload");
            Assert.That(row.Documents.Single().OriginalState, Is.EqualTo(DocumentOriginalState.None));
            Assert.That(row.PreviousOriginalsToReturn.Select(d => d.DocumentId), Is.EqualTo(new Guid?[] { s.DocumentId }));
            Assert.That(check.OriginalsToReturn, Is.EqualTo(1));
            Assert.That(returnsText, Does.Contain("Testovací"), "the return list has the child");
        });

        var giveBack = await s.Organizer.Client.PutAsJsonAsync($"/api/applications/{s.ApplicationId}/documents/{s.DocumentId}/original",
            new SetDocumentOriginalRequest { State = DocumentOriginalState.Returned });
        var after = await CheckInAsync(s);

        Assert.That(giveBack.StatusCode, Is.EqualTo(HttpStatusCode.OK), await giveBack.Content.ReadAsStringAsync());
        Assert.Multiple(() =>
        {
            Assert.That(after.Rows.Single().PreviousOriginalsToReturn, Is.Empty);
            Assert.That(after.OriginalsToReturn, Is.Zero);
        });
    }

    [Test]
    public async Task AnOriginalNobodyPresented_CannotBeGivenBack()
    {
        var s = await ScenarioAsync();

        var response = await SetOriginalAsync(s, DocumentOriginalState.Returned);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await response.ErrorAsync(), Is.EqualTo("Vrátit lze jen originál, který byl předložen."));
    }

    [Test]
    public async Task ATypeThatDoesNotAskForTheOriginal_RefusesTheTick_AndIsNotCounted()
    {
        var s = await ScenarioAsync(requiresOriginal: false);

        var response = await SetOriginalAsync(s, DocumentOriginalState.Presented);
        var check = await CheckInAsync(s);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(check.OriginalsExpected, Is.Zero);
    }

    [Test]
    public async Task TheParent_CannotTickTheOriginal_AndAnotherOrganizerCannotEither()
    {
        var s = await ScenarioAsync();
        var otherOrganizer = await _factory.RegisterReadyOrganizerAsync();

        var parent = await SetOriginalAsync(s, DocumentOriginalState.Presented, s.Parent);
        var stranger = await SetOriginalAsync(s, DocumentOriginalState.Presented, otherOrganizer);
        var strangerList = await otherOrganizer.Client.GetAsync($"/api/camps/{s.CampId}/check-in");

        Assert.Multiple(() =>
        {
            Assert.That(parent.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(stranger.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(strangerList.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        });
        var stored = await _factory.WithDbAsync(db => db.ApplicationDocuments.AsNoTracking().SingleAsync(d => d.Id == s.DocumentId));
        Assert.That(stored.OriginalPresentedAt, Is.Null);
    }

    // ---- the printed lists --------------------------------------------------------------------------------------------------------------

    [Test]
    public async Task TheEntryList_IsAPdf_WithTheChildAndTheDocument_ButNoSensitiveValue()
    {
        var s = await ScenarioAsync();
        // The values that must never reach the list: whatever the application holds as the birth number, and a health datum and an insurer that are easy to find in a text.
        var birthNumber = await _factory.WithDbAsync(async db =>
        {
            var child = await db.ChildInfos.SingleAsync(c => c.ApplicationId == s.ApplicationId);
            child.HealthRestrictions = "ZZZZZ-HEALTH-MARKER";
            child.HealthInsuranceCompanyOther = "ZZZZZ-INSURER-MARKER";
            await db.SaveChangesAsync();
            return child.BirthNumber;
        });

        var json = await s.Organizer.Client.GetStringAsync($"/api/camps/{s.CampId}/check-in");
        var response = await s.Organizer.Client.GetAsync($"/api/camps/{s.CampId}/check-in/pdf");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/pdf"));
        var text = PdfText(await response.Content.ReadAsByteArrayAsync());
        Assert.Multiple(() =>
        {
            Assert.That(text, Does.Contain("Nástupní kontrola"));
            Assert.That(text, Does.Contain("Testovací"), "the child");
            Assert.That(text, Does.Contain("Posudek"), "the document by its type");
            Assert.That(text, Does.Not.Contain("ZZZZZ"));
            Assert.That(json, Does.Not.Contain("ZZZZZ"));
            if (!string.IsNullOrWhiteSpace(birthNumber))
            {
                Assert.That(text, Does.Not.Contain(birthNumber));
                Assert.That(json, Does.Not.Contain(birthNumber));
                Assert.That(text, Does.Not.Contain(birthNumber.Replace("/", string.Empty)));
            }
        });
    }

    [Test]
    public async Task TheReturnList_HasOnlyThePresentedOriginals()
    {
        var s = await ScenarioAsync();

        var empty = await s.Organizer.Client.GetAsync($"/api/camps/{s.CampId}/check-in/pdf?mode=return");
        await SetOriginalAsync(s, DocumentOriginalState.Presented);
        var withOne = await s.Organizer.Client.GetAsync($"/api/camps/{s.CampId}/check-in/pdf?mode=return");

        Assert.That(empty.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(withOne.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var emptyText = PdfText(await empty.Content.ReadAsByteArrayAsync());
        var text = PdfText(await withOne.Content.ReadAsByteArrayAsync());
        Assert.Multiple(() =>
        {
            Assert.That(emptyText, Does.Contain("Originály k vrácení"));
            Assert.That(emptyText, Does.Not.Contain("Testovací"));
            Assert.That(text, Does.Contain("Testovací"));
            Assert.That(text, Does.Contain("Posudek"));
        });
    }

    [Test]
    public async Task AnUnknownKindOfList_IsRefused()
    {
        var s = await ScenarioAsync();

        var response = await s.Organizer.Client.GetAsync($"/api/camps/{s.CampId}/check-in/pdf?mode=everything");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }
}
