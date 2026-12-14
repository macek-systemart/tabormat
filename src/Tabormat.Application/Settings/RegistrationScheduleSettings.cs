namespace Tabormat.Application.Settings;

public class RegistrationScheduleSettings
{
    public const string SectionName = "RegistrationSchedule";

    public int IntervalMinutes { get; set; } = 15;
}
