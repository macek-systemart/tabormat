namespace Tabormat.Shared;

/// <summary>
/// The consent of a parent that a minor child leaves without an accompanying adult (D-146). It is a legal act of the parent in the organizer's own wording
/// (<c>OrganizerConsentTexts.SelfDepartureText</c>; Tabormat ships none), so only a minor has it.
/// </summary>
public static class SelfDepartureRules
{
    /// <summary>The heading of the consent where the parent gives it and where the organizer writes its text.</summary>
    public const string Title = "Souhlas se samostatným odjezdem dítěte";

    /// <summary>
    /// The same for a child whose date of birth may not be known (the event does not ask for it, or the parent left it out): null then. Nobody knows whether the child is a minor, so the
    /// consent is neither offered nor taken.
    /// </summary>
    public static bool? IsMinorOn(DateTime? dateOfBirth, DateTime day) => dateOfBirth is { } known ? IsMinorOn(known, day) : null;

    /// <summary>Whether a child born on <paramref name="dateOfBirth"/> is still a minor on <paramref name="day"/> (a child becomes an adult at the start of the day of the 18th birthday).</summary>
    public static bool IsMinorOn(DateTime dateOfBirth, DateTime day)
    {
        var birth = dateOfBirth.Date;
        var adultFrom = birth.AddYears(18);
        return day.Date < adultFrom;
    }
}
