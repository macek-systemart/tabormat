using System.Net;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Services;

/// <summary>Multipart uploads of the real client: the generated document upload and the hand-written invoice upload.</summary>
[TestFixture]
public class TabormatApiClientUploadTests
{
    private static readonly Guid ApplicationId = Guid.Parse("11111111-2222-3333-4444-555555555555");
    private static readonly Guid RequiredDocumentId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");

    private static (TabormatApiClient Client, StubHttpMessageHandler Handler) CreateClient(string responseJson)
    {
        var handler = new StubHttpMessageHandler();
        handler.Respond(HttpStatusCode.Created, responseJson);
        var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.example.test/") };
        return (new TabormatApiClient(http), handler);
    }

    private static FileParameter Pdf(string fileName) =>
        new(new MemoryStream(new byte[] { 1, 2, 3 }), fileName, "application/pdf");

    [Test]
    public async Task UploadDocumentAsync_PostsRequiredDocumentIdAndFileToTheApplicationDocuments()
    {
        var (client, handler) = CreateClient(
            $"{{\"documentId\":\"{Guid.Empty}\",\"applicationId\":\"{ApplicationId}\",\"requiredDocumentId\":\"{RequiredDocumentId}\",\"fileName\":\"souhlas.pdf\",\"status\":\"PendingReview\"}}");
        using var file = Pdf("souhlas.pdf");

        var response = await client.UploadDocumentAsync(ApplicationId, requiredDocumentId: RequiredDocumentId, file: file);

        var request = handler.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(request.Method, Is.EqualTo(HttpMethod.Post));
            Assert.That(request.Uri!.ToString(), Is.EqualTo($"https://api.example.test/api/Applications/{ApplicationId}/documents"));
            Assert.That(request.Fields["requiredDocumentId"], Is.EqualTo(RequiredDocumentId.ToString()));
            var sent = request.Files.Single();
            Assert.That(sent.Name, Is.EqualTo("file"));
            Assert.That(sent.FileName, Is.EqualTo("souhlas.pdf"));
            Assert.That(sent.ContentType, Is.EqualTo("application/pdf"));
            Assert.That(sent.Content, Is.EqualTo(new byte[] { 1, 2, 3 }));
            Assert.That(response.RequiredDocumentId, Is.EqualTo(RequiredDocumentId));
            Assert.That(response.Status, Is.EqualTo(ApplicationDocumentStatus.PendingReview));
        });
    }

    private const string UploadedJson =
        "{\"documentId\":\"00000000-0000-0000-0000-000000000000\",\"applicationId\":\"11111111-2222-3333-4444-555555555555\",\"requiredDocumentId\":\"aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee\",\"fileName\":\"a.pdf\",\"status\":\"PendingReview\"}";

    [Test]
    public async Task UploadDocumentAsync_SendsDraftIdentityInTheFormOnly()
    {
        var (client, handler) = CreateClient(UploadedJson);
        using var file = Pdf("a.pdf");
        var profile = Guid.NewGuid();
        await client.UploadDocumentAsync(ApplicationId, requiredDocumentId: RequiredDocumentId, file: file, draftProfileId: profile, draftOnly: true);
        var request = handler.Requests.Single();
        Assert.That(request.Uri!.Query, Is.Empty);
        Assert.That(request.Fields["draftProfileId"], Is.EqualTo(profile.ToString()));
        Assert.That(request.Fields["draftOnly"], Is.EqualTo("true").IgnoreCase);
    }

    [Test]
    public async Task UploadDocumentAsync_WithoutIssueDate_SendsNoDateParameter()
    {
        var (client, handler) = CreateClient(UploadedJson);
        using var file = Pdf("a.pdf");

        await client.UploadDocumentAsync(ApplicationId, requiredDocumentId: RequiredDocumentId, file: file);

        Assert.That(handler.Requests.Single().Uri!.Query, Is.Empty);
    }

    // The issue date of a document is a calendar day (D-138): the digits of the day, no offset, whatever the time zone of the browser is.
    [TestCase(2024, 7, 13)]
    [TestCase(2026, 1, 1)]
    [TestCase(2024, 2, 29)]
    public async Task UploadDocumentAsync_SendsTheIssueDateAsThePlainDayOfTheCalendar(int year, int month, int day)
    {
        var (client, handler) = CreateClient(UploadedJson);
        using var file = Pdf("a.pdf");

        await client.UploadDocumentAsync(
            ApplicationId, issuedOn: Tabormat.Frontend.Services.CalendarDate.ForQuery(new DateOnly(year, month, day)), requiredDocumentId: RequiredDocumentId, file: file);

        Assert.That(Uri.UnescapeDataString(handler.Requests.Single().Uri!.Query), Is.EqualTo($"?issuedOn={year:0000}-{month:00}-{day:00}T00:00:00"));
    }

    [TestCase(DateTimeKind.Local)]
    [TestCase(DateTimeKind.Unspecified)]
    [TestCase(DateTimeKind.Utc)]
    public async Task UploadInvoiceWithFileAsync_SendsDueDateAsPlainCalendarDate(DateTimeKind kind)
    {
        var (client, handler) = CreateClient("{\"invoiceId\":\"" + Guid.NewGuid() + "\",\"invoiceNumber\":\"FV-1\"}");
        using var file = Pdf("faktura.pdf");

        await client.UploadInvoiceWithFileAsync(ApplicationId, file, 1490m, new DateTime(2026, 11, 4, 0, 0, 0, kind));

        Assert.That(handler.Requests.Single().Fields["dueDate"], Is.EqualTo("2026-11-04"));
    }

    [Test]
    public async Task UploadInvoiceWithFileAsync_SendsInvariantAmountAndOmitsAMissingVariableSymbol()
    {
        // cs-CZ (CzechCultureSetUp) would format the amount as "1490,50", which the API does not bind.
        var (client, handler) = CreateClient("{\"invoiceId\":\"" + Guid.NewGuid() + "\",\"invoiceNumber\":\"FV-1\"}");
        using var file = Pdf("faktura.pdf");

        await client.UploadInvoiceWithFileAsync(ApplicationId, file, 1490.50m, new DateTime(2026, 11, 4));

        var request = handler.Requests.Single();
        Assert.Multiple(() =>
        {
            Assert.That(request.Uri!.ToString(), Is.EqualTo($"https://api.example.test/api/Applications/{ApplicationId}/invoices/upload"));
            Assert.That(request.Fields["amount"], Is.EqualTo("1490.50"));
            Assert.That(request.Fields["replace"], Is.EqualTo("false"));
            Assert.That(request.Fields.ContainsKey("variableSymbol"), Is.False);
            Assert.That(request.Files.Single().FileName, Is.EqualTo("faktura.pdf"));
        });
    }

    [Test]
    public async Task UploadInvoiceWithFileAsync_ReplacingAnInvoice_SendsVariableSymbolAndReplace()
    {
        var (client, handler) = CreateClient("{\"invoiceId\":\"" + Guid.NewGuid() + "\",\"invoiceNumber\":\"FV-2\"}");
        using var file = Pdf("faktura-oprava.pdf");

        await client.UploadInvoiceWithFileAsync(ApplicationId, file, 12000m, new DateTime(2026, 11, 4), variableSymbol: "2026000123", replace: true);

        var fields = handler.Requests.Single().Fields;
        Assert.Multiple(() =>
        {
            Assert.That(fields["amount"], Is.EqualTo("12000"));
            Assert.That(fields["variableSymbol"], Is.EqualTo("2026000123"));
            Assert.That(fields["replace"], Is.EqualTo("true"));
        });
    }
}
