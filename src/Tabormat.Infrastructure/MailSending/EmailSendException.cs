namespace Tabormat.Infrastructure.MailSending;

/// <summary>
/// An e-mail did not go out and the cause is the SMTP server it was sent through, not the message: the category is a text of
/// <c>EmailEventCategories</c>, <see cref="Failure"/> is what the log and the outbox may keep (the type of the failure and its SMTP codes; the
/// text a server answered is never kept, D-103). A <see cref="RetryAfter"/> means nothing was tried: the circuit breaker of that server is open,
/// and the e-mail is to wait that long without using up an attempt.
/// </summary>
public sealed class EmailSendException(string category, string failure, TimeSpan? retryAfter = null) : Exception($"{category}: {failure}")
{
    public string Category { get; } = category;

    public string Failure { get; } = failure;

    public TimeSpan? RetryAfter { get; } = retryAfter;
}
