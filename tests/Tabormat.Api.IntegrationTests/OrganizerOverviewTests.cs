using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

// B-032: the organizer's lists across camps through the real API on PostgreSQL — applications by status, documents waiting
// for review and unpaid invoices. The organizer's own camps only (a camp filter never reaches another organizer), no
// unsubmitted drafts (D-019), no invoices of free events (D-052), the admin reads (D-050), another organizer is refused,
// and each list has exactly the rows the dashboard tile counts. Every sort key runs once against PostgreSQL.
public class OrganizerOverviewTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory(new Dictionary<string, string?>
    {
        ["FileStorage:BasePath"] = Path.Combine(Path.GetTempPath(), "tabormat-it-uploads"),
    });

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    /// <summary>
    /// Organizer with two open camps (the first with a document to upload): Ondřej applied to the first camp and uploaded
    /// the document, Bára to the second; a draft in the first camp has a child and an uploaded document too.
    /// </summary>
    private sealed record Scenario(ApiSession Organizer, Guid FirstCamp, Guid SecondCamp, Guid Ondrej, Guid Bara, Guid Draft,
        Guid OndrejDocument, Guid DraftDocument);

    private async Task<Scenario> CreateScenarioAsync()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var firstCamp = await organizer.CreateOpenCampAsync(c => c.Name = $"IT Léto {Guid.NewGuid():N}"[..16]);
        var secondCamp = await organizer.CreateOpenCampAsync(c =>
        {
            c.Name = $"IT Podzim {Guid.NewGuid():N}"[..16];
            c.StartDate = DateTime.UtcNow.Date.AddMonths(5);
            c.EndDate = DateTime.UtcNow.Date.AddMonths(5).AddDays(3);
        });
        var requiredDocument = await organizer.CreateRequiredDocumentAsync(firstCamp, submissionRequired: false);

        var ondrejParent = await _factory.RegisterParentAsync();
        var ondrej = await ondrejParent.SubmitNewApplicationAsync(firstCamp, "Ondřej");
        var ondrejDocument = await UploadAsync(ondrejParent, ondrej, requiredDocument);
        var bara = await (await _factory.RegisterParentAsync()).SubmitNewApplicationAsync(secondCamp, "Bára");
        var draftParent = await _factory.RegisterParentAsync();
        var draft = await draftParent.CreateFilledDraftAsync(firstCamp, "Rozpracovaný");
        var draftDocument = await UploadAsync(draftParent, draft, requiredDocument);

        return new Scenario(organizer, firstCamp, secondCamp, ondrej, bara, draft, ondrejDocument, draftDocument);
    }

    private static async Task<Guid> UploadAsync(ApiSession parent, Guid applicationId, Guid requiredDocumentId)
    {
        var upload = await parent.UploadDocumentAsync(applicationId, requiredDocumentId);
        await CampFlow.EnsureAsync(upload, HttpStatusCode.Created, "upload document");
        return (await upload.Content.ReadFromJsonAsync<UploadApplicationDocumentResponse>())!.DocumentId;
    }

    private static async Task<PaginatedResponse<T>> ListAsync<T>(ApiSession session, string url)
    {
        var response = await session.Client.GetAsync(url);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), $"{url}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<PaginatedResponse<T>>())!;
    }

    private static Task<DashboardResponse?> DashboardAsync(ApiSession organizer) =>
        organizer.Client.GetFromJsonAsync<DashboardResponse>($"/api/organizers/{organizer.OrganizerId}/dashboard");

    [Test]
    public async Task Applications_AcrossCamps_WithoutDrafts_FilteredByStatusAndCamp()
    {
        var s = await CreateScenarioAsync();
        var organizerId = s.Organizer.OrganizerId;

        var all = await ListAsync<OrganizerApplicationListItemResponse>(s.Organizer, $"/api/organizers/{organizerId}/applications");
        Assert.Multiple(() =>
        {
            Assert.That(all.Items.Select(a => a.ApplicationId), Is.EquivalentTo(new[] { s.Ondrej, s.Bara }), "no draft (D-019)");
            Assert.That(all.TotalCount, Is.EqualTo(2));
            var ondrej = all.Items.Single(a => a.ApplicationId == s.Ondrej);
            Assert.That((ondrej.CampId, ondrej.ChildFirstName, ondrej.Status), Is.EqualTo((s.FirstCamp, "Ondřej", ApplicationStatus.New)));
            Assert.That(ondrej.CampName, Does.StartWith("IT Léto"));
            Assert.That(ondrej.SubmittedAt, Is.Not.Null);
        });

        // The dashboard tile "Nové přihlášky" counts the rows of the New filter it links to.
        var fresh = await ListAsync<OrganizerApplicationListItemResponse>(s.Organizer, $"/api/organizers/{organizerId}/applications?status=New");
        Assert.That(fresh.TotalCount, Is.EqualTo((await DashboardAsync(s.Organizer))!.PendingApplications));

        await CampFlow.EnsureAsync(await s.Organizer.SetStatusResponseAsync(s.Bara, ApplicationStatus.PendingCompletion),
            HttpStatusCode.OK, "request completion");
        var toHandle = await ListAsync<OrganizerApplicationListItemResponse>(s.Organizer,
            $"/api/organizers/{organizerId}/applications?status=New,PendingCompletion");
        var approved = await ListAsync<OrganizerApplicationListItemResponse>(s.Organizer,
            $"/api/organizers/{organizerId}/applications?status=Approved");
        var secondCamp = await ListAsync<OrganizerApplicationListItemResponse>(s.Organizer,
            $"/api/organizers/{organizerId}/applications?campId={s.SecondCamp}");
        Assert.Multiple(() =>
        {
            Assert.That(toHandle.Items.Select(a => (a.ApplicationId, a.Status)),
                Is.EquivalentTo(new[] { (s.Ondrej, ApplicationStatus.New), (s.Bara, ApplicationStatus.PendingCompletion) }));
            Assert.That(approved.Items, Is.Empty);
            Assert.That(secondCamp.Items.Select(a => a.ApplicationId), Is.EqualTo(new[] { s.Bara }));
        });
    }

    [Test]
    public async Task PendingDocuments_AcrossCampsAndForOneCamp_WithoutDraftDocuments()
    {
        var s = await CreateScenarioAsync();
        var organizerId = s.Organizer.OrganizerId;

        var all = await ListAsync<OrganizerPendingDocumentListItemResponse>(s.Organizer, $"/api/organizers/{organizerId}/pending-documents");
        var firstCamp = await ListAsync<OrganizerPendingDocumentListItemResponse>(s.Organizer,
            $"/api/organizers/{organizerId}/pending-documents?campId={s.FirstCamp}");
        var secondCamp = await ListAsync<OrganizerPendingDocumentListItemResponse>(s.Organizer,
            $"/api/organizers/{organizerId}/pending-documents?campId={s.SecondCamp}");
        var dashboard = (await DashboardAsync(s.Organizer))!;

        Assert.Multiple(() =>
        {
            Assert.That(all.Items.Select(d => d.DocumentId), Is.EqualTo(new[] { s.OndrejDocument }), "the draft's document is not there (D-019)");
            Assert.That(all.TotalCount, Is.EqualTo(dashboard.PendingDocuments), "the dashboard tile counts the rows");
            var row = all.Items.Single();
            Assert.That((row.ApplicationId, row.CampId, row.ChildFirstName), Is.EqualTo((s.Ondrej, s.FirstCamp, "Ondřej")));
            Assert.That(row.DocumentName, Is.EqualTo("Potvrzení od lékaře"));
            Assert.That(row.ApplicationStatus, Is.EqualTo(ApplicationStatus.New));
            Assert.That(firstCamp.Items.Select(d => d.DocumentId), Is.EqualTo(new[] { s.OndrejDocument }));
            Assert.That(secondCamp.Items, Is.Empty);
        });

        // Reviewed: the document leaves the queue.
        var review = await s.Organizer.Client.PatchAsJsonAsync($"/api/applications/{s.Ondrej}/documents/{s.OndrejDocument}/review",
            new ReviewDocumentRequest { NewStatus = ApplicationDocumentStatus.Approved });
        await CampFlow.EnsureAsync(review, HttpStatusCode.OK, "review");
        var afterReview = await ListAsync<OrganizerPendingDocumentListItemResponse>(s.Organizer, $"/api/organizers/{organizerId}/pending-documents");
        Assert.That(afterReview.Items, Is.Empty);
    }

    [Test]
    public async Task UnpaidInvoices_AcrossCamps_WithoutFreeEventsAndPaidInvoices()
    {
        var s = await _factory.SeedInvoiceScenarioAsync();
        var parent = await _factory.RegisterParentAsync();
        var secondCamp = await _factory.SeedCampAsync(s.Organizer, price: 1800m);
        var second = await _factory.SeedApprovedApplicationAsync(secondCamp, parent);
        var freeCamp = await _factory.SeedCampAsync(s.Organizer, price: 0m);
        var free = await _factory.SeedApprovedApplicationAsync(freeCamp, parent);
        var first = await s.Organizer.GenerateInvoiceAsync(s.ApplicationId);
        var secondInvoice = await s.Organizer.GenerateInvoiceAsync(second);
        // An invoice the free event got before (D-052): kept readable and payable, but nothing the parent owes.
        await _factory.WithDbAsync(async db =>
        {
            var stored = await db.Invoices.SingleAsync(i => i.Id == first.InvoiceId);
            db.Invoices.Add(new Domain.Entities.Invoice
            {
                Id = Guid.NewGuid(), ApplicationId = free, OrganizerId = stored.OrganizerId, InvoiceNumber = $"IT{Guid.NewGuid():N}"[..12], Amount = 500m,
                Currency = "CZK", DueDate = stored.DueDate, Status = InvoiceStatus.Sent, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
            });
            await db.SaveChangesAsync();
        });
        var organizerId = s.Organizer.OrganizerId;

        var all = await ListAsync<OrganizerUnpaidInvoiceListItemResponse>(s.Organizer, $"/api/organizers/{organizerId}/unpaid-invoices");
        var forSecondCamp = await ListAsync<OrganizerUnpaidInvoiceListItemResponse>(s.Organizer,
            $"/api/organizers/{organizerId}/unpaid-invoices?campId={secondCamp}");
        var forFreeCamp = await ListAsync<OrganizerUnpaidInvoiceListItemResponse>(s.Organizer,
            $"/api/organizers/{organizerId}/unpaid-invoices?campId={freeCamp}");
        var dashboard = (await DashboardAsync(s.Organizer))!;

        Assert.Multiple(() =>
        {
            Assert.That(all.Items.Select(i => i.InvoiceId), Is.EquivalentTo(new[] { first.InvoiceId, secondInvoice.InvoiceId }));
            Assert.That(all.TotalCount, Is.EqualTo(dashboard.UnpaidInvoices), "the dashboard tile counts the rows");
            var row = all.Items.Single(i => i.InvoiceId == secondInvoice.InvoiceId);
            Assert.That((row.ApplicationId, row.CampId, row.ChildFirstName), Is.EqualTo((second, secondCamp, "Eliška")));
            Assert.That((row.InvoiceNumber, row.Amount, row.Status), Is.EqualTo((secondInvoice.InvoiceNumber, 1800m, InvoiceStatus.Issued)));
            Assert.That(forSecondCamp.Items.Select(i => i.InvoiceId), Is.EqualTo(new[] { secondInvoice.InvoiceId }));
            Assert.That(forFreeCamp.Items, Is.Empty, "a free event owes nothing (D-052)");
        });

        await CampFlow.EnsureAsync(await s.Organizer.RecordPaymentAsync(first.InvoiceId, first.Amount), HttpStatusCode.Created, "payment");
        // D-053: an advance leaves the invoice partially paid, still owed, with what is still due.
        await CampFlow.EnsureAsync(await s.Organizer.RecordPaymentAsync(secondInvoice.InvoiceId, 800m), HttpStatusCode.Created, "advance");
        var afterPayment = await ListAsync<OrganizerUnpaidInvoiceListItemResponse>(s.Organizer, $"/api/organizers/{organizerId}/unpaid-invoices");
        Assert.That(afterPayment.Items.Select(i => i.InvoiceId), Is.EqualTo(new[] { secondInvoice.InvoiceId }), "the paid invoice left the list");
        var partial = afterPayment.Items.Single();
        Assert.That((partial.Status, partial.PaidAmount, partial.AmountDue), Is.EqualTo((InvoiceStatus.PartiallyPaid, 800m, 1000m)));
        Assert.That(afterPayment.TotalCount, Is.EqualTo((await DashboardAsync(s.Organizer))!.UnpaidInvoices));
    }

    [TestCase("applications")]
    [TestCase("pending-documents")]
    [TestCase("unpaid-invoices")]
    public async Task AnotherOrganizer_IsForbidden_TheAdminReads(string list)
    {
        var s = await CreateScenarioAsync();
        var other = await _factory.RegisterOrganizerAsync();
        var admin = await _factory.LoginAdminAsync();
        var url = $"/api/organizers/{s.Organizer.OrganizerId}/{list}";

        var foreign = await other.Client.GetAsync(url);
        var byAdmin = await admin.Client.GetAsync(url);
        var unknown = await s.Organizer.Client.GetAsync($"/api/organizers/{Guid.NewGuid()}/{list}");
        var (foreignError, adminBody, unknownError) = (await foreign.ErrorAsync(), await byAdmin.Content.ReadAsStringAsync(), await unknown.ErrorAsync());

        Assert.Multiple(() =>
        {
            Assert.That(foreign.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden), foreignError);
            Assert.That(foreignError, Is.EqualTo("Přístup odepřen."));
            Assert.That(byAdmin.StatusCode, Is.EqualTo(HttpStatusCode.OK), adminBody);
            Assert.That(unknown.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(unknownError, Is.EqualTo("Pořadatel nenalezen."));
        });
    }

    // Another organizer asks under his own id for a camp of the first one: the camp filter only narrows the caller's
    // own camps, so nothing of the first organizer comes back.
    [TestCase("applications")]
    [TestCase("pending-documents")]
    public async Task CampOfAnotherOrganizer_UnderOwnId_GivesNothing(string list)
    {
        var s = await CreateScenarioAsync();
        var other = await _factory.RegisterOrganizerAsync();

        var response = await other.Client.GetAsync($"/api/organizers/{other.OrganizerId}/{list}?campId={s.FirstCamp}");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var body = await response.Content.ReadAsStringAsync();
        Assert.That(body, Does.Not.Contain("Ondřej"));
        Assert.That(body, Does.Contain("\"totalCount\":0"));
    }

    [TestCase("Draft")]
    [TestCase("New,Nonsense")]
    [TestCase("3")]
    public async Task Applications_UnknownStatus_Is400(string status)
    {
        var organizer = await _factory.RegisterOrganizerAsync();

        var response = await organizer.Client.GetAsync($"/api/organizers/{organizer.OrganizerId}/applications?status={status}");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await response.ErrorAsync(), Is.EqualTo("Neplatná hodnota filtru stavu."));
    }

    // Every sort key and the paging run against PostgreSQL (InMemory repository tests cannot prove the SQL translation).
    [TestCase("applications", "submittedAt")]
    [TestCase("applications", "submittedAt_desc")]
    [TestCase("applications", "camp")]
    [TestCase("applications", "camp_desc")]
    [TestCase("pending-documents", "uploadedAt")]
    [TestCase("pending-documents", "uploadedAt_desc")]
    [TestCase("pending-documents", "camp")]
    [TestCase("pending-documents", "camp_desc")]
    [TestCase("unpaid-invoices", "dueDate")]
    [TestCase("unpaid-invoices", "dueDate_desc")]
    [TestCase("unpaid-invoices", "camp")]
    [TestCase("unpaid-invoices", "camp_desc")]
    public async Task EverySortKey_RunsOnPostgreSql(string list, string sortBy)
    {
        var s = await _factory.SeedInvoiceScenarioAsync();
        await s.Organizer.GenerateInvoiceAsync(s.ApplicationId);

        var response = await s.Organizer.Client.GetAsync(
            $"/api/organizers/{s.Organizer.OrganizerId}/{list}?campId={s.CampId}&sortBy={sortBy}&page=1&pageSize=5");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
    }

    [Test]
    public async Task Applications_Paging_OrdersByTheSortAndCountsAll()
    {
        var s = await CreateScenarioAsync();
        var organizerId = s.Organizer.OrganizerId;

        var firstPage = await ListAsync<OrganizerApplicationListItemResponse>(s.Organizer,
            $"/api/organizers/{organizerId}/applications?sortBy=submittedAt&page=1&pageSize=1");
        var secondPage = await ListAsync<OrganizerApplicationListItemResponse>(s.Organizer,
            $"/api/organizers/{organizerId}/applications?sortBy=submittedAt&page=2&pageSize=1");
        var normalized = await ListAsync<OrganizerApplicationListItemResponse>(s.Organizer,
            $"/api/organizers/{organizerId}/applications?page=0&pageSize=1000");

        Assert.Multiple(() =>
        {
            Assert.That(firstPage.Items.Select(a => a.ApplicationId), Is.EqualTo(new[] { s.Ondrej }), "submitted first");
            Assert.That(secondPage.Items.Select(a => a.ApplicationId), Is.EqualTo(new[] { s.Bara }));
            Assert.That((firstPage.TotalCount, firstPage.TotalPages), Is.EqualTo((2, 2)));
            Assert.That((normalized.Page, normalized.PageSize, normalized.Items.Count), Is.EqualTo((1, 100, 2)));
        });
    }
}
