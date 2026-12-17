using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Tests.TestDoubles;

/// <summary>
/// The history of the changes of a sent application (D-144) as a unit test sees it: it keeps what a service reported, like the real one it adds nothing for a draft or for a field that
/// did not change, and it sets the values of a hidden field aside (they are never in a row). A test reads <see cref="Reported"/> to see which fields a save changed.
/// </summary>
public sealed class RecordingChangeLog : IApplicationChangeLogService
{
    private readonly List<ApplicationChangeLog> _rows = [];

    /// <summary>The rows the services added, in order.</summary>
    public IReadOnlyList<ApplicationChangeLog> Rows => _rows;

    /// <summary>The keys of the changed fields, in order.</summary>
    public IReadOnlyList<string> Reported => _rows.Select(r => r.FieldKey).ToList();

    /// <summary>How many times the organizer would have been told at once.</summary>
    public int NotifyCalls { get; private set; }

    /// <summary>What the organizer's setting says; the digest is the default.</summary>
    public ChangeNotificationMode Mode { get; set; } = ChangeNotificationMode.Digest;

    public Task<ChangeBatch> RecordAsync(
        CampApplication application, Guid? actorUserId, ChangeActor actor, IEnumerable<FieldChange> changes, Guid? changeRequestId = null, CancellationToken cancellationToken = default)
    {
        if (application.SubmittedAt is null)
        {
            return Task.FromResult(ChangeBatch.Empty);
        }

        var rows = changes.Where(c => c.IsChange).Select(c => new ApplicationChangeLog
        {
            Id = Guid.NewGuid(),
            ApplicationId = application.Id,
            ChangedAt = ApplicationFixtureDefaults.Now,
            ActorUserId = actorUserId,
            Actor = actor,
            FieldKey = c.Key,
            FieldLabel = c.Label,
            OldValue = c.HideValues ? null : FieldChange.Normalize(c.OldValue),
            NewValue = c.HideValues ? null : FieldChange.Normalize(c.NewValue),
            ValuesHidden = c.HideValues,
            ChangeRequestId = changeRequestId,
        }).ToList();
        _rows.AddRange(rows);
        return Task.FromResult(rows.Count == 0 ? ChangeBatch.Empty : new ChangeBatch(rows, Mode));
    }

    public Task NotifyAsync(CampApplication application, ChangeBatch batch, CancellationToken cancellationToken = default)
    {
        if (batch.HasChanges && batch.Mode == ChangeNotificationMode.Immediate)
        {
            NotifyCalls++;
        }

        return Task.CompletedTask;
    }

    public Task<(List<ApplicationChangeLogItemResponse>? Items, string? Error, int StatusCode)> ListAsync(
        Guid applicationId, Guid userId, bool isAdmin, bool hideSensitive = false, CancellationToken cancellationToken = default) =>
        Task.FromResult<(List<ApplicationChangeLogItemResponse>?, string?, int)>((new List<ApplicationChangeLogItemResponse>(), null, 200));
}
