using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests.Infrastructure;

/// <summary>
/// Data pro fakturační scénáře. Tábor, schválenou přihlášku a zákonného zástupce zakládá přímo přes DbContext
/// (průvodce přihláškou přes API by byl zbytečně dlouhý); faktury, platby a refundy jdou přes HTTP API.
/// </summary>
public static class InvoiceSeed
{
    public const string Iban = "CZ6508000000192000145399";

    /// <summary>Spustí akci nad DbContextem v novém scope API (stejná databáze jako běžící API).</summary>
    /// <summary>Doplní pořadateli fakturační údaje nutné pro generování faktur (IČO, IBAN).</summary>
    public static Task CompleteBillingAsync(this TabormatApiFactory factory, ApiSession organizer,
        string? dic = null, bool isVatPayer = false) =>
        factory.WithDbAsync(async db =>
        {
            var organizerId = organizer.OrganizerId!.Value;
            var billing = await db.OrganizerBillingInfos.SingleAsync(b => b.OrganizerId == organizerId);
            billing.ICO = "12345678";
            billing.DIC = dic;
            billing.BankAccount = "19-2000145399/0800";
            billing.BankAccountIBAN = Iban;
            var entity = await db.Organizers.SingleAsync(o => o.Id == organizerId);
            entity.IsVatPayer = isVatPayer;
            entity.ContactEmail = organizer.Email;
            await db.SaveChangesAsync();
        });

    public static Task<Guid> SeedCampAsync(this TabormatApiFactory factory, ApiSession organizer, decimal price = 2500m) =>
        factory.WithDbAsync(async db =>
        {
            var now = DateTime.UtcNow;
            var camp = new Camp
            {
                Id = Guid.NewGuid(),
                OrganizerId = organizer.OrganizerId!.Value,
                Name = $"IT tábor {Guid.NewGuid():N}"[..20],
                StartDate = now.Date.AddMonths(2),
                EndDate = now.Date.AddMonths(2).AddDays(7),
                Capacity = 50,
                Price = price,
                Currency = "CZK",
                CreatedAt = now,
                UpdatedAt = now,
            };
            db.Camps.Add(camp);
            await db.SaveChangesAsync();
            return camp.Id;
        });

    /// <summary>Schválená přihláška rodiče do tábora (s dítětem a primárním zákonným zástupcem).</summary>
    public static Task<Guid> SeedApprovedApplicationAsync(this TabormatApiFactory factory, Guid campId, ApiSession parent,
        ApplicationStatus status = ApplicationStatus.Approved) =>
        factory.WithDbAsync(async db =>
        {
            var now = DateTime.UtcNow;
            var application = new Domain.Entities.Application
            {
                Id = Guid.NewGuid(),
                CampId = campId,
                ParentId = parent.UserId,
                Status = status,
                SubmittedAt = now.AddDays(-3),
                CreatedAt = now.AddDays(-4),
                UpdatedAt = now,
            };
            db.Applications.Add(application);
            db.ChildInfos.Add(new ChildInfo
            {
                Id = Guid.NewGuid(),
                ApplicationId = application.Id,
                FirstName = "Eliška",
                LastName = "Testová",
                DateOfBirth = now.Date.AddYears(-10),
                CreatedAt = now,
                UpdatedAt = now,
            });
            db.PrimaryGuardians.Add(new PrimaryGuardian
            {
                Id = Guid.NewGuid(),
                ApplicationId = application.Id,
                FirstName = "Jana",
                LastName = "Testová",
                Relationship = Relationship.Mother,
                Email = parent.Email,
                Phone = "+420777123456",
                Address = "Testovací 1, 110 00 Praha",
                CreatedAt = now,
                UpdatedAt = now,
            });
            await db.SaveChangesAsync();
            return application.Id;
        });

    /// <summary>Pořadatel s kompletními fakturačními údaji, jeho tábor a schválená přihláška nového rodiče.</summary>
    public static async Task<InvoiceScenario> SeedInvoiceScenarioAsync(this TabormatApiFactory factory, decimal price = 2500m)
    {
        var organizer = await factory.RegisterOrganizerAsync();
        await factory.CompleteBillingAsync(organizer);
        var parent = await factory.RegisterParentAsync();
        var campId = await factory.SeedCampAsync(organizer, price);
        var applicationId = await factory.SeedApprovedApplicationAsync(campId, parent);
        return new InvoiceScenario(organizer, parent, campId, applicationId);
    }

    public static async Task<GenerateInvoiceResponse> GenerateInvoiceAsync(this ApiSession organizer, Guid applicationId,
        GenerateInvoiceRequest? request = null)
    {
        var response = await organizer.Client.PostAsJsonAsync(
            $"/api/applications/{applicationId}/invoices/generate", request ?? new GenerateInvoiceRequest());
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created), await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<GenerateInvoiceResponse>())!;
    }

    public static async Task SendInvoiceAsync(this ApiSession organizer, Guid invoiceId)
    {
        var response = await organizer.Client.PostAsync($"/api/invoices/{invoiceId}/send", null);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
    }

    public static Task<HttpResponseMessage> RecordPaymentAsync(this ApiSession organizer, Guid invoiceId, decimal amount) =>
        organizer.Client.PostAsJsonAsync($"/api/invoices/{invoiceId}/payments", new RecordPaymentRequest { Amount = amount });

    /// <summary>
    /// Nahraje vlastní PDF faktury pořadatele (multipart jako frontend). Částka celá, aby nezáleželo na kultuře;
    /// splatnost je řetězec tak, jak ho pošle klient (výchozí yyyy-MM-dd za 14 dní).
    /// </summary>
    public static async Task<HttpResponseMessage> UploadInvoiceAsync(this ApiSession organizer, Guid applicationId,
        int amount, bool replace = false, string? variableSymbol = null, string? dueDate = null, byte[]? content = null)
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(content ?? "%PDF-1.4\n% IT faktura\n%%EOF\n"u8.ToArray());
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(file, "file", "faktura.pdf");
        form.Add(new StringContent(amount.ToString(CultureInfo.InvariantCulture)), "amount");
        form.Add(new StringContent(dueDate ?? DateTime.UtcNow.Date.AddDays(14).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)), "dueDate");
        form.Add(new StringContent(replace ? "true" : "false"), "replace");
        if (variableSymbol is not null)
        {
            form.Add(new StringContent(variableSymbol), "variableSymbol");
        }
        return await organizer.Client.PostAsync($"/api/applications/{applicationId}/invoices/upload", form);
    }

    public static Task<HttpResponseMessage> RefundAsync(this ApiSession organizer, Guid invoiceId) =>
        organizer.Client.PostAsJsonAsync($"/api/invoices/{invoiceId}/refund", new RefundPaymentRequest { RefundReason = "IT refund" });
}

public sealed record InvoiceScenario(ApiSession Organizer, ApiSession Parent, Guid CampId, Guid ApplicationId);
