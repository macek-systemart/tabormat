namespace Tabormat.Infrastructure.MailSending;

/// <summary>
/// Recipient addresses are personal data and must not reach the logs in full (Seq and the container logs outlive the
/// retention of <c>EmailLogs</c> and the erasure of an account). A log line carries the message id and this masked form.
/// </summary>
internal static class EmailAddressMasking
{
    /// <summary>"jana.novakova@example.com" becomes "j***@example.com"; anything that is not an address becomes "***".</summary>
    public static string Mask(string? address)
    {
        var at = address?.LastIndexOf('@') ?? -1;
        return at > 0 ? $"{address![0]}***{address[at..]}" : "***";
    }
}
