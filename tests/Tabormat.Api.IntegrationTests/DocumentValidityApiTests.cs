using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

// D-138: the validity of an uploaded document, over HTTP and the real database. The rules are in DocumentValidityRulesTests (the boundary day), the service cases in ApplicationDocumentServiceTests;
// here the wiring: the date goes with the upload, the answer carries the verdict, the review refuses an invalid document until the organizer accepts it explicitly, the organizer fills the date in,
// and the parent is told. Who may call the endpoint at all: Authz/AuthzMatrix.
public class DocumentValidityApiTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory(new Dictionary<string, string?>
    {
        ["FileStorage:BasePath"] = Path.Combine(Path.GetTempPath(), "tabormat-it-uploads-validity"),
    });

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    // The camp of the test helpers ends three months and seven days from today, so a document of 12 months is valid when issued within the last nine months and expired when older.
    private static string Day(int monthsAgo) => DateTime.UtcNow.Date.AddMonths(-monthsAgo).ToString("s");

    private sealed record Scenario(ApiSession Organizer, ApiSession Parent, Guid CampId, Guid ApplicationId, Guid RequiredDocumentId);

    private async Task<Scenario> ScenarioAsync(int? validityMonths = 12, bool requiresIssueDate = true, bool submit = true)
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var create = await organizer.Client.PostAsJsonAsync($"/api/camps/{campId}/required-documents", new CreateRequiredDocumentRequest
        {
            Name = "Posudek",
            SubmissionRequired = false, // the application is submitted before the document is uploaded
            ValidityMonths = validityMonths,
            RequiresIssueDate = requiresIssueDate,
        });
        await CampFlow.EnsureAsync(create, HttpStatusCode.Created, "required document with a validity");
        var requiredDocument = (await create.Content.ReadFromJsonAsync<RequiredDocumentResponse>())!;
        var parent = await _factory.RegisterParentAsync();
        var applicationId = submit ? await parent.SubmitNewApplicationAsync(campId) : await parent.CreateDraftAsync(campId);
        return new Scenario(organizer, parent, campId, applicationId, requiredDocument.Id);
    }

    private static async Task<UploadApplicationDocumentResponse> UploadOkAsync(Scenario s, string? issuedOn)
    {
        var upload = await s.Parent.UploadDocumentAsync(s.ApplicationId, s.RequiredDocumentId, issuedOn);
        Assert.That(upload.StatusCode, Is.EqualTo(HttpStatusCode.Created), await upload.Content.ReadAsStringAsync());
        return (await upload.Content.ReadFromJsonAsync<UploadApplicationDocumentResponse>())!;
    }

    private static Task<HttpResponseMessage> ReviewAsync(Scenario s, Guid documentId, bool acceptInvalid) =>
        s.Organizer.Client.PatchAsJsonAsync($"/api/applications/{s.ApplicationId}/documents/{documentId}/review",
            new ReviewDocumentRequest { NewStatus = ApplicationDocumentStatus.Approved, AcceptInvalid = acceptInvalid });

    [Test]
    public async Task TheRequiredDocumentType_KeepsItsValidityAndOriginal_AndAValidityAlwaysAsksForTheDate()
    {
        var s = await ScenarioAsync(validityMonths: 24, requiresIssueDate: false);

        var list = await s.Organizer.Client.GetFromJsonAsync<List<RequiredDocumentResponse>>($"/api/camps/{s.CampId}/required-documents");

        var type = list!.Single();
        Assert.Multiple(() =>
        {
            Assert.That(type.ValidityMonths, Is.EqualTo(24));
            Assert.That(type.RequiresIssueDate, Is.True, "the months are counted from the issue date");
        });
    }

    [Test]
    public async Task AValidityOutsideOneToOneHundredTwentyMonths_IsRefusedByTheModelValidation()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();

        var response = await organizer.Client.PostAsJsonAsync($"/api/camps/{campId}/required-documents", new CreateRequiredDocumentRequest
        {
            Name = "Posudek", SubmissionRequired = true, ValidityMonths = 121,
        });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task AnUploadOfATypeThatAsksForTheDate_WithoutIt_IsRefused_AndNothingIsStored()
    {
        var s = await ScenarioAsync();

        var upload = await s.Parent.UploadDocumentAsync(s.ApplicationId, s.RequiredDocumentId);

        Assert.That(upload.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await upload.ErrorAsync(), Is.EqualTo("Zadejte datum vystavení dokumentu."));
        Assert.That(await _factory.WithDbAsync(db => db.ApplicationDocuments.CountAsync(d => d.ApplicationId == s.ApplicationId)), Is.Zero);
    }

    [Test]
    public async Task AnUploadWithADateInTheFuture_IsRefused()
    {
        var s = await ScenarioAsync();

        var upload = await s.Parent.UploadDocumentAsync(s.ApplicationId, s.RequiredDocumentId, DateTime.UtcNow.Date.AddDays(3).ToString("s"));

        Assert.That(upload.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await upload.ErrorAsync(), Is.EqualTo("Datum vystavení nemůže být v budoucnu."));
    }

    [Test]
    public async Task AValidDocument_IsStoredWithItsDate_AndTheAnswerAndTheListSayItIsValid()
    {
        var s = await ScenarioAsync();

        var uploaded = await UploadOkAsync(s, Day(monthsAgo: 2));
        var documents = await s.Organizer.Client.GetFromJsonAsync<List<ApplicationDocumentListItemResponse>>($"/api/applications/{s.ApplicationId}/documents");

        var document = documents!.Single();
        Assert.Multiple(() =>
        {
            Assert.That(uploaded.Validity, Is.EqualTo(DocumentValidityState.Valid));
            Assert.That(document.IssuedOn, Is.EqualTo(DateTime.UtcNow.Date.AddMonths(-2)));
            Assert.That(document.Validity, Is.EqualTo(DocumentValidityState.Valid));
            Assert.That(document.ValidUntil, Is.EqualTo(DateTime.UtcNow.Date.AddMonths(10)));
            Assert.That(document.RequiresIssueDate, Is.True);
        });
    }

    [Test]
    public async Task AnExpiredDocument_IsStored_ButTheParentIsToldAndTheReadinessSaysItIsInvalid()
    {
        var s = await ScenarioAsync();

        var uploaded = await UploadOkAsync(s, Day(monthsAgo: 11));
        var readiness = await s.Parent.Client.GetFromJsonAsync<ApplicationReadinessResponse>($"/api/applications/{s.ApplicationId}/readiness");

        var item = readiness!.Items.Single(i => i.Kind == ReadinessItemKind.DocumentInvalid);
        Assert.Multiple(() =>
        {
            Assert.That(uploaded.Validity, Is.EqualTo(DocumentValidityState.Expired));
            Assert.That(item.Severity, Is.EqualTo(ReadinessSeverity.Missing), "it is the parent's turn: a newer document");
            Assert.That(item.Detail, Does.StartWith("Platnost končí").And.Contain("před koncem akce"));
        });
    }

    [Test]
    public async Task ApprovingAnExpiredDocument_NeedsTheExplicitAcceptance_AndTheActIsRecordedAndShown()
    {
        var s = await ScenarioAsync();
        var uploaded = await UploadOkAsync(s, Day(monthsAgo: 11));

        var plain = await ReviewAsync(s, uploaded.DocumentId, acceptInvalid: false);
        var statusAfterRefusal = await _factory.WithDbAsync(db => db.ApplicationDocuments.Where(d => d.Id == uploaded.DocumentId).Select(d => d.Status).SingleAsync());
        var accepted = await ReviewAsync(s, uploaded.DocumentId, acceptInvalid: true);

        Assert.That(plain.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await plain.ErrorAsync(), Does.Contain("Dokument je neplatný.").And.Contain("Přijmout i tak"));
        Assert.That(statusAfterRefusal, Is.EqualTo(ApplicationDocumentStatus.PendingReview), "a refused approval changes nothing");
        Assert.That(accepted.StatusCode, Is.EqualTo(HttpStatusCode.OK), await accepted.Content.ReadAsStringAsync());
        Assert.That((await accepted.Content.ReadFromJsonAsync<ReviewDocumentResponse>())!.ValidityAcceptedAnyway, Is.True);

        var (acceptedAt, acceptedBy) = await _factory.WithDbAsync(async db =>
        {
            var d = await db.ApplicationDocuments.AsNoTracking().SingleAsync(x => x.Id == uploaded.DocumentId);
            return (d.ValidityAcceptedAt, d.ValidityAcceptedByUserId);
        });
        Assert.That(acceptedAt, Is.Not.Null);
        Assert.That(acceptedBy, Is.EqualTo(s.Organizer.UserId));
        var forParent = await s.Parent.Client.GetFromJsonAsync<ApplicationReadinessResponse>($"/api/applications/{s.ApplicationId}/readiness");
        Assert.That(forParent!.Items.Select(i => i.Kind), Does.Not.Contain(ReadinessItemKind.DocumentInvalid), "accepted by the organizer, it is no longer the parent's gap");
    }

    [Test]
    public async Task AcceptInvalid_OnAValidDocument_RecordsNothing()
    {
        var s = await ScenarioAsync();
        var uploaded = await UploadOkAsync(s, Day(monthsAgo: 1));

        var review = await ReviewAsync(s, uploaded.DocumentId, acceptInvalid: true);

        Assert.That(review.StatusCode, Is.EqualTo(HttpStatusCode.OK), await review.Content.ReadAsStringAsync());
        Assert.That((await review.Content.ReadFromJsonAsync<ReviewDocumentResponse>())!.ValidityAcceptedAnyway, Is.False, "there was nothing to accept anyway");
    }

    [Test]
    public async Task TheParent_CanUploadANewerDocument_WhenTheValidityOfTheFirstEndsBeforeTheEvent()
    {
        var s = await ScenarioAsync();
        var first = await UploadOkAsync(s, Day(monthsAgo: 11));

        var second = await UploadOkAsync(s, Day(monthsAgo: 1));

        var documents = await _factory.WithDbAsync(db => db.ApplicationDocuments.AsNoTracking().Where(d => d.ApplicationId == s.ApplicationId).Select(d => d.Id).ToListAsync());
        Assert.That(second.DocumentId, Is.Not.EqualTo(first.DocumentId));
        Assert.That(second.Validity, Is.EqualTo(DocumentValidityState.Valid));
        Assert.That(documents, Is.EqualTo(new[] { second.DocumentId }), "the expired one that was still waiting for review is replaced");
    }

    [Test]
    public async Task AnExpiredDocumentThatWasAcceptedAnyway_IsNotReplacedBytheParent()
    {
        var s = await ScenarioAsync();
        var first = await UploadOkAsync(s, Day(monthsAgo: 11));
        await CampFlow.EnsureAsync(await ReviewAsync(s, first.DocumentId, acceptInvalid: true), HttpStatusCode.OK, "accept anyway");

        var again = await s.Parent.UploadDocumentAsync(s.ApplicationId, s.RequiredDocumentId, Day(monthsAgo: 1));

        Assert.That(again.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task TheOrganizer_FillsInTheMissingDate_AndTheVerdictFollows()
    {
        // A document the organizer saved from the mailbox has no date unless he gave it; he reads it from the document at the review.
        var s = await ScenarioAsync(submit: true);
        var uploaded = await UploadOkAsync(s, Day(monthsAgo: 1));
        var clear = await s.Organizer.Client.PutAsJsonAsync($"/api/applications/{s.ApplicationId}/documents/{uploaded.DocumentId}/issued-on", new SetDocumentIssuedOnRequest { IssuedOn = null });
        Assert.That(clear.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await clear.Content.ReadFromJsonAsync<ApplicationDocumentListItemResponse>())!.Validity, Is.EqualTo(DocumentValidityState.DateMissing));

        var review = await ReviewAsync(s, uploaded.DocumentId, acceptInvalid: false);
        Assert.That(review.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), "an approval needs the date the type asks for");
        Assert.That(await review.ErrorAsync(), Is.EqualTo("Doplňte datum vystavení dokumentu, než ho schválíte."));

        var set = await s.Organizer.Client.PutAsJsonAsync($"/api/applications/{s.ApplicationId}/documents/{uploaded.DocumentId}/issued-on",
            new SetDocumentIssuedOnRequest { IssuedOn = DateTime.UtcNow.Date.AddMonths(-11) });
        var item = (await set.Content.ReadFromJsonAsync<ApplicationDocumentListItemResponse>())!;

        Assert.That(set.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(item.Validity, Is.EqualTo(DocumentValidityState.Expired));
        Assert.That(item.ValidityDetail, Does.StartWith("Platnost končí"));
    }

    [Test]
    public async Task TheDateOfADocument_IsRefusedInTheFuture_AndTheParentCannotSetIt()
    {
        var s = await ScenarioAsync();
        var uploaded = await UploadOkAsync(s, Day(monthsAgo: 1));
        var url = $"/api/applications/{s.ApplicationId}/documents/{uploaded.DocumentId}/issued-on";

        var future = await s.Organizer.Client.PutAsJsonAsync(url, new SetDocumentIssuedOnRequest { IssuedOn = DateTime.UtcNow.Date.AddDays(5) });
        var byParent = await s.Parent.Client.PutAsJsonAsync(url, new SetDocumentIssuedOnRequest { IssuedOn = DateTime.UtcNow.Date.AddMonths(-1) });

        Assert.That(future.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(byParent.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden), "the date is what the organizer reads from the document, the parent's own is given at the upload");
    }

    [Test]
    public async Task ATypeWithoutAValidity_NeedsNoDate_AndIsNeverInvalid()
    {
        var s = await ScenarioAsync(validityMonths: null, requiresIssueDate: false);

        var uploaded = await UploadOkAsync(s, issuedOn: null);

        Assert.That(uploaded.Validity, Is.EqualTo(DocumentValidityState.NotApplicable));
        Assert.That((await ReviewAsync(s, uploaded.DocumentId, acceptInvalid: false)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }
}
