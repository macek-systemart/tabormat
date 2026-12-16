using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Services;

/// <summary>
/// Data účastníků sdílená seznamem a detailem (<see cref="ParticipantQueryService"/>), exporty
/// (<see cref="ParticipantExportService"/>) a filtrem hromadného e-mailu (<see cref="BulkEmailService"/>): dávkové
/// načtení dítěte a zástupce, věk k začátku tábora a stav úhrady podle aktuální faktury.
/// </summary>
internal static class ParticipantLookups
{
    public static async Task<Dictionary<Guid, ChildInfo>> LoadChildInfosAsync(
        IChildInfoRepository childInfoRepository, List<Guid> applicationIds, CancellationToken cancellationToken)
    {
        if (applicationIds.Count == 0)
        {
            return new Dictionary<Guid, ChildInfo>();
        }

        return (await childInfoRepository.GetByApplicationIdsAsync(applicationIds, cancellationToken))
            .GroupBy(c => c.ApplicationId)
            .ToDictionary(g => g.Key, g => g.First());
    }

    public static async Task<Dictionary<Guid, PrimaryGuardian>> LoadPrimaryGuardiansAsync(
        IPrimaryGuardianRepository primaryGuardianRepository, List<Guid> applicationIds, CancellationToken cancellationToken)
    {
        if (applicationIds.Count == 0)
        {
            return new Dictionary<Guid, PrimaryGuardian>();
        }

        return (await primaryGuardianRepository.GetByApplicationIdsAsync(applicationIds, cancellationToken))
            .GroupBy(g => g.ApplicationId)
            .ToDictionary(g => g.Key, g => g.First());
    }

    /// <summary>
    /// The place in the line of every waiting application among <paramref name="applications"/> (D-128): computed per event from the submission times of all
    /// the waiting applications of that event (not only of the page that is shown), so the number is the true one. Applications that do not wait have no entry.
    /// </summary>
    public static async Task<Dictionary<Guid, int>> LoadWaitlistPositionsAsync(
        IApplicationRepository applicationRepository, IEnumerable<Domain.Entities.Application> applications, CancellationToken cancellationToken)
    {
        var campIds = applications
            .Where(a => a.Status == ApplicationStatus.Waitlisted)
            .Select(a => a.CampId)
            .Distinct()
            .ToList();
        var positions = new Dictionary<Guid, int>();
        if (campIds.Count == 0)
        {
            return positions;
        }

        var submissions = await applicationRepository.GetWaitlistSubmissionsAsync(campIds, cancellationToken);
        foreach (var camp in submissions.GroupBy(s => s.CampId))
        {
            foreach (var (applicationId, position) in WaitlistRules.Positions(camp.Select(s => (s.ApplicationId, s.SubmittedAt))))
            {
                positions[applicationId] = position;
            }
        }

        return positions;
    }

    /// <summary>
    /// Stav úhrady podle aktuální faktury přihlášky: <c>null</c> = bez faktury, <c>true</c> = aktuální faktura je
    /// uhrazená (<see cref="IsPaid"/>).
    /// </summary>
    public static async Task<Dictionary<Guid, bool?>> LoadPaymentStatusAsync(
        IInvoiceRepository invoiceRepository, List<Guid> applicationIds, CancellationToken cancellationToken)
    {
        // Batch variant of IsPaid(SelectCurrentInvoice(...)): one query for all applications (no N+1), same rule as the
        // detail and the parent's list — the current invoice decides (domain#11).
        var invoices = applicationIds.Count > 0
            ? await invoiceRepository.GetByApplicationIdsAsync(applicationIds, cancellationToken)
            : new List<Invoice>();
        var currentInvoiceByApplicationId = invoices
            .GroupBy(i => i.ApplicationId)
            .ToDictionary(g => g.Key, g => SelectCurrentInvoice(g));

        return applicationIds.Distinct().ToDictionary(
            id => id,
            id => currentInvoiceByApplicationId.TryGetValue(id, out var invoice) ? IsPaid(invoice) : null);
    }

    /// <summary>
    /// The invoice that currently applies to an application: the newest non-cancelled one, otherwise the newest
    /// cancelled one. An application can have several invoices (replaced, or cancelled and issued again), so callers
    /// must never take an arbitrary first row.
    /// </summary>
    public static Invoice? SelectCurrentInvoice(IEnumerable<Invoice> invoices) =>
        invoices
            .OrderBy(i => i.Status == InvoiceStatus.Cancelled)
            .ThenByDescending(i => i.CreatedAt)
            .FirstOrDefault();

    /// <summary>Paid state shown everywhere: null without an invoice, otherwise whether the current invoice is paid.</summary>
    public static bool? IsPaid(Invoice? currentInvoice) =>
        currentInvoice is null ? null : currentInvoice.Status == InvoiceStatus.Paid;

    /// <summary>The age in whole years on a day; null without a date of birth (the event does not ask for it, or the parent left it out).</summary>
    public static int? CalculateAge(DateTime? birth, DateTime referenceDate)
    {
        if (birth is not { } dateOfBirth)
        {
            return null;
        }

        var age = referenceDate.Year - dateOfBirth.Year;
        if (dateOfBirth.Date > referenceDate.AddYears(-age))
        {
            age--;
        }
        return age;
    }
}
