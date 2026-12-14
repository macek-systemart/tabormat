using Tabormat.Shared.Enums;

namespace Tabormat.Domain.Entities;

/// <summary>
/// One change of one field of an application after it was sent (D-144): who, when and which field. The values are kept only for fields that are not sensitive; for the birth number, the health
/// insurance company, the health fields, a question the organizer marked sensitive and the free texts (a note, the persons who may collect the child) the log says only that it changed
/// (<see cref="ValuesHidden"/>), so the history is no second copy of what the application protects. The row lives and dies with the application.
/// </summary>
public class ApplicationChangeLog
{
    public const int FieldKeyMaxLength = 100;

    public const int FieldLabelMaxLength = 200;

    public const int ValueMaxLength = 500;

    public Guid Id { get; set; }

    public Guid ApplicationId { get; set; }

    public DateTime ChangedAt { get; set; }

    /// <summary>The user who made the change; null where the account was erased.</summary>
    public Guid? ActorUserId { get; set; }

    public ChangeActor Actor { get; set; }

    /// <summary>A stable key of the field (<c>child.firstName</c>, <c>guardian.primary.phone</c>, <c>customField:{id}</c>, <c>logistics.outbound</c>).</summary>
    public string FieldKey { get; set; } = string.Empty;

    /// <summary>The name of the field as the user read it when it changed.</summary>
    public string FieldLabel { get; set; } = string.Empty;

    public string? OldValue { get; set; }

    public string? NewValue { get; set; }

    /// <summary>The values are not kept (a sensitive field): the log says only that the field changed.</summary>
    public bool ValuesHidden { get; set; }

    /// <summary>The request of the parent whose approval made the change; null for a change the parent made himself.</summary>
    public Guid? ChangeRequestId { get; set; }

    /// <summary>When the organizer was told by the digest or at once, or when no telling was needed (his setting is "ne"); null while the change waits for the digest.</summary>
    public DateTime? NotifiedAt { get; set; }

    public Application Application { get; set; } = null!;
}
