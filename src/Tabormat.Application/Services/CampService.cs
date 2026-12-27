using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Application.Authorization;
using Tabormat.Application.Demo;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Services;

public class CampService : ICampService
{
    private readonly TeamAccess? _team;
    private readonly ICampRepository _campRepository;
    private readonly IOrganizerRepository _organizerRepository;
    private readonly IRegistrationOpeningGuard _registrationOpeningGuard;
    private readonly IApplicationRepository _applicationRepository;
    private readonly IPdfGeneratorService _pdfGeneratorService;
    private readonly IFileStorageService _fileStorageService;
    private readonly IWaitlistService _waitlistService;
    private readonly ICustomFieldRepository _customFieldRepository;
    private readonly TimeProvider _timeProvider;
    private readonly IDemoMode _demo;

    public CampService(ICampRepository campRepository, IOrganizerRepository organizerRepository, IRegistrationOpeningGuard registrationOpeningGuard, IApplicationRepository applicationRepository, IPdfGeneratorService pdfGeneratorService, IFileStorageService fileStorageService, IWaitlistService waitlistService, ICustomFieldRepository customFieldRepository, TimeProvider timeProvider, IDemoMode demo, TeamAccess? team = null)
    {
        _team = team;
        _campRepository = campRepository;
        _organizerRepository = organizerRepository;
        _registrationOpeningGuard = registrationOpeningGuard;
        _applicationRepository = applicationRepository;
        _pdfGeneratorService = pdfGeneratorService;
        _fileStorageService = fileStorageService;
        _waitlistService = waitlistService;
        _customFieldRepository = customFieldRepository;
        _timeProvider = timeProvider;
        _demo = demo;
    }

    public async Task<List<EventType>> GetCatalogEventTypesAsync(CancellationToken cancellationToken = default) =>
        await _campRepository.GetPublicEventTypesAsync(await CatalogOrganizerIdAsync(cancellationToken), cancellationToken);

    // The catalog of the demo is the one of its sample organization: the event of a visitor's trial organization is for who has its link. Null = every organizer.
    private async Task<Guid?> CatalogOrganizerIdAsync(CancellationToken cancellationToken) =>
        _demo.IsEnabled ? (await _organizerRepository.GetInstanceOrganizerAsync(cancellationToken))?.Id : null;

    public async Task<(PaginatedResponse<PublicCampListItemResponse>? Response, string? Error, int StatusCode)> GetPublicCampsAsync(
        string? search,
        int? minAge,
        int? maxAge,
        DateTime? dateFrom,
        DateTime? dateTo,
        string? location,
        int page,
        int pageSize,
        string sortBy,
        CancellationToken cancellationToken = default)
    {
        (page, pageSize) = Paging.Normalize(page, pageSize);

        var (camps, totalCount) = await _campRepository.GetPublicCampsAsync(
            search, minAge, maxAge, dateFrom, dateTo, location, page, pageSize, sortBy,
            await CatalogOrganizerIdAsync(cancellationToken), cancellationToken);

        return (await CatalogResponseAsync(camps, totalCount, page, pageSize, cancellationToken), null, 200);
    }

    public async Task<PaginatedResponse<PublicCampListItemResponse>> GetParentCampsAsync(
        Guid parentId, bool reserved, string? search, int? minAge, int? maxAge, DateTime? dateFrom, DateTime? dateTo,
        string? location, int page, int pageSize, string sortBy, CancellationToken cancellationToken = default)
    {
        (page, pageSize) = Paging.Normalize(page, pageSize);
        var (camps, totalCount) = await _campRepository.GetParentCampsAsync(
            parentId, reserved, search, minAge, maxAge, dateFrom, dateTo, location, page, pageSize, sortBy, cancellationToken);
        return await CatalogResponseAsync(camps, totalCount, page, pageSize, cancellationToken);
    }

    private async Task<PaginatedResponse<PublicCampListItemResponse>> CatalogResponseAsync(
        List<Camp> camps, int totalCount, int page, int pageSize, CancellationToken cancellationToken)
    {
        // Counts for all listed camps in two queries (the anonymous catalog used to run 1–2 queries per camp)
        var stats = await _campRepository.GetApplicationStatsAsync(camps.Select(c => c.Id).ToList(), cancellationToken);

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var items = camps
            .Select(camp => ToPublicListItem(camp, stats.GetValueOrDefault(camp.Id) ?? CampApplicationStats.Empty, now))
            .ToList();

        var response = new PaginatedResponse<PublicCampListItemResponse>
        {
            Items = items,
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount
        };

        return response;
    }

    public async Task<(PaginatedResponse<CampListItemResponse>? Response, string? Error, int StatusCode)> GetCampsByOrganizerIdAsync(
        Guid organizerId,
        Guid userId,
        bool isAdmin,
        int page,
        int pageSize,
        string sortBy,
        CancellationToken cancellationToken = default)
    {
        (page, pageSize) = Paging.Normalize(page, pageSize);

        var organizer = await _organizerRepository.GetByIdAsync(organizerId, cancellationToken);
        if (organizer is null)
        {
            return (null, "Pořadatel nenalezen.", 404);
        }

        var access = ResourceAccess.ForCampList(organizer, new Caller(userId, isAdmin, _team));
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        var (camps, totalCount) = await _campRepository.GetByOrganizerIdAsync(
            organizerId, page, pageSize, sortBy, cancellationToken);

        var campIds = camps.Select(c => c.Id).ToList();
        var stats = await _campRepository.GetApplicationStatsAsync(campIds, cancellationToken);

        var items = new List<CampListItemResponse>();
        foreach (var c in camps)
        {
            var campStats = stats.GetValueOrDefault(c.Id) ?? CampApplicationStats.Empty;
            var applicationCount = campStats.OccupiedPlaces;
            var pendingCount = campStats.PendingApplications;
            var genderBreakdown = CountsGenders(c) ? campStats.GenderBreakdown : null;
            items.Add(new CampListItemResponse
            {
                Id = c.Id,
                Name = c.Name,
                EventType = c.EventType,
                StartDate = c.StartDate,
                EndDate = c.EndDate,
                Capacity = c.Capacity,
                IsRegistrationOpen = c.IsRegistrationOpen,
                CurrentApplicationCount = applicationCount,
                PendingApplicationCount = pendingCount,
                Price = c.Price,
                Currency = c.Currency,
                Location = c.Location,
                PhotoUrl = c.PhotoPath != null ? $"/api/camps/{c.Id}/photo" : null,
                RequireBirthNumber = c.RequireBirthNumber,
                GenderBreakdown = genderBreakdown
            });
        }

        var response = new PaginatedResponse<CampListItemResponse>
        {
            Items = items,
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount
        };

        return (response, null, 200);
    }

    private const string EndBeforeStartError = "Datum ukončení nesmí být před datem zahájení.";

    public async Task<(CreateCampResponse? Response, string? Error, int StatusCode)> CreateCampAsync(
        Guid userId,
        bool isAdmin,
        CreateCampRequest request,
        CancellationToken cancellationToken = default)
    {
        // The admin does not create camps in an organizer's name (D-050), checked before the missing profile.
        var access = ResourceAccess.ForOwnWrite(new Caller(userId, isAdmin));
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        var organizer = _team is { Role: TeamRole.Leader } && _team.UserId == userId
            ? await _organizerRepository.GetByIdAsync(_team.OrganizerId, cancellationToken)
            : await _organizerRepository.GetByUserIdAsync(userId, cancellationToken);
        if (organizer is null)
        {
            return (null, "Uživatel nemá profil pořadatele.", 404);
        }

        // Validate StartDate is in the future
        if (request.StartDate <= _timeProvider.GetUtcNow().UtcDateTime)
        {
            return (null, "Datum zahájení musí být v budoucnosti.", 400);
        }

        // A one-day event ends on the day it starts (D-051); the end only must not be before the start.
        if (request.EndDate < request.StartDate)
        {
            return (null, EndBeforeStartError, 400);
        }

        // Validate MinAge <= MaxAge if both are provided
        if (request.MinAge.HasValue && request.MaxAge.HasValue && request.MinAge.Value > request.MaxAge.Value)
        {
            return (null, "Minimální věk musí být menší nebo roven maximálnímu věku.", 400);
        }

        // A new camp's schedule (B-014): both times in the future, the opening before the closing, within the event.
        if (ScheduleError(request.RegistrationOpenFrom, request.RegistrationOpenTo, request.EndDate, storedFrom: null, storedTo: null) is { } scheduleError)
        {
            return (null, scheduleError, 400);
        }

        var (fieldSettings, requireBirthNumber, fieldSettingsError) = ApplicationFieldModes.Apply(
            stored: null, requireBirthNumber: request.RequireBirthNumber, request.FieldSettings, request.RequireBirthNumber);
        if (fieldSettingsError is not null)
        {
            return (null, fieldSettingsError, 400);
        }

        var camp = new Camp
        {
            Id = Guid.NewGuid(),
            OrganizerId = organizer.Id,
            Name = request.Name,
            EventType = request.EventType,
            StartDate = ToUtc(request.StartDate),
            EndDate = ToUtc(request.EndDate),
            Capacity = request.Capacity,
            Price = request.Price,
            Currency = "CZK",
            Description = request.Description,
            WebsiteUrl = request.WebsiteUrl,
            Location = request.Location,
            MinAge = request.MinAge,
            MaxAge = request.MaxAge,
            RequireBirthNumber = requireBirthNumber,
            FieldSettings = fieldSettings,
            ShowCapacity = request.ShowCapacity,
            AllowWaitlist = request.AllowWaitlist,
            WaitlistOfferDays = request.WaitlistOfferDays,
            TermsEnabled = request.TermsEnabled,
            TermsText = request.TermsText,
            IsRegistrationOpen = false,
            RegistrationOpenFrom = ToUtc(request.RegistrationOpenFrom),
            RegistrationOpenTo = ToUtc(request.RegistrationOpenTo),
            CreatedAt = _timeProvider.GetUtcNow().UtcDateTime,
            UpdatedAt = _timeProvider.GetUtcNow().UtcDateTime
        };

        if (request.ConsentSettings is { } settings && await CampConsents.ApplyAsync(camp, settings, _campRepository, cancellationToken) is { } consentError)
            return (null, consentError, 400);

        // The questions made with the event: the same check as adding them one by one, and one save with the event, so a wrong question leaves no event behind.
        var customFields = new List<CustomField>();
        foreach (var question in request.CustomFields ?? [])
        {
            if (question is null)
            {
                return (null, "Vlastní pole je prázdné.", 400);
            }

            var sortOrder = question.SortOrder > 0 ? question.SortOrder : customFields.Select(f => f.SortOrder).DefaultIfEmpty().Max() + 1;
            var (field, fieldError) = CustomFieldService.Build(camp.Id, question, sortOrder, camp.CreatedAt);
            if (field is null)
            {
                return (null, $"Vlastní pole „{question.Label}“: {fieldError}", 400);
            }

            customFields.Add(field);
        }

        await _campRepository.AddAsync(camp, cancellationToken);
        foreach (var field in customFields)
        {
            await _customFieldRepository.AddAsync(field, cancellationToken);
        }

        await _campRepository.SaveChangesAsync(cancellationToken);

        var response = new CreateCampResponse
        {
            CampId = camp.Id,
            Name = camp.Name,
            StartDate = camp.StartDate,
            EndDate = camp.EndDate,
            Capacity = camp.Capacity,
            Price = camp.Price,
            Currency = camp.Currency,
            ConsentSettings = CampConsents.Resolve(camp),
            FieldSettings = camp.FieldModes().ToDictionary()
        };

        return (response, null, 201);
    }

    public async Task<(UpdateCampResponse? Response, string? Error, int StatusCode)> UpdateCampAsync(
        Guid campId,
        Guid userId,
        bool isAdmin,
        UpdateCampRequest request,
        CancellationToken cancellationToken = default)
    {
        // Find camp with organizer for ownership check
        var camp = await _campRepository.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null)
        {
            return (null, "Akce nenalezena.", 404);
        }

        // Check ownership - Admin bypasses ownership check
        var access = ResourceAccess.ForCampWork(camp, new Caller(userId, isAdmin, _team), AccessIntent.Write);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        // A one-day event ends on the day it starts (D-051); the end only must not be before the start.
        if (request.EndDate < request.StartDate)
        {
            return (null, EndBeforeStartError, 400);
        }

        // Validate MinAge <= MaxAge if both are provided
        if (request.MinAge.HasValue && request.MaxAge.HasValue && request.MinAge.Value > request.MaxAge.Value)
        {
            return (null, "Minimální věk musí být menší nebo roven maximálnímu věku.", 400);
        }

        // The schedule (B-014): what the organizer sets or changes must be in the future; a time kept as stored may have
        // passed (the scheduler ran), the edit form sends it back unchanged.
        if (ScheduleError(request.RegistrationOpenFrom, request.RegistrationOpenTo, request.EndDate,
                camp.RegistrationOpenFrom, camp.RegistrationOpenTo) is { } scheduleError)
        {
            return (null, scheduleError, 400);
        }

        // Allowed also with applications already sent: what they hold stays, and only a completion asks for what is required now.
        var (fieldSettings, requireBirthNumber, fieldSettingsError) = ApplicationFieldModes.Apply(
            camp.FieldSettings, camp.RequireBirthNumber, request.FieldSettings, request.RequireBirthNumber);
        if (fieldSettingsError is not null)
        {
            return (null, fieldSettingsError, 400);
        }

        // Validate before touching the tracked event: another operation (for example an MCP proposal) may still save its own changes.
        var proposed = new Camp
        {
            Id = camp.Id, OrganizerId = camp.OrganizerId, ConsentSettings = camp.ConsentSettings,
            TermsText = camp.TermsText, TermsEnabled = camp.TermsEnabled,
        };
        if (request.ConsentSettings is { } settings)
        {
            if (await CampConsents.ApplyAsync(proposed, settings, _campRepository, cancellationToken) is { } consentError)
                return (null, consentError, 400);
            proposed.TermsText = request.TermsText ?? camp.TermsText;
        }
        else if (camp.ConsentSettings is null && request.TermsEnabled is { } enabled)
        {
            // Legacy toggle works only on events that still use it. Omission never clears an existing selection.
            proposed.TermsEnabled = enabled;
            proposed.TermsText = enabled ? request.TermsText ?? camp.TermsText : request.TermsText;
        }
        if (camp.IsRegistrationOpen && await _registrationOpeningGuard.EnsureCanOpenAsync(proposed, cancellationToken) is { } openingError)
            return (null, openingError, 400);

        // Update camp fields
        var previousCapacity = camp.Capacity;
        camp.Name = request.Name;
        camp.EventType = request.EventType;
        camp.StartDate = ToUtc(request.StartDate);
        camp.EndDate = ToUtc(request.EndDate);
        camp.Capacity = request.Capacity;
        camp.Price = request.Price;
        camp.Currency = "CZK";
        camp.Description = request.Description;
        camp.WebsiteUrl = request.WebsiteUrl;
        camp.Location = request.Location;
        camp.MinAge = request.MinAge;
        camp.MaxAge = request.MaxAge;
        camp.RequireBirthNumber = requireBirthNumber;
        camp.FieldSettings = fieldSettings;
        camp.ShowCapacity = request.ShowCapacity;
        // The waitlist settings stay as stored when a client does not send them (an older form, a client of the REST API that only changes other fields; the MCP has no tool
        // that updates an event as a whole since D-121, the proposal of a change from W7 will carry them, B-450).
        camp.AllowWaitlist = request.AllowWaitlist ?? camp.AllowWaitlist;
        camp.WaitlistOfferDays = request.WaitlistOfferDays ?? camp.WaitlistOfferDays;
        camp.ConsentSettings = proposed.ConsentSettings;
        camp.TermsEnabled = proposed.TermsEnabled;
        if (camp.TermsText != proposed.TermsText)
        {
            camp.TermsText = proposed.TermsText;
            camp.TermsVersion++;
        }
        camp.RegistrationOpenFrom = ToUtc(request.RegistrationOpenFrom);
        camp.RegistrationOpenTo = ToUtc(request.RegistrationOpenTo);
        camp.UpdatedAt = _timeProvider.GetUtcNow().UtcDateTime;

        await _campRepository.SaveChangesAsync(cancellationToken);

        // A raised capacity frees places: the organizer is told when somebody waits for one (D-129).
        if (request.Capacity > previousCapacity)
        {
            await _waitlistService.NotifyFreePlaceAsync(camp.Id, cancellationToken);
        }

        var response = new UpdateCampResponse
        {
            CampId = camp.Id,
            Name = camp.Name,
            EventType = camp.EventType,
            StartDate = camp.StartDate,
            EndDate = camp.EndDate,
            Capacity = camp.Capacity,
            Price = camp.Price,
            Currency = camp.Currency,
            Description = camp.Description,
            WebsiteUrl = camp.WebsiteUrl,
            Location = camp.Location,
            MinAge = camp.MinAge,
            MaxAge = camp.MaxAge,
            RequireBirthNumber = camp.RequireBirthNumber,
            ConsentSettings = CampConsents.Resolve(camp),
            FieldSettings = camp.FieldModes().ToDictionary(),
            ShowCapacity = camp.ShowCapacity,
            AllowWaitlist = camp.AllowWaitlist,
            WaitlistOfferDays = camp.WaitlistOfferDays,
            TermsEnabled = camp.TermsEnabled,
            TermsText = camp.TermsText,
            RegistrationOpenFrom = camp.RegistrationOpenFrom,
            RegistrationOpenTo = camp.RegistrationOpenTo
        };

        return (response, null, 200);
    }

    public async Task<(CampDetailResponse? Response, string? Error, int StatusCode)> GetCampDetailAsync(
        Guid campId,
        Guid? userId,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        var camp = await _campRepository.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null)
        {
            return (null, "Akce nenalezena.", 404);
        }

        var canManage = userId.HasValue && !ResourceAccess.ForCampWork(camp, new Caller(userId.Value, isAdmin, _team), AccessIntent.Read).IsDenied;

        // Same count the application submit checks (submitted applications that still hold a place), so the detail
        // never says "open" for a camp the server would refuse (D-046).
        var occupiedPlaces = await _campRepository.CountOccupiedPlacesAsync(campId, cancellationToken);
        // D-133: the places that are free but belong to the ones who wait (the organizer offers them) are not free for a newcomer either.
        var waitingWithoutOffer = await _campRepository.CountWaitingWithoutOfferAsync(campId, cancellationToken);
        // B-081: the wizard's steps are known before the visitor signs in.
        var (hasCustomFields, hasRequiredDocuments) = await _campRepository.GetApplicationStepsAsync(campId, cancellationToken);
        var hasTransportOptions = await _campRepository.HasTransportOptionsAsync(campId, cancellationToken);

        await _campRepository.LoadPhotosAsync(camp, cancellationToken);
        var response = new CampDetailResponse
        {
            Media = CampPhotoService.Describe(camp),
            Id = camp.Id,
            Name = camp.Name,
            EventType = camp.EventType,
            StartDate = camp.StartDate,
            EndDate = camp.EndDate,
            Capacity = camp.Capacity,
            Price = camp.Price,
            Currency = camp.Currency,
            Description = camp.Description,
            WebsiteUrl = camp.WebsiteUrl,
            PhotoUrl = camp.PhotoPath != null ? $"/api/camps/{camp.Id}/photo" : null,
            Location = camp.Location,
            MinAge = camp.MinAge,
            MaxAge = camp.MaxAge,
            IsRegistrationOpen = camp.IsRegistrationOpen,
            IsFull = WaitlistRules.IsFull(camp.Capacity, occupiedPlaces, camp.AllowWaitlist, waitingWithoutOffer),
            ShowCapacity = camp.ShowCapacity,
            AllowWaitlist = camp.AllowWaitlist,
            WaitlistOfferDays = camp.WaitlistOfferDays,
            RequireBirthNumber = camp.RequireBirthNumber,
            ConsentSettings = CampConsents.Resolve(camp),
            FieldSettings = camp.FieldModes().ToDictionary(),
            HasCustomFields = hasCustomFields,
            HasRequiredDocuments = hasRequiredDocuments,
            HasTransportOptions = hasTransportOptions,
            TermsEnabled = camp.TermsEnabled,
            TermsText = canManage || camp.TermsEnabled ? camp.TermsText : null,
            RegistrationOpenFrom = camp.RegistrationOpenFrom,
            RegistrationOpenTo = camp.RegistrationOpenTo,
            CreatedAt = camp.CreatedAt,
            UpdatedAt = camp.UpdatedAt,
            OrganizerId = camp.OrganizerId,
            // Who runs the camp and how to reach them before applying (B-020): only what the organizer already
            // publishes (the profile's contact e-mail, which is the login e-mail unless the organizer set another, and
            // the web), never the phone or billing details.
            OrganizerName = camp.Organizer.OrganizationName,
            OrganizerContactEmail = NullIfBlank(camp.Organizer.ContactEmail),
            OrganizerWebsite = NullIfBlank(camp.Organizer.Website),
            // The catalog's "Volná místa" (B-020): only when the organizer shows the numbers.
            FreePlaces = camp.ShowCapacity ? Math.Max(0, camp.Capacity - occupiedPlaces) : null
        };

        if (!canManage)
            response.ConsentSettings.Custom = response.ConsentSettings.Custom!.Where(c => c.Mode != ApplicationFieldMode.Hidden).ToList();

        if (canManage || isAdmin)
        {
            response.TotalApplications = occupiedPlaces;
            response.PendingApplicationCount = await _applicationRepository.CountByCampIdAndStatusAsync(campId, ApplicationStatus.New, cancellationToken);
            response.WaitlistCount = await _applicationRepository.CountByCampIdAndStatusAsync(campId, ApplicationStatus.Waitlisted, cancellationToken);
            response.WaitlistWithoutOfferCount = waitingWithoutOffer;
            response.GenderBreakdown = CountsGenders(camp) ? await _campRepository.GetGenderBreakdownByCampIdAsync(campId, cancellationToken) : null;
        }

        return (response, null, 200);
    }

    public async Task<(ToggleRegistrationResponse? Response, string? Error, int StatusCode)> ToggleRegistrationAsync(
        Guid campId,
        Guid userId,
        bool isAdmin,
        ToggleRegistrationRequest request,
        CancellationToken cancellationToken = default)
    {
        // Find camp with organizer for ownership check
        var camp = await _campRepository.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null)
        {
            return (null, "Akce nenalezena.", 404);
        }

        // Check ownership - Admin bypasses ownership check
        var access = ResourceAccess.ForCampWork(camp, new Caller(userId, isAdmin, _team), AccessIntent.Write);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        // Zásady ochrany osobních údajů — stejné podmínky jako plánované otevření
        if (request.IsOpen)
        {
            var openingError = await _registrationOpeningGuard.EnsureCanOpenAsync(camp, cancellationToken);
            if (openingError is not null)
            {
                return (null, openingError, 400);
            }
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        if (!request.IsOpen && camp.RegistrationOpenFrom <= now)
        {
            // Ruční uzavření přebíjí plán: už proběhlé plánované otevření se nesmí při dalším běhu plánovače opakovat.
            camp.RegistrationOpenFrom = null;
        }
        else if (request.IsOpen && camp.RegistrationOpenTo <= now)
        {
            // Zrcadlově: ruční otevření po proběhlém plánovaném uzavření plánovač nesmí při dalším běhu znovu zavřít.
            camp.RegistrationOpenTo = null;
        }

        // Update registration status
        camp.IsRegistrationOpen = request.IsOpen;
        camp.UpdatedAt = now;

        await _campRepository.SaveChangesAsync(cancellationToken);

        var response = new ToggleRegistrationResponse
        {
            CampId = camp.Id,
            IsRegistrationOpen = camp.IsRegistrationOpen
        };

        return (response, null, 200);
    }

    public async Task<(string? Error, int StatusCode)> DeleteCampAsync(
        Guid campId,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        // Find camp with organizer for ownership check
        var camp = await _campRepository.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null || camp.DeletedAt.HasValue)
        {
            return ("Akce nenalezena.", 404);
        }

        // Check ownership - Admin bypasses ownership check
        var access = ResourceAccess.ForCampWork(camp, new Caller(userId, isAdmin, _team), AccessIntent.Write);
        if (access.IsDenied)
        {
            return (access.Error, access.StatusCode);
        }

        // Odeslané přihlášky (v jakémkoli stavu) smazání blokují; neodeslané drafty ne.
        if (await _campRepository.HasSubmittedApplicationsAsync(campId, cancellationToken))
        {
            return ($"Nelze smazat {EventTypeLabelService.GetName(camp.EventType, CzechCase.Accusative)} s existujícími přihláškami.", 409);
        }

        // Soft delete
        camp.DeletedAt = _timeProvider.GetUtcNow().UtcDateTime;
        camp.UpdatedAt = _timeProvider.GetUtcNow().UtcDateTime;

        await _campRepository.SaveChangesAsync(cancellationToken);

        return (null, 204);
    }

    public async Task<(byte[]? PdfBytes, string? FileName, string? Error, int StatusCode)> GetCampPosterAsync(
        Guid campId,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        var camp = await _campRepository.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null)
        {
            return (null, null, "Akce nenalezena.", 404);
        }

        var access = ResourceAccess.ForCamp(camp, new Caller(userId, isAdmin), AccessIntent.Read);
        if (access.IsDenied)
        {
            return (null, null, access.Error, access.StatusCode);
        }

        byte[]? photoBytes = null;
        if (!string.IsNullOrEmpty(camp.PhotoPath) && CampPhotoService.BelongsToCamp(campId, camp.PhotoPath, poster: false))
        {
            var (fileBytes, _, _) = await _fileStorageService.GetFileAsync(camp.PhotoPath, cancellationToken);
            photoBytes = fileBytes;
        }

        var data = new CampPosterPdfData
        {
            CampName = camp.Name,
            EventType = camp.EventType,
            StartDate = camp.StartDate,
            EndDate = camp.EndDate,
            Location = camp.Location,
            Price = camp.Price,
            Currency = camp.Currency,
            Capacity = camp.Capacity,
            Description = camp.Description,
            MinAge = camp.MinAge,
            MaxAge = camp.MaxAge,
            PhotoBytes = photoBytes,
            PublicUrl = $"/parent/camps/{camp.Id}",
            OrganizerName = camp.Organizer.OrganizationName
        };

        var pdfBytes = _pdfGeneratorService.GenerateCampPosterPdf(data);
        var fileName = $"plakat-{camp.Name}.pdf";

        return (pdfBytes, fileName, null, 200);
    }

    /// <summary>
    /// An event as an item of the public list: the card of the catalog and the card of the single event mode are the same projection, so the price, the capacity,
    /// the photo and "full" behave the same in both. <paramref name="camp"/> comes with its organizer.
    /// </summary>
    internal static PublicCampListItemResponse ToPublicListItem(Camp camp, CampApplicationStats stats, DateTime nowUtc)
    {
        var applicationCount = stats.OccupiedPlaces;
        return new PublicCampListItemResponse
        {
            Id = camp.Id,
            Name = camp.Name,
            StartDate = camp.StartDate,
            EndDate = camp.EndDate,
            Capacity = camp.ShowCapacity ? camp.Capacity : null,
            CurrentApplicationCount = camp.ShowCapacity ? applicationCount : null,
            IsRegistrationOpen = camp.IsRegistrationOpen,
            RegistrationOpensAt = !camp.IsRegistrationOpen && camp.RegistrationOpenFrom > nowUtc ? camp.RegistrationOpenFrom : null,
            AllowWaitlist = camp.AllowWaitlist,
            IsFull = WaitlistRules.IsFull(camp.Capacity, applicationCount, camp.AllowWaitlist, stats.WaitingWithoutOffer),
            Price = camp.Price,
            Currency = camp.Currency,
            Location = camp.Location,
            MinAge = camp.MinAge,
            MaxAge = camp.MaxAge,
            OrganizerName = camp.Organizer.OrganizationName,
            PhotoUrl = camp.PhotoPath != null ? $"/api/camps/{camp.Id}/photo" : null,
            GenderBreakdown = camp.ShowCapacity && CountsGenders(camp) ? stats.GenderBreakdown : null
        };
    }

    // An event that does not ask for the gender has nothing to count: the few applications from the time it did would pass for the whole.
    private static bool CountsGenders(Camp camp) => !camp.FieldModes().IsHidden(ApplicationFieldCatalog.ChildGender);

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public async Task<(RegistrationReadinessResponse? Response, string? Error, int StatusCode)> GetRegistrationReadinessAsync(
        Guid campId,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        var camp = await _campRepository.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null)
        {
            return (null, "Akce nenalezena.", 404);
        }

        var access = ResourceAccess.ForCamp(camp, new Caller(userId, isAdmin), AccessIntent.Read);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        var readiness = await _registrationOpeningGuard.GetReadinessAsync(camp.OrganizerId, camp, cancellationToken);
        return (readiness, null, 200);
    }

    public async Task<(RegistrationReadinessResponse? Response, string? Error, int StatusCode)> GetNewCampRegistrationReadinessAsync(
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

        var readiness = await _registrationOpeningGuard.GetReadinessAsync(organizerId, camp: null, cancellationToken);
        return (readiness, null, 200);
    }

    // The first problem of the schedule (RegistrationScheduleRules, shared with the camp form), or null. The event ends with
    // its last calendar day in Prague.
    private string? ScheduleError(DateTime? from, DateTime? to, DateTime endDate, DateTime? storedFrom, DateTime? storedTo)
    {
        var eventEndsBefore = PragueTime.StartOfDayUtc(endDate.Date.AddDays(1));
        var problems = RegistrationScheduleRules.Check(
            ToUtc(from), ToUtc(to), eventEndsBefore, _timeProvider.GetUtcNow().UtcDateTime, storedFrom, storedTo);
        return problems.Count > 0 ? problems[0].Message : null;
    }

    private static DateTime ToUtc(DateTime dt) =>
        dt.Kind == DateTimeKind.Utc ? dt : DateTime.SpecifyKind(dt, DateTimeKind.Utc);

    private static DateTime? ToUtc(DateTime? dt) =>
        dt.HasValue ? ToUtc(dt.Value) : null;
}
