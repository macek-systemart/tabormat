using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.IntegrationTests;

/// <summary>
/// Datum vystavení a splatnosti faktury je kalendářní den v Europe/Prague bez ohledu na to, s jakým offsetem ho klient
/// pošle. Ukládá se jako 00:00 toho dne (UTC), PDF ho tiskne přímo.
/// </summary>
public class InvoiceCalendarDateTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() =>
        _factory = new TabormatApiFactory(new Dictionary<string, string?>
        {
            ["FileStorage:BasePath"] = Path.Combine(Path.GetTempPath(), "tabormat-it-uploads"),
        });

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private static DateTime UtcMidnight(string date) =>
        DateTime.SpecifyKind(DateTime.ParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture), DateTimeKind.Utc);

    private Task<(DateTime? IssuedAt, DateTime DueDate)> StoredDatesAsync(Guid invoiceId) =>
        _factory.WithDbAsync(db => db.Invoices.Where(i => i.Id == invoiceId)
            .Select(i => new ValueTuple<DateTime?, DateTime>(i.IssuedAt, i.DueDate)).SingleAsync());

    // Regrese (I2-invoicing#4, review frontend#4): starý nacachovaný frontend posílal místní půlnoc prohlížeče s offsetem
    // („2026-10-21T00:00:00+02:00“) a UTC server uložil i vytiskl 20. 10. jako datum vystavení, DUZP a splatnost.
    // Okamžiky s časem (23:30 / 00:30) a s „Z“ v předchozím UTC dni selžou na původním kódu na jakémkoli stroji; půlnoc
    // s offsetem jen na serveru v UTC (System.Text.Json z ní dělá místní čas stroje). Poslední případ je dnešní frontend.
    [TestCase("2026-03-01T23:30:00+01:00", "2026-07-01T00:30:00+02:00", "2026-03-01", "2026-07-01")]
    [TestCase("2026-02-28T23:30:00Z", "2026-03-14T23:30:00Z", "2026-03-01", "2026-03-15")]
    [TestCase("2026-10-21T00:00:00+02:00", "2026-11-04T00:00:00+01:00", "2026-10-21", "2026-11-04")]
    [TestCase("2026-03-01T00:00:00", "2026-03-15T00:00:00", "2026-03-01", "2026-03-15")]
    public async Task Generate_DatesWithAnyOffset_AreStoredAsPragueCalendarDates(
        string issueDate, string dueDate, string expectedIssueDate, string expectedDueDate)
    {
        var s = await _factory.SeedInvoiceScenarioAsync();
        // Surový JSON: offset musí dorazit tak, jak ho poslal klient.
        using var body = new StringContent(
            $$"""{"issueDate":"{{issueDate}}","dueDate":"{{dueDate}}"}""", Encoding.UTF8, "application/json");

        var response = await s.Organizer.Client.PostAsync($"/api/applications/{s.ApplicationId}/invoices/generate", body);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created), await response.Content.ReadAsStringAsync());
        var invoice = (await response.Content.ReadFromJsonAsync<GenerateInvoiceResponse>())!;
        var (issuedAt, storedDueDate) = await StoredDatesAsync(invoice.InvoiceId);
        Assert.That(issuedAt, Is.EqualTo(UtcMidnight(expectedIssueDate)));
        Assert.That(storedDueDate, Is.EqualTo(UtcMidnight(expectedDueDate)));
        // The year of the series is the year of the Prague issue date (default template {RRRR}{NNNN}, D-054).
        Assert.That(invoice.InvoiceNumber, Is.EqualTo($"{expectedIssueDate[..4]}0001"));
    }

    // Regrese (I2-invoicing#4, review frontend#4): totéž pro splatnost nahrané faktury (multipart, dřív ToString("O")).
    [TestCase("2026-03-01T23:30:00+01:00", "2026-03-01")]
    [TestCase("2026-07-01T00:30:00+02:00", "2026-07-01")]
    [TestCase("2026-03-01", "2026-03-01")]
    public async Task Upload_DueDateWithAnyOffset_IsStoredAsPragueCalendarDate(string dueDate, string expectedDueDate)
    {
        var s = await _factory.SeedInvoiceScenarioAsync();

        var response = await s.Organizer.UploadInvoiceAsync(s.ApplicationId, 2500, dueDate: dueDate);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created), await response.Content.ReadAsStringAsync());
        var invoice = (await response.Content.ReadFromJsonAsync<UploadExternalInvoiceResponse>())!;
        var (_, storedDueDate) = await StoredDatesAsync(invoice.InvoiceId);
        Assert.That(storedDueDate, Is.EqualTo(UtcMidnight(expectedDueDate)));
    }
}
