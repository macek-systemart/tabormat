using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Application.Services;

/// <inheritdoc cref="ICampCheckInService"/>
/// <remarks>
/// The children are the <b>approved</b> applications of the event (D-141): those who come. A new application, one awaiting completion, a waitlisted one and a cancelled one are not at the
/// door. The data are read in a fixed number of queries whatever the number of children (the extra columns read for all of them at once), and what leaves is a closed list of fields: the
/// name of the child and of the guardian, the payment, the documents by the name of their type, the originals. Not the birth number, the health data, the insurance company, a file name or
/// a file; the printed list is built from the same rows.
/// </remarks>
public class CampCheckInService(
    ICampRepository camps,
    IApplicationRepository applications,
    ICampRequiredDocumentRepository requiredDocuments,
    IApplicationDocumentRepository documents,
    IInvoiceRepository invoices,
    IChildInfoRepository children,
    IPrimaryGuardianRepository guardians,
    IEnumerable<ICheckInColumnSource> columnSources,
    TimeProvider time) : ICampCheckInService
{
    public async Task<(CampCheckInResponse? Response, string? Error, int StatusCode)> GetCheckInAsync(
        Guid campId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default)
    {
        var (camp, error, statusCode) = await FindCampAsync(campId, userId, isAdmin, cancellationToken);
        return camp is null ? (null, error, statusCode) : (await BuildAsync(camp, cancellationToken), null, 200);
    }

    public async Task<(CheckInPdfData? Data, string? Error, int StatusCode)> GetCheckInPdfDataAsync(
        Guid campId, Guid userId, bool isAdmin, CheckInPdfMode mode, CancellationToken cancellationToken = default)
    {
        var (camp, error, statusCode) = await FindCampAsync(campId, userId, isAdmin, cancellationToken);
        if (camp is null)
        {
            return (null, error, statusCode);
        }

        var check = await BuildAsync(camp, cancellationToken);
        var data = new CheckInPdfData
        {
            Mode = mode,
            CampName = camp.Name,
            StartDate = camp.StartDate,
            EndDate = camp.EndDate,
            OrganizerName = camp.Organizer.OrganizationName,
            ExtraColumns = [.. check.Columns.Select(c => c.Title)],
            ShowPayment = !check.IsFree,
        };

        var rows = mode == CheckInPdfMode.Return
            ? check.Rows.Where(r => OriginalsToReturnOf(r).Any())
            : check.Rows;
        foreach (var row in rows)
        {
            var documentsToPrint = mode == CheckInPdfMode.Return ? OriginalsToReturnOf(row) : row.Documents;
            data.Rows.Add(new CheckInPdfRow
            {
                ChildName = $"{row.ChildLastName} {row.ChildFirstName}".Trim(),
                GuardianName = row.GuardianName ?? string.Empty,
                Payment = PaymentText(row),
                Documents = [.. documentsToPrint.Select(d => new CheckInPdfDocument
                {
                    Name = d.Name,
                    State = DocumentStateText(d),
                    RequiresOriginal = IsOriginalToCheck(d),
                    OriginalPresented = d.OriginalState != DocumentOriginalState.None,
                    OriginalPresentedAt = d.OriginalPresentedAt,
                })],
                Cells = [.. check.Columns.Select(c => row.Cells.TryGetValue(c.Key, out var cell) ? cell.Text : string.Empty)],
            });
        }

        return (data, null, 200);
    }

    private static bool IsToReturn(CheckInDocumentResponse d) => d.OriginalState == DocumentOriginalState.Presented;

    // The originals still with the organizer: those of the documents shown on the row and those of older uploads of the same types.
    private static IEnumerable<CheckInDocumentResponse> OriginalsToReturnOf(CheckInRowResponse row) => row.Documents.Where(IsToReturn).Concat(row.PreviousOriginalsToReturn);

    // An original is checked for a document that was uploaded and not rejected, of a type that asks for it.
    private static bool IsOriginalToCheck(CheckInDocumentResponse d) =>
        d.RequiresOriginal && d.DocumentId is not null && d.Status != ApplicationDocumentStatus.Rejected;

    private async Task<(Camp? Camp, string? Error, int StatusCode)> FindCampAsync(Guid campId, Guid userId, bool isAdmin, CancellationToken cancellationToken)
    {
        var camp = await camps.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null)
        {
            return (null, "Akce nenalezena.", 404);
        }

        var access = ResourceAccess.ForCamp(camp, new Caller(userId, isAdmin), AccessIntent.Read);
        return access.IsDenied ? (null, access.Error, access.StatusCode) : (camp, null, 200);
    }

    private async Task<CampCheckInResponse> BuildAsync(Camp camp, CancellationToken cancellationToken)
    {
        var approved = (await applications.GetSubmittedLiveByCampIdsAsync([camp.Id], cancellationToken))
            .Where(a => a.Status == ApplicationStatus.Approved)
            .ToList();
        var ids = approved.Select(a => a.Id).ToList();
        var required = await requiredDocuments.GetByCampIdAsync(camp.Id, cancellationToken);
        var documentsByApplication = ids.Count == 0
            ? Enumerable.Empty<ApplicationDocument>().ToLookup(d => d.ApplicationId)
            : (await documents.GetByApplicationIdsAsync(ids, cancellationToken)).ToLookup(d => d.ApplicationId);
        var invoicesByApplication = ids.Count == 0
            ? Enumerable.Empty<Invoice>().ToLookup(i => i.ApplicationId)
            : (await invoices.GetByApplicationIdsAsync(ids, cancellationToken)).ToLookup(i => i.ApplicationId);
        var childByApplication = await ParticipantLookups.LoadChildInfosAsync(children, ids, cancellationToken);
        var guardianByApplication = await ParticipantLookups.LoadPrimaryGuardiansAsync(guardians, ids, cancellationToken);

        var sources = columnSources.ToList();
        var cellsBySource = new Dictionary<string, IReadOnlyDictionary<Guid, CheckInCellResponse>>();
        foreach (var source in sources)
        {
            cellsBySource[source.Key] = approved.Count == 0
                ? new Dictionary<Guid, CheckInCellResponse>()
                : await source.GetCellsAsync(camp, approved, cancellationToken);
        }

        var today = PragueTime.ToPragueDate(time.GetUtcNow().UtcDateTime);
        var free = FreeEvent.IsFree(camp.Price);
        var rows = new List<CheckInRowResponse>();
        foreach (var application in approved)
        {
            childByApplication.TryGetValue(application.Id, out var child);
            guardianByApplication.TryGetValue(application.Id, out var guardian);
            var (payment, amountDue, currency) = PaymentOf(camp, free, [.. invoicesByApplication[application.Id]], today);
            var row = new CheckInRowResponse
            {
                ApplicationId = application.Id,
                ChildFirstName = child?.FirstName,
                ChildLastName = child?.LastName,
                GuardianName = guardian is null ? null : $"{guardian.FirstName} {guardian.LastName}".Trim(),
                Payment = payment,
                AmountDue = amountDue,
                Currency = currency,
                Documents = DocumentsOf(camp, required, [.. documentsByApplication[application.Id]]),
                PreviousOriginalsToReturn = PreviousOriginalsOf(camp, required, [.. documentsByApplication[application.Id]]),
            };
            foreach (var source in sources)
            {
                if (cellsBySource[source.Key].TryGetValue(application.Id, out var cell))
                {
                    row.Cells[source.Key] = cell;
                }
            }

            rows.Add(row);
        }

        rows = [.. rows
            .OrderBy(r => r.ChildLastName, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(r => r.ChildFirstName, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(r => r.ApplicationId)];

        // What is expected excludes a rejected upload; an original that was presented before its document was rejected is still with the organizer, so it counts as presented and to return.
        // The originals of older uploads (PreviousOriginalsToReturn) are still with the organizer as well, so they count to return; they are not on the rows, so the other counts leave them out.
        var originals = rows.SelectMany(r => r.Documents).Where(d => d.RequiresOriginal && d.DocumentId is not null).ToList();
        return new CampCheckInResponse
        {
            CampId = camp.Id,
            CampName = camp.Name,
            StartDate = camp.StartDate,
            EndDate = camp.EndDate,
            IsFree = free,
            Columns = [.. sources.Select(s => new CheckInColumnResponse { Key = s.Key, Title = s.Title })],
            Rows = rows,
            OriginalsExpected = originals.Count(IsOriginalToCheck),
            OriginalsPresented = originals.Count(d => d.OriginalState != DocumentOriginalState.None),
            OriginalsToReturn = originals.Count(IsToReturn) + rows.Sum(r => r.PreviousOriginalsToReturn.Count),
            OriginalsReturned = originals.Count(d => d.OriginalState == DocumentOriginalState.Returned),
        };
    }

    // One entry per required document of the event, in the order of the event; the newest upload of a type decides (as in the readiness, D-124).
    private static List<CheckInDocumentResponse> DocumentsOf(Camp camp, IReadOnlyList<CampRequiredDocument> required, IReadOnlyList<ApplicationDocument> uploaded)
    {
        var latestByType = uploaded
            .GroupBy(d => d.RequiredDocumentId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(d => d.UploadedAt).First());
        return [.. required.Select(type => DocumentItem(camp, type, latestByType.GetValueOrDefault(type.Id)))];
    }

    // The older uploads (not the newest of their type, which the row shows) whose original was presented and not given back: a new upload does not make the organizer lose track of a paper original still held.
    private static List<CheckInDocumentResponse> PreviousOriginalsOf(Camp camp, IReadOnlyList<CampRequiredDocument> required, IReadOnlyList<ApplicationDocument> uploaded)
    {
        var result = new List<CheckInDocumentResponse>();
        foreach (var type in required.Where(t => t.RequiresOriginal))
        {
            var ofType = uploaded.Where(d => d.RequiredDocumentId == type.Id).OrderByDescending(d => d.UploadedAt).ToList();
            result.AddRange(ofType
                .Skip(1)
                .Where(d => d.OriginalPresentedAt is not null && d.OriginalReturnedAt is null)
                .OrderBy(d => d.OriginalPresentedAt)
                .Select(d => DocumentItem(camp, type, d)));
        }

        return result;
    }

    private static CheckInDocumentResponse DocumentItem(Camp camp, CampRequiredDocument type, ApplicationDocument? upload)
    {
        var item = new CheckInDocumentResponse { RequiredDocumentId = type.Id, Name = type.Name, RequiresOriginal = type.RequiresOriginal };
        if (upload is not null)
        {
            item.DocumentId = upload.Id;
            item.Status = upload.Status;
            item.Validity = DocumentValidityRules.Evaluate(type, upload.IssuedOn, camp.EndDate).State;
            item.ValidityAcceptedAnyway = upload.ValidityAcceptedAt is not null;
            item.OriginalPresentedAt = upload.OriginalPresentedAt;
            item.OriginalReturnedAt = upload.OriginalReturnedAt;
            item.OriginalState = upload.OriginalReturnedAt is not null ? DocumentOriginalState.Returned
                : upload.OriginalPresentedAt is not null ? DocumentOriginalState.Presented
                : DocumentOriginalState.None;
        }

        return item;
    }

    // The current invoice decides (the newest one that is not cancelled), the same words as in the readiness (D-124); a free event has nothing to pay (D-052).
    private static (CheckInPaymentState State, decimal? AmountDue, string? Currency) PaymentOf(Camp camp, bool free, IReadOnlyList<Invoice> invoices, DateTime today)
    {
        if (free)
        {
            return (CheckInPaymentState.NotRequired, null, null);
        }

        var current = invoices.Count == 0 ? null : ParticipantLookups.SelectCurrentInvoice(invoices);
        if (current is null || current.Status is InvoiceStatus.Cancelled or InvoiceStatus.Draft)
        {
            return (CheckInPaymentState.NoInvoice, null, null);
        }

        if (current.Status == InvoiceStatus.Paid)
        {
            return (CheckInPaymentState.Paid, null, null);
        }

        var due = InvoicePaymentState.AmountDue(current);
        if (current.Status == InvoiceStatus.PartiallyPaid || current.PaidAmount > 0m)
        {
            return (CheckInPaymentState.PartiallyPaid, due, current.Currency);
        }

        var pastDue = current.Status == InvoiceStatus.Overdue || PragueTime.ToPragueDate(current.DueDate) < today;
        return (pastDue ? CheckInPaymentState.Overdue : CheckInPaymentState.Unpaid, due, current.Currency);
    }

    private static string PaymentText(CheckInRowResponse row) => row.Payment switch
    {
        CheckInPaymentState.NotRequired => "Bez poplatku",
        CheckInPaymentState.NoInvoice => "Faktura není vystavena",
        CheckInPaymentState.Paid => "Uhrazeno",
        CheckInPaymentState.PartiallyPaid => $"Uhrazeno částečně, zbývá {CzechFormat.Money(row.AmountDue ?? 0m, row.Currency)}",
        CheckInPaymentState.Overdue => $"Po splatnosti, zbývá {CzechFormat.Money(row.AmountDue ?? 0m, row.Currency)}",
        _ => $"Neuhrazeno, zbývá {CzechFormat.Money(row.AmountDue ?? 0m, row.Currency)}",
    };

    private static string DocumentStateText(CheckInDocumentResponse document)
    {
        if (document.Status is null)
        {
            return "Chybí";
        }

        if (document.Status == ApplicationDocumentStatus.Rejected)
        {
            return "Zamítnut";
        }

        if (document.Validity == DocumentValidityState.Expired && !document.ValidityAcceptedAnyway)
        {
            return "Neplatný";
        }

        return document.Status == ApplicationDocumentStatus.Approved ? "Přijat" : "Čeká na kontrolu";
    }
}
