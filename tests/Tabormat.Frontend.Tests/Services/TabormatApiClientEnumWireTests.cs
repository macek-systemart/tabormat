using System.Net;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Services;

/// <summary>
/// D-085: the real client reads and writes the enums of the DTOs as names (the converter is on the enum type). An unknown
/// name in a response is a failed deserialization (<see cref="ApiException"/>), no longer a text the screens render as is.
/// </summary>
[TestFixture]
public class TabormatApiClientEnumWireTests
{
    private static readonly Guid ApplicationId = Guid.Parse("11111111-2222-3333-4444-555555555555");

    private static (TabormatApiClient Client, StubHttpMessageHandler Handler) CreateClient(string responseJson)
    {
        var handler = new StubHttpMessageHandler();
        handler.Respond(HttpStatusCode.OK, responseJson);
        var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.example.test/") };
        return (new TabormatApiClient(http), handler);
    }

    private static string Detail(string status, string invoiceStatus = "\"Sent\"", string paymentStatus = "\"Paid\"") =>
        $$$"""
        {"applicationId":"{{{ApplicationId}}}","status":{{{status}}},
         "invoice":{"id":"{{{Guid.Empty}}}","status":{{{invoiceStatus}}},"payments":[]},
         "payment":{"status":{{{paymentStatus}}}}}
        """;

    [TestCase("\"New\"", "\"Draft\"", "\"Unpaid\"", ApplicationStatus.New, InvoiceStatus.Draft, PaymentStatus.Unpaid)]
    [TestCase("\"PendingCompletion\"", "\"PartiallyPaid\"", "\"Paid\"", ApplicationStatus.PendingCompletion, InvoiceStatus.PartiallyPaid, PaymentStatus.Paid)]
    [TestCase("\"Approved\"", "\"Overdue\"", "\"Refunded\"", ApplicationStatus.Approved, InvoiceStatus.Overdue, PaymentStatus.Refunded)]
    [TestCase("\"Cancelled\"", "\"Cancelled\"", "\"Refunded\"", ApplicationStatus.Cancelled, InvoiceStatus.Cancelled, PaymentStatus.Refunded)]
    public async Task GetApplicationDetailAsync_ReadsTheEnumsFromTheirNames(
        string status, string invoiceStatus, string paymentStatus,
        ApplicationStatus expectedStatus, InvoiceStatus expectedInvoice, PaymentStatus expectedPayment)
    {
        var (client, _) = CreateClient(Detail(status, invoiceStatus, paymentStatus));

        var detail = await client.GetApplicationDetailAsync(ApplicationId);

        Assert.Multiple(() =>
        {
            Assert.That(detail.Status, Is.EqualTo(expectedStatus));
            Assert.That(detail.Invoice!.Status, Is.EqualTo(expectedInvoice));
            Assert.That(detail.Payment!.Status, Is.EqualTo(expectedPayment));
        });
    }

    [Test]
    public async Task GetApplicationDetailAsync_StillReadsANumber()
    {
        var (client, _) = CreateClient(Detail("2"));

        var detail = await client.GetApplicationDetailAsync(ApplicationId);

        Assert.That(detail.Status, Is.EqualTo(ApplicationStatus.Approved));
    }

    [Test]
    public void GetApplicationDetailAsync_UnknownName_FailsTheDeserialization()
    {
        var (client, _) = CreateClient(Detail("\"Archived\""));

        Assert.That(async () => await client.GetApplicationDetailAsync(ApplicationId), Throws.InstanceOf<ApiException>());
    }

    [Test]
    public async Task UpdateApplicationStatusAsync_WritesTheNewStatusAsItsName()
    {
        var (client, handler) = CreateClient($$"""{"applicationId":"{{ApplicationId}}","status":"Rejected"}""");

        await client.UpdateApplicationStatusAsync(ApplicationId,
            new UpdateApplicationStatusRequest { NewStatus = ApplicationStatus.Rejected, RejectionReason = "Plno" });

        Assert.That(handler.Requests.Single().Body, Does.Contain("\"NewStatus\":\"Rejected\""));
    }
}
