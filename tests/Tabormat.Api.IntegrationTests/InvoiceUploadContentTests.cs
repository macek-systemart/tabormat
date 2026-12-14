using System.Net;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Infrastructure;

namespace Tabormat.Api.IntegrationTests;

/// <summary>
/// Vlastní faktura se rodiči servíruje jako application/pdf, proto nahraný soubor musí být skutečné PDF (první bajty),
/// ne jen název s příponou .pdf (audit O13).
/// </summary>
public class InvoiceUploadContentTests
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

    [TestCase("<html><body>not a pdf</body></html>")]
    [TestCase("not a pdf at all")]
    public async Task Upload_FileNamedPdfWithoutPdfContent_Returns400AndCreatesNoInvoice(string content)
    {
        var s = await _factory.SeedInvoiceScenarioAsync();

        var response = await s.Organizer.UploadInvoiceAsync(s.ApplicationId, 4500, content: System.Text.Encoding.UTF8.GetBytes(content));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), await response.Content.ReadAsStringAsync());
        Assert.That(await response.Content.ReadAsStringAsync(), Does.Contain("není platné PDF"));
        var invoices = await _factory.WithDbAsync(db => db.Invoices.AsNoTracking().CountAsync(i => i.ApplicationId == s.ApplicationId));
        Assert.That(invoices, Is.Zero);
    }

    [Test]
    public async Task Upload_RealPdf_IsAccepted()
    {
        var s = await _factory.SeedInvoiceScenarioAsync();

        var response = await s.Organizer.UploadInvoiceAsync(s.ApplicationId, 4500);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created), await response.Content.ReadAsStringAsync());
    }
}
