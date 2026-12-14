using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.IntegrationTests;

/// <summary>Daňové náležitosti faktur rodičům: plátce DPH musí mít DIČ (fakturační údaje i generování faktury).</summary>
public class InvoiceTaxDetailsTests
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

    private Task<(bool IsVatPayer, string BillingName, string? Ico, string Street)> BillingStateAsync(Guid organizerId) =>
        _factory.WithDbAsync(async db =>
        {
            var isVatPayer = await db.Organizers.Where(o => o.Id == organizerId).Select(o => o.IsVatPayer).SingleAsync();
            var billing = await db.OrganizerBillingInfos.AsNoTracking().SingleAsync(b => b.OrganizerId == organizerId);
            return (isVatPayer, billing.BillingName, billing.ICO, billing.Street);
        });

    // Regrese (domain#22): „plátce DPH“ šlo uložit bez DIČ.
    [Test]
    public async Task UpdateBilling_VatPayerWithoutDic_Returns400()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var before = await BillingStateAsync(organizer.OrganizerId!.Value);

        var response = await organizer.Client.PutAsJsonAsync($"/api/organizers/{organizer.OrganizerId}/billing", new UpdateBillingInfoRequest
        {
            BillingName = "IT Jiný název s.r.o.",
            ICO = "12345678",
            Street = "Jiná 2",
            City = "Praha",
            PostalCode = "110 00",
            IsVatPayer = true,
        });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), await response.Content.ReadAsStringAsync());
        Assert.That(await response.ErrorAsync(), Is.EqualTo("Plátce DPH musí mít ve fakturačních údajích vyplněné DIČ."));
        // Odmítnutý požadavek nic neuložil: ani příznak plátce DPH, ani fakturační údaje.
        Assert.That(await BillingStateAsync(organizer.OrganizerId!.Value), Is.EqualTo(before));
    }

    // Regrese (payments#15): plátce DPH bez DIČ dostal fakturu s DPH 21 %, ale bez DIČ a DUZP (neplatný daňový doklad).
    [Test]
    public async Task GenerateInvoice_VatPayerWithoutDic_Returns422()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        await _factory.CompleteBillingAsync(organizer, dic: null, isVatPayer: true);
        var campId = await _factory.SeedCampAsync(organizer);
        var applicationId = await _factory.SeedApprovedApplicationAsync(campId, await _factory.RegisterParentAsync());

        var response = await organizer.Client.PostAsJsonAsync(
            $"/api/applications/{applicationId}/invoices/generate", new GenerateInvoiceRequest());

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.UnprocessableEntity), await response.Content.ReadAsStringAsync());
        Assert.That(await response.ErrorAsync(), Is.EqualTo(
            "MISSING_BILLING_DETAILS: Pořadatel je plátce DPH, ale ve fakturačních údajích chybí DIČ. Doplňte ho v profilu organizátora."));
    }
}
