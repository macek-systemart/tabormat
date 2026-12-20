using Tabormat.Shared.DTOs;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.Enums;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Application.Services;

public class GuardianService : IGuardianService
{
    private readonly TeamAccess? _team;
    private readonly IApplicationRepository _applicationRepository;
    private readonly IPrimaryGuardianRepository _primaryGuardianRepository;
    private readonly ISecondaryGuardianRepository _secondaryGuardianRepository;
    private readonly ITextFieldValidator _textFieldValidator;
    private readonly IContactValidator _contactValidator;
    private readonly IApplicationChangeLogService _changeLog;
    private readonly TimeProvider _timeProvider;

    public GuardianService(
        IApplicationRepository applicationRepository,
        IPrimaryGuardianRepository primaryGuardianRepository,
        ISecondaryGuardianRepository secondaryGuardianRepository,
        ITextFieldValidator textFieldValidator,
        IContactValidator contactValidator,
        IApplicationChangeLogService changeLog,
        TimeProvider timeProvider,
        TeamAccess? team = null)
    {
        _team = team;
        _applicationRepository = applicationRepository;
        _primaryGuardianRepository = primaryGuardianRepository;
        _secondaryGuardianRepository = secondaryGuardianRepository;
        _textFieldValidator = textFieldValidator;
        _contactValidator = contactValidator;
        _changeLog = changeLog;
        _timeProvider = timeProvider;
    }

    public async Task<(UpsertGuardiansResponse? Response, string? Error, int StatusCode)> UpsertGuardiansAsync(
        Guid applicationId,
        Guid parentUserId,
        string parentUserEmail,
        UpsertGuardiansRequest request,
        bool isAdmin = false,
        CancellationToken cancellationToken = default)
    {
        // Load application
        var application = await _applicationRepository.GetByIdWithCampAsync(applicationId, cancellationToken);
        if (application is null)
        {
            return (null, "Přihláška nenalezena.", 404);
        }

        // Ownership check - parent must own the application
        var access = ResourceAccess.ForApplicationWrite(application, new Caller(parentUserId, isAdmin), "Nemáte oprávnění upravovat tuto přihlášku.");
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        // A draft and a completion the organizer asked for are the parent's whole; a sent application is open to the contacts of the guardians until the deadline of the event (D-143).
        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        var editMode = ParentEditWindow.ModeOf(application, application.Camp, nowUtc);
        if (editMode == ApplicationEditMode.Closed)
        {
            return (null, ParentEditWindow.ClosedReason(application, application.Camp, nowUtc), 400);
        }

        // A field the event hides: what the request carries in it is ignored without an error, and what the application holds from the time the field was asked for stays.
        var modes = application.FieldModes();
        var takesPrimary = modes.HasPrimaryGuardian;
        var takesSecondary = !modes.IsHidden(ApplicationFieldCatalog.SecondaryGuardian);
        var primaryGuardian = await _primaryGuardianRepository.GetByApplicationIdAsync(applicationId, cancellationToken);
        var secondaryGuardian = await _secondaryGuardianRepository.GetByApplicationIdAsync(applicationId, cancellationToken);

        if (takesPrimary && request.PrimaryGuardian is null && editMode != ApplicationEditMode.AfterSubmit && modes.IsRequired(ApplicationFieldCatalog.PrimaryGuardian))
        {
            return (null, "Primární zákonný zástupce je povinný.", 400);
        }

        var validationResult = new Models.ValidationResult();
        var primary = PrimaryValues(modes, request.PrimaryGuardian, primaryGuardian);
        if (takesPrimary && request.PrimaryGuardian is { } sentPrimary)
        {
            ValidateNames(validationResult, modes.IsHidden(ApplicationFieldCatalog.PrimaryGuardianName) ? null : primary, "PrimaryGuardian");

            // Where the guardian is optional, a blank e-mail of an empty guardian is no mistake: it is the one of the account anyway
            if (modes.IsRequired(ApplicationFieldCatalog.PrimaryGuardian) || !string.IsNullOrWhiteSpace(sentPrimary.Email))
            {
                validationResult.Merge(_contactValidator.ValidateEmail(sentPrimary.Email));
            }

            // The first guardian is the parent who applies: his e-mail is the one of the account
            if (!string.IsNullOrWhiteSpace(sentPrimary.Email) &&
                !string.Equals(sentPrimary.Email.Trim(), parentUserEmail.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                validationResult.AddError("E-mail primárního zákonného zástupce musí odpovídat e-mailu přihlášeného uživatele.");
            }

            if (!modes.IsHidden(ApplicationFieldCatalog.PrimaryGuardianPhone))
            {
                validationResult.Merge(_contactValidator.ValidatePhone(sentPrimary.Phone));
            }

            if (!modes.IsHidden(ApplicationFieldCatalog.PrimaryGuardianAddress) && primary.Address?.Length > 200)
            {
                validationResult.AddError("Pole 'PrimaryGuardian.Address' může mít maximálně 200 znaků.");
            }
        }

        // The second guardian may come in part: what is filled in is checked, the rest only when the event requires it
        var secondary = SecondaryValues(modes, request.SecondaryGuardian, secondaryGuardian);
        if (takesSecondary && request.SecondaryGuardian is not null)
        {
            ValidateNames(validationResult, secondary, "SecondaryGuardian");
            if (!modes.IsHidden(ApplicationFieldCatalog.SecondaryGuardianEmail) && !string.IsNullOrWhiteSpace(secondary.Email))
            {
                validationResult.Merge(_contactValidator.ValidateEmail(secondary.Email));
            }

            if (!modes.IsHidden(ApplicationFieldCatalog.SecondaryGuardianPhone) && !string.IsNullOrWhiteSpace(secondary.Phone))
            {
                validationResult.Merge(_contactValidator.ValidatePhone(secondary.Phone));
            }

            if (!modes.IsHidden(ApplicationFieldCatalog.SecondaryGuardianAddress) && secondary.Address?.Length > 200)
            {
                validationResult.AddError("Pole 'SecondaryGuardian.Address' může mít maximálně 200 znaků.");
            }
        }

        // What the event requires. In a sent application only what the parent would empty is refused: a setting the organizer changed after the sending is asked for at a completion, not here.
        var missing = ApplicationFieldRules.MissingOfPrimaryGuardian(modes, primary).Concat(ApplicationFieldRules.MissingOfSecondaryGuardian(modes, secondary));
        if (editMode == ApplicationEditMode.AfterSubmit)
        {
            missing = missing
                .Except(ApplicationFieldRules.MissingOfPrimaryGuardian(modes, ApplicationContact.ValuesOf(primaryGuardian)))
                .Except(ApplicationFieldRules.MissingOfSecondaryGuardian(modes, ApplicationContact.ValuesOf(secondaryGuardian)));
        }

        foreach (var key in missing)
        {
            validationResult.AddError(ApplicationFieldRules.MissingMessage(key));
        }

        if (!validationResult.IsValid)
        {
            return (null, string.Join(" ", validationResult.Errors), 400);
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        // What the history says changed (a sent application only): the values before, read before they are overwritten.
        var guardianChanges = new List<FieldChange>();

        // A guardian the parent left empty makes no row; the e-mail of the account is known without it.
        if (takesPrimary && (primaryGuardian is not null || ApplicationFieldRules.IsPrimaryGuardianFilled(modes, primary)))
        {
            if (primaryGuardian is null)
            {
                primaryGuardian = new PrimaryGuardian
                {
                    Id = Guid.NewGuid(),
                    ApplicationId = applicationId,
                    CreatedAt = now
                };
                await _primaryGuardianRepository.AddAsync(primaryGuardian, cancellationToken);
            }

            if (application.SubmittedAt is not null)
            {
                guardianChanges.AddRange(PrimaryChanges(primaryGuardian, primary));
            }

            primaryGuardian.FirstName = primary.FirstName ?? string.Empty;
            primaryGuardian.LastName = primary.LastName ?? string.Empty;
            primaryGuardian.Relationship = primary.Relationship;
            primaryGuardian.Email = (FieldChange.Normalize(request.PrimaryGuardian?.Email) ?? parentUserEmail).Trim();
            primaryGuardian.Phone = primary.Phone ?? string.Empty;
            primaryGuardian.Address = primary.Address;
            primaryGuardian.UpdatedAt = now;
        }

        if (takesSecondary)
        {
            if (secondaryGuardian is null)
            {
                secondaryGuardian = new SecondaryGuardian
                {
                    Id = Guid.NewGuid(),
                    ApplicationId = applicationId,
                    CreatedAt = now
                };
                await _secondaryGuardianRepository.AddAsync(secondaryGuardian, cancellationToken);
            }

            if (application.SubmittedAt is not null)
            {
                guardianChanges.AddRange(SecondaryChanges(secondaryGuardian, secondary));
            }

            secondaryGuardian.FirstName = secondary.FirstName;
            secondaryGuardian.LastName = secondary.LastName;
            secondaryGuardian.Relationship = secondary.Relationship;
            secondaryGuardian.Email = secondary.Email;
            secondaryGuardian.Phone = secondary.Phone;
            secondaryGuardian.Address = secondary.Address;
            secondaryGuardian.UpdatedAt = now;
        }

        var batch = await _changeLog.RecordAsync(application, parentUserId, ChangeActor.Parent, guardianChanges, cancellationToken: cancellationToken);
        await _primaryGuardianRepository.SaveChangesAsync(cancellationToken);
        await _changeLog.NotifyAsync(application, batch, cancellationToken);

        return (new UpsertGuardiansResponse { PrimaryGuardian = Map(primaryGuardian), SecondaryGuardian = Map(secondaryGuardian) }, null, 200);
    }

    // The guardian as it will be stored: what the request says in the fields the event asks for, what is on file in the hidden ones.
    private static GuardianFieldValues PrimaryValues(ApplicationFieldModes modes, PrimaryGuardianRequest? request, PrimaryGuardian? stored)
    {
        var hidesName = modes.IsHidden(ApplicationFieldCatalog.PrimaryGuardianName);
        return new GuardianFieldValues(
            hidesName ? stored?.FirstName : request?.FirstName?.Trim(),
            hidesName ? stored?.LastName : request?.LastName?.Trim(),
            modes.IsHidden(ApplicationFieldCatalog.PrimaryGuardianRelationship) ? stored?.Relationship : request?.Relationship,
            modes.IsHidden(ApplicationFieldCatalog.PrimaryGuardianPhone) ? stored?.Phone : request?.Phone?.Trim(),
            Email: null,
            modes.IsHidden(ApplicationFieldCatalog.PrimaryGuardianAddress) ? stored?.Address : request?.Address?.Trim());
    }

    // No second guardian in the request removes the one on file as a whole, also the fields that are hidden now.
    private static GuardianFieldValues SecondaryValues(ApplicationFieldModes modes, SecondaryGuardianRequest? request, SecondaryGuardian? stored) =>
        request is null
            ? new GuardianFieldValues(null, null, null, null, null, null)
            : new GuardianFieldValues(
                FieldChange.Normalize(request.FirstName),
                FieldChange.Normalize(request.LastName),
                request.Relationship,
                modes.IsHidden(ApplicationFieldCatalog.SecondaryGuardianPhone) ? stored?.Phone : request.Phone?.Trim(),
                modes.IsHidden(ApplicationFieldCatalog.SecondaryGuardianEmail) ? stored?.Email : request.Email?.Trim(),
                modes.IsHidden(ApplicationFieldCatalog.SecondaryGuardianAddress) ? stored?.Address : request.Address?.Trim());

    private void ValidateNames(Models.ValidationResult validationResult, GuardianFieldValues? guardian, string prefix)
    {
        if (!string.IsNullOrEmpty(guardian?.FirstName))
        {
            validationResult.Merge(_textFieldValidator.ValidateLength(guardian.FirstName, 2, 50, $"{prefix}.FirstName"));
        }

        if (!string.IsNullOrEmpty(guardian?.LastName))
        {
            validationResult.Merge(_textFieldValidator.ValidateLength(guardian.LastName, 2, 50, $"{prefix}.LastName"));
        }
    }

    private static PrimaryGuardianResponse? Map(PrimaryGuardian? guardian) => guardian is null ? null : new PrimaryGuardianResponse
    {
        Id = guardian.Id,
        ApplicationId = guardian.ApplicationId,
        FirstName = guardian.FirstName,
        LastName = guardian.LastName,
        Relationship = guardian.Relationship,
        Email = guardian.Email,
        Phone = guardian.Phone,
        Address = guardian.Address,
        UpdatedAt = guardian.UpdatedAt
    };

    private static SecondaryGuardianResponse? Map(SecondaryGuardian? guardian) => guardian is null ? null : new SecondaryGuardianResponse
    {
        Id = guardian.Id,
        ApplicationId = guardian.ApplicationId,
        FirstName = guardian.FirstName,
        LastName = guardian.LastName,
        Relationship = guardian.Relationship,
        Email = guardian.Email,
        Phone = guardian.Phone,
        Address = guardian.Address,
        UpdatedAt = guardian.UpdatedAt
    };

    private static IEnumerable<FieldChange> PrimaryChanges(PrimaryGuardian current, GuardianFieldValues guardian)
    {
        yield return new FieldChange("guardian.primary.firstName", "Jméno zástupce", current.FirstName, guardian.FirstName);
        yield return new FieldChange("guardian.primary.lastName", "Příjmení zástupce", current.LastName, guardian.LastName);
        yield return new FieldChange("guardian.primary.relationship", "Vztah zástupce k dítěti", CzechLabels.ForRelationship(current.Relationship), CzechLabels.ForRelationship(guardian.Relationship));
        yield return new FieldChange("guardian.primary.phone", "Telefon zástupce", current.Phone, guardian.Phone);
        yield return new FieldChange("guardian.primary.address", "Adresa zástupce", current.Address, guardian.Address);
    }

    // No second guardian sent clears the one on file, so every field of the second guardian goes to nothing.
    private static IEnumerable<FieldChange> SecondaryChanges(SecondaryGuardian current, GuardianFieldValues guardian)
    {
        yield return new FieldChange("guardian.secondary.firstName", "Jméno druhého zástupce", current.FirstName, guardian.FirstName);
        yield return new FieldChange("guardian.secondary.lastName", "Příjmení druhého zástupce", current.LastName, guardian.LastName);
        yield return new FieldChange("guardian.secondary.relationship", "Vztah druhého zástupce k dítěti", CzechLabels.ForRelationship(current.Relationship), CzechLabels.ForRelationship(guardian.Relationship));
        yield return new FieldChange("guardian.secondary.email", "E-mail druhého zástupce", current.Email, guardian.Email);
        yield return new FieldChange("guardian.secondary.phone", "Telefon druhého zástupce", current.Phone, guardian.Phone);
        yield return new FieldChange("guardian.secondary.address", "Adresa druhého zástupce", current.Address, guardian.Address);
    }

    public async Task<(GetGuardiansResponse? Response, string? Error, int StatusCode)> GetGuardiansAsync(
        Guid applicationId,
        Guid userId,
        string userRole,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        // Load application with camp and organizer for authorization
        var application = await _applicationRepository.GetByIdWithCampAndOrganizerAsync(applicationId, cancellationToken);
        if (application is null)
        {
            return (null, "Přihláška nenalezena.", 404);
        }

        // Authorization check: parent owner, organizer owner, or admin
        // Neodeslaný draft vidí jen rodič (a admin); pořadateli neexistuje
        var access = ResourceAccess.ForApplicationRead(application, new Caller(userId, isAdmin, _team), "Nemáte oprávnění zobrazit tuto přihlášku.");
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        // Load guardians
        var primaryGuardian = await _primaryGuardianRepository.GetByApplicationIdAsync(applicationId, cancellationToken);
        var secondaryGuardian = await _secondaryGuardianRepository.GetByApplicationIdAsync(applicationId, cancellationToken);

        // Null for a guardian that is not filled in yet (or that the event does not ask for)
        return (new GetGuardiansResponse
        {
            PrimaryGuardian = Map(primaryGuardian),
            SecondaryGuardian = Map(secondaryGuardian),
            ContactEmail = ApplicationContact.EmailOf(primaryGuardian, application)
        }, null, 200);
    }
}
