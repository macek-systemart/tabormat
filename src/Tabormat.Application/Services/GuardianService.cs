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
        TimeProvider timeProvider)
    {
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
        if (ParentEditWindow.ModeOf(application, application.Camp, nowUtc) == ApplicationEditMode.Closed)
        {
            return (null, ParentEditWindow.ClosedReason(application, application.Camp, nowUtc), 400);
        }

        // Validate primary guardian is provided
        if (request.PrimaryGuardian is null)
        {
            return (null, "Primární zákonný zástupce je povinný.", 400);
        }

        // Validate primary guardian fields
        var validationResult = new Models.ValidationResult();

        // Trim and validate PrimaryGuardian.FirstName
        var primaryFirstName = _textFieldValidator.Trim(request.PrimaryGuardian.FirstName);
        validationResult.Merge(_textFieldValidator.ValidateRequired(primaryFirstName, "PrimaryGuardian.FirstName"));
        validationResult.Merge(_textFieldValidator.ValidateLength(primaryFirstName, 2, 50, "PrimaryGuardian.FirstName"));

        // Trim and validate PrimaryGuardian.LastName
        var primaryLastName = _textFieldValidator.Trim(request.PrimaryGuardian.LastName);
        validationResult.Merge(_textFieldValidator.ValidateRequired(primaryLastName, "PrimaryGuardian.LastName"));
        validationResult.Merge(_textFieldValidator.ValidateLength(primaryLastName, 2, 50, "PrimaryGuardian.LastName"));

        // Validate PrimaryGuardian.Email
        validationResult.Merge(_contactValidator.ValidateEmail(request.PrimaryGuardian.Email));

        // Validate PrimaryGuardian.Email matches authenticated user's email
        if (!string.IsNullOrWhiteSpace(request.PrimaryGuardian.Email) &&
            !string.Equals(request.PrimaryGuardian.Email.Trim(), parentUserEmail.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            validationResult.AddError("E-mail primárního zákonného zástupce musí odpovídat e-mailu přihlášeného uživatele.");
        }

        // Validate PrimaryGuardian.Phone
        validationResult.Merge(_contactValidator.ValidatePhone(request.PrimaryGuardian.Phone));

        // Validate PrimaryGuardian.Address length
        if (request.PrimaryGuardian.Address != null && request.PrimaryGuardian.Address.Trim().Length > 200)
        {
            validationResult.AddError("Pole 'PrimaryGuardian.Address' může mít maximálně 200 znaků.");
        }

        // Validate secondary guardian fields (if provided and not empty)
        var secondaryFirstName = (string?)null;
        var secondaryLastName = (string?)null;
        if (request.SecondaryGuardian is not null)
        {
            // Trim and validate SecondaryGuardian.FirstName (optional, but if provided must be 2-50)
            if (!string.IsNullOrWhiteSpace(request.SecondaryGuardian.FirstName))
            {
                secondaryFirstName = _textFieldValidator.Trim(request.SecondaryGuardian.FirstName);
                validationResult.Merge(_textFieldValidator.ValidateLength(secondaryFirstName, 2, 50, "SecondaryGuardian.FirstName"));
            }

            // Trim and validate SecondaryGuardian.LastName (optional, but if provided must be 2-50)
            if (!string.IsNullOrWhiteSpace(request.SecondaryGuardian.LastName))
            {
                secondaryLastName = _textFieldValidator.Trim(request.SecondaryGuardian.LastName);
                validationResult.Merge(_textFieldValidator.ValidateLength(secondaryLastName, 2, 50, "SecondaryGuardian.LastName"));
            }

            // Validate SecondaryGuardian.Email (optional, but if provided must be valid)
            if (!string.IsNullOrWhiteSpace(request.SecondaryGuardian.Email))
            {
                validationResult.Merge(_contactValidator.ValidateEmail(request.SecondaryGuardian.Email));
            }

            // Validate SecondaryGuardian.Phone (optional, but if provided must be valid)
            if (!string.IsNullOrWhiteSpace(request.SecondaryGuardian.Phone))
            {
                validationResult.Merge(_contactValidator.ValidatePhone(request.SecondaryGuardian.Phone));
            }
        }

        if (!validationResult.IsValid)
        {
            return (null, string.Join(" ", validationResult.Errors), 400);
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;

        // Get or create PrimaryGuardian
        var primaryGuardian = await _primaryGuardianRepository.GetByApplicationIdAsync(applicationId, cancellationToken);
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

        // What the history says changed (a sent application only): the values before, read before they are overwritten.
        var guardianChanges = new List<FieldChange>();
        if (application.SubmittedAt is not null)
        {
            guardianChanges.AddRange(PrimaryChanges(primaryGuardian, primaryFirstName!, primaryLastName!, request.PrimaryGuardian));
        }

        // Update primary guardian fields
        primaryGuardian.FirstName = primaryFirstName!;
        primaryGuardian.LastName = primaryLastName!;
        primaryGuardian.Relationship = request.PrimaryGuardian.Relationship;
        primaryGuardian.Email = request.PrimaryGuardian.Email.Trim();
        primaryGuardian.Phone = request.PrimaryGuardian.Phone.Trim();
        primaryGuardian.Address = request.PrimaryGuardian.Address?.Trim();
        primaryGuardian.UpdatedAt = now;

        // Get or create SecondaryGuardian
        var secondaryGuardian = await _secondaryGuardianRepository.GetByApplicationIdAsync(applicationId, cancellationToken);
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
            guardianChanges.AddRange(SecondaryChanges(secondaryGuardian, request.SecondaryGuardian, secondaryFirstName, secondaryLastName));
        }

        // Update secondary guardian fields
        if (request.SecondaryGuardian is not null)
        {
            secondaryGuardian.FirstName = secondaryFirstName;
            secondaryGuardian.LastName = secondaryLastName;
            secondaryGuardian.Relationship = request.SecondaryGuardian.Relationship;
            secondaryGuardian.Email = request.SecondaryGuardian.Email?.Trim();
            secondaryGuardian.Phone = request.SecondaryGuardian.Phone?.Trim();
        }
        else
        {
            // Clear secondary guardian data if not provided
            secondaryGuardian.FirstName = null;
            secondaryGuardian.LastName = null;
            secondaryGuardian.Relationship = null;
            secondaryGuardian.Email = null;
            secondaryGuardian.Phone = null;
        }
        secondaryGuardian.UpdatedAt = now;

        var batch = await _changeLog.RecordAsync(application, parentUserId, ChangeActor.Parent, guardianChanges, cancellationToken: cancellationToken);
        await _primaryGuardianRepository.SaveChangesAsync(cancellationToken);
        await _changeLog.NotifyAsync(application, batch, cancellationToken);

        // Build response
        var response = new UpsertGuardiansResponse
        {
            PrimaryGuardian = new PrimaryGuardianResponse
            {
                Id = primaryGuardian.Id,
                ApplicationId = primaryGuardian.ApplicationId,
                FirstName = primaryGuardian.FirstName,
                LastName = primaryGuardian.LastName,
                Relationship = primaryGuardian.Relationship,
                Email = primaryGuardian.Email,
                Phone = primaryGuardian.Phone,
                Address = primaryGuardian.Address,
                UpdatedAt = primaryGuardian.UpdatedAt
            },
            SecondaryGuardian = new SecondaryGuardianResponse
            {
                Id = secondaryGuardian.Id,
                ApplicationId = secondaryGuardian.ApplicationId,
                FirstName = secondaryGuardian.FirstName,
                LastName = secondaryGuardian.LastName,
                Relationship = secondaryGuardian.Relationship,
                Email = secondaryGuardian.Email,
                Phone = secondaryGuardian.Phone,
                UpdatedAt = secondaryGuardian.UpdatedAt
            }
        };

        return (response, null, 200);
    }

    private static IEnumerable<FieldChange> PrimaryChanges(PrimaryGuardian current, string firstName, string lastName, PrimaryGuardianRequest request)
    {
        yield return new FieldChange("guardian.primary.firstName", "Jméno zástupce", current.FirstName, firstName);
        yield return new FieldChange("guardian.primary.lastName", "Příjmení zástupce", current.LastName, lastName);
        yield return new FieldChange("guardian.primary.relationship", "Vztah zástupce k dítěti", CzechLabels.ForRelationship(current.Relationship), CzechLabels.ForRelationship(request.Relationship));
        yield return new FieldChange("guardian.primary.phone", "Telefon zástupce", current.Phone, request.Phone);
        yield return new FieldChange("guardian.primary.address", "Adresa zástupce", current.Address, request.Address);
    }

    private static IEnumerable<FieldChange> SecondaryChanges(SecondaryGuardian current, SecondaryGuardianRequest? request, string? firstName, string? lastName)
    {
        // No second guardian sent clears the one on file (the service does the same), so every field of the second guardian goes to nothing.
        yield return new FieldChange("guardian.secondary.firstName", "Jméno druhého zástupce", current.FirstName, request is null ? null : firstName);
        yield return new FieldChange("guardian.secondary.lastName", "Příjmení druhého zástupce", current.LastName, request is null ? null : lastName);
        yield return new FieldChange("guardian.secondary.relationship", "Vztah druhého zástupce k dítěti", CzechLabels.ForRelationship(current.Relationship), CzechLabels.ForRelationship(request?.Relationship));
        yield return new FieldChange("guardian.secondary.email", "E-mail druhého zástupce", current.Email, request?.Email);
        yield return new FieldChange("guardian.secondary.phone", "Telefon druhého zástupce", current.Phone, request?.Phone);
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
        var access = ResourceAccess.ForApplicationRead(application, new Caller(userId, isAdmin), "Nemáte oprávnění zobrazit tuto přihlášku.");
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        // Load guardians
        var primaryGuardian = await _primaryGuardianRepository.GetByApplicationIdAsync(applicationId, cancellationToken);
        var secondaryGuardian = await _secondaryGuardianRepository.GetByApplicationIdAsync(applicationId, cancellationToken);

        // Build response - return 200 with null values if no guardians set yet
        var response = new GetGuardiansResponse
        {
            PrimaryGuardian = primaryGuardian is not null
                ? new PrimaryGuardianResponse
                {
                    Id = primaryGuardian.Id,
                    ApplicationId = primaryGuardian.ApplicationId,
                    FirstName = primaryGuardian.FirstName,
                    LastName = primaryGuardian.LastName,
                    Relationship = primaryGuardian.Relationship,
                    Email = primaryGuardian.Email,
                    Phone = primaryGuardian.Phone,
                    Address = primaryGuardian.Address,
                    UpdatedAt = primaryGuardian.UpdatedAt
                }
                : null,
            SecondaryGuardian = secondaryGuardian is not null
                ? new SecondaryGuardianResponse
                {
                    Id = secondaryGuardian.Id,
                    ApplicationId = secondaryGuardian.ApplicationId,
                    FirstName = secondaryGuardian.FirstName,
                    LastName = secondaryGuardian.LastName,
                    Relationship = secondaryGuardian.Relationship,
                    Email = secondaryGuardian.Email,
                    Phone = secondaryGuardian.Phone,
                    UpdatedAt = secondaryGuardian.UpdatedAt
                }
                : null
        };

        return (response, null, 200);
    }
}
