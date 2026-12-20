namespace Tabormat.Shared;

/// <summary>Completed years on a calendar date, with 29 February birthdays on 28 February in non-leap years.</summary>
public static class Age
{
    public static int At(DateOnly dateOfBirth, DateOnly referenceDate)
    {
        var age = referenceDate.Year - dateOfBirth.Year;
        return referenceDate < dateOfBirth.AddYears(age) ? age - 1 : age;
    }
}
