using Tabormat.Application.Models;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Application.Interfaces;

/// <summary>
/// The history of the changes of a sent application and the telling of the organizer (D-144). A service that changes a sent application reports the changes <b>before</b> its own save
/// (<see cref="RecordAsync"/> only adds rows to the unit of work, so the rows are saved with the change they describe) and calls <see cref="NotifyAsync"/> <b>after</b> it.
/// </summary>
public interface IApplicationChangeLogService
{
    /// <summary>
    /// Adds a row per changed field. The application must have its event loaded. An application that was never sent (a draft) has no history, so nothing is added; neither is a field whose value
    /// did not change. The values of a field that <see cref="FieldChange.HideValues"/> are not stored. Nothing is saved here.
    /// </summary>
    Task<ChangeBatch> RecordAsync(
        CampApplication application, Guid? actorUserId, ChangeActor actor, IEnumerable<FieldChange> changes, Guid? changeRequestId = null, CancellationToken cancellationToken = default);

    /// <summary>Tells the organizer at once when his setting says so (after the save of the rows); the daily digest and "ne" need nothing here. A failure to send is logged, never raised to the parent. The marking of the rows and the queuing of the e-mail run in one transaction that is rolled back when either fails, so call it outside any other transaction: inside one, the outer transaction would still commit the marking.</summary>
    Task NotifyAsync(CampApplication application, ChangeBatch batch, CancellationToken cancellationToken = default);

    /// <summary>
    /// The history of an application, newest first: the parent who owns it, the organizer of its event and the admin read it (a draft has none, and nobody else sees it). <paramref name="hideSensitive"/>
    /// is the read of an AI assistant and of a key of the REST API without the access to sensitive data: the values of a question that is sensitive <b>now</b> (not when it was answered), of a question that is gone and the address of a representative stay back.
    /// </summary>
    Task<(List<ApplicationChangeLogItemResponse>? Items, string? Error, int StatusCode)> ListAsync(
        Guid applicationId, Guid userId, bool isAdmin, bool hideSensitive = false, CancellationToken cancellationToken = default);
}
