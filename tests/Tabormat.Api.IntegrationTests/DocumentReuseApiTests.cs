using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

// D-140: a parent uses a document of an earlier application again, over HTTP and the real database and storage. The rules are in DocumentReuseRulesTests, the service cases in
// DocumentReuseServiceTests; here the wiring and, above all, the ownership: a document of another parent account is never offered and never copied. Who may call the endpoints at all: Authz/AuthzMatrix.
public class DocumentReuseApiTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory(new Dictionary<string, string?>
    {
        ["FileStorage:BasePath"] = Path.Combine(Path.GetTempPath(), "tabormat-it-uploads-reuse"),
    });

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    // The events of the helpers end three months and seven days from today, so a certificate of 24 months is valid at them when issued within the last twenty months.
    private static string Day(int monthsAgo) => DateTime.UtcNow.Date.AddMonths(-monthsAgo).ToString("s");

    private sealed record Scenario(
        ApiSession Organizer, ApiSession Parent, Guid FirstCampId, Guid SecondCampId, Guid FirstApplicationId, Guid SecondApplicationId, Guid SourceDocumentId, Guid TargetTypeId, string FirstCampName);

    // The parent applied to a first event, uploaded a certificate there, and now applies to a second one with a certificate of the same kind (under another name).
    private async Task<Scenario> ScenarioAsync(int sourceMonthsAgo = 2, int sourceTypeMonths = 24, int targetTypeMonths = 24, string secondChild = "Tomáš", bool submitSecond = true)
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var firstCampName = $"Zimní tábor {Guid.NewGuid():N}";
        var firstCampId = await organizer.CreateOpenCampAsync(c => c.Name = firstCampName);
        var secondCampId = await organizer.CreateOpenCampAsync();
        var sourceType = await CreateTypeAsync(organizer, firstCampId, "Posudek", sourceTypeMonths);
        var targetType = await CreateTypeAsync(organizer, secondCampId, "Potvrzení od lékaře", targetTypeMonths);

        var parent = await _factory.RegisterParentAsync();
        var firstApplicationId = await parent.SubmitNewApplicationAsync(firstCampId);
        var upload = await parent.UploadDocumentAsync(firstApplicationId, sourceType, Day(sourceMonthsAgo));
        Assert.That(upload.StatusCode, Is.EqualTo(HttpStatusCode.Created), await upload.Content.ReadAsStringAsync());
        var sourceDocumentId = (await upload.Content.ReadFromJsonAsync<UploadApplicationDocumentResponse>())!.DocumentId;

        var secondApplicationId = submitSecond
            ? await parent.SubmitNewApplicationAsync(secondCampId, secondChild)
            : await parent.CreateFilledDraftAsync(secondCampId, secondChild);
        return new Scenario(organizer, parent, firstCampId, secondCampId, firstApplicationId, secondApplicationId, sourceDocumentId, targetType, firstCampName);
    }

    private static async Task<Guid> CreateTypeAsync(ApiSession organizer, Guid campId, string name, int validityMonths)
    {
        var response = await organizer.Client.PostAsJsonAsync($"/api/camps/{campId}/required-documents", new CreateRequiredDocumentRequest
        {
            Name = name,
            DocumentType = DocumentType.ZdravotniPosudek,
            SubmissionRequired = false, // the applications are submitted before a document is uploaded
            ValidityMonths = validityMonths,
            RequiresIssueDate = true,
        });
        await CampFlow.EnsureAsync(response, HttpStatusCode.Created, "required document with a validity");
        return (await response.Content.ReadFromJsonAsync<RequiredDocumentResponse>())!.Id;
    }

    private static Task<HttpResponseMessage> ReuseAsync(ApiSession parent, Guid applicationId, Guid requiredDocumentId, Guid sourceDocumentId) =>
        parent.Client.PostAsJsonAsync($"/api/applications/{applicationId}/documents/{requiredDocumentId}/reuse", new ReuseDocumentRequest { SourceDocumentId = sourceDocumentId });

    private static async Task<List<ReusableDocumentResponse>> OffersAsync(ApiSession parent, Guid applicationId)
    {
        var response = await parent.Client.GetAsync($"/api/applications/{applicationId}/documents/reusable");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<List<ReusableDocumentResponse>>())!;
    }

    private Task<int> DocumentCountAsync(Guid applicationId) =>
        _factory.WithDbAsync(db => db.ApplicationDocuments.CountAsync(d => d.ApplicationId == applicationId));

    [Test]
    public async Task TheOffer_NamesTheEarlierEvent_AndTheRequiredDocumentItFits_ByTheKindNotTheName()
    {
        var s = await ScenarioAsync();

        var offer = (await OffersAsync(s.Parent, s.SecondApplicationId)).Single();

        Assert.Multiple(() =>
        {
            Assert.That(offer.SourceDocumentId, Is.EqualTo(s.SourceDocumentId));
            Assert.That(offer.RequiredDocumentId, Is.EqualTo(s.TargetTypeId), "\"Posudek\" of the first event fits \"Potvrzení od lékaře\" of the second: both are a medical certificate");
            Assert.That(offer.SourceCampName, Is.EqualTo(s.FirstCampName));
            Assert.That(offer.FileName, Is.EqualTo("potvrzeni.pdf"));
            Assert.That(offer.ValidUntil, Is.Not.Null);
        });
    }

    [Test]
    public async Task Using_CopiesTheFileAsANewDocumentToReview_KeepsTheSource_AndTellsTheParent()
    {
        var s = await ScenarioAsync();

        var response = await ReuseAsync(s.Parent, s.SecondApplicationId, s.TargetTypeId, s.SourceDocumentId);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created), await response.Content.ReadAsStringAsync());
        var copy = (await response.Content.ReadFromJsonAsync<UploadApplicationDocumentResponse>())!;
        var (source, copied) = await _factory.WithDbAsync(async db => (
            await db.ApplicationDocuments.AsNoTracking().SingleAsync(d => d.Id == s.SourceDocumentId),
            await db.ApplicationDocuments.AsNoTracking().SingleAsync(d => d.Id == copy.DocumentId)));
        Assert.Multiple(() =>
        {
            Assert.That(copied.ReusedFromDocumentId, Is.EqualTo(s.SourceDocumentId));
            Assert.That(copied.ApplicationId, Is.EqualTo(s.SecondApplicationId));
            Assert.That(copied.RequiredDocumentId, Is.EqualTo(s.TargetTypeId));
            Assert.That(copied.Status, Is.EqualTo(ApplicationDocumentStatus.PendingReview), "the organizer of the second event reviews it as any new document");
            Assert.That(copied.IssuedOn, Is.EqualTo(source.IssuedOn));
            Assert.That(copied.StoragePath, Is.Not.EqualTo(source.StoragePath), "its own file");
            Assert.That(source.Status, Is.EqualTo(ApplicationDocumentStatus.PendingReview), "the source is not touched");
        });

        var file = await s.Parent.Client.GetAsync($"/api/applications/{s.SecondApplicationId}/documents/{copy.DocumentId}/file");
        Assert.That(file.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await file.Content.ReadAsByteArrayAsync(), Is.EqualTo("%PDF-1.4 test"u8.ToArray()), "the bytes of the source");

        var listed = await s.Parent.Client.GetFromJsonAsync<List<ApplicationDocumentListItemResponse>>($"/api/applications/{s.SecondApplicationId}/documents");
        Assert.That(listed!.Single().IsReused, Is.True);
        var receipt = _factory.EmailQueue.Emails.Single(e => e.TemplateCode == "document_received" && e.CorrelationId == copy.DocumentId);
        Assert.That(receipt.To, Is.EqualTo(s.Parent.Email), "the parent is told it arrived, like for an upload (D-139)");
    }

    [Test]
    public async Task TheDocumentOfAnotherParentAccount_IsNeverOffered_AndNeverCopied_EvenForTheSameChild()
    {
        var s = await ScenarioAsync();
        // Another account with a child of the same name and date of birth (the helpers give every child the same birth number) applies to the second event.
        var stranger = await _factory.RegisterParentAsync();
        var strangerApplicationId = await stranger.SubmitNewApplicationAsync(s.SecondCampId);

        var offers = await OffersAsync(stranger, strangerApplicationId);
        var response = await ReuseAsync(stranger, strangerApplicationId, s.TargetTypeId, s.SourceDocumentId);

        Assert.Multiple(() =>
        {
            Assert.That(offers, Is.Empty, "a document of somebody else's child is not his to use");
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), "the same answer as for a document that does not exist");
        });
        Assert.That(await response.ErrorAsync(), Is.EqualTo("Dokument nenalezen."));
        Assert.That(await DocumentCountAsync(strangerApplicationId), Is.Zero, "nothing was copied");
    }

    [Test]
    public async Task AnApplicationOfAnotherParent_CannotOfferOrReuse()
    {
        var s = await ScenarioAsync();
        var stranger = await _factory.RegisterParentAsync();

        var offers = await stranger.Client.GetAsync($"/api/applications/{s.SecondApplicationId}/documents/reusable");
        var reuse = await ReuseAsync(stranger, s.SecondApplicationId, s.TargetTypeId, s.SourceDocumentId);

        Assert.Multiple(() =>
        {
            Assert.That(offers.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(reuse.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        });
        Assert.That(await DocumentCountAsync(s.SecondApplicationId), Is.Zero);
    }

    [Test]
    public async Task ADocumentOfAnotherChild_IsNotOffered_AndTheServerRefusesIt()
    {
        var s = await ScenarioAsync(secondChild: "Adam");

        var offers = await OffersAsync(s.Parent, s.SecondApplicationId);
        var response = await ReuseAsync(s.Parent, s.SecondApplicationId, s.TargetTypeId, s.SourceDocumentId);

        Assert.That(offers, Is.Empty, "the sibling's certificate");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await response.ErrorAsync(), Does.Contain("jinému dítěti"));
        Assert.That(await DocumentCountAsync(s.SecondApplicationId), Is.Zero);
    }

    [Test]
    public async Task ADocumentThatWouldBeExpiredAtTheNewEvent_IsNotOffered_AndRefusedWithTheReason()
    {
        // Valid at the first event (36 months, issued 30 months ago), not at the second (24 months).
        var s = await ScenarioAsync(sourceMonthsAgo: 30, sourceTypeMonths: 36, targetTypeMonths: 24);

        var offers = await OffersAsync(s.Parent, s.SecondApplicationId);
        var response = await ReuseAsync(s.Parent, s.SecondApplicationId, s.TargetTypeId, s.SourceDocumentId);

        Assert.That(offers, Is.Empty);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await response.ErrorAsync(), Does.Contain("před koncem akce"));
        Assert.That(await DocumentCountAsync(s.SecondApplicationId), Is.Zero);
    }

    [Test]
    public async Task TheWizardAsksByTheNamedChild_BeforeAnythingIsSaved_AndSeesTheSameOffer()
    {
        var s = await ScenarioAsync(submitSecond: false);
        var child = (await s.Parent.Client.GetFromJsonAsync<GetChildInfoResponse>($"/api/applications/{s.FirstApplicationId}/child"))!;

        async Task<HttpResponseMessage> Ask(string firstName) => await s.Parent.Client.PostAsJsonAsync("/api/applications/reusable-documents", new FindReusableDocumentsRequest
        {
            CampId = s.SecondCampId,
            ApplicationId = s.SecondApplicationId,
            ChildFirstName = firstName.ToUpperInvariant(),
            ChildLastName = " " + child.LastName,
            ChildDateOfBirth = child.DateOfBirth!.Value.Date,
        });

        var same = await Ask(child.FirstName!);
        var other = await Ask("Adam");

        Assert.That(same.StatusCode, Is.EqualTo(HttpStatusCode.OK), await same.Content.ReadAsStringAsync());
        Assert.That((await same.Content.ReadFromJsonAsync<List<ReusableDocumentResponse>>())!.Single().SourceDocumentId, Is.EqualTo(s.SourceDocumentId), "case and spaces do not matter");
        Assert.That(await other.Content.ReadFromJsonAsync<List<ReusableDocumentResponse>>(), Is.Empty);
    }

    [Test]
    public async Task TheWizardsQuestion_AboutAnEventTheParentCannotRead_IsNotFound()
    {
        var s = await ScenarioAsync();
        var closedCamp = await (await _factory.RegisterReadyOrganizerAsync()).CreateCampAsync(); // registration not opened, nobody applied

        var response = await s.Parent.Client.PostAsJsonAsync("/api/applications/reusable-documents", new FindReusableDocumentsRequest
        {
            CampId = closedCamp, ChildFirstName = "Tomáš", ChildLastName = "Testovací", ChildDateOfBirth = new DateTime(2015, 1, 1),
        });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task TheWizardsQuestion_NamingAnApplicationOfAnotherParent_IsNotFound()
    {
        var s = await ScenarioAsync();
        var stranger = await _factory.RegisterParentAsync();

        var response = await stranger.Client.PostAsJsonAsync("/api/applications/reusable-documents", new FindReusableDocumentsRequest
        {
            CampId = s.SecondCampId, ApplicationId = s.SecondApplicationId, ChildFirstName = "Tomáš", ChildLastName = "Testovací", ChildDateOfBirth = new DateTime(2015, 1, 1),
        });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }
}
