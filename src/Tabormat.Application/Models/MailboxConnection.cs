using Tabormat.Shared.Enums;

namespace Tabormat.Application.Models;

/// <summary>
/// The connection details of an organizer's own mailbox as the test and the download use them (E5, D-100), with the plain password. It lives only
/// for one connection and is never logged: <see cref="ToString"/> says nothing of it (a record would print every property).
/// </summary>
public sealed record MailboxConnection(
    MailboxProtocol Protocol, string Host, int Port, OwnSmtpSecurity Security, string Username, string Password, string Folder)
{
    public override string ToString() => nameof(MailboxConnection);
}

/// <summary>
/// The details of the mailbox that a test checked (E5, D-100), password as the stored cipher text. A verification applies only to exactly these:
/// the repository sets it only while the stored ones still equal them, so a change that arrives during the test is never verified untested.
/// </summary>
public sealed record MailboxTestedDetails(
    MailboxProtocol Protocol, string Host, int Port, OwnSmtpSecurity Security, string Username, string Folder, string? PasswordCipher);

/// <summary>
/// Where the download of a mailbox starts (E5, D-100): everything the mailbox holds now is old and stays where it is. IMAP: the folder's UIDVALIDITY and
/// the last UID there is; POP3: the UIDLs of the messages there are.
/// </summary>
public sealed record MailboxBaseline(long? UidValidity, long? LastUid, IReadOnlyList<string> Uidls)
{
    public override string ToString() => nameof(MailboxBaseline);
}

/// <summary>The outcome of a test of a mailbox: success (with the number of messages and, when asked, the starting point), or the failure's category.</summary>
public sealed record MailboxTestResult(bool Success, string? Category, int MessageCount, MailboxBaseline? Baseline)
{
    public static MailboxTestResult Passed(int messageCount, MailboxBaseline? baseline) => new(true, null, messageCount, baseline);

    public static MailboxTestResult Failed(string category) => new(false, category, 0, null);

    public override string ToString() => Success ? "MailboxTestResult passed" : $"MailboxTestResult failed ({Category})";
}
