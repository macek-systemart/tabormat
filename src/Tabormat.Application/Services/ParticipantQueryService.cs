using Tabormat.Shared.DTOs;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Application.Services;

/// <summary>
/// Čtení přihlášek: seznam účastníků tábora pro pořadatele, přihlášky rodiče, detail přihlášky a historie jejích
/// e-mailů.
/// </summary>
public class ParticipantQueryService : IParticipantQueryService
{
    private readonly TeamAccess? _team;
    private readonly IApplicationRepository _applicationRepository;
    private readonly ICampRepository _campRepository;
    private readonly IChildInfoRepository _childInfoRepository;
    private readonly IPrimaryGuardianRepository _primaryGuardianRepository;
    private readonly IInvoiceRepository _invoiceRepository;
    private readonly IPaymentRepository _paymentRepository;
    private readonly IApplicationConsentsRepository _consentsRepository;
    private readonly IApplicationEmailLogRepository _applicationEmailLogRepository;
    private readonly IApplicationReadinessService _readiness;
    private readonly ILogisticsRepository _logisticsRepository;
    private readonly IWaitlistOfferRepository _waitlistOfferRepository;

    public ParticipantQueryService(
        IApplicationRepository applicationRepository,
        ICampRepository campRepository,
        IChildInfoRepository childInfoRepository,
        IPrimaryGuardianRepository primaryGuardianRepository,
        IInvoiceRepository invoiceRepository,
        IPaymentRepository paymentRepository,
        IApplicationConsentsRepository consentsRepository,
        IApplicationEmailLogRepository applicationEmailLogRepository,
        IApplicationReadinessService readiness,
        ILogisticsRepository logisticsRepository,
        IWaitlistOfferRepository waitlistOfferRepository,
        TeamAccess? team = null)
    {
        _team = team;
        _applicationRepository = applicationRepository;
        _campRepository = campRepository;
        _childInfoRepository = childInfoRepository;
        _primaryGuardianRepository = primaryGuardianRepository;
        _invoiceRepository = invoiceRepository;
        _paymentRepository = paymentRepository;
        _consentsRepository = consentsRepository;
        _applicationEmailLogRepository = applicationEmailLogRepository;
        _readiness = readiness;
        _logisticsRepository = logisticsRepository;
        _waitlistOfferRepository = waitlistOfferRepository;
    }

    public async Task<(PaginatedResponse<ParticipantListItemResponse>? Response, string? Error, int StatusCode)> GetParticipantsByCampIdAsync(
        Guid campId,
        Guid userId,
        bool isAdmin,
        string? status,
        DateTime? submittedFrom,
        DateTime? submittedTo,
        int? minAge,
        int? maxAge,
        bool? isPaid,
        int page,
        int pageSize,
        string sortBy,
        CancellationToken cancellationToken = default)
    {
        (page, pageSize) = Paging.Normalize(page, pageSize);

        var camp = await _campRepository.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null)
        {
            return (null, "Akce nenalezena.", 404);
        }

        var access = ResourceAccess.ForCampWork(camp, new Caller(userId, isAdmin, _team), AccessIntent.Read);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        if (_team?.Role is not null && isPaid.HasValue)
            return (null, ResourceAccess.AccessDenied, 403);

        // Parse status filter
        ApplicationStatus? statusFilter = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<ApplicationStatus>(status, true, out var parsedStatus))
            {
                return (null, "Neplatná hodnota filtru stavu.", 400);
            }
            statusFilter = parsedStatus;
        }

        // When age or isPaid filters are active, fetch all matching applications and filter in-memory
        bool hasServiceFilters = minAge.HasValue || maxAge.HasValue || isPaid.HasValue;

        List<CampApplication> applications;
        int totalCount;
        if (hasServiceFilters)
        {
            applications = await _applicationRepository.GetAllByCampIdAsync(
                campId, statusFilter, submittedFrom, submittedTo, sortBy, cancellationToken);
            totalCount = applications.Count;
        }
        else
        {
            (applications, totalCount) = await _applicationRepository.GetByCampIdAsync(
                campId, statusFilter, submittedFrom, submittedTo, page, pageSize, sortBy, cancellationToken);
        }

        // Child, guardian and payment data in batches (a fixed number of queries instead of 3–4 per application)
        var applicationIds = applications.Select(a => a.Id).ToList();
        var childInfos = await ParticipantLookups.LoadChildInfosAsync(_childInfoRepository, applicationIds, cancellationToken);
        var paidByApplicationId = _team?.Role is not null ? null
            : await ParticipantLookups.LoadPaymentStatusAsync(_invoiceRepository, applicationIds, cancellationToken);
        var guardians = await ParticipantLookups.LoadPrimaryGuardiansAsync(_primaryGuardianRepository, applicationIds, cancellationToken);
        var waitlistPositions = await ParticipantLookups.LoadWaitlistPositionsAsync(_applicationRepository, applications, cancellationToken);

        // The way there and back (D-145): only the choice, never the note or the adults who may collect the child (D-146). An event without options has nothing to ask for.
        var campOptions = await _logisticsRepository.GetOptionsByCampIdAsync(campId, cancellationToken);
        var optionsById = ParticipantTransport.ById(campOptions);
        var logistics = campOptions.Count > 0
            ? await _logisticsRepository.GetByApplicationIdsAsync(applicationIds, cancellationToken)
            : [];

        var items = new List<ParticipantListItemResponse>();
        foreach (var a in applications)
        {
            childInfos.TryGetValue(a.Id, out var childInfo);
            int? age = childInfo != null ? ParticipantLookups.CalculateAge(childInfo.DateOfBirth, camp.StartDate) : null;
            var applicationIsPaid = paidByApplicationId?[a.Id];

            // Apply age filters
            if (minAge.HasValue && (age == null || age < minAge.Value))
                continue;
            if (maxAge.HasValue && (age == null || age > maxAge.Value))
                continue;

            // Apply isPaid filter
            if (isPaid.HasValue)
            {
                if (isPaid.Value && applicationIsPaid != true)
                    continue;
                if (!isPaid.Value && applicationIsPaid == true)
                    continue;
            }

            guardians.TryGetValue(a.Id, out var guardian);
            logistics.TryGetValue(a.Id, out var applicationLogistics);
            var outbound = ParticipantTransport.Outbound(applicationLogistics, optionsById);
            var back = ParticipantTransport.Return(applicationLogistics, optionsById);
            items.Add(new ParticipantListItemResponse
            {
                ApplicationId = a.Id,
                ChildFirstName = childInfo?.FirstName,
                ChildLastName = childInfo?.LastName,
                Age = age,
                Gender = childInfo?.Gender,
                Status = a.Status,
                WaitlistPosition = waitlistPositions.TryGetValue(a.Id, out var waitlistPosition) ? waitlistPosition : null,
                RejectedFromWaitlist = a.RejectedFromWaitlist,
                IsPaid = applicationIsPaid,
                ParentEmail = ApplicationContact.EmailOf(guardian, a),
                ParentPhone = ApplicationContact.PhoneOf(guardian),
                SubmittedAt = a.SubmittedAt,
                CreatedAt = a.CreatedAt,
                TransportOutbound = outbound.Label,
                TransportReturn = back.Label,
                TransportOutboundKey = outbound.Key,
                TransportReturnKey = back.Key,
                TransportMissing = ApplicationReadinessCalculator.Applies(a) && ParticipantTransport.IsMissing(applicationLogistics, campOptions, optionsById)
            });
        }

        if (hasServiceFilters)
        {
            totalCount = items.Count;
            items = items
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToList();
        }

        var paginatedResponse = new PaginatedResponse<ParticipantListItemResponse>
        {
            Items = items,
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount
        };

        return (paginatedResponse, null, 200);
    }

    public async Task<(PaginatedResponse<ParentApplicationListItemResponse>? Response, string? Error, int StatusCode)> GetParentApplicationsAsync(
        Guid parentUserId,
        string? status,
        Guid? campId,
        DateTime? submittedFrom,
        DateTime? submittedTo,
        int page,
        int pageSize,
        string sortBy,
        CancellationToken cancellationToken = default)
    {
        (page, pageSize) = Paging.Normalize(page, pageSize);

        ApplicationStatus? statusFilter = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<ApplicationStatus>(status, true, out var parsedStatus))
            {
                return (null, "Neplatná hodnota filtru stavu.", 400);
            }
            statusFilter = parsedStatus;
        }

        var (applications, totalCount) = await _applicationRepository.GetByParentIdAsync(
            parentUserId, statusFilter, campId, submittedFrom, submittedTo, page, pageSize, sortBy, cancellationToken);

        var applicationIds = applications.Select(a => a.Id).ToList();
        var invoices = applicationIds.Count > 0
            ? await _invoiceRepository.GetByApplicationIdsAsync(applicationIds, cancellationToken)
            : new List<Invoice>();
        var invoicesByApplicationId = invoices
            .GroupBy(i => i.ApplicationId)
            .ToDictionary(g => g.Key, g => ParticipantLookups.SelectCurrentInvoice(g)!);
        var childInfos = await ParticipantLookups.LoadChildInfosAsync(_childInfoRepository, applicationIds, cancellationToken);
        var waitlistPositions = await ParticipantLookups.LoadWaitlistPositionsAsync(_applicationRepository, applications, cancellationToken);

        // How many things each submitted application still lacks (D-124): one batch for the page, the same rule as the card in the detail.
        var missing = await _readiness.CountMissingAsync(applications, cancellationToken);

        var items = applications.Select(a =>
        {
            invoicesByApplicationId.TryGetValue(a.Id, out var invoice);
            childInfos.TryGetValue(a.Id, out var child);
            return new ParentApplicationListItemResponse
            {
                ApplicationId = a.Id,
                DraftVersion = a.SubmittedAt is null ? a.Version : null,
                CampId = a.CampId,
                CampName = a.Camp?.Name ?? string.Empty,
                EventType = a.Camp?.EventType ?? EventType.Camp,
                ChildFirstName = child?.FirstName,
                ChildLastName = child?.LastName,
                Status = a.Status,
                WaitlistPosition = waitlistPositions.TryGetValue(a.Id, out var waitlistPosition) ? waitlistPosition : null,
                SubmittedAt = a.SubmittedAt,
                IsPaid = invoice != null ? invoice.Status == InvoiceStatus.Paid : null,
                InvoiceStatus = invoice?.Status,
                ReadinessMissingCount = missing.TryGetValue(a.Id, out var count) ? count : null
            };
        }).ToList();

        var paginatedResponse = new PaginatedResponse<ParentApplicationListItemResponse>
        {
            Items = items,
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount
        };

        return (paginatedResponse, null, 200);
    }

    public async Task<(ApplicationDetailResponse? Response, string? Error, int StatusCode)> GetApplicationDetailAsync(
        Guid applicationId,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        var application = await _applicationRepository.GetByIdWithCampAndOrganizerAsync(applicationId, cancellationToken);
        if (application is null)
        {
            return (null, "Přihláška nenalezena.", 404);
        }

        // Authorization: parent owns the application, organizer owns the camp, or admin
        // Neodeslaný draft vidí jen rodič (a admin); pořadateli neexistuje
        var access = ResourceAccess.ForApplicationRead(application, new Caller(userId, isAdmin, _team), "Přístup odepřen.");
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        // Load child info
        var childInfo = await _childInfoRepository.GetByApplicationIdAsync(applicationId, cancellationToken);

        var invoices = _team?.Role is not null ? []
            : await _invoiceRepository.GetByApplicationIdsAsync([applicationId], cancellationToken);
        var invoice = ParticipantLookups.SelectCurrentInvoice(invoices);

        // Load the invoice's payments (D-053: several); the summary keeps the paid one, else the newest
        var payments = invoice is not null
            ? await _paymentRepository.GetAllByInvoiceIdAsync(invoice.Id, cancellationToken)
            : new List<Payment>();
        var payment = payments
            .OrderByDescending(p => p.Status == PaymentStatus.Paid)
            .ThenByDescending(p => p.CreatedAt)
            .FirstOrDefault();

        // Load consents
        var consents = await _consentsRepository.GetByApplicationIdAsync(applicationId, cancellationToken);

        // The place in the line while it waits and the latest offer of a place (D-128, D-129)
        var waitlistPositions = await ParticipantLookups.LoadWaitlistPositionsAsync(_applicationRepository, [application], cancellationToken);
        var offers = await _waitlistOfferRepository.GetLatestByApplicationIdsAsync([applicationId], cancellationToken);
        offers.TryGetValue(applicationId, out var waitlistOffer);

        var detailResponse = new ApplicationDetailResponse
        {
            ApplicationId = application.Id,
            CanReadParentInfo = await CampParentInfoService.CanReadAsync(application.Camp!, new Caller(userId, isAdmin), _applicationRepository, cancellationToken),
            Status = application.Status,
            WaitlistPosition = waitlistPositions.TryGetValue(applicationId, out var waitlistPosition) ? waitlistPosition : null,
            RejectedFromWaitlist = application.RejectedFromWaitlist,
            WaitlistOffer = waitlistOffer is null
                ? null
                : new WaitlistOfferResponse
                {
                    OfferId = waitlistOffer.Id,
                    ApplicationId = waitlistOffer.ApplicationId,
                    CampId = application.CampId,
                    Status = waitlistOffer.Status,
                    OfferedAt = waitlistOffer.OfferedAt,
                    ExpiresAt = waitlistOffer.ExpiresAt
                },
            SubmittedAt = application.SubmittedAt,
            DraftProfileId = !isAdmin && application.ParentId == userId && application.SubmittedAt is null ? application.DraftProfileId : null,
            // What the organizer wrote is for the parent and the organizer's side alike (B-022, B-056, B-100).
            RejectionReason = application.RejectionReason,
            CompletionMessage = application.CompletionMessage,
            CompletionRequestedAt = application.CompletionRequestedAt,
            ResubmittedAt = application.ResubmittedAt,
            Camp = new ApplicationDetailCampSummary
            {
                Id = application.Camp!.Id,
                Name = application.Camp.Name,
                StartDate = application.Camp.StartDate,
                EndDate = application.Camp.EndDate
            },
            ChildSummary = childInfo is not null
                ? new ApplicationDetailChildSummary
                {
                    FirstName = childInfo.FirstName,
                    LastName = childInfo.LastName,
                    Age = ParticipantLookups.CalculateAge(childInfo.DateOfBirth, application.Camp.StartDate)
                }
                : null,
            Invoice = invoice is not null
                ? new ApplicationDetailInvoiceSummary
                {
                    Id = invoice.Id,
                    Status = invoice.Status,
                    Amount = invoice.Amount,
                    PaidAmount = invoice.PaidAmount,
                    AmountDue = InvoicePaymentState.AmountDue(invoice),
                    Currency = invoice.Currency,
                    DueDate = invoice.DueDate,
                    InvoiceNumber = invoice.InvoiceNumber,
                    PdfUrl = invoice.FilePath != null ? $"/api/invoices/{invoice.Id}/file" : null,
                    Payments = InvoicePaymentResponses.From(payments)
                }
                : null,
            Payment = payment is not null
                ? new ApplicationDetailPaymentSummary
                {
                    Status = payment.Status,
                    PaidAt = payment.PaidAt
                }
                : null,
            DataProcessingConsentAt = consents?.DataProcessingConsentAt,
            CampTermsConsentAt = consents?.CampTermsConsentAt,
            OrganizerPrivacyPolicyConsentAt = consents?.OrganizerPrivacyPolicyConsentAt,
            OrganizerPrivacyPolicyVersion = consents?.OrganizerPrivacyPolicyVersion ?? 0
        };

        return (detailResponse, null, 200);
    }

    public async Task<(List<ApplicationEmailLogResponse>? Response, string? Error, int StatusCode)> GetApplicationEmailLogsAsync(
        Guid applicationId,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        var application = await _applicationRepository.GetByIdWithCampAndOrganizerAsync(applicationId, cancellationToken);
        if (application is null)
        {
            return (null, "Přihláška nenalezena.", 404);
        }

        // Authorization: organizer owns the camp, or admin
        // Neodeslaný draft pořadateli neexistuje (jen admin)
        var access = ResourceAccess.ForApplicationAsOrganizer(application, new Caller(userId, isAdmin), AccessIntent.Read, "Přístup odepřen.");
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        var logs = await _applicationEmailLogRepository.GetByApplicationIdAsync(applicationId, cancellationToken);

        var response = logs.Select(log => new ApplicationEmailLogResponse
        {
            Id = log.Id,
            Subject = log.Subject,
            BodyPreview = EmailLogPreview.Shown(log.BodyPreview),
            // What the organizer wrote from his mailbox is his mail, which the admin never reads (ResourceAccess.ForOrganizerMailbox).
            BodyText = isAdmin && log.TemplateCode == InboxReplyService.TemplateCode ? null : log.BodyText,
            IsBodyStored = log.BodyText is not null,
            AttachmentNames = [.. SentEmailLog.AttachmentNamesOf(log)],
            ThreadId = log.ThreadKey,
            EmailType = log.EmailType,
            MailTarget = log.MailTarget,
            SentAt = log.SentAt,
            SentByUserName = log.SentByUser?.Email,
            TemplateCode = log.TemplateCode,
            DeliveryStatus = log.DeliveryStatus
        }).ToList();

        return (response, null, 200);
    }
}
