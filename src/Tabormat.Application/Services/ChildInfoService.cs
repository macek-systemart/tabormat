using Tabormat.Shared.DTOs;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.Enums;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Application.Services;

public class ChildInfoService : IChildInfoService
{
    private readonly TeamAccess? _team;
    private readonly IApplicationRepository _applicationRepository;
    private readonly IChildInfoRepository _childInfoRepository;
    private readonly IHealthInsuranceCompanyRepository _healthInsuranceCompanyRepository;
    private readonly ITextFieldValidator _textFieldValidator;
    private readonly IDateOfBirthValidator _dateOfBirthValidator;
    private readonly IBirthNumberValidator _birthNumberValidator;
    private readonly IApplicationChangeLogService _changeLog;
    private readonly IChildProfileService _profiles;
    private readonly TimeProvider _timeProvider;

    public ChildInfoService(
        IApplicationRepository applicationRepository,
        IChildInfoRepository childInfoRepository,
        IHealthInsuranceCompanyRepository healthInsuranceCompanyRepository,
        ITextFieldValidator textFieldValidator,
        IDateOfBirthValidator dateOfBirthValidator,
        IBirthNumberValidator birthNumberValidator,
        IApplicationChangeLogService changeLog,
        IChildProfileService profiles,
        TimeProvider timeProvider,
        TeamAccess? team = null)
    {
        _team = team;
        _applicationRepository = applicationRepository;
        _childInfoRepository = childInfoRepository;
        _healthInsuranceCompanyRepository = healthInsuranceCompanyRepository;
        _textFieldValidator = textFieldValidator;
        _dateOfBirthValidator = dateOfBirthValidator;
        _birthNumberValidator = birthNumberValidator;
        _changeLog = changeLog;
        _profiles = profiles;
        _timeProvider = timeProvider;
    }

    public async Task<(UpsertChildInfoResponse? Response, string? Error, int StatusCode)> UpsertChildInfoAsync(
        Guid applicationId,
        Guid parentUserId,
        UpsertChildInfoRequest request,
        bool isAdmin = false,
        CancellationToken cancellationToken = default)
    {
        // Load application with camp
        var application = await _applicationRepository.GetByIdWithCampAsync(applicationId, cancellationToken);
        if (application is null)
        {
            return (null, "Přihláška nenalezena.", 404);
        }

        var access = ResourceAccess.ForApplicationWrite(application, new Caller(parentUserId, isAdmin), "Nemáte oprávnění upravovat tuto přihlášku.");
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        // The core of the child is the parent's own only in a draft and in a completion the organizer asked for; after sending it changes by a request the organizer approves (D-143, D-144).
        if (CoreRefusal(application) is { } refusal)
        {
            return (null, refusal, 400);
        }

        // Validate fields
        var validationResult = new Models.ValidationResult();

        // Trim and validate FirstName
        var firstName = _textFieldValidator.Trim(request.FirstName);
        validationResult.Merge(_textFieldValidator.ValidateRequired(firstName, "FirstName"));
        validationResult.Merge(_textFieldValidator.ValidateLength(firstName, 2, 50, "FirstName"));

        // Trim and validate LastName
        var lastName = _textFieldValidator.Trim(request.LastName);
        validationResult.Merge(_textFieldValidator.ValidateRequired(lastName, "LastName"));
        validationResult.Merge(_textFieldValidator.ValidateLength(lastName, 2, 50, "LastName"));

        // A field the event hides: what the request carries in it is ignored without an error, and what the application holds from the time the field was asked for stays.
        var modes = application.FieldModes();
        var childInfo = await _childInfoRepository.GetByApplicationIdAsync(applicationId, cancellationToken);

        // Nationality (ISO 3166-1 alpha-2); a child nobody asked about is Czech, and so is one whose request leaves it out
        var nationality = modes.IsHidden(ApplicationFieldCatalog.ChildNationality)
            ? childInfo?.Nationality ?? ApplicationFieldRules.DefaultNationality
            : request.Nationality?.Trim().ToUpperInvariant() ?? ApplicationFieldRules.DefaultNationality;
        if (nationality.Length == 0)
        {
            if (!modes.IsRequired(ApplicationFieldCatalog.ChildNationality))
            {
                nationality = ApplicationFieldRules.DefaultNationality;
            }
        }
        else if (nationality.Length != 2 || !nationality.All(char.IsLetter))
        {
            validationResult.AddError("Státní občanství musí být platný ISO 3166-1 alpha-2 kód (např. CZ, SK, DE).");
        }

        // Stejné pravidlo jako průvodce přihláškou (TASK-021): povinné a validované RČ i výpočet data narození jen pro
        // českou národnost; ostatní (včetně SK) mají RČ nepovinné, bez kontroly formátu, a datum narození zadávají ručně.
        var birthNumber = modes.IsHidden(ApplicationFieldCatalog.ChildBirthNumber) ? childInfo?.BirthNumber : request.BirthNumber?.Trim();
        var derivesDateOfBirth = ApplicationFieldRules.DerivesDateOfBirth(modes, nationality, birthNumber);
        if (derivesDateOfBirth)
        {
            validationResult.Merge(_birthNumberValidator.ValidateBirthNumber(birthNumber!));
        }
        else if (birthNumber?.Length > 20)
        {
            validationResult.AddError("Rodné číslo je příliš dlouhé.");
        }

        DateTime? dateOfBirth;
        if (modes.IsHidden(ApplicationFieldCatalog.ChildDateOfBirth))
        {
            dateOfBirth = childInfo?.DateOfBirth;
        }
        else
        {
            dateOfBirth = derivesDateOfBirth ? _birthNumberValidator.ExtractDateOfBirth(birthNumber!) ?? request.DateOfBirth : request.DateOfBirth;
            ValidateDateOfBirth(validationResult, dateOfBirth, application.Camp);
        }

        // HealthInsuranceCompany: one of the list, or a text of its own
        var insuranceId = request.HealthInsuranceCompanyId;
        var insuranceOther = insuranceId.HasValue ? null : request.HealthInsuranceCompanyOther?.Trim();
        if (modes.IsHidden(ApplicationFieldCatalog.ChildInsurance))
        {
            insuranceId = childInfo?.HealthInsuranceCompanyId;
            insuranceOther = childInfo?.HealthInsuranceCompanyOther;
        }
        else if (insuranceId.HasValue)
        {
            var company = await _healthInsuranceCompanyRepository.GetByIdAsync(insuranceId.Value, cancellationToken);
            if (company is null)
            {
                validationResult.AddError("Zadaná zdravotní pojišťovna nebyla nalezena.");
            }
            else if (!company.IsActive)
            {
                validationResult.AddError("Zadaná zdravotní pojišťovna není aktivní.");
            }
        }
        else if (insuranceOther?.Length > 100)
        {
            validationResult.AddError("Pole 'HealthInsuranceCompanyOther' může mít maximálně 100 znaků.");
        }

        // Validate HealthRestrictions length
        var healthRestrictions = modes.IsHidden(ApplicationFieldCatalog.ChildHealthRestrictions) ? childInfo?.HealthRestrictions : request.HealthRestrictions?.Trim();
        if (!modes.IsHidden(ApplicationFieldCatalog.ChildHealthRestrictions) && request.HealthRestrictions?.Length > 1000)
        {
            validationResult.AddError("Pole 'HealthRestrictions' může mít maximálně 1000 znaků.");
        }

        var gender = modes.IsHidden(ApplicationFieldCatalog.ChildGender) ? childInfo?.Gender : request.Gender;

        var missing = ApplicationFieldRules.MissingOfChild(
            modes, new ChildFieldValues(dateOfBirth, gender, nationality, birthNumber, insuranceId.HasValue || !string.IsNullOrWhiteSpace(insuranceOther), healthRestrictions));
        foreach (var key in missing)
        {
            validationResult.AddError(ApplicationFieldRules.MissingMessage(key));
        }

        if (!validationResult.IsValid)
        {
            return (null, string.Join(" ", validationResult.Errors), 400);
        }

        if (application.DraftProfileId is not null && request.Profile?.ChildProfileId != application.DraftProfileId)
            return (null, ResourceAccess.DraftChanged, 409);
        if (request.Profile is { } profile)
        {
            var link = await _profiles.PrepareDraftAsync(application, childInfo is not null, profile, cancellationToken);
            if (link.IsDenied) return (null, link.Error, link.StatusCode);
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        if (application.SubmittedAt is null) application.UpdatedAt = now;

        if (childInfo is null)
        {
            childInfo = new ChildInfo
            {
                Id = Guid.NewGuid(),
                ApplicationId = applicationId,
                CreatedAt = now
            };
            await _childInfoRepository.AddAsync(childInfo, cancellationToken);
        }

        // What the history says changed (an application the organizer returned for completion): the values before, read now (ToList) because the fields are overwritten below.
        var changes = application.SubmittedAt is null
            ? []
            : ChildChanges(childInfo, firstName, lastName, ToUtc(dateOfBirth), gender, nationality, birthNumber, insuranceId, insuranceOther, healthRestrictions).ToList();

        // Update fields
        childInfo.FirstName = firstName;
        childInfo.LastName = lastName;
        childInfo.DateOfBirth = ToUtc(dateOfBirth);
        childInfo.Gender = gender;
        childInfo.Nationality = nationality;
        childInfo.BirthNumber = birthNumber;
        childInfo.HealthInsuranceCompanyId = insuranceId;
        childInfo.HealthInsuranceCompanyOther = insuranceOther;
        childInfo.HealthRestrictions = healthRestrictions;
        childInfo.UpdatedAt = now;

        var batch = await _changeLog.RecordAsync(application, parentUserId, ChangeActor.Parent, changes, cancellationToken: cancellationToken);
        await _childInfoRepository.SaveChangesAsync(cancellationToken);
        await _changeLog.NotifyAsync(application, batch, cancellationToken);

        var response = new UpsertChildInfoResponse
        {
            ChildInfoId = childInfo.Id,
            ApplicationId = childInfo.ApplicationId,
            FirstName = childInfo.FirstName,
            LastName = childInfo.LastName,
            DateOfBirth = childInfo.DateOfBirth,
            Gender = childInfo.Gender,
            Nationality = childInfo.Nationality,
            BirthNumber = childInfo.BirthNumber,
            HealthInsuranceCompanyId = childInfo.HealthInsuranceCompanyId,
            HealthInsuranceCompanyOther = childInfo.HealthInsuranceCompanyOther,
            HealthRestrictions = childInfo.HealthRestrictions,
            UpdatedAt = childInfo.UpdatedAt
        };

        return (response, null, 200);
    }

    public async Task<(GetChildInfoResponse? Response, string? Error, int StatusCode)> UpdateChildBasicsAsync(
        Guid applicationId,
        Guid parentUserId,
        Models.ChildBasicsUpdate update,
        bool isAdmin = false,
        CancellationToken cancellationToken = default)
    {
        var application = await _applicationRepository.GetByIdWithCampAsync(applicationId, cancellationToken);
        if (application is null)
        {
            return (null, "Přihláška nenalezena.", 404);
        }

        var access = ResourceAccess.ForApplicationWrite(application, new Caller(parentUserId, isAdmin), "Nemáte oprávnění upravovat tuto přihlášku.");
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        if (CoreRefusal(application) is { } refusal)
        {
            return (null, refusal, 400);
        }

        // A hidden field of the event is as if the call did not carry it: nothing is stored and nothing is refused.
        var modes = application.FieldModes();
        update = update with
        {
            DateOfBirth = modes.IsHidden(ApplicationFieldCatalog.ChildDateOfBirth) ? null : update.DateOfBirth,
            Gender = modes.IsHidden(ApplicationFieldCatalog.ChildGender) ? null : update.Gender,
            Nationality = modes.IsHidden(ApplicationFieldCatalog.ChildNationality) ? null : update.Nationality,
        };

        var childInfo = await _childInfoRepository.GetByApplicationIdAsync(applicationId, cancellationToken);
        var validationResult = new Models.ValidationResult();

        var firstName = update.FirstName is null ? childInfo?.FirstName : _textFieldValidator.Trim(update.FirstName);
        var lastName = update.LastName is null ? childInfo?.LastName : _textFieldValidator.Trim(update.LastName);
        if (update.FirstName is not null)
        {
            validationResult.Merge(_textFieldValidator.ValidateRequired(firstName, "FirstName"));
            validationResult.Merge(_textFieldValidator.ValidateLength(firstName, 2, 50, "FirstName"));
        }

        if (update.LastName is not null)
        {
            validationResult.Merge(_textFieldValidator.ValidateRequired(lastName, "LastName"));
            validationResult.Merge(_textFieldValidator.ValidateLength(lastName, 2, 50, "LastName"));
        }

        var storedNationality = childInfo?.Nationality ?? "CZ";
        var nationality = update.Nationality is null ? storedNationality : update.Nationality.Trim().ToUpperInvariant();
        if (update.Nationality is not null && (nationality.Length != 2 || !nationality.All(char.IsLetter)))
        {
            validationResult.AddError("Státní občanství musí být platný ISO 3166-1 alpha-2 kód (např. CZ, SK, DE).");
        }

        var dateOfBirth = update.DateOfBirth ?? childInfo?.DateOfBirth;
        // The first save of a child has nothing on file to change: its nationality is whatever the call says (CZ without it).
        var nationalityChanges = childInfo is not null && update.Nationality is not null && nationality != storedNationality;
        // The date of birth of a Czech child is the one the birth number gives (the form computes it), and the number is not ours to read. Whether the child is Czech is decided by the
        // nationality on file, never by the one the call brings: a call that turns the nationality away from CZ and the date in one go, or in two, would otherwise lift the lock (A6).
        var derivedFromBirthNumber = ApplicationFieldRules.DerivesDateOfBirth(modes, storedNationality, childInfo?.BirthNumber);
        if (derivedFromBirthNumber && update.DateOfBirth is not null)
        {
            validationResult.AddError("Datum narození českého dítěte vychází z jeho rodného čísla, které asistent nemění. Upravte údaje v aplikaci.");
        }
        else if (derivedFromBirthNumber && nationalityChanges)
        {
            validationResult.AddError("Státní občanství českého dítěte s rodným číslem asistent nemění, vychází z něj datum narození. Upravte údaje v aplikaci.");
        }
        else if (nationalityChanges && update.DateOfBirth is not null)
        {
            validationResult.AddError("Státní občanství a datum narození měňte každé zvlášť, jedno po druhém.");
        }

        // This call writes a part of the child, so the other required fields are not asked for here; the checklist and the submission are the ones that refuse what is missing.
        var needsDateOfBirth = modes.IsRequired(ApplicationFieldCatalog.ChildDateOfBirth);
        if (childInfo is null && (string.IsNullOrWhiteSpace(firstName) || string.IsNullOrWhiteSpace(lastName) || (needsDateOfBirth && dateOfBirth is null)))
        {
            validationResult.AddError($"Pro první uložení údajů o dítěti je potřeba {(needsDateOfBirth ? "jméno, příjmení a datum narození" : "jméno a příjmení")}.");
        }

        if (update.DateOfBirth is not null)
        {
            ValidateDateOfBirth(validationResult, dateOfBirth, application.Camp);
        }

        if (!validationResult.IsValid)
        {
            return (null, string.Join(" ", validationResult.Errors), 400);
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        if (childInfo is null)
        {
            childInfo = new ChildInfo { Id = Guid.NewGuid(), ApplicationId = applicationId, CreatedAt = now };
            await _childInfoRepository.AddAsync(childInfo, cancellationToken);
        }

        var basicsChanges = application.SubmittedAt is null
            ? []
            : ChildChanges(childInfo, firstName!, lastName!, ToUtc(dateOfBirth), update.Gender ?? childInfo.Gender, nationality, childInfo.BirthNumber,
                childInfo.HealthInsuranceCompanyId, childInfo.HealthInsuranceCompanyOther, childInfo.HealthRestrictions).ToList();

        // Only these columns are assigned: the birth number, the insurer and the health text stay exactly as they are.
        childInfo.FirstName = firstName!;
        childInfo.LastName = lastName!;
        childInfo.DateOfBirth = ToUtc(dateOfBirth);
        if (update.Gender is not null)
        {
            childInfo.Gender = update.Gender;
        }

        childInfo.Nationality = nationality;
        childInfo.UpdatedAt = now;
        var basicsBatch = await _changeLog.RecordAsync(application, parentUserId, ChangeActor.Parent, basicsChanges, cancellationToken: cancellationToken);
        await _childInfoRepository.SaveChangesAsync(cancellationToken);
        await _changeLog.NotifyAsync(application, basicsBatch, cancellationToken);

        return await GetChildInfoAsync(applicationId, parentUserId, "Parent", isAdmin, cancellationToken);
    }

    /// <summary>
    /// Why the parent cannot write the core of the child now, or null where he can. In a sent application that waits or is approved he asks for a correction instead (D-144); in any other
    /// status, or after the deadline of an application that is closed to the parent, he writes to the organizer.
    /// </summary>
    private string? CoreRefusal(CampApplication application)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        return ParentEditWindow.ModeOf(application, application.Camp, now) switch
        {
            ApplicationEditMode.Full => null,
            ApplicationEditMode.AfterSubmit => CoreByRequestError,
            _ => ParentEditWindow.ClosedReason(application, application.Camp, now),
        };
    }

    public const string CoreByRequestError = "Jméno, datum narození, rodné číslo a pojišťovnu dítěte po odeslání přihlášky měníte přes „Požádat o opravu“, pořadatel ji schválí.";

    /// <summary>The fields of the child that the history of a sent application watches; the birth number, the insurer and the health text are watched but their values never kept.</summary>
    internal static IEnumerable<FieldChange> ChildChanges(
        ChildInfo current, string firstName, string lastName, DateTime? dateOfBirth, Gender? gender, string nationality, string? birthNumber,
        Guid? insuranceId, string? insuranceOther, string? health)
    {
        yield return new FieldChange("child.firstName", "Jméno dítěte", current.FirstName, firstName);
        yield return new FieldChange("child.lastName", "Příjmení dítěte", current.LastName, lastName);
        yield return new FieldChange("child.dateOfBirth", "Datum narození dítěte", FormatDate(current.DateOfBirth), FormatDate(dateOfBirth));
        yield return new FieldChange("child.gender", "Pohlaví dítěte", CzechLabels.ForGender(current.Gender), CzechLabels.ForGender(gender));
        yield return new FieldChange("child.nationality", "Státní občanství dítěte", current.Nationality, nationality);
        yield return new FieldChange("child.birthNumber", "Rodné číslo", current.BirthNumber, birthNumber, HideValues: true);
        yield return new FieldChange("child.insurance", "Zdravotní pojišťovna", $"{current.HealthInsuranceCompanyId}|{current.HealthInsuranceCompanyOther}", $"{insuranceId}|{insuranceOther}", HideValues: true);
        yield return new FieldChange("child.healthRestrictions", "Zdravotní omezení", current.HealthRestrictions, health, HideValues: true);
    }

    // A date that is given: in the past and within the ages of the event. The validator decides "in the past" by the Prague calendar day; a second check against the UTC date skipped
    // the age range for a child born yesterday in Prague between 00:00 and 01:00/02:00 Prague time. Without a date there is no age to check.
    private void ValidateDateOfBirth(Models.ValidationResult validationResult, DateTime? dateOfBirth, Camp? camp)
    {
        if (dateOfBirth is not { } date)
        {
            return;
        }

        var result = _dateOfBirthValidator.ValidateDateOfBirth(date);
        validationResult.Merge(result);
        if (result.IsValid && camp is not null)
        {
            validationResult.Merge(_dateOfBirthValidator.ValidateAgeRange(date, camp.MinAge, camp.MaxAge, camp.StartDate));
        }
    }

    private static string? FormatDate(DateTime? date) => date?.ToString("d. M. yyyy", System.Globalization.CultureInfo.GetCultureInfo("cs-CZ"));

    private static DateTime? ToUtc(DateTime? date) =>
        date is not { } dt ? null : dt.Kind == DateTimeKind.Utc ? dt : DateTime.SpecifyKind(dt, DateTimeKind.Utc);

    public async Task<(GetChildInfoResponse? Response, string? Error, int StatusCode)> GetChildInfoAsync(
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

        var access = ResourceAccess.ForApplicationRead(application, new Caller(userId, isAdmin, _team), "Nemáte oprávnění zobrazit tuto přihlášku.");
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        var isParentOwner = application.ParentId == userId;

        // Load child info
        var childInfo = await _childInfoRepository.GetByApplicationIdAsync(applicationId, cancellationToken);

        if (childInfo is null)
        {
            // Application exists but no child data yet - return 200 with null values
            return (new GetChildInfoResponse(), null, 200);
        }

        // Load health insurance company if set
        HealthInsuranceCompanyInfo? healthInsuranceCompanyInfo = null;
        if (childInfo.HealthInsuranceCompanyId.HasValue)
        {
            var company = await _healthInsuranceCompanyRepository.GetByIdAsync(
                childInfo.HealthInsuranceCompanyId.Value, cancellationToken);
            if (company is not null)
            {
                healthInsuranceCompanyInfo = new HealthInsuranceCompanyInfo
                {
                    Id = company.Id,
                    Code = company.Code,
                    Name = company.Name
                };
            }
        }

        // Age at camp start date
        var age = application.Camp is null ? null : ParticipantLookups.CalculateAge(childInfo.DateOfBirth, application.Camp.StartDate);

        // GDPR: jedno pravidlo pro API, exporty i PDF — pořadatel vidí RČ jen u tábora, který ho vyžaduje
        var showBirthNumber = application.Camp is not null
            ? BirthNumberPolicy.IsVisible(application.Camp, isParentOwner, isAdmin)
            : isParentOwner || isAdmin;

        var response = new GetChildInfoResponse
        {
            FirstName = childInfo.FirstName,
            LastName = childInfo.LastName,
            DateOfBirth = childInfo.DateOfBirth,
            Age = age,
            Gender = childInfo.Gender,
            Nationality = ApplicationFieldRules.ShownNationality(application.FieldModes(), childInfo.Nationality),
            BirthNumber = showBirthNumber ? childInfo.BirthNumber : null,
            HealthInsuranceCompany = healthInsuranceCompanyInfo,
            HealthInsuranceCompanyOther = childInfo.HealthInsuranceCompanyOther,
            HealthRestrictions = childInfo.HealthRestrictions
        };

        return (response, null, 200);
    }
}
