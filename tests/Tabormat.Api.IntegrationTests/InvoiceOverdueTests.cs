using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

/// <summary>Splatnost faktur a zrušení přihlášky nad skutečným PostgreSQL.</summary>
public class InvoiceOverdueTests
{
    // Hodiny API (TimeProvider z DI) řídí test; job splatnosti tak běží v pevném okamžiku, ne v reálném čase.
    private readonly FakeTimeProvider _clock = new();
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() =>
        _factory = new TabormatApiFactory(new Dictionary<string, string?>
        {
            ["FileStorage:BasePath"] = Path.Combine(Path.GetTempPath(), "tabormat-it-uploads"),
        }, timeProvider: _clock);

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private async Task<Guid> SeedInvoiceAsync(Guid applicationId, DateTime dueDate, InvoiceStatus status = InvoiceStatus.Sent,
        decimal amount = 2500m)
    {
        var id = Guid.NewGuid();
        await _factory.WithDbAsync(async db =>
        {
            var now = _clock.GetUtcNow().UtcDateTime;
            db.Invoices.Add(new Invoice
            {
                Id = id,
                ApplicationId = applicationId,
                OrganizerId = await db.Applications.Where(a => a.Id == applicationId).Select(a => a.Camp.OrganizerId).SingleAsync(),
                InvoiceNumber = $"IT-{id:N}",
                Amount = amount,
                DueDate = dueDate,
                Status = status,
                SentAt = now.AddDays(-14),
                CreatedAt = now.AddDays(-14),
                UpdatedAt = now.AddDays(-14),
            });
            await db.SaveChangesAsync();
        });
        return id;
    }

    private Task<InvoiceStatus> StatusOfAsync(Guid invoiceId) =>
        _factory.WithDbAsync(db => db.Invoices.Where(i => i.Id == invoiceId).Select(i => i.Status).SingleAsync());

    private async Task<int> RunOverdueJobAsync()
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IOverdueInvoiceService>().ProcessOverdueInvoicesAsync();
    }

    // Regrese (domain#13): faktura splatná dnes (uložená jako půlnoc UTC nebo jako pražská půlnoc v UTC) byla
    // „po splatnosti“ už ráno v den splatnosti. Okamžiky jsou pevné: 02:30 v Praze (pražský i UTC den jsou stejné,
    // zachytí uzávěrku „DueDate < now“) a 00:30 v Praze, kdy je v UTC ještě předchozí den (zachytí uzávěrku podle
    // UTC kalendářního dne) — v zimě i v létě.
    // Regrese (domain#9): faktura zrušené přihlášky přešla na Overdue.
    [TestCase("2026-01-14T01:30:00Z", "2026-01-14", TestName = "OverdueJob_UsesPragueCalendarDay_AndSkipsCancelledApplications(CET 02:30)")]
    [TestCase("2026-07-14T00:30:00Z", "2026-07-14", TestName = "OverdueJob_UsesPragueCalendarDay_AndSkipsCancelledApplications(CEST 02:30)")]
    [TestCase("2026-01-14T23:30:00Z", "2026-01-15", TestName = "OverdueJob_UsesPragueCalendarDay_AndSkipsCancelledApplications(CET 00:30)")]
    [TestCase("2026-07-14T22:30:00Z", "2026-07-15", TestName = "OverdueJob_UsesPragueCalendarDay_AndSkipsCancelledApplications(CEST 00:30)")]
    public async Task OverdueJob_UsesPragueCalendarDay_AndSkipsCancelledApplications(string nowUtc, string expectedPragueToday)
    {
        var now = DateTimeOffset.Parse(nowUtc, CultureInfo.InvariantCulture);
        // AdjustTime (na rozdíl od SetUtcNow) smí jít i zpět: pořadí test case NUnit nezaručuje.
        _clock.AdjustTime(now);
        var pragueToday = PragueTime.ToPragueDate(now.UtcDateTime);
        Assert.That(pragueToday, Is.EqualTo(DateTime.ParseExact(expectedPragueToday, "yyyy-MM-dd", CultureInfo.InvariantCulture)));
        var s = await _factory.SeedInvoiceScenarioAsync();
        var dueToday = await SeedInvoiceAsync(s.ApplicationId, DateTime.SpecifyKind(pragueToday, DateTimeKind.Utc));
        var todayApplication = await _factory.SeedApprovedApplicationAsync(s.CampId, await _factory.RegisterParentAsync());
        var dueTodayPragueMidnight = await SeedInvoiceAsync(todayApplication, PragueTime.StartOfDayUtc(pragueToday));
        var otherApplication = await _factory.SeedApprovedApplicationAsync(s.CampId, await _factory.RegisterParentAsync());
        var dueYesterday = await SeedInvoiceAsync(otherApplication, DateTime.SpecifyKind(pragueToday.AddDays(-1), DateTimeKind.Utc));
        var cancelledApplication = await _factory.SeedApprovedApplicationAsync(
            s.CampId, await _factory.RegisterParentAsync(), ApplicationStatus.Cancelled);
        var ofCancelledApplication = await SeedInvoiceAsync(
            cancelledApplication, DateTime.SpecifyKind(pragueToday.AddDays(-3), DateTimeKind.Utc));

        await RunOverdueJobAsync();

        Assert.That(await StatusOfAsync(dueToday), Is.EqualTo(InvoiceStatus.Sent));
        Assert.That(await StatusOfAsync(dueTodayPragueMidnight), Is.EqualTo(InvoiceStatus.Sent));
        Assert.That(await StatusOfAsync(dueYesterday), Is.EqualTo(InvoiceStatus.Overdue));
        Assert.That(await StatusOfAsync(ofCancelledApplication), Is.EqualTo(InvoiceStatus.Sent));
    }

    // Po splatnosti přejde na Overdue jen odeslaná faktura: koncept, vystavená (neodeslaná), zaplacená, stornovaná
    // i už prošlá faktura si stav ponechají a druhý běh jobu už nic nezmění.
    [Test]
    public async Task OverdueJob_MarksOnlySentInvoices_AndSecondRunChangesNothing()
    {
        // Arrange
        _clock.AdjustTime(new DateTimeOffset(2026, 3, 10, 9, 0, 0, TimeSpan.Zero));
        // Faktury, které ve sdílené databázi nechaly jiné testy, zpracuje job nejdřív, aby počty níže patřily jen tomuto testu.
        await RunOverdueJobAsync();
        var dueYesterday = new DateTime(2026, 3, 9, 0, 0, 0, DateTimeKind.Utc);
        var s = await _factory.SeedInvoiceScenarioAsync();
        var sent = await SeedInvoiceAsync(s.ApplicationId, dueYesterday);
        var keepTheirStatus = new Dictionary<Guid, InvoiceStatus>();
        foreach (var status in new[]
                 {
                     InvoiceStatus.Draft, InvoiceStatus.Issued, InvoiceStatus.Paid, InvoiceStatus.Cancelled, InvoiceStatus.Overdue,
                 })
        {
            var applicationId = await _factory.SeedApprovedApplicationAsync(s.CampId, await _factory.RegisterParentAsync());
            keepTheirStatus[await SeedInvoiceAsync(applicationId, dueYesterday, status)] = status;
        }

        // Act
        var firstRun = await RunOverdueJobAsync();
        var secondRun = await RunOverdueJobAsync();

        // Assert
        Assert.That(firstRun, Is.EqualTo(1));
        Assert.That(await StatusOfAsync(sent), Is.EqualTo(InvoiceStatus.Overdue));
        foreach (var (invoiceId, status) in keepTheirStatus)
        {
            Assert.That(await StatusOfAsync(invoiceId), Is.EqualTo(status), status.ToString());
        }
        Assert.That(secondRun, Is.EqualTo(0));
    }

    // B-146 (D-052): u akce zdarma se nic neplatí, takže job neoznačí po splatnosti fakturu na 0 Kč ani dřív vystavenou
    // fakturu akce, kterou pořadatel změnil na zdarma (tu už nejde odeslat ani upomenout).
    [Test]
    public async Task OverdueJob_SkipsZeroAmountInvoicesAndInvoicesOfFreeEvents()
    {
        _clock.AdjustTime(new DateTimeOffset(2026, 4, 10, 9, 0, 0, TimeSpan.Zero));
        var dueYesterday = new DateTime(2026, 4, 9, 0, 0, 0, DateTimeKind.Utc);
        var paid = await _factory.SeedInvoiceScenarioAsync();
        var payable = await SeedInvoiceAsync(paid.ApplicationId, dueYesterday);
        var zeroApplication = await _factory.SeedApprovedApplicationAsync(paid.CampId, await _factory.RegisterParentAsync());
        var zeroAmount = await SeedInvoiceAsync(zeroApplication, dueYesterday, amount: 0m);
        var free = await _factory.SeedInvoiceScenarioAsync(price: 0m);
        var ofFreeEvent = await SeedInvoiceAsync(free.ApplicationId, dueYesterday);

        await RunOverdueJobAsync();

        Assert.That(await StatusOfAsync(payable), Is.EqualTo(InvoiceStatus.Overdue));
        Assert.That(await StatusOfAsync(zeroAmount), Is.EqualTo(InvoiceStatus.Sent));
        Assert.That(await StatusOfAsync(ofFreeEvent), Is.EqualTo(InvoiceStatus.Sent));
    }

    // Regrese (domain#9): po zrušení přihlášky se pořadatel nic nedozvěděl.
    // Regrese (review domain#9): automatické storno neuhrazené faktury znemožnilo zaznamenat (a vrátit) platbu převodem,
    // kterou rodič poslal před zrušením a pořadatel ji ještě nezaznamenal.
    [Test]
    public async Task ParentCancelsApplication_UnpaidInvoiceStaysRecordable_AndOrganizerIsNotified()
    {
        var s = await _factory.SeedInvoiceScenarioAsync();
        var invoice = await s.Organizer.GenerateInvoiceAsync(s.ApplicationId);
        await s.Organizer.SendInvoiceAsync(invoice.InvoiceId);

        var cancel = await s.Parent.Client.PostAsync($"/api/applications/{s.ApplicationId}/cancel", null);

        Assert.That(cancel.StatusCode, Is.EqualTo(HttpStatusCode.OK), await cancel.Content.ReadAsStringAsync());
        var detail = await s.Organizer.Client.GetFromJsonAsync<InvoiceDetailResponse>($"/api/invoices/{invoice.InvoiceId}");
        Assert.That(detail!.Status, Is.EqualTo(InvoiceStatus.Sent));
        Assert.That(_factory.EmailQueue.EmailsTo(s.Organizer.Email)
            .Any(e => e.Body.Contains(invoice.InvoiceNumber) && e.Body.Contains("zaznamenejte")), Is.True);

        var payment = await s.Organizer.RecordPaymentAsync(invoice.InvoiceId, invoice.Amount);
        Assert.That(payment.StatusCode, Is.EqualTo(HttpStatusCode.Created), await payment.Content.ReadAsStringAsync());
        var refund = await s.Organizer.RefundAsync(invoice.InvoiceId);
        Assert.That(refund.StatusCode, Is.EqualTo(HttpStatusCode.OK), await refund.Content.ReadAsStringAsync());
    }
}
