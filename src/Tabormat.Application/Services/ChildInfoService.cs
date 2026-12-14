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
    private readonly IApplicationRepository _applicationRepository;
    private readonly IChildInfoRepository _childInfoRepository;
    private readonly IHealthInsuranceCompanyRepository _healthInsuranceCompanyRepository;
    private readonly ITextFieldValidator _textFieldValidator;
    private readonly IDateOfBirthValidator _dateOfBirthValidator;
    private readonly IBirthNumberValidator _birthNumberValidator;
    private readonly IApplicationChangeLogService _changeLog;
    private readonly TimeProvider _timeProvider;

    public ChildInfoService(
        IApplicationRepository applicationRepository,
        IChildInfoRepository childInfoRepository,
        IHealthInsuranceCompanyRepository healthInsuranceCompanyRepository,
        ITextFieldValidator textFieldValidator,
        IDateOfBirthValidator dateOfBirthValidator,
        IBirthNumberValidator birthNumberValidator,
        IApplicationChangeLogService changeLog,
        TimeProvider timeProvider)
    {
        _applicationRepository = applicationRepository;
        _childInfoRepository = childInfoRepository;
        _healthInsuranceCompanyRepository = healthInsuranceCompanyRepository;
        _textFieldValidator = textFieldValidator;
        _dateOfBirthValidator = dateOfBirthValidator;
        _birthNumberValidator = birthNumberValidator;
        _changeLog = changeLog;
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

        // Validate Nationality (required, ISO 3166-1 alpha-2)
        var nationality = request.Nationality?.Trim().ToUpperInvariant() ?? "CZ";
        if (nationality.Length != 2 || !nationality.All(char.IsLetter))
        {
            validationResult.AddError("Státní občanství musí být platný ISO 3166-1 alpha-2 kód (např. CZ, SK, DE).");
        }

        // Stejné pravidlo jako průvodce přihláškou (TASK-021): povinné a validované RČ i výpočet data narození jen pro
        // českou národnost; ostatní (včetně SK) mají RČ nepovinné a datum narození zadávají ručně.
        var isCzechNationality = nationality == "CZ";
        var requireBirthNumber = application.Camp?.RequireBirthNumber ?? true;

        // Conditional BirthNumber validation based on camp setting and nationality
        if (requireBirthNumber && isCzechNationality)
        {
            // CZ: BirthNumber is required and must be valid
            if (string.IsNullOrWhiteSpace(request.BirthNumber))
            {
                validationResult.AddError("Pro české státní občanství je rodné číslo povinné.");
            }
            else
            {
                validationResult.Merge(_birthNumberValidator.ValidateBirthNumber(request.BirthNumber));
            }
        }
        // When RequireBirthNumber=false or non-CZ: BirthNumber is optional, no format validation

        // Determine DateOfBirth
        DateTime? effectiveDateOfBirth = request.DateOfBirth;
        if (requireBirthNumber && isCzechNationality && !string.IsNullOrWhiteSpace(request.BirthNumber))
        {
            // Extract DOB from birth number for CZ
            var extractedDob = _birthNumberValidator.ExtractDateOfBirth(request.BirthNumber);
            if (extractedDob.HasValue)
            {
                effectiveDateOfBirth = extractedDob.Value;
            }
        }

        // Validate DateOfBirth
        var dateOfBirthResult = _dateOfBirthValidator.ValidateDateOfBirth(effectiveDateOfBirth);
        validationResult.Merge(dateOfBirthResult);

        // Validate age range against camp if date of birth is valid. The validator decides "in the past" by the Prague
        // calendar day; a second check against the UTC date skipped the age range for a child born yesterday in Prague
        // between 00:00 and 01:00/02:00 Prague time.
        if (dateOfBirthResult.IsValid && effectiveDateOfBirth is { } dateOfBirth && application.Camp != null)
        {
            validationResult.Merge(_dateOfBirthValidator.ValidateAgeRange(
                dateOfBirth,
                application.Camp.MinAge,
                application.Camp.MaxAge,
                application.Camp.StartDate));
        }

        // Validate HealthInsuranceCompany
        if (request.HealthInsuranceCompanyId.HasValue)
        {
            var company = await _healthInsuranceCompanyRepository.GetByIdAsync(
                request.HealthInsuranceCompanyId.Value, cancellationToken);
            if (company is null)
            {
                validationResult.AddError("Zadaná zdravotní pojišťovna nebyla nalezena.");
            }
            else if (!company.IsActive)
            {
                validationResult.AddError("Zadaná zdravotní pojišťovna není aktivní.");
            }
        }
        else
        {
            // If no company ID, HealthInsuranceCompanyOther is required
            if (string.IsNullOrWhiteSpace(request.HealthInsuranceCompanyOther))
            {
                validationResult.AddError("Musí být zadáno buď HealthInsuranceCompanyId nebo HealthInsuranceCompanyOther.");
            }
            else if (request.HealthInsuranceCompanyOther.Trim().Length > 100)
            {
                validationResult.AddError("Pole 'HealthInsuranceCompanyOther' může mít maximálně 100 znaků.");
            }
        }

        // Validate HealthRestrictions length
        if (request.HealthRestrictions != null && request.HealthRestrictions.Length > 1000)
        {
            validationResult.AddError("Pole 'HealthRestrictions' může mít maximálně 1000 znaků.");
        }

        if (!validationResult.IsValid)
        {
            return (null, string.Join(" ", validationResult.Errors), 400);
        }

        // Get or create ChildInfo
        var childInfo = await _childInfoRepository.GetByApplicationIdAsync(applicationId, cancellationToken);
        var now = _timeProvider.GetUtcNow().UtcDateTime;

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
            : ChildChanges(childInfo, firstName, lastName, ToUtc(effectiveDateOfBirth!.Value), request.Gender, nationality, request.BirthNumber?.Trim(),
                request.HealthInsuranceCompanyId, request.HealthInsuranceCompanyId.HasValue ? null : request.HealthInsuranceCompanyOther?.Trim(), request.HealthRestrictions?.Trim()).ToList();

        // Update fields
        childInfo.FirstName = firstName;
        childInfo.LastName = lastName;
        childInfo.DateOfBirth = ToUtc(effectiveDateOfBirth!.Value);
        childInfo.Gender = request.Gender;
        childInfo.Nationality = nationality;
        childInfo.BirthNumber = request.BirthNumber?.Trim();
        childInfo.HealthInsuranceCompanyId = request.HealthInsuranceCompanyId;
        childInfo.HealthInsuranceCompanyOther = request.HealthInsuranceCompanyId.HasValue
            ? null
            : request.HealthInsuranceCompanyOther?.Trim();
        childInfo.HealthRestrictions = request.HealthRestrictions?.Trim();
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

        var requireBirthNumber = application.Camp?.RequireBirthNumber ?? true;
        DateTime? dateOfBirth = update.DateOfBirth ?? childInfo?.DateOfBirth;
        // The first save of a child has nothing on file to change: its nationality is whatever the call says (CZ without it).
        var nationalityChanges = childInfo is not null && update.Nationality is not null && nationality != storedNationality;
        // The date of birth of a Czech child is the one the birth number gives (the form computes it), and the number is not ours to read. Whether the child is Czech is decided by the
        // nationality on file, never by the one the call brings: a call that turns the nationality away from CZ and the date in one go, or in two, would otherwise lift the lock (A6).
        var derivedFromBirthNumber = childInfo is { BirthNumber: { } birthNumber } && !string.IsNullOrWhiteSpace(birthNumber) && requireBirthNumber && storedNationality == "CZ";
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

        if (childInfo is null && (string.IsNullOrWhiteSpace(firstName) || string.IsNullOrWhiteSpace(lastName) || dateOfBirth is null))
        {
            validationResult.AddError("Pro první uložení údajů o dítěti je potřeba jméno, příjmení a datum narození.");
        }

        if (update.DateOfBirth is not null)
        {
            var dateOfBirthResult = _dateOfBirthValidator.ValidateDateOfBirth(dateOfBirth);
            validationResult.Merge(dateOfBirthResult);
            if (dateOfBirthResult.IsValid && dateOfBirth is { } valid && application.Camp != null)
            {
                validationResult.Merge(_dateOfBirthValidator.ValidateAgeRange(valid, application.Camp.MinAge, application.Camp.MaxAge, application.Camp.StartDate));
            }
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
            : ChildChanges(childInfo, firstName!, lastName!, ToUtc(dateOfBirth!.Value), update.Gender ?? childInfo.Gender, nationality, childInfo.BirthNumber,
                childInfo.HealthInsuranceCompanyId, childInfo.HealthInsuranceCompanyOther, childInfo.HealthRestrictions).ToList();

        // Only these columns are assigned: the birth number, the insurer and the health text stay exactly as they are.
        childInfo.FirstName = firstName!;
        childInfo.LastName = lastName!;
        childInfo.DateOfBirth = ToUtc(dateOfBirth!.Value);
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
        ChildInfo current, string firstName, string lastName, DateTime dateOfBirth, Gender? gender, string nationality, string? birthNumber,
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

    private static string FormatDate(DateTime date) => date.ToString("d. M. yyyy", System.Globalization.CultureInfo.GetCultureInfo("cs-CZ"));

    private static DateTime ToUtc(DateTime dt) =>
        dt.Kind == DateTimeKind.Utc ? dt : DateTime.SpecifyKind(dt, DateTimeKind.Utc);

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

        var access = ResourceAccess.ForApplicationRead(application, new Caller(userId, isAdmin), "Nemáte oprávnění zobrazit tuto přihlášku.");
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

        // Calculate age at camp start date
        int? age = null;
        if (application.Camp is not null)
        {
            var campStartDate = application.Camp.StartDate;
            var ageYears = campStartDate.Year - childInfo.DateOfBirth.Year;
            if (childInfo.DateOfBirth.Date > campStartDate.AddYears(-ageYears).Date)
            {
                ageYears--;
            }
            age = ageYears;
        }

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
            Nationality = childInfo.Nationality,
            BirthNumber = showBirthNumber ? childInfo.BirthNumber : null,
            HealthInsuranceCompany = healthInsuranceCompanyInfo,
            HealthInsuranceCompanyOther = childInfo.HealthInsuranceCompanyOther,
            HealthRestrictions = childInfo.HealthRestrictions
        };

        return (response, null, 200);
    }
}
