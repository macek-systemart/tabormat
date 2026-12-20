using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Application.Services;

/// <inheritdoc cref="IApplicationChangeRequestService"/>
public class ApplicationChangeRequestService(
    IApplicationChangeRepository requests,
    IApplicationRepository applications,
    ICampRepository camps,
    IOrganizerRepository organizers,
    IChildInfoRepository children,
    IHealthInsuranceCompanyRepository insurers,
    ITextFieldValidator textValidator,
    IDateOfBirthValidator dateOfBirthValidator,
    IBirthNumberValidator birthNumberValidator,
    IApplicationChangeLogService changeLog,
    IParentNoticeMailer notices,
    IEmailTemplateRenderer renderer,
    TimeProvider time,
    TeamAccess? team = null) : IApplicationChangeRequestService
{
    public const string KeyFirstName = "firstName";
    public const string KeyLastName = "lastName";
    public const string KeyDateOfBirth = "dateOfBirth";
    public const string KeyBirthNumber = "birthNumber";
    public const string KeyHealthInsurance = "healthInsurance";

    public const string NotSentError = "Přihláška ještě není odeslaná. Údaje dítěte upravte přímo v přihlášce.";
    public const string CompletionError = "Přihláška čeká na doplnění, údaje dítěte upravíte přímo v ní.";
    public const string ClosedError = "V tomto stavu přihlášky už žádost o opravu nejde podat. Napište pořadateli.";
    public const string AlreadyPendingError = "Jedna žádost o opravu už čeká na rozhodnutí pořadatele. Počkejte na ni, nebo ji vezměte zpět.";
    public const string NothingChangesError = "V žádosti není žádná změna proti tomu, co je v přihlášce.";
    public const string RequestNotFound = "Žádost o opravu nenalezena.";
    public const string DecidedError = "Žádost už byla vyřízená.";
    public const string NotAskedForError = "Akce se na údaje z této žádosti už neptá, takže v přihlášce není co opravit. Žádost zamítněte.";
    public const string DateFromBirthNumberError = "Datum narození českého dítěte vychází z jeho rodného čísla. Požádejte o změnu rodného čísla.";
    public const string PendingStatusText = "čeká na rozhodnutí pořadatele";

    public async Task<(ChangeRequestResponse? Response, string? Error, int StatusCode)> CreateAsync(
        Guid applicationId, Guid userId, bool isAdmin, CreateChangeRequestRequest request, CancellationToken cancellationToken = default)
    {
        var application = await applications.GetByIdWithCampAndOrganizerAsync(applicationId, cancellationToken);
        if (application is null)
        {
            return (null, ResourceAccess.ApplicationNotFound, 404);
        }

        var access = ResourceAccess.ForApplicationWrite(application, new Caller(userId, isAdmin), "Nemáte oprávnění upravovat tuto přihlášku.");
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        if (application.SubmittedAt is null)
        {
            return (null, NotSentError, 400);
        }

        if (application.Status == ApplicationStatus.PendingCompletion)
        {
            return (null, CompletionError, 400);
        }

        // The organizer approves every request, so the deadline of the changes parents make themselves does not bind it; a refused or cancelled application is closed.
        if (application.Status is not (ApplicationStatus.New or ApplicationStatus.Approved))
        {
            return (null, ClosedError, 400);
        }

        if (await requests.HasPendingRequestAsync(applicationId, cancellationToken))
        {
            return (null, AlreadyPendingError, 400);
        }

        var child = await children.GetByApplicationIdAsync(applicationId, cancellationToken);
        if (child is null)
        {
            return (null, "Údaje dítěte v přihlášce chybí.", 400);
        }

        var (entity, error) = await BuildAsync(application, child, request, cancellationToken);
        if (entity is null)
        {
            return (null, error, 400);
        }

        entity.Id = Guid.NewGuid();
        entity.ApplicationId = applicationId;
        entity.RequestedByUserId = userId;
        entity.Status = ChangeRequestStatus.Pending;
        entity.CreatedAt = time.GetUtcNow().UtcDateTime;

        await requests.AddRequestAsync(entity, cancellationToken);
        // The history says that a request was made and for which fields (names only), in the same save as the request; the organizer is told like about any change.
        var batch = await changeLog.RecordAsync(application, userId, ChangeActor.Parent,
            [new FieldChange($"request:{entity.Id}", $"Žádost o opravu: {string.Join(", ", RequestedLabels(entity))}", null, PendingStatusText)],
            entity.Id, cancellationToken);
        await requests.SaveChangesAsync(cancellationToken);
        await changeLog.NotifyAsync(application, batch, cancellationToken);

        return (await MapOneAsync(entity, application, child, seesBirthNumber: false, cancellationToken), null, 201);
    }

    public async Task<(List<ChangeRequestResponse>? Items, string? Error, int StatusCode)> ListByApplicationAsync(
        Guid applicationId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default)
    {
        var application = await applications.GetByIdWithCampAndOrganizerAsync(applicationId, cancellationToken);
        if (application is null)
        {
            return (null, ResourceAccess.ApplicationNotFound, 404);
        }

        var caller = new Caller(userId, isAdmin, team);
        var access = ResourceAccess.ForApplicationRead(application, caller, "Přístup odepřen.");
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        var rows = await requests.GetRequestsByApplicationIdAsync(applicationId, cancellationToken);
        var child = await children.GetByApplicationIdAsync(applicationId, cancellationToken);
        var seesBirthNumber = (IsOrganizerOf(application, userId) || caller.IsLeaderOf(application.Camp.OrganizerId)) && BirthNumberPolicy.IsVisibleToOrganizer(application.Camp);
        var names = await InsurerNamesAsync(cancellationToken);
        return (rows.Select(r => Map(r, application, child, names, seesBirthNumber)).ToList(), null, 200);
    }

    public async Task<(PaginatedResponse<ChangeRequestResponse>? Response, string? Error, int StatusCode)> ListByCampAsync(
        Guid campId, Guid userId, bool isAdmin, ChangeRequestStatus? status, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        var camp = await camps.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null)
        {
            return (null, ApplicationEditService.CampNotFound, 404);
        }

        var access = ResourceAccess.ForCampWork(camp, new Caller(userId, isAdmin, team), AccessIntent.Read);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        (page, pageSize) = Paging.Normalize(page, pageSize);
        var (items, total) = await requests.GetRequestsByCampIdAsync(campId, status, page, pageSize, cancellationToken);
        return (await PageAsync(items, total, page, pageSize, cancellationToken), null, 200);
    }

    public async Task<(PaginatedResponse<ChangeRequestResponse>? Response, string? Error, int StatusCode)> ListPendingByOrganizerAsync(
        Guid organizerId, Guid userId, bool isAdmin, Guid? campId, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        var organizer = await organizers.GetByIdAsync(organizerId, cancellationToken);
        if (organizer is null)
        {
            return (null, "Pořadatel nenalezen.", 404);
        }

        var access = ResourceAccess.ForOrganizer(organizer, new Caller(userId, isAdmin), AccessIntent.Read);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        (page, pageSize) = Paging.Normalize(page, pageSize);
        var (items, total) = await requests.GetPendingByOrganizerIdAsync(organizerId, campId, page, pageSize, cancellationToken);
        return (await PageAsync(items, total, page, pageSize, cancellationToken), null, 200);
    }

    public async Task<(ChangeRequestResponse? Response, string? Error, int StatusCode)> ApproveAsync(
        Guid requestId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default)
    {
        var (request, application, error, status) = await LoadForOrganizerAsync(requestId, userId, isAdmin, cancellationToken);
        if (request is null || application is null)
        {
            return (null, error, status);
        }

        // A request about an application that was refused or cancelled meanwhile is not approved: there is nothing to correct (it can still be rejected).
        if (application.Status is not (ApplicationStatus.New or ApplicationStatus.Approved))
        {
            return (null, ClosedError, 400);
        }

        var child = await children.GetByApplicationIdAsync(application.Id, cancellationToken);
        if (child is null)
        {
            return (null, "Údaje dítěte v přihlášce chybí.", 400);
        }

        // The event may have stopped asking for a field while the request waited: a hidden field keeps the value it has, as in every other write.
        var modes = application.Camp.FieldModes();
        var corrected = RequestedLabels(request, modes).ToList();
        if (corrected.Count == 0)
        {
            return (null, NotAskedForError, 400);
        }

        var names = await InsurerNamesAsync(cancellationToken);
        var changes = Apply(request, child, modes, names);
        child.UpdatedAt = time.GetUtcNow().UtcDateTime;

        request.Status = ChangeRequestStatus.Approved;
        request.DecidedAt = child.UpdatedAt;
        request.DecidedByUserId = userId;
        // The number lives in the application now; the request does not keep it (a flag says it was asked for).
        request.BirthNumber = null;

        await changeLog.RecordAsync(application, userId, ChangeActor.Correction, changes, request.Id, cancellationToken);
        await requests.SaveChangesAsync(cancellationToken);

        await notices.SendAsync(
            application, "application_change_request_approved", $"Oprava údajů schválena – {application.Camp.Name}",
            ApprovedText(application, child, corrected), request.Id, userId, cancellationToken);
        return (Map(request, application, child, names, seesBirthNumber: false), null, 200);
    }

    public async Task<(ChangeRequestResponse? Response, string? Error, int StatusCode)> RejectAsync(
        Guid requestId, Guid userId, bool isAdmin, RejectChangeRequestRequest body, CancellationToken cancellationToken = default)
    {
        var (request, application, error, status) = await LoadForOrganizerAsync(requestId, userId, isAdmin, cancellationToken);
        if (request is null || application is null)
        {
            return (null, error, status);
        }

        var note = string.IsNullOrWhiteSpace(body.Note) ? null : body.Note.Trim();
        if (note is { Length: > ApplicationChangeRequest.DecisionNoteMaxLength })
        {
            return (null, $"Poznámka může mít nejvýš {ApplicationChangeRequest.DecisionNoteMaxLength} znaků.", 400);
        }

        request.Status = ChangeRequestStatus.Rejected;
        request.DecidedAt = time.GetUtcNow().UtcDateTime;
        request.DecidedByUserId = userId;
        request.DecisionNote = note;
        // A rejected number is not kept.
        request.BirthNumber = null;

        await changeLog.RecordAsync(application, userId, ChangeActor.Organizer,
            [new FieldChange($"request:{request.Id}", $"Žádost o opravu: {string.Join(", ", RequestedLabels(request))}", PendingStatusText, "zamítnuto")],
            request.Id, cancellationToken);
        await requests.SaveChangesAsync(cancellationToken);

        var child = await children.GetByApplicationIdAsync(application.Id, cancellationToken);
        await notices.SendAsync(
            application, "application_change_request_rejected", $"Oprava údajů zamítnuta – {application.Camp.Name}",
            RejectedText(application, child, request), request.Id, userId, cancellationToken);
        return (Map(request, application, child, await InsurerNamesAsync(cancellationToken), seesBirthNumber: false), null, 200);
    }

    public async Task<(ChangeRequestResponse? Response, string? Error, int StatusCode)> WithdrawAsync(
        Guid requestId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default)
    {
        var request = await requests.GetRequestByIdAsync(requestId, cancellationToken);
        if (request is null)
        {
            return (null, RequestNotFound, 404);
        }

        var application = request.Application;
        var access = ResourceAccess.ForApplicationWrite(application, new Caller(userId, isAdmin), "Nemáte oprávnění upravovat tuto přihlášku.");
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        if (request.Status != ChangeRequestStatus.Pending)
        {
            return (null, DecidedError, 400);
        }

        request.Status = ChangeRequestStatus.Withdrawn;
        request.DecidedAt = time.GetUtcNow().UtcDateTime;
        request.BirthNumber = null;

        await changeLog.RecordAsync(application, userId, ChangeActor.Parent,
            [new FieldChange($"request:{request.Id}", $"Žádost o opravu: {string.Join(", ", RequestedLabels(request))}", PendingStatusText, "vzato zpět rodičem")],
            request.Id, cancellationToken);
        await requests.SaveChangesAsync(cancellationToken);

        var child = await children.GetByApplicationIdAsync(application.Id, cancellationToken);
        return (Map(request, application, child, await InsurerNamesAsync(cancellationToken), seesBirthNumber: false), null, 200);
    }

    // ---------------------------------------------------------------- building and applying

    private async Task<(ApplicationChangeRequest? Entity, string? Error)> BuildAsync(
        CampApplication application, ChildInfo child, CreateChangeRequestRequest request, CancellationToken cancellationToken)
    {
        var errors = new Models.ValidationResult();
        var entity = new ApplicationChangeRequest();

        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        if (note is { Length: > ApplicationChangeRequest.NoteMaxLength })
        {
            errors.AddError($"Vysvětlení může mít nejvýš {ApplicationChangeRequest.NoteMaxLength} znaků.");
        }

        entity.Note = note;

        // What equals what is on file is not a change and is not asked for.
        var firstName = textValidator.Trim(request.FirstName);
        if (!string.IsNullOrEmpty(firstName) && firstName != child.FirstName)
        {
            errors.Merge(textValidator.ValidateLength(firstName, 2, 50, "FirstName"));
            entity.FirstName = firstName;
        }

        var lastName = textValidator.Trim(request.LastName);
        if (!string.IsNullOrEmpty(lastName) && lastName != child.LastName)
        {
            errors.Merge(textValidator.ValidateLength(lastName, 2, 50, "LastName"));
            entity.LastName = lastName;
        }

        // What the event does not ask for is not asked to be corrected either: the value is left out without an error.
        var camp = application.Camp;
        var modes = camp.FieldModes();
        var takesDateOfBirth = !modes.IsHidden(ApplicationFieldCatalog.ChildDateOfBirth);

        DateTime? newDateOfBirth = takesDateOfBirth && request.DateOfBirth is { } posted ? PragueTime.ToStoredCalendarDate(posted) : null;
        var birthNumber = modes.IsHidden(ApplicationFieldCatalog.ChildBirthNumber) ? null : request.BirthNumber?.Trim();
        if (!string.IsNullOrEmpty(birthNumber) && birthNumber != child.BirthNumber?.Trim())
        {
            if (ApplicationFieldRules.DerivesDateOfBirth(modes, child.Nationality, birthNumber))
            {
                var validation = birthNumberValidator.ValidateBirthNumber(birthNumber);
                errors.Merge(validation);
                if (takesDateOfBirth && validation.IsValid && birthNumberValidator.ExtractDateOfBirth(birthNumber) is { } derived)
                {
                    // The date of birth of a Czech child is the one the number gives, whatever else the request says.
                    newDateOfBirth = DateTime.SpecifyKind(derived.Date, DateTimeKind.Utc);
                }
            }
            else if (birthNumber.Length > 20)
            {
                errors.AddError("Rodné číslo je příliš dlouhé.");
            }

            entity.BirthNumber = birthNumber;
            entity.BirthNumberRequested = true;
        }
        else if (newDateOfBirth is not null && ApplicationFieldRules.DerivesDateOfBirth(modes, child.Nationality, child.BirthNumber))
        {
            errors.AddError(DateFromBirthNumberError);
            newDateOfBirth = null;
        }

        if (newDateOfBirth is { } dateOfBirth && dateOfBirth.Date != child.DateOfBirth?.Date)
        {
            var dobResult = dateOfBirthValidator.ValidateDateOfBirth(dateOfBirth);
            errors.Merge(dobResult);
            if (dobResult.IsValid)
            {
                errors.Merge(dateOfBirthValidator.ValidateAgeRange(dateOfBirth, camp.MinAge, camp.MaxAge, camp.StartDate));
            }

            entity.DateOfBirth = dateOfBirth;
        }

        if (modes.IsHidden(ApplicationFieldCatalog.ChildInsurance))
        {
            // Not asked for, see above.
        }
        else if (request.HealthInsuranceCompanyId is { } companyId)
        {
            if (companyId != child.HealthInsuranceCompanyId)
            {
                var company = await insurers.GetByIdAsync(companyId, cancellationToken);
                if (company is null)
                {
                    errors.AddError("Zadaná zdravotní pojišťovna nebyla nalezena.");
                }
                else if (!company.IsActive)
                {
                    errors.AddError("Zadaná zdravotní pojišťovna není aktivní.");
                }

                entity.HealthInsuranceCompanyId = companyId;
                entity.HealthInsuranceRequested = true;
            }
        }
        else if (!string.IsNullOrWhiteSpace(request.HealthInsuranceCompanyOther))
        {
            var other = request.HealthInsuranceCompanyOther.Trim();
            if (other.Length > 100)
            {
                errors.AddError("Název zdravotní pojišťovny může mít nejvýš 100 znaků.");
            }
            else if (child.HealthInsuranceCompanyId is not null || !string.Equals(other, child.HealthInsuranceCompanyOther?.Trim(), StringComparison.Ordinal))
            {
                entity.HealthInsuranceCompanyOther = other;
                entity.HealthInsuranceRequested = true;
            }
        }

        if (!errors.IsValid)
        {
            return (null, string.Join(" ", errors.Errors));
        }

        if (entity.FirstName is null && entity.LastName is null && entity.DateOfBirth is null && !entity.BirthNumberRequested && !entity.HealthInsuranceRequested)
        {
            return (null, NothingChangesError);
        }

        return (entity, null);
    }

    /// <summary>
    /// Writes the requested values into the child, except the fields the event hides, and returns what changed for the history; the birth number and the insurance company are reported
    /// without values.
    /// </summary>
    private static List<FieldChange> Apply(ApplicationChangeRequest request, ChildInfo child, ApplicationFieldModes modes, IReadOnlyDictionary<Guid, string> insurerNames)
    {
        var changes = new List<FieldChange>();
        if (request.FirstName is { } firstName)
        {
            changes.Add(new FieldChange(KeyFirstName, "Jméno dítěte", child.FirstName, firstName));
            child.FirstName = firstName;
        }

        if (request.LastName is { } lastName)
        {
            changes.Add(new FieldChange(KeyLastName, "Příjmení dítěte", child.LastName, lastName));
            child.LastName = lastName;
        }

        if (request.DateOfBirth is { } dateOfBirth && !modes.IsHidden(ApplicationFieldCatalog.ChildDateOfBirth))
        {
            changes.Add(new FieldChange(KeyDateOfBirth, "Datum narození", child.DateOfBirth?.ToString("d. M. yyyy"), dateOfBirth.ToString("d. M. yyyy")));
            child.DateOfBirth = dateOfBirth;
        }

        if (request.BirthNumberRequested && !modes.IsHidden(ApplicationFieldCatalog.ChildBirthNumber))
        {
            // Hidden: the history says only that the number changed. A request that lost its number (a row decided before) leaves the one on file.
            if (!string.IsNullOrWhiteSpace(request.BirthNumber))
            {
                changes.Add(new FieldChange(KeyBirthNumber, "Rodné číslo", child.BirthNumber, request.BirthNumber, HideValues: true));
                child.BirthNumber = request.BirthNumber;
            }
        }

        if (request.HealthInsuranceRequested && !modes.IsHidden(ApplicationFieldCatalog.ChildInsurance))
        {
            var before = InsurerName(child.HealthInsuranceCompanyId, child.HealthInsuranceCompanyOther, insurerNames);
            child.HealthInsuranceCompanyId = request.HealthInsuranceCompanyId;
            child.HealthInsuranceCompanyOther = request.HealthInsuranceCompanyId.HasValue ? null : request.HealthInsuranceCompanyOther;
            var after = InsurerName(child.HealthInsuranceCompanyId, child.HealthInsuranceCompanyOther, insurerNames);
            changes.Add(new FieldChange(KeyHealthInsurance, "Zdravotní pojišťovna", before, after, HideValues: true));
        }

        return changes;
    }

    /// <summary>What the request asks to correct; with <paramref name="modes"/> only what the event still asks for.</summary>
    private static IEnumerable<string> RequestedLabels(ApplicationChangeRequest request, ApplicationFieldModes? modes = null)
    {
        if (request.FirstName is not null)
        {
            yield return "jméno";
        }

        if (request.LastName is not null)
        {
            yield return "příjmení";
        }

        if (request.DateOfBirth is not null && modes?.IsHidden(ApplicationFieldCatalog.ChildDateOfBirth) != true)
        {
            yield return "datum narození";
        }

        if (request.BirthNumberRequested && modes?.IsHidden(ApplicationFieldCatalog.ChildBirthNumber) != true)
        {
            yield return "rodné číslo";
        }

        if (request.HealthInsuranceRequested && modes?.IsHidden(ApplicationFieldCatalog.ChildInsurance) != true)
        {
            yield return "zdravotní pojišťovna";
        }
    }

    // ---------------------------------------------------------------- loading, mapping, e-mails

    private async Task<(ApplicationChangeRequest? Request, CampApplication? Application, string? Error, int StatusCode)> LoadForOrganizerAsync(
        Guid requestId, Guid userId, bool isAdmin, CancellationToken cancellationToken)
    {
        var request = await requests.GetRequestByIdAsync(requestId, cancellationToken);
        if (request is null)
        {
            return (null, null, RequestNotFound, 404);
        }

        var access = ResourceAccess.ForApplicationAsOrganizer(request.Application, new Caller(userId, isAdmin, team), AccessIntent.Write, "Nemáte oprávnění rozhodovat o této žádosti.");
        if (access.IsDenied)
        {
            return (null, null, access.Error, access.StatusCode);
        }

        if (request.Status != ChangeRequestStatus.Pending)
        {
            return (null, null, DecidedError, 400);
        }

        return (request, request.Application, null, 200);
    }

    private static bool IsOrganizerOf(CampApplication application, Guid userId) => application.Camp?.Organizer?.UserId == userId;

    // A list of requests across the applications of an event or of all events never carries the birth number (D-144): the organizer reads it in the request of one application, where he decides.
    private async Task<PaginatedResponse<ChangeRequestResponse>> PageAsync(
        List<ApplicationChangeRequest> items, int total, int page, int pageSize, CancellationToken cancellationToken)
    {
        var ids = items.Select(i => i.ApplicationId).Distinct().ToList();
        var childrenById = (await children.GetByApplicationIdsAsync(ids, cancellationToken)).ToDictionary(c => c.ApplicationId);
        var names = await InsurerNamesAsync(cancellationToken);
        return new PaginatedResponse<ChangeRequestResponse>
        {
            Items = items.Select(r => Map(r, r.Application, childrenById.GetValueOrDefault(r.ApplicationId), names, seesBirthNumber: false)).ToList(),
            Page = page,
            PageSize = pageSize,
            TotalCount = total,
        };
    }

    private async Task<ChangeRequestResponse> MapOneAsync(
        ApplicationChangeRequest request, CampApplication application, ChildInfo? child, bool seesBirthNumber, CancellationToken cancellationToken) =>
        Map(request, application, child, await InsurerNamesAsync(cancellationToken), seesBirthNumber);

    private async Task<Dictionary<Guid, string>> InsurerNamesAsync(CancellationToken cancellationToken) =>
        (await insurers.GetAllAsync(includeInactive: true, cancellationToken)).ToDictionary(c => c.Id, c => c.Name);

    private static string? InsurerName(Guid? id, string? other, IReadOnlyDictionary<Guid, string> names) =>
        id is { } value ? names.GetValueOrDefault(value) : other;

    /// <summary>
    /// The request as it is given out. The birth number is shown (old and new) only to the organizer of the event while the request waits: he compares it with the document, and the
    /// application shows it to him anyway. To anybody else, and once the request is decided, it is hidden; the decided row does not hold it any more.
    /// </summary>
    private static ChangeRequestResponse Map(
        ApplicationChangeRequest request, CampApplication application, ChildInfo? child, IReadOnlyDictionary<Guid, string> names, bool seesBirthNumber)
    {
        var pending = request.Status == ChangeRequestStatus.Pending;
        var fields = new List<ChangeRequestFieldResponse>();
        if (request.FirstName is not null)
        {
            fields.Add(new ChangeRequestFieldResponse { Key = KeyFirstName, Label = "Jméno", CurrentValue = pending ? child?.FirstName : null, RequestedValue = request.FirstName });
        }

        if (request.LastName is not null)
        {
            fields.Add(new ChangeRequestFieldResponse { Key = KeyLastName, Label = "Příjmení", CurrentValue = pending ? child?.LastName : null, RequestedValue = request.LastName });
        }

        if (request.DateOfBirth is { } dateOfBirth)
        {
            fields.Add(new ChangeRequestFieldResponse
            {
                Key = KeyDateOfBirth, Label = "Datum narození",
                CurrentValue = pending ? child?.DateOfBirth?.ToString("d. M. yyyy") : null, RequestedValue = dateOfBirth.ToString("d. M. yyyy"),
            });
        }

        if (request.BirthNumberRequested)
        {
            var show = pending && seesBirthNumber;
            fields.Add(new ChangeRequestFieldResponse
            {
                Key = KeyBirthNumber, Label = "Rodné číslo",
                CurrentValue = show ? child?.BirthNumber : null, RequestedValue = show ? request.BirthNumber : null, ValuesHidden = !show,
            });
        }

        if (request.HealthInsuranceRequested)
        {
            fields.Add(new ChangeRequestFieldResponse
            {
                Key = KeyHealthInsurance, Label = "Zdravotní pojišťovna",
                CurrentValue = pending && child is not null ? InsurerName(child.HealthInsuranceCompanyId, child.HealthInsuranceCompanyOther, names) : null,
                RequestedValue = InsurerName(request.HealthInsuranceCompanyId, request.HealthInsuranceCompanyOther, names),
            });
        }

        return new ChangeRequestResponse
        {
            Id = request.Id,
            ApplicationId = request.ApplicationId,
            CampId = application.CampId,
            CampName = application.Camp?.Name ?? string.Empty,
            ChildName = child is null ? null : $"{child.FirstName} {child.LastName}".Trim(),
            Status = request.Status,
            Note = request.Note,
            CreatedAt = request.CreatedAt,
            DecidedAt = request.DecidedAt,
            DecisionNote = request.DecisionNote,
            Fields = fields,
        };
    }

    // The e-mail names the fields, never a value (the birth number least of all): the parent sees the values in the application.
    private string ApprovedText(CampApplication application, ChildInfo? child, IReadOnlyList<string> corrected) =>
        $"Dobrý den,\n\npořadatel schválil vaši žádost o opravu údajů dítěte{ChildSuffix(child)} v přihlášce na {application.Camp.Name}. " +
        $"Opraveno: {string.Join(", ", corrected)}. Údaje v přihlášce jsou už nové.\n\n" +
        $"Přihláška: {renderer.BuildParentApplicationUrl(application.Id)}";

    private string RejectedText(CampApplication application, ChildInfo? child, ApplicationChangeRequest request) =>
        $"Dobrý den,\n\npořadatel zamítl vaši žádost o opravu údajů dítěte{ChildSuffix(child)} v přihlášce na {application.Camp.Name} " +
        $"({string.Join(", ", RequestedLabels(request))}). Údaje v přihlášce zůstaly beze změny." +
        (string.IsNullOrWhiteSpace(request.DecisionNote) ? string.Empty : $"\n\nPoznámka pořadatele: {request.DecisionNote}") +
        $"\n\nPokud je v přihlášce něco špatně, napište pořadateli odpovědí na tento e-mail.\n\nPřihláška: {renderer.BuildParentApplicationUrl(application.Id)}";

    private static string ChildSuffix(ChildInfo? child) => child is null ? string.Empty : $" {child.FirstName} {child.LastName}".TrimEnd();
}
