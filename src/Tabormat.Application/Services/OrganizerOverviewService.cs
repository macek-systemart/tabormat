using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Services;

/// <summary>
/// Přehledy pořadatele napříč tábory (B-032): přihlášky podle stavu, dokumenty ke kontrole a neuhrazené faktury.
/// Vlastnictví ověřuje <see cref="ResourceAccess.ForOrganizer"/> (admin jen čte, D-050); výběr řádků (jen odeslané
/// přihlášky, faktury bez akcí zdarma) drží repozitáře, stejný jako počty na dashboardu.
/// </summary>
public class OrganizerOverviewService : IOrganizerOverviewService
{
    private const string OrganizerNotFound = "Pořadatel nenalezen.";
    private const string InvalidStatusFilter = "Neplatná hodnota filtru stavu.";

    private readonly IOrganizerRepository _organizerRepository;
    private readonly IApplicationRepository _applicationRepository;
    private readonly IApplicationDocumentRepository _documentRepository;
    private readonly IInvoiceRepository _invoiceRepository;
    private readonly IChildInfoRepository _childInfoRepository;

    public OrganizerOverviewService(
        IOrganizerRepository organizerRepository,
        IApplicationRepository applicationRepository,
        IApplicationDocumentRepository documentRepository,
        IInvoiceRepository invoiceRepository,
        IChildInfoRepository childInfoRepository)
    {
        _organizerRepository = organizerRepository;
        _applicationRepository = applicationRepository;
        _documentRepository = documentRepository;
        _invoiceRepository = invoiceRepository;
        _childInfoRepository = childInfoRepository;
    }

    public async Task<(PaginatedResponse<OrganizerApplicationListItemResponse>? Response, string? Error, int StatusCode)> GetApplicationsAsync(
        Guid organizerId,
        Guid userId,
        bool isAdmin,
        string? status,
        Guid? campId,
        int page,
        int pageSize,
        string? sortBy,
        CancellationToken cancellationToken = default)
    {
        var access = await CheckAccessAsync(organizerId, userId, isAdmin, cancellationToken);
        if (access.Error is not null)
        {
            return (null, access.Error, access.StatusCode);
        }

        if (!TryParseStatuses(status, out var statuses))
        {
            return (null, InvalidStatusFilter, 400);
        }

        (page, pageSize) = Paging.Normalize(page, pageSize);
        var (applications, totalCount) = await _applicationRepository.GetByOrganizerIdAsync(
            organizerId, statuses, campId, page, pageSize, sortBy, cancellationToken);
        var children = await ParticipantLookups.LoadChildInfosAsync(
            _childInfoRepository, applications.Select(a => a.Id).ToList(), cancellationToken);

        var items = applications.Select(a =>
        {
            children.TryGetValue(a.Id, out var child);
            return new OrganizerApplicationListItemResponse
            {
                ApplicationId = a.Id,
                CampId = a.CampId,
                CampName = a.Camp.Name,
                ChildFirstName = child?.FirstName,
                ChildLastName = child?.LastName,
                Status = a.Status,
                SubmittedAt = a.SubmittedAt,
            };
        }).ToList();

        return (Page(items, page, pageSize, totalCount), null, 200);
    }

    public async Task<(PaginatedResponse<OrganizerPendingDocumentListItemResponse>? Response, string? Error, int StatusCode)> GetPendingDocumentsAsync(
        Guid organizerId,
        Guid userId,
        bool isAdmin,
        Guid? campId,
        int page,
        int pageSize,
        string? sortBy,
        CancellationToken cancellationToken = default)
    {
        var access = await CheckAccessAsync(organizerId, userId, isAdmin, cancellationToken);
        if (access.Error is not null)
        {
            return (null, access.Error, access.StatusCode);
        }

        (page, pageSize) = Paging.Normalize(page, pageSize);
        var (documents, totalCount) = await _documentRepository.GetByOrganizerIdAndStatusAsync(
            organizerId, ApplicationDocumentStatus.PendingReview, campId, page, pageSize, sortBy, cancellationToken);
        var children = await ParticipantLookups.LoadChildInfosAsync(
            _childInfoRepository, documents.Select(d => d.ApplicationId).Distinct().ToList(), cancellationToken);

        var items = documents.Select(d =>
        {
            children.TryGetValue(d.ApplicationId, out var child);
            var validity = DocumentValidityRules.Evaluate(d.RequiredDocument, d.IssuedOn, d.Application.Camp.EndDate);
            return new OrganizerPendingDocumentListItemResponse
            {
                DocumentId = d.Id,
                ApplicationId = d.ApplicationId,
                CampId = d.Application.CampId,
                CampName = d.Application.Camp.Name,
                ChildFirstName = child?.FirstName,
                ChildLastName = child?.LastName,
                DocumentName = d.RequiredDocument.Name,
                UploadedAt = d.UploadedAt,
                ApplicationStatus = d.Application.Status,
                IssuedOn = d.IssuedOn,
                RequiresIssueDate = d.RequiredDocument.RequiresIssueDate || d.RequiredDocument.ValidityMonths is not null,
                Validity = validity.State,
                ValidUntil = validity.ValidUntil,
            };
        }).ToList();

        return (Page(items, page, pageSize, totalCount), null, 200);
    }

    public async Task<(PaginatedResponse<OrganizerUnpaidInvoiceListItemResponse>? Response, string? Error, int StatusCode)> GetUnpaidInvoicesAsync(
        Guid organizerId,
        Guid userId,
        bool isAdmin,
        Guid? campId,
        int page,
        int pageSize,
        string? sortBy,
        CancellationToken cancellationToken = default)
    {
        var access = await CheckAccessAsync(organizerId, userId, isAdmin, cancellationToken);
        if (access.Error is not null)
        {
            return (null, access.Error, access.StatusCode);
        }

        (page, pageSize) = Paging.Normalize(page, pageSize);
        var (invoices, totalCount) = await _invoiceRepository.GetUnpaidByOrganizerIdAsync(
            organizerId, campId, page, pageSize, sortBy, cancellationToken);
        var children = await ParticipantLookups.LoadChildInfosAsync(
            _childInfoRepository, invoices.Select(i => i.ApplicationId).Distinct().ToList(), cancellationToken);

        var items = invoices.Select(i =>
        {
            children.TryGetValue(i.ApplicationId, out var child);
            return new OrganizerUnpaidInvoiceListItemResponse
            {
                InvoiceId = i.Id,
                InvoiceNumber = i.InvoiceNumber,
                ApplicationId = i.ApplicationId,
                CampId = i.Application.CampId,
                CampName = i.Application.Camp.Name,
                ChildFirstName = child?.FirstName,
                ChildLastName = child?.LastName,
                Amount = i.Amount,
                PaidAmount = i.PaidAmount,
                AmountDue = InvoicePaymentState.AmountDue(i),
                Currency = i.Currency,
                DueDate = i.DueDate,
                Status = i.Status,
                SentAt = i.SentAt,
            };
        }).ToList();

        return (Page(items, page, pageSize, totalCount), null, 200);
    }

    private async Task<(string? Error, int StatusCode)> CheckAccessAsync(
        Guid organizerId, Guid userId, bool isAdmin, CancellationToken cancellationToken)
    {
        var organizer = await _organizerRepository.GetByIdAsync(organizerId, cancellationToken);
        if (organizer is null)
        {
            return (OrganizerNotFound, 404);
        }

        var access = ResourceAccess.ForOrganizer(organizer, new Caller(userId, isAdmin), AccessIntent.Read);
        return access.IsDenied ? (access.Error, access.StatusCode) : (null, 200);
    }

    /// <summary>
    /// The status filter: comma-separated status names, case ignored; empty = every status. A number or an unknown name
    /// is refused (Enum.TryParse alone would take "7").
    /// </summary>
    private static bool TryParseStatuses(string? status, out IReadOnlyCollection<ApplicationStatus> statuses)
    {
        var parsed = new HashSet<ApplicationStatus>();
        foreach (var part in (status ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (part.Any(char.IsDigit)
                || !Enum.TryParse<ApplicationStatus>(part, ignoreCase: true, out var value)
                || !Enum.IsDefined(value))
            {
                statuses = [];
                return false;
            }

            parsed.Add(value);
        }

        statuses = parsed;
        return true;
    }

    private static PaginatedResponse<T> Page<T>(List<T> items, int page, int pageSize, int totalCount) => new()
    {
        Items = items,
        Page = page,
        PageSize = pageSize,
        TotalCount = totalCount,
    };
}
