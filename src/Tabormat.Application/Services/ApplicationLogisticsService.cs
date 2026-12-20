using System.Globalization;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Application.Services;

/// <inheritdoc cref="IApplicationLogisticsService"/>
public class ApplicationLogisticsService(
    ILogisticsRepository logistics,
    IApplicationRepository applications,
    IChildInfoRepository children,
    IOrganizerConsentTextsRepository consentTexts,
    ITextFieldValidator textValidator,
    IContactValidator contactValidator,
    IApplicationChangeLogService changeLog,
    IParentNoticeMailer notices,
    IEmailTemplateRenderer renderer,
    TimeProvider time,
    TeamAccess? team = null) : IApplicationLogisticsService
{
    public const string KeyOutbound = "transportOutbound";
    public const string KeyReturn = "transportReturn";
    public const string KeyNote = "transportNote";
    public const string KeyPersons = "authorizedPersons";
    public const string KeyConsent = "selfDepartureConsent";
    public const string KeyEarlyPickup = "earlyPickup";

    public const string OrganizerClosedError = "U zamítnuté nebo zrušené přihlášky se doprava a předání nemění.";
    public const string OrganizerOnlyChoiceError = "Poznámku, osoby k vyzvednutí a souhlas se samostatným odjezdem zadává jen rodič. Pořadatel nastavuje jen zvolenou dopravu.";
    public const string BothOptionAndOwnError = "Zvolte buď možnost dopravy, nebo vlastní dopravu, ne obojí.";
    public const string OptionNotOfCampError = "Zvolená možnost dopravy k této akci nepatří nebo je pro opačný směr.";
    public const string ConsentVersionError = "Text souhlasu se mezitím změnil. Přečtěte si ho znovu a potvrďte ho.";
    public const string ConsentAdultError = "Souhlas se samostatným odjezdem se dává jen u nezletilého dítěte.";
    public const string ConsentUnknownAgeError = "V přihlášce není datum narození dítěte, souhlas se samostatným odjezdem proto nejde udělit.";
    public const string ConsentTextMissingError = "Pořadatel zatím nevyplnil text souhlasu se samostatným odjezdem, souhlas proto zatím nejde udělit.";
    public const string TooManyPersonsError = "K vyzvednutí lze uvést nejvýš 6 osob.";
    public const string EarlyPickupClosedError = "Dřívější vyzvednutí lze žádat jen u odeslané přihlášky, která čeká nebo je schválená, a nejpozději v poslední den akce.";
    public const string EarlyPickupDayError = "Den vyzvednutí musí být v době akce a ne v minulosti.";
    public const string NoEarlyPickupError = "Žádné dřívější vyzvednutí není zadané.";
    public const string NothingToConfirmError = "Rodič žádné dřívější vyzvednutí nepožádal.";
    public const string AlreadyConfirmedError = "Dřívější vyzvednutí už je potvrzené.";
    public const string NoTransportText = "nezvoleno";
    public const string OwnTransportText = "vlastní doprava";
    public const string ConfirmedTemplateCode = "early_pickup_confirmed";

    private const string Forbidden = "Nemáte oprávnění k údajům o dopravě a předání této přihlášky.";

    public async Task<(ApplicationLogisticsResponse? Response, string? Error, int StatusCode)> GetAsync(
        Guid applicationId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default)
    {
        var (application, isParent, error, status) = await LoadAsync(applicationId, userId, isAdmin, cancellationToken);
        if (application is null)
        {
            return (null, error, status);
        }

        var row = await logistics.GetByApplicationIdAsync(applicationId, cancellationToken);
        return (await MapAsync(application, row, isParent, cancellationToken), null, 200);
    }

    public async Task<(ApplicationLogisticsResponse? Response, string? Error, int StatusCode)> UpdateAsync(
        Guid applicationId, Guid userId, bool isAdmin, UpdateApplicationLogisticsRequest request, CancellationToken cancellationToken = default)
    {
        var (application, isParent, error, status) = await LoadAsync(applicationId, userId, isAdmin, cancellationToken);
        if (application is null)
        {
            return (null, error, status);
        }

        var nowUtc = time.GetUtcNow().UtcDateTime;
        if (isParent)
        {
            if (application.DraftProfileId != request.DraftProfileId) return (null, ResourceAccess.DraftChanged, 409);
            if (ParentEditWindow.ModeOf(application, application.Camp, nowUtc) == ApplicationEditMode.Closed)
            {
                return (null, ParentEditWindow.ClosedReason(application, application.Camp, nowUtc), 400);
            }
        }
        else
        {
            if (!OrganizerMayChange(application))
            {
                return (null, OrganizerClosedError, 400);
            }

            if (request.Note is not null || request.AuthorizedPersons.Count > 0 || request.SelfDepartureConsent || request.SelfDepartureConsentVersion != 0)
            {
                return (null, OrganizerOnlyChoiceError, 400);
            }
        }

        if (request.OutboundOptionId is not null && request.OutboundOwnTransport || request.ReturnOptionId is not null && request.ReturnOwnTransport)
        {
            return (null, BothOptionAndOwnError, 400);
        }

        var options = (await logistics.GetOptionsByCampIdAsync(application.CampId, cancellationToken)).ToDictionary(o => o.Id);
        if (!OptionFits(request.OutboundOptionId, TransportDirection.Outbound, options) || !OptionFits(request.ReturnOptionId, TransportDirection.Return, options))
        {
            return (null, OptionNotOfCampError, 400);
        }

        var row = await logistics.GetByApplicationIdAsync(applicationId, cancellationToken);
        var isNew = row is null;
        row ??= new ApplicationLogistics { Id = Guid.NewGuid(), ApplicationId = applicationId, CreatedAt = nowUtc };

        var before = Snapshot(row, options);
        var changes = new List<FieldChange>();
        List<AuthorizedPickupPerson>? newPersons = null;

        if (isParent)
        {
            var (note, persons, validationError) = ValidateParentWords(request);
            if (validationError is not null)
            {
                return (null, validationError, 400);
            }

            var (consentError, consentStatus, consentText) = await ValidateConsentAsync(application, row, request, cancellationToken);
            if (consentError is not null)
            {
                return (null, consentError, consentStatus);
            }

            row.Note = note;
            newPersons = persons;
            ApplyConsent(row, request, consentText, nowUtc);
        }

        row.OutboundOptionId = request.OutboundOptionId;
        row.OutboundOwnTransport = request.OutboundOwnTransport;
        row.ReturnOptionId = request.ReturnOptionId;
        row.ReturnOwnTransport = request.ReturnOwnTransport;
        row.UpdatedAt = nowUtc;
        if (application.SubmittedAt is null && isNew) application.UpdatedAt = nowUtc;

        var after = Snapshot(row, options, newPersons);
        changes.Add(new FieldChange(KeyOutbound, "Doprava tam", before.Outbound, after.Outbound));
        changes.Add(new FieldChange(KeyReturn, "Doprava zpět", before.Return, after.Return));
        if (isParent)
        {
            // The note and the adults are the parent's own words and people's names and phones: the row says only that they changed.
            changes.Add(new FieldChange(KeyNote, "Poznámka k dopravě", before.Note, after.Note, HideValues: true));
            changes.Add(new FieldChange(KeyPersons, "Osoby k vyzvednutí", before.Persons, after.Persons, HideValues: true));
            changes.Add(new FieldChange(KeyConsent, "Souhlas se samostatným odjezdem", before.Consent, after.Consent));
        }

        if (isNew)
        {
            await logistics.AddAsync(row, cancellationToken);
        }

        if (newPersons is not null)
        {
            logistics.ReplacePersons(row, newPersons);
        }

        var batch = await changeLog.RecordAsync(application, userId, isParent ? ChangeActor.Parent : ChangeActor.Organizer, changes, cancellationToken: cancellationToken);
        await logistics.SaveChangesAsync(cancellationToken);
        await changeLog.NotifyAsync(application, batch, cancellationToken);

        return (await MapAsync(application, row, isParent, cancellationToken, newPersons), null, 200);
    }

    public async Task<(ApplicationLogisticsResponse? Response, string? Error, int StatusCode)> RequestEarlyPickupAsync(
        Guid applicationId, Guid userId, bool isAdmin, RequestEarlyPickupRequest request, CancellationToken cancellationToken = default)
    {
        var (application, isParent, error, status) = await LoadAsync(applicationId, userId, isAdmin, cancellationToken);
        if (application is null)
        {
            return (null, error, status);
        }

        // Only the parent asks; for the organizer the request is not his to make (he confirms it).
        if (!isParent)
        {
            return (null, Forbidden, 403);
        }

        var nowUtc = time.GetUtcNow().UtcDateTime;
        var today = PragueTime.ToPragueDate(nowUtc);
        if (!CanRequestEarlyPickup(application, today))
        {
            return (null, EarlyPickupClosedError, 400);
        }

        var day = PragueTime.ToPragueDate(request.Date);
        if (day < today || day < PragueTime.ToPragueDate(application.Camp.StartDate) || day > PragueTime.ToPragueDate(application.Camp.EndDate))
        {
            return (null, EarlyPickupDayError, 400);
        }

        var reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
        if (reason is { Length: > ApplicationLogistics.EarlyPickupReasonMaxLength })
        {
            return (null, $"Důvod může mít nejvýš {ApplicationLogistics.EarlyPickupReasonMaxLength} znaků.", 400);
        }

        var row = await logistics.GetByApplicationIdAsync(applicationId, cancellationToken);
        var isNew = row is null;
        row ??= new ApplicationLogistics { Id = Guid.NewGuid(), ApplicationId = applicationId, CreatedAt = nowUtc };

        var old = EarlyPickupSummary(row);
        row.EarlyPickupStatus = EarlyPickupStatus.Requested;
        row.EarlyPickupDate = PragueTime.ToStoredCalendarDate(day);
        row.EarlyPickupTime = request.Time;
        row.EarlyPickupReason = reason;
        row.EarlyPickupRequestedAt = nowUtc;
        row.EarlyPickupDecidedAt = null;
        row.EarlyPickupDecidedByUserId = null;
        row.UpdatedAt = nowUtc;

        if (isNew)
        {
            await logistics.AddAsync(row, cancellationToken);
        }

        // The history names the day and the hour, never the reason (it may say why a child is ill).
        var batch = await changeLog.RecordAsync(application, userId, ChangeActor.Parent,
            [new FieldChange(KeyEarlyPickup, "Dřívější vyzvednutí", old, EarlyPickupSummary(row))], cancellationToken: cancellationToken);
        await logistics.SaveChangesAsync(cancellationToken);
        await changeLog.NotifyAsync(application, batch, cancellationToken);

        return (await MapAsync(application, row, isParent: true, cancellationToken), null, 200);
    }

    public async Task<(ApplicationLogisticsResponse? Response, string? Error, int StatusCode)> WithdrawEarlyPickupAsync(
        Guid applicationId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default)
    {
        var (application, isParent, error, status) = await LoadAsync(applicationId, userId, isAdmin, cancellationToken);
        if (application is null)
        {
            return (null, error, status);
        }

        if (!isParent)
        {
            return (null, Forbidden, 403);
        }

        var row = await logistics.GetByApplicationIdAsync(applicationId, cancellationToken);
        if (row is null || row.EarlyPickupStatus == EarlyPickupStatus.None)
        {
            return (null, NoEarlyPickupError, 400);
        }

        var old = EarlyPickupSummary(row);
        row.EarlyPickupStatus = EarlyPickupStatus.None;
        row.EarlyPickupDate = null;
        row.EarlyPickupTime = null;
        row.EarlyPickupReason = null;
        row.EarlyPickupRequestedAt = null;
        row.EarlyPickupDecidedAt = null;
        row.EarlyPickupDecidedByUserId = null;
        row.UpdatedAt = time.GetUtcNow().UtcDateTime;

        var batch = await changeLog.RecordAsync(application, userId, ChangeActor.Parent,
            [new FieldChange(KeyEarlyPickup, "Dřívější vyzvednutí", old, "zrušeno")], cancellationToken: cancellationToken);
        await logistics.SaveChangesAsync(cancellationToken);
        await changeLog.NotifyAsync(application, batch, cancellationToken);

        return (await MapAsync(application, row, isParent: true, cancellationToken), null, 200);
    }

    public async Task<(ApplicationLogisticsResponse? Response, string? Error, int StatusCode)> ConfirmEarlyPickupAsync(
        Guid applicationId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default)
    {
        var (application, isParent, error, status) = await LoadAsync(applicationId, userId, isAdmin, cancellationToken);
        if (application is null)
        {
            return (null, error, status);
        }

        if (isParent)
        {
            return (null, Forbidden, 403);
        }

        var row = await logistics.GetByApplicationIdAsync(applicationId, cancellationToken);
        if (row is null || row.EarlyPickupStatus == EarlyPickupStatus.None)
        {
            return (null, NothingToConfirmError, 400);
        }

        if (row.EarlyPickupStatus == EarlyPickupStatus.Confirmed)
        {
            return (null, AlreadyConfirmedError, 400);
        }

        var old = EarlyPickupSummary(row);
        var nowUtc = time.GetUtcNow().UtcDateTime;
        row.EarlyPickupStatus = EarlyPickupStatus.Confirmed;
        row.EarlyPickupDecidedAt = nowUtc;
        row.EarlyPickupDecidedByUserId = userId;
        row.UpdatedAt = nowUtc;

        await changeLog.RecordAsync(application, userId, ChangeActor.Organizer,
            [new FieldChange(KeyEarlyPickup, "Dřívější vyzvednutí", old, EarlyPickupSummary(row))], cancellationToken: cancellationToken);
        await logistics.SaveChangesAsync(cancellationToken);

        var child = await children.GetByApplicationIdAsync(applicationId, cancellationToken);
        await notices.SendAsync(
            application, ConfirmedTemplateCode, $"Dřívější vyzvednutí potvrzeno – {application.Camp.Name}",
            ConfirmedText(application, child, row), row.Id, userId, cancellationToken);

        return (await MapAsync(application, row, isParent: false, cancellationToken), null, 200);
    }

    /// <summary>The summary of a request the history keeps: the day and the hour, with "(potvrzeno)" once the organizer said yes; null where there is none.</summary>
    internal static string? EarlyPickupSummary(ApplicationLogistics row) =>
        row.EarlyPickupStatus == EarlyPickupStatus.None || row.EarlyPickupDate is not { } date || row.EarlyPickupTime is not { } at
            ? null
            : $"{FormatDay(date)} v {FormatTime(at)}{(row.EarlyPickupStatus == EarlyPickupStatus.Confirmed ? " (potvrzeno)" : string.Empty)}";

    internal static string FormatDay(DateTime day) => day.ToString("d. M. yyyy", CultureInfo.InvariantCulture);

    internal static string FormatTime(TimeOnly at) => at.ToString("HH':'mm", CultureInfo.InvariantCulture);

    /// <summary>Whether a parent may ask for an earlier collection of the application: a sent application that waits or is approved, until the last day of the event.</summary>
    internal static bool CanRequestEarlyPickup(CampApplication application, DateTime today) =>
        application.SubmittedAt is not null
        && application.Status is ApplicationStatus.New or ApplicationStatus.Approved
        && today <= PragueTime.ToPragueDate(application.Camp.EndDate);

    private static bool OrganizerMayChange(CampApplication application) =>
        application.SubmittedAt is not null && application.Status is ApplicationStatus.New or ApplicationStatus.Approved or ApplicationStatus.PendingCompletion;

    private static bool OptionFits(Guid? optionId, TransportDirection direction, IReadOnlyDictionary<Guid, CampTransportOption> options) =>
        optionId is null || options.TryGetValue(optionId.Value, out var option) && option.Direction == direction;

    private async Task<(CampApplication? Application, bool IsParent, string? Error, int StatusCode)> LoadAsync(
        Guid applicationId, Guid userId, bool isAdmin, CancellationToken cancellationToken)
    {
        var application = await applications.GetByIdWithCampAndOrganizerAsync(applicationId, cancellationToken);
        if (application is null)
        {
            return (null, false, ResourceAccess.ApplicationNotFound, 404);
        }

        var access = ResourceAccess.ForApplicationHandover(application, new Caller(userId, isAdmin, team), Forbidden);
        return access.IsDenied
            ? (null, false, access.Error, access.StatusCode)
            : (application, application.ParentId == userId, null, 200);
    }

    private (string? Note, List<AuthorizedPickupPerson> Persons, string? Error) ValidateParentWords(UpdateApplicationLogisticsRequest request)
    {
        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        if (note is { Length: > ApplicationLogistics.NoteMaxLength })
        {
            return (null, [], $"Poznámka může mít nejvýš {ApplicationLogistics.NoteMaxLength} znaků.");
        }

        if (request.AuthorizedPersons.Count > ApplicationLogistics.MaxAuthorizedPersons)
        {
            return (null, [], TooManyPersonsError);
        }

        var result = new ValidationResult();
        var persons = new List<AuthorizedPickupPerson>();
        for (var i = 0; i < request.AuthorizedPersons.Count; i++)
        {
            var dto = request.AuthorizedPersons[i];
            var label = $"Osoba {i + 1}";
            var name = textValidator.Trim(dto.Name);
            var relationship = textValidator.Trim(dto.Relationship);
            var phone = textValidator.Trim(dto.Phone);
            result.Merge(textValidator.ValidateRequired(name, $"{label}: jméno"));
            result.Merge(textValidator.ValidateLength(name, 2, AuthorizedPickupPerson.NameMaxLength, $"{label}: jméno"));
            result.Merge(textValidator.ValidateRequired(relationship, $"{label}: vztah k dítěti"));
            result.Merge(textValidator.ValidateLength(relationship, 2, AuthorizedPickupPerson.RelationshipMaxLength, $"{label}: vztah k dítěti"));
            result.Merge(textValidator.ValidateRequired(phone, $"{label}: telefon"));
            result.Merge(textValidator.ValidateLength(phone, 0, AuthorizedPickupPerson.PhoneMaxLength, $"{label}: telefon"));
            result.Merge(contactValidator.ValidatePhone(phone));
            persons.Add(new AuthorizedPickupPerson { Id = Guid.NewGuid(), Name = name, Relationship = relationship, Phone = phone, SortOrder = i });
        }

        return result.IsValid ? (note, persons, null) : (null, [], string.Join(" ", result.Errors));
    }

    /// <summary>Null when the consent may be saved; the organizer's present text comes along when a new consent is given to it.</summary>
    private async Task<(string? Error, int StatusCode, (string Text, int Version)? NewConsentText)> ValidateConsentAsync(
        CampApplication application, ApplicationLogistics row, UpdateApplicationLogisticsRequest request, CancellationToken cancellationToken)
    {
        if (!request.SelfDepartureConsent)
        {
            return (null, 200, null);
        }

        // A consent that stands, unchanged, is not asked again (the text may have been reworded since the parent agreed).
        if (row.SelfDepartureConsent && request.SelfDepartureConsentVersion == row.SelfDepartureConsentVersion)
        {
            return (null, 200, null);
        }

        // The parent agrees to the organizer's own wording (Tabormat ships none), and only to the one on the screen.
        var text = await CurrentTextAsync(application, cancellationToken);
        if (text is null)
        {
            return (ConsentTextMissingError, 400, null);
        }

        if (request.SelfDepartureConsentVersion != text.Value.Version)
        {
            return (ConsentVersionError, 409, null);
        }

        var child = await children.GetByApplicationIdAsync(application.Id, cancellationToken);
        // The same answer as the offer of the consent: a minor, or an application without the data of the child yet.
        var isMinor = child is null ? true : SelfDepartureRules.IsMinorOn(child.DateOfBirth, application.Camp.EndDate);
        return isMinor switch
        {
            true => (null, 200, text),
            false => (ConsentAdultError, 400, null),
            null => (ConsentUnknownAgeError, 400, null),
        };
    }

    /// <summary>The organizer's present text of the consent and its version; null while it has written none.</summary>
    private async Task<(string Text, int Version)?> CurrentTextAsync(CampApplication application, CancellationToken cancellationToken)
    {
        var texts = await consentTexts.GetByOrganizerIdAsync(application.Camp.OrganizerId, cancellationToken);
        return string.IsNullOrWhiteSpace(texts?.SelfDepartureText) ? null : (texts.SelfDepartureText, texts.SelfDepartureVersion);
    }

    private static void ApplyConsent(ApplicationLogistics row, UpdateApplicationLogisticsRequest request, (string Text, int Version)? newConsentText, DateTime nowUtc)
    {
        if (!request.SelfDepartureConsent)
        {
            row.SelfDepartureConsent = false;
            row.SelfDepartureConsentAt = null;
            row.SelfDepartureConsentVersion = 0;
            row.SelfDepartureConsentText = null;
            return;
        }

        if (newConsentText is not { } text)
        {
            // A consent that stands, unchanged (ValidateConsentAsync passes no text for it).
            return;
        }

        // The consent keeps the wording the parent agreed to.
        row.SelfDepartureConsent = true;
        row.SelfDepartureConsentAt = nowUtc;
        row.SelfDepartureConsentVersion = text.Version;
        row.SelfDepartureConsentText = text.Text;
    }

    private sealed record LogisticsSnapshot(string Outbound, string Return, string? Note, string? Persons, string Consent);

    // What the history compares: the option names, the note and the adults as one signature (never shown, the row hides them), the consent as words.
    private static LogisticsSnapshot Snapshot(
        ApplicationLogistics row, IReadOnlyDictionary<Guid, CampTransportOption> options, IReadOnlyList<AuthorizedPickupPerson>? persons = null) =>
        new(
            ChoiceText(row.OutboundOptionId, row.OutboundOwnTransport, options),
            ChoiceText(row.ReturnOptionId, row.ReturnOwnTransport, options),
            row.Note,
            string.Join("|", (persons ?? row.AuthorizedPersons.OrderBy(p => p.SortOrder).ToList()).Select(p => $"{p.Name};{p.Relationship};{p.Phone}")),
            row.SelfDepartureConsent ? $"ano (verze {row.SelfDepartureConsentVersion})" : "ne");

    private static string ChoiceText(Guid? optionId, bool own, IReadOnlyDictionary<Guid, CampTransportOption> options) =>
        own ? OwnTransportText
        : optionId is { } id && options.TryGetValue(id, out var option) ? $"{option.Name}, {FormatTime(option.Time)}"
        : NoTransportText;

    private async Task<ApplicationLogisticsResponse> MapAsync(
        CampApplication application, ApplicationLogistics? row, bool isParent, CancellationToken cancellationToken, IReadOnlyList<AuthorizedPickupPerson>? persons = null)
    {
        var child = await children.GetByApplicationIdAsync(application.Id, cancellationToken);
        var nowUtc = time.GetUtcNow().UtcDateTime;
        var mode = isParent ? ParentEditWindow.ModeOf(application, application.Camp, nowUtc) : ApplicationEditMode.Closed;
        var response = new ApplicationLogisticsResponse
        {
            ApplicationId = application.Id,
            CampOffersTransport = await logistics.HasOptionsAsync(application.CampId, cancellationToken),
            // Without the data of the child yet (a draft) the consent is offered, the safer way round; a child without a date of birth is an unknown age (null) and it is not.
            ChildIsMinor = child is null ? true : SelfDepartureRules.IsMinorOn(child.DateOfBirth, application.Camp.EndDate),
            CanEdit = isParent ? mode != ApplicationEditMode.Closed : OrganizerMayChange(application),
            CanRequestEarlyPickup = isParent && CanRequestEarlyPickup(application, PragueTime.ToPragueDate(nowUtc)),
        };

        if (await CurrentTextAsync(application, cancellationToken) is { } text)
        {
            response.SelfDepartureText = text.Text;
            response.SelfDepartureCurrentVersion = text.Version;
        }

        if (row is null)
        {
            return response;
        }

        response.OutboundOptionId = row.OutboundOptionId;
        response.OutboundOwnTransport = row.OutboundOwnTransport;
        response.ReturnOptionId = row.ReturnOptionId;
        response.ReturnOwnTransport = row.ReturnOwnTransport;
        response.Note = row.Note;
        response.EarlyPickupStatus = row.EarlyPickupStatus;
        response.EarlyPickupDate = row.EarlyPickupDate;
        response.EarlyPickupTime = row.EarlyPickupTime;
        response.EarlyPickupReason = row.EarlyPickupReason;
        response.EarlyPickupRequestedAt = row.EarlyPickupRequestedAt;
        response.SelfDepartureConsent = row.SelfDepartureConsent;
        response.SelfDepartureConsentAt = row.SelfDepartureConsentAt;
        response.SelfDepartureConsentVersion = row.SelfDepartureConsentVersion;
        response.SelfDepartureConsentGivenText = row.SelfDepartureConsentText;
        response.AuthorizedPersons = (persons ?? row.AuthorizedPersons.OrderBy(p => p.SortOrder).ToList())
            .Select(p => new AuthorizedPersonDto { Name = p.Name, Relationship = p.Relationship, Phone = p.Phone })
            .ToList();
        return response;
    }

    // The e-mail is a fixed text: the day and the hour the parent chose, the name of the child and the link to the application. Nothing a caller of the MCP chose reaches it.
    private string ConfirmedText(CampApplication application, ChildInfo? child, ApplicationLogistics row) =>
        $"Dobrý den,\n\npořadatel potvrdil dřívější vyzvednutí dítěte{(child is null ? string.Empty : $" {child.FirstName} {child.LastName}".TrimEnd())} na akci {application.Camp.Name}: " +
        $"{(row.EarlyPickupDate is { } day ? FormatDay(day) : string.Empty)} v {(row.EarlyPickupTime is { } at ? FormatTime(at) : string.Empty)}.\n\n" +
        $"Přihláška: {renderer.BuildParentApplicationUrl(application.Id)}";
}
