using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.IntegrationTests;

/// <summary>
/// Datum vystavení nahrané faktury má stejný tvar jako u vygenerované: kalendářní den v Europe/Prague v 00:00 (UTC).
/// </summary>
public class InvoiceUploadIssueDateTests
{
    // 23:30 UTC 1. 3. je v Praze už 2. 3. (00:30 SEČ): den v UTC a v Praze se liší.
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 3, 1, 23, 30, 0, TimeSpan.Zero));
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() =>
        _factory = new TabormatApiFactory(new Dictionary<string, string?>
        {
            ["FileStorage:BasePath"] = Path.Combine(Path.GetTempPath(), "tabormat-it-uploads"),
        }, timeProvider: _clock);

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    // Regrese I7a-backend#3: nahraná faktura ukládala jako IssuedAt aktuální okamžik (23:30 UTC 1. 3.), vygenerovaná
    // pražské kalendářní datum v 00:00 — sloupec měl dva tvary a nahraná faktura ukazovala datum vystavení 1. 3.
    [Test]
    public async Task Upload_StoresIssuedAtAsPragueCalendarDate()
    {
        var s = await _factory.SeedInvoiceScenarioAsync();

        var response = await s.Organizer.UploadInvoiceAsync(s.ApplicationId, 2500, dueDate: "2026-03-16");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created), await response.Content.ReadAsStringAsync());
        var invoice = (await response.Content.ReadFromJsonAsync<UploadExternalInvoiceResponse>())!;
        var stored = await _factory.WithDbAsync(db => db.Invoices.AsNoTracking().SingleAsync(i => i.Id == invoice.InvoiceId));
        Assert.That(stored.IssuedAt, Is.EqualTo(new DateTime(2026, 3, 2, 0, 0, 0, DateTimeKind.Utc)));
        Assert.That(stored.CreatedAt, Is.EqualTo(new DateTime(2026, 3, 1, 23, 30, 0, DateTimeKind.Utc)));

        var detail = await s.Organizer.Client.GetFromJsonAsync<InvoiceDetailResponse>($"/api/invoices/{invoice.InvoiceId}");
        Assert.That(detail!.IssuedAt, Is.EqualTo(new DateTime(2026, 3, 2, 0, 0, 0, DateTimeKind.Utc)));
    }
}
