namespace Tabormat.Shared;

/// <summary>
/// The rules of a camp's registration schedule (B-014): when the scheduler opens and closes the registration
/// (<c>RegistrationScheduleBackgroundService</c>, D-019, D-031). The API and the camp form read the same rules, each with
/// the field the message belongs to:
/// <list type="bullet">
/// <item>an opening or closing time that is new or changed must be in the future; one kept as stored may have passed
/// already (the schedule ran, an edit sends it back unchanged) and either can always be cleared;</item>
/// <item>the opening is before the closing;</item>
/// <item>both are at the latest on the last day of the event (Prague calendar day).</item>
/// </list>
/// All instants are UTC.
/// </summary>
public static class RegistrationScheduleRules
{
    public const string FromField = "RegistrationOpenFrom";
    public const string ToField = "RegistrationOpenTo";

    public const string FromInPastError = "Otevření registrace nesmí být v minulosti.";
    public const string ToInPastError = "Uzavření registrace nesmí být v minulosti.";
    public const string ToNotAfterFromError = "Uzavření registrace musí být později než její otevření.";
    public const string FromAfterEventError = "Registrace se musí otevřít nejpozději v poslední den akce.";
    public const string ToAfterEventError = "Registrace se musí uzavřít nejpozději v poslední den akce.";

    /// <param name="from">The requested opening, or null for none.</param>
    /// <param name="to">The requested closing, or null for none.</param>
    /// <param name="eventEndsBeforeUtc">The instant the day after the event's last day starts in Prague (exclusive bound);
    /// null when the end date is not known yet (the form reports it on its own).</param>
    /// <param name="nowUtc">The current instant.</param>
    /// <param name="storedFrom">The opening stored now (null for a new camp).</param>
    /// <param name="storedTo">The closing stored now (null for a new camp).</param>
    /// <returns>The problems in the order they are checked, field → Czech message; empty when the schedule is valid.</returns>
    public static IReadOnlyList<(string Field, string Message)> Check(
        DateTime? from,
        DateTime? to,
        DateTime? eventEndsBeforeUtc,
        DateTime nowUtc,
        DateTime? storedFrom = null,
        DateTime? storedTo = null)
    {
        var problems = new List<(string Field, string Message)>();

        if (from is { } f && f != storedFrom && f <= nowUtc)
            problems.Add((FromField, FromInPastError));
        else if (from is { } f2 && eventEndsBeforeUtc is { } end && f2 >= end)
            problems.Add((FromField, FromAfterEventError));

        if (to is { } t && t != storedTo && t <= nowUtc)
            problems.Add((ToField, ToInPastError));
        else if (from is { } open && to is { } close && close <= open)
            problems.Add((ToField, ToNotAfterFromError));
        else if (to is { } t2 && eventEndsBeforeUtc is { } end && t2 > end)
            problems.Add((ToField, ToAfterEventError));

        return problems;
    }
}
