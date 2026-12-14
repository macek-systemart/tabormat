using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Repositories;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Tests.Infrastructure;

/// <summary>Počet neuhrazených faktur na nástěnce pořadatele. Regrese (domain#26): nástěnka ukazovala natvrdo 0.</summary>
[TestFixture]
public class InvoiceRepositoryCountTests
{
    private InMemoryDb _db = null!;
    private InvoiceRepository _repository = null!;
    private OrganizerWithCamp _organizer = null!;
    private User _parent = null!;

    [SetUp]
    public async Task SetUp()
    {
        _db = new InMemoryDb();
        _repository = new InvoiceRepository(_db.Context);
        _organizer = TestData.OrganizerWithCamp();
        _parent = TestData.User();
        await _db.SeedAsync([.. _organizer.Entities, _parent]);
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    // Neuhrazené jsou vystavené, odeslané, částečně uhrazené (D-053) a po splatnosti; koncept, zaplacená a stornovaná ne.
    [Test]
    public async Task CountUnpaidByOrganizerIdAsync_CountsIssuedSentPartiallyPaidAndOverdueOfTheOrganizerOnly()
    {
        var application = await SeedApplicationAsync(_organizer.Camp.Id, ApplicationStatus.Approved);
        var other = TestData.OrganizerWithCamp("Cizí tábor");
        await _db.SeedAsync(other.Entities);
        var otherApplication = await SeedApplicationAsync(other.Camp.Id, ApplicationStatus.Approved);
        await _db.SeedAsync([
            .. Enum.GetValues<InvoiceStatus>().Select(status => Invoice(application.Id, status)),
            Invoice(otherApplication.Id, InvoiceStatus.Overdue)]);

        var count = await _repository.CountUnpaidByOrganizerIdAsync(_organizer.Organizer.Id);

        Assert.That(count, Is.EqualTo(4));
    }

    // Faktura přihlášky, kterou rodič zrušil, zůstává, jak je, dokud ji pořadatel nestornuje; jako dluh se nepočítá.
    [Test]
    public async Task CountUnpaidByOrganizerIdAsync_InvoiceOfACancelledApplication_IsNotCounted()
    {
        var approved = await SeedApplicationAsync(_organizer.Camp.Id, ApplicationStatus.Approved);
        var cancelled = await SeedApplicationAsync(_organizer.Camp.Id, ApplicationStatus.Cancelled);
        await _db.SeedAsync(Invoice(approved.Id, InvoiceStatus.Sent), Invoice(cancelled.Id, InvoiceStatus.Sent));

        var count = await _repository.CountUnpaidByOrganizerIdAsync(_organizer.Organizer.Id);

        Assert.That(count, Is.EqualTo(1));
    }

    // B-146 (D-052): a 0 Kč invoice and an invoice of an event made free are nothing to pay, so the dashboard's
    // „Neuhrazené faktury“ does not count them.
    [Test]
    public async Task CountUnpaidByOrganizerIdAsync_ZeroAmountInvoiceAndInvoiceOfAFreeEvent_AreNotCounted()
    {
        var application = await SeedApplicationAsync(_organizer.Camp.Id, ApplicationStatus.Approved);
        var free = TestData.OrganizerWithCamp("Výlet zdarma");
        free.Camp.OrganizerId = _organizer.Organizer.Id;
        free.Camp.Price = 0m;
        await _db.SeedAsync(free.Camp);
        var freeApplication = await SeedApplicationAsync(free.Camp.Id, ApplicationStatus.Approved);
        var zeroAmount = Invoice(application.Id, InvoiceStatus.Sent);
        zeroAmount.Amount = 0m;
        await _db.SeedAsync(Invoice(application.Id, InvoiceStatus.Overdue), zeroAmount, Invoice(freeApplication.Id, InvoiceStatus.Sent));

        var count = await _repository.CountUnpaidByOrganizerIdAsync(_organizer.Organizer.Id);

        Assert.That(count, Is.EqualTo(1));
    }

    // B-146 (D-052): the daily job does not mark a 0 Kč invoice or an invoice of a free event as overdue.
    [Test]
    public async Task GetSentInvoicesBeforeDueDateAsync_SkipsZeroAmountInvoicesAndInvoicesOfFreeEvents()
    {
        var application = await SeedApplicationAsync(_organizer.Camp.Id, ApplicationStatus.Approved);
        var free = TestData.OrganizerWithCamp("Výlet zdarma");
        free.Camp.OrganizerId = _organizer.Organizer.Id;
        free.Camp.Price = 0m;
        await _db.SeedAsync(free.Camp);
        var freeApplication = await SeedApplicationAsync(free.Camp.Id, ApplicationStatus.Approved);
        var due = Invoice(application.Id, InvoiceStatus.Sent);
        var zeroAmount = Invoice(application.Id, InvoiceStatus.Sent);
        zeroAmount.Amount = 0m;
        var ofFreeEvent = Invoice(freeApplication.Id, InvoiceStatus.Sent);
        await _db.SeedAsync(due, zeroAmount, ofFreeEvent);

        var overdue = await _repository.GetSentInvoicesBeforeDueDateAsync(new DateTime(2026, 6, 20, 0, 0, 0, DateTimeKind.Utc));

        Assert.That(overdue.Select(i => i.Id), Is.EqualTo(new[] { due.Id }));
    }

    private async Task<CampApplication> SeedApplicationAsync(Guid campId, ApplicationStatus status)
    {
        var application = TestData.Application(campId, _parent.Id, submittedAt: DateTime.UtcNow);
        application.Status = status;
        await _db.SeedAsync(application);
        return application;
    }

    private static Invoice Invoice(Guid applicationId, InvoiceStatus status) => new()
    {
        Id = Guid.NewGuid(), ApplicationId = applicationId, InvoiceNumber = $"F{Guid.NewGuid():N}"[..12], Amount = 1000m,
        DueDate = new DateTime(2026, 6, 15, 0, 0, 0, DateTimeKind.Utc), Status = status, CreatedAt = DateTime.UtcNow,
        UpdatedAt = DateTime.UtcNow
    };
}
