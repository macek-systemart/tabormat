namespace Tabormat.Application.Settings;

public class OverdueInvoiceSettings
{
    public const string SectionName = "OverdueInvoice";

    public int RunHourUtc { get; set; } = 2;
    public int RunMinuteUtc { get; set; } = 0;
}
