using System.Net;
using System.Net.Http.Json;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Models;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

/// <summary>
/// B-146 through the real seeded templates on PostgreSQL: the e-mails about an application name the term like the app
/// (<c>{{campTerm}}</c>, one date for a one-day event, D-051) and the approval does not promise an invoice for a free
/// event (D-052). A variable that a sending path forgets makes the renderer refuse the template and the parent gets the
/// one-line fallback, which only these end-to-end checks of the sent e-mail catch.
/// </summary>
public class ApplicationEmailTermTests
{
    private const string InvoicePromise = "V nejbližší době Vám zašleme fakturu k úhradě a případné další pokyny.";
    private const string FreeEventNote = "Účast je zdarma, nic neplatíte.";

    private TabormatApiFactory _factory = null!;
    private ApiSession _organizer = null!;

    [OneTimeSetUp]
    public async Task SetUp()
    {
        _factory = new TabormatApiFactory();
        _organizer = await _factory.RegisterReadyOrganizerAsync();
    }

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private static DateTime Day => DateTime.UtcNow.Date.AddMonths(4);

    private Task<Guid> CreateOneDayFreeCampAsync() => _organizer.CreateOpenCampAsync(c =>
    {
        c.StartDate = Day;
        c.EndDate = Day;
        c.Price = 0m;
    });

    private Task<Guid> CreatePaidCampAsync() => _organizer.CreateOpenCampAsync(c =>
    {
        c.StartDate = Day;
        c.EndDate = Day.AddDays(6);
        c.Price = 3200m;
    });

    private EmailMessage SentEmail(ApiSession parent, string templateCode) =>
        _factory.EmailQueue.EmailsTo(parent.Email).Single(e => e.TemplateCode == templateCode);

    private static string Date(DateTime day) => day.ToString("dd.MM.yyyy");

    [Test]
    public async Task OneDayFreeEvent_ConfirmationAndApproval_NameTheDayOnce_AndPromiseNoInvoice()
    {
        var campId = await CreateOneDayFreeCampAsync();
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.SubmitNewApplicationAsync(campId);
        var approve = await _organizer.SetStatusResponseAsync(applicationId, ApplicationStatus.Approved);
        Assert.That(approve.StatusCode, Is.EqualTo(HttpStatusCode.OK), await approve.Content.ReadAsStringAsync());

        var confirmed = SentEmail(parent, "application_confirmed").Body;
        var approved = SentEmail(parent, "application_approved").Body;
        Assert.Multiple(() =>
        {
            // The seeded template rendered (not the one-line fallback) with the day once.
            Assert.That(confirmed, Does.Contain($", {Date(Day)}) byla úspěšně přijata"));
            Assert.That(confirmed, Does.Not.Contain($"{Date(Day)} –").And.Not.Contain($"{Date(Day)}&nbsp;–"));
            Assert.That(approved, Does.Contain($", {Date(Day)}).</p>"));
            Assert.That(approved, Does.Contain(FreeEventNote));
            Assert.That(approved, Does.Not.Contain("faktur"));
            Assert.That(approved, Does.Not.Contain("{{"));
        });
    }

    [Test]
    public async Task PaidEvent_ConfirmationAndApproval_NameTheRange_AndPromiseTheInvoice()
    {
        var campId = await CreatePaidCampAsync();
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.SubmitNewApplicationAsync(campId);
        var approve = await _organizer.SetStatusResponseAsync(applicationId, ApplicationStatus.Approved);
        Assert.That(approve.StatusCode, Is.EqualTo(HttpStatusCode.OK), await approve.Content.ReadAsStringAsync());

        var term = $"{Date(Day)} – {Date(Day.AddDays(6))}";
        Assert.Multiple(() =>
        {
            Assert.That(SentEmail(parent, "application_confirmed").Body, Does.Contain($", {term}) byla úspěšně přijata"));
            var approved = SentEmail(parent, "application_approved").Body;
            Assert.That(approved, Does.Contain($", {term}).</p>"));
            Assert.That(approved, Does.Contain(InvoicePromise));
            Assert.That(approved, Does.Not.Contain(FreeEventNote));
        });
    }

    // The bulk status change builds its own variables: the same rule.
    [Test]
    public async Task BulkApproval_OfAFreeEvent_PromisesNoInvoice()
    {
        var campId = await CreateOneDayFreeCampAsync();
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.SubmitNewApplicationAsync(campId);

        var bulk = await _organizer.Client.PostAsJsonAsync($"/api/camps/{campId}/participants/bulk-status",
            new BulkStatusChangeRequest { ApplicationIds = [applicationId], NewStatus = ApplicationStatus.Approved });

        Assert.That(bulk.StatusCode, Is.EqualTo(HttpStatusCode.OK), await bulk.Content.ReadAsStringAsync());
        var approved = SentEmail(parent, "application_approved").Body;
        Assert.That(approved, Does.Contain($", {Date(Day)}).</p>"));
        Assert.That(approved, Does.Contain(FreeEventNote));
        Assert.That(approved, Does.Not.Contain("faktur"));
    }

    // An organizer's own template written before B-146 keeps working: the old variables are still offered and filled.
    [Test]
    public async Task OrganizersTemplate_WithTheOldDateVariables_IsSavedAndRendered()
    {
        var campId = await CreatePaidCampAsync();
        var save = await _organizer.Client.PutAsJsonAsync($"/api/camps/{campId}/email-templates/application_approved", new
        {
            subject = "Schváleno: {{campName}}",
            body = "Termín {{campStartDate}} až {{campEndDate}} ({{campTerm}}).",
        });
        Assert.That(save.StatusCode, Is.EqualTo(HttpStatusCode.OK), await save.Content.ReadAsStringAsync());
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.SubmitNewApplicationAsync(campId);

        var approve = await _organizer.SetStatusResponseAsync(applicationId, ApplicationStatus.Approved);

        Assert.That(approve.StatusCode, Is.EqualTo(HttpStatusCode.OK), await approve.Content.ReadAsStringAsync());
        Assert.That(SentEmail(parent, "application_approved").Body,
            Does.Contain($"Termín {Date(Day)} až {Date(Day.AddDays(6))} ({Date(Day)} – {Date(Day.AddDays(6))})."));
    }
}
