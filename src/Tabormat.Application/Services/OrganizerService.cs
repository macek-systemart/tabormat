using Tabormat.Shared.DTOs;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Shared;

namespace Tabormat.Application.Services;

public class OrganizerService : IOrganizerService
{
    private readonly IOrganizerRepository _organizerRepository;
    private readonly IOrganizerBillingRepository _billingRepository;
    private readonly ICampRepository _campRepository;
    private readonly IApplicationRepository _applicationRepository;
    private readonly IApplicationDocumentRepository _applicationDocumentRepository;
    private readonly IInvoiceRepository _invoiceRepository;
    private readonly IApplicationChangeRepository _changeRepository;
    private readonly TimeProvider _timeProvider;

    public OrganizerService(IOrganizerRepository organizerRepository, IOrganizerBillingRepository billingRepository, ICampRepository campRepository, IApplicationRepository applicationRepository, IApplicationDocumentRepository applicationDocumentRepository, IInvoiceRepository invoiceRepository, IApplicationChangeRepository changeRepository, TimeProvider timeProvider)
    {
        _organizerRepository = organizerRepository;
        _billingRepository = billingRepository;
        _campRepository = campRepository;
        _applicationRepository = applicationRepository;
        _applicationDocumentRepository = applicationDocumentRepository;
        _invoiceRepository = invoiceRepository;
        _changeRepository = changeRepository;
        _timeProvider = timeProvider;
    }

    public async Task<(OrganizerProfileResponse? Response, string? Error, int StatusCode)> GetOrganizerProfileAsync(
        Guid organizerId,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        var organizer = await _organizerRepository.GetByIdAsync(organizerId, cancellationToken);
        if (organizer is null)
        {
            return (null, "Pořadatel nenalezen.", 404);
        }

        // Check ownership - only owner or admin can access
        var access = ResourceAccess.ForOrganizer(organizer, new Caller(userId, isAdmin), AccessIntent.Read);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        var billingInfo = await _billingRepository.GetByOrganizerIdAsync(organizerId, cancellationToken);

        var response = new OrganizerProfileResponse
        {
            OrganizerId = organizer.Id,
            OrganizationName = organizer.OrganizationName,
            ShortName = organizer.ShortName,
            Website = organizer.Website,
            ContactEmail = organizer.ContactEmail,
            ContactPhone = organizer.ContactPhone,
            LogoUrl = organizer.LogoPath != null ? $"/api/organizers/{organizer.Id}/logo" : null,
            BrandColor = organizer.BrandColor,
            BillingInfo = billingInfo is not null ? BillingInfoMapping.ToResponse(billingInfo, organizer.IsVatPayer) : null,
            IsVatPayer = organizer.IsVatPayer
        };

        return (response, null, 200);
    }

    public async Task<(UpdateOrganizerResponse? Response, string? Error, int StatusCode)> UpdateOrganizerProfileAsync(
        Guid organizerId,
        Guid userId,
        bool isAdmin,
        UpdateOrganizerRequest request,
        CancellationToken cancellationToken = default)
    {
        var organizer = await _organizerRepository.GetByIdAsync(organizerId, cancellationToken);
        if (organizer is null)
        {
            return (null, "Pořadatel nenalezen.", 404);
        }

        var access = ResourceAccess.ForOrganizer(organizer, new Caller(userId, isAdmin), AccessIntent.Write);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        // Only a new or changed contact e-mail is validated: an older invalid one does not block editing other fields.
        var contactEmail = request.ContactEmail.Trim();
        if (contactEmail != organizer.ContactEmail.Trim() && !ContactEmailAddress.IsValid(contactEmail))
        {
            return (null, ContactEmailAddress.InvalidMessage, 400);
        }

        // Null keeps the color (the form of the profile and the proposals of the AI do not carry it), an empty text clears it.
        if (request.BrandColor is { } brandColor && !string.IsNullOrWhiteSpace(brandColor) && !BrandColor.IsValid(brandColor))
        {
            return (null, BrandColor.InvalidMessage, 400);
        }

        organizer.OrganizationName = request.OrganizationName;
        organizer.ShortName = request.ShortName;
        organizer.Website = request.Website;
        organizer.ContactEmail = contactEmail;
        organizer.ContactPhone = request.ContactPhone;
        if (request.BrandColor is not null)
        {
            organizer.BrandColor = BrandColor.Normalize(request.BrandColor);
        }

        organizer.UpdatedAt = _timeProvider.GetUtcNow().UtcDateTime;

        await _organizerRepository.SaveChangesAsync(cancellationToken);

        var response = new UpdateOrganizerResponse
        {
            OrganizerId = organizer.Id,
            OrganizationName = organizer.OrganizationName,
            ShortName = organizer.ShortName,
            Website = organizer.Website,
            ContactEmail = organizer.ContactEmail,
            ContactPhone = organizer.ContactPhone,
            BrandColor = organizer.BrandColor
        };

        return (response, null, 200);
    }

    public async Task<(DashboardResponse? Response, string? Error, int StatusCode)> GetDashboardAsync(
        Guid organizerId,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        var organizer = await _organizerRepository.GetByIdAsync(organizerId, cancellationToken);
        if (organizer is null)
        {
            return (null, "Pořadatel nenalezen.", 404);
        }

        var access = ResourceAccess.ForOrganizer(organizer, new Caller(userId, isAdmin), AccessIntent.Read);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        var totalCamps = await _campRepository.CountByOrganizerIdAsync(organizerId, cancellationToken);
        var activeCamps = await _campRepository.CountActiveCampsByOrganizerIdAsync(organizerId, cancellationToken);

        var totalApplications = await _applicationRepository.CountByOrganizerIdAsync(organizerId, cancellationToken);
        var pendingApplications = await _applicationRepository.CountByOrganizerIdAndStatusAsync(organizerId, Shared.Enums.ApplicationStatus.New, cancellationToken);

        var pendingDocuments = await _applicationDocumentRepository.CountByOrganizerIdAndStatusAsync(
            organizerId, Shared.Enums.ApplicationDocumentStatus.PendingReview, cancellationToken);

        var unpaidInvoices = await _invoiceRepository.CountUnpaidByOrganizerIdAsync(organizerId, cancellationToken);
        var pendingChangeRequests = await _changeRepository.CountPendingByOrganizerIdAsync(organizerId, cancellationToken);

        // D-128: an event with somebody waiting that has a place to offer (a place held by an open offer is not free)
        var waitlistedWithFreePlace = 0;
        var campsWithFreePlace = new List<Guid>();
        foreach (var camp in await _applicationRepository.GetWaitlistCountsByOrganizerIdAsync(organizerId, cancellationToken))
        {
            if (camp.WaitingWithoutOffer == 0)
            {
                continue;
            }

            if (camp.Capacity - await _campRepository.CountOccupiedPlacesAsync(camp.CampId, cancellationToken) > 0)
            {
                waitlistedWithFreePlace += camp.WaitingWithoutOffer;
                campsWithFreePlace.Add(camp.CampId);
            }
        }

        var response = new DashboardResponse
        {
            TotalCamps = totalCamps,
            ActiveCamps = activeCamps,
            TotalApplications = totalApplications,
            PendingApplications = pendingApplications,
            PendingDocuments = pendingDocuments,
            UnpaidInvoices = unpaidInvoices,
            PendingChangeRequests = pendingChangeRequests,
            WaitlistedWithFreePlace = waitlistedWithFreePlace,
            CampsWithFreePlaceForWaitlist = campsWithFreePlace.Count,
            WaitlistCampId = campsWithFreePlace.Count == 1 ? campsWithFreePlace[0] : null
        };

        return (response, null, 200);
    }
}
