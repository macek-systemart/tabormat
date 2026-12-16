using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

/// <summary>What a parent may change in his application at the moment and until when (D-143).</summary>
public class ApplicationEditStateResponse
{
    public Guid ApplicationId { get; set; }

    public ApplicationEditMode Mode { get; set; }

    /// <summary>The last Prague calendar day the parent changes the sent application himself (the day of the date, inclusive); the deadline of the event.</summary>
    public DateTime Deadline { get; set; }

    /// <summary>Why the parent cannot change the application (<see cref="ApplicationEditMode.Closed"/>); null otherwise.</summary>
    public string? ClosedReason { get; set; }

    /// <summary>The questions the organizer marked "měnit po odeslání": the parent changes only these answers while <see cref="Mode"/> is <see cref="ApplicationEditMode.AfterSubmit"/>.</summary>
    public List<Guid> EditableCustomFieldIds { get; set; } = [];

    /// <summary>The application belongs to a minor child: the consent to a departure without an adult (D-146) makes sense. Null when the application has no date of birth.</summary>
    public bool? ChildIsMinor { get; set; }
}

/// <summary>One change in the history of an application (D-144): who, when and which field; the values only where the field is not sensitive.</summary>
public class ApplicationChangeLogItemResponse
{
    public Guid Id { get; set; }

    public DateTime ChangedAt { get; set; }

    public ChangeActor Actor { get; set; }

    public string FieldLabel { get; set; } = string.Empty;

    public string? OldValue { get; set; }

    public string? NewValue { get; set; }

    /// <summary>The field is sensitive: the history says only that it changed ("změněno"), the values are not kept.</summary>
    public bool ValuesHidden { get; set; }
}

/// <summary>The deadline of an event until which parents change sent applications themselves (D-143).</summary>
public class ParentEditDeadlineResponse
{
    public Guid CampId { get; set; }

    /// <summary>The day the organizer set; null while the default applies.</summary>
    public DateTime? Deadline { get; set; }

    /// <summary>The day that applies: the set one, else three days before the start of the event.</summary>
    public DateTime EffectiveDeadline { get; set; }

    /// <summary>True while the default (three days before the start) applies.</summary>
    public bool IsDefault { get; set; }
}

public class UpdateParentEditDeadlineRequest
{
    /// <summary>The last day (a calendar day) on which parents change sent applications; null restores the default (three days before the start).</summary>
    public DateTime? Deadline { get; set; }
}
