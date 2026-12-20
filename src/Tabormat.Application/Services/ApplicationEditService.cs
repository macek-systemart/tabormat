using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Services;

/// <inheritdoc cref="IApplicationEditService"/>
public class ApplicationEditService(
    IApplicationRepository applications,
    ICampRepository camps,
    ICustomFieldRepository customFields,
    IChildInfoRepository children,
    TimeProvider time,
    TeamAccess? team = null) : IApplicationEditService
{
    public const string CampNotFound = "Akce nenalezena.";

    public const string DeadlineAfterEndError = "Uzávěrka změn nemůže být po skončení akce.";

    public async Task<(ApplicationEditStateResponse? Response, string? Error, int StatusCode)> GetEditStateAsync(
        Guid applicationId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default)
    {
        var application = await applications.GetByIdWithCampAndOrganizerAsync(applicationId, cancellationToken);
        if (application is null)
        {
            return (null, "Přihláška nenalezena.", 404);
        }

        var access = ResourceAccess.ForApplicationRead(application, new Caller(userId, isAdmin, team), "Přístup odepřen.");
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        var now = time.GetUtcNow().UtcDateTime;
        var mode = ParentEditWindow.ModeOf(application, application.Camp, now);
        var fields = await customFields.GetByCampIdAsync(application.CampId, cancellationToken);
        var child = await children.GetByApplicationIdAsync(applicationId, cancellationToken);
        return (new ApplicationEditStateResponse
        {
            ApplicationId = applicationId,
            Mode = mode,
            Deadline = ParentEditWindow.DeadlineDay(application.Camp),
            ClosedReason = mode == ApplicationEditMode.Closed ? ParentEditWindow.ClosedReason(application, application.Camp, now) : null,
            EditableCustomFieldIds = fields.Where(f => f.EditableAfterSubmit).OrderBy(f => f.SortOrder).Select(f => f.Id).ToList(),
            // Without the data of the child yet (a draft) the consent is offered, the safer way round; a child without a date of birth is an unknown age (null) and it is not.
            ChildIsMinor = child is null ? true : SelfDepartureRules.IsMinorOn(child.DateOfBirth, application.Camp.EndDate),
        }, null, 200);
    }

    public async Task<(ParentEditDeadlineResponse? Response, string? Error, int StatusCode)> GetDeadlineAsync(
        Guid campId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default)
    {
        var camp = await camps.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null)
        {
            return (null, CampNotFound, 404);
        }

        var access = ResourceAccess.ForCampWork(camp, new Caller(userId, isAdmin, team), AccessIntent.Read);
        return access.IsDenied ? (null, access.Error, access.StatusCode) : (Map(camp), null, 200);
    }

    public async Task<(ParentEditDeadlineResponse? Response, string? Error, int StatusCode)> SetDeadlineAsync(
        Guid campId, Guid userId, bool isAdmin, UpdateParentEditDeadlineRequest request, CancellationToken cancellationToken = default)
    {
        var camp = await camps.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null)
        {
            return (null, CampNotFound, 404);
        }

        var access = ResourceAccess.ForCampWork(camp, new Caller(userId, isAdmin, team), AccessIntent.Write);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        if (request.Deadline is { } day)
        {
            // The calendar day the organizer picked, whatever offset the client sent (the same rule as every calendar date).
            var stored = PragueTime.ToStoredCalendarDate(day);
            if (stored.Date > PragueTime.ToPragueDate(camp.EndDate))
            {
                return (null, DeadlineAfterEndError, 400);
            }

            camp.ParentEditDeadline = stored;
        }
        else
        {
            camp.ParentEditDeadline = null;
        }

        camp.UpdatedAt = time.GetUtcNow().UtcDateTime;
        await camps.SaveChangesAsync(cancellationToken);
        return (Map(camp), null, 200);
    }

    private static ParentEditDeadlineResponse Map(Domain.Entities.Camp camp) => new()
    {
        CampId = camp.Id,
        Deadline = camp.ParentEditDeadline,
        EffectiveDeadline = ParentEditWindow.DeadlineDay(camp),
        IsDefault = camp.ParentEditDeadline is null,
    };
}
