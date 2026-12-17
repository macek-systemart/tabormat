using System.Globalization;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Services;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Components.Organizer.Inbox;

/// <summary>The texts of the mailbox that the list and the detail of an e-mail write the same way (D-101).</summary>
public static class InboxLabels
{
    public const string NoSubject = "(bez předmětu)";

    public const string UnknownSender = "(neznámý odesílatel)";

    private static readonly CultureInfo Czech = CultureInfo.GetCultureInfo("cs-CZ");

    /// <summary>
    /// The date of a row of the list (B-293, D-103), as a mail client writes it: the time ("14:05") for an e-mail of today, the day ("2. 12.") for one
    /// of this year, the whole date ("02.12.2025") for an older one. Everything in Prague time, so the day changes at the midnight of Prague.
    /// </summary>
    public static string ListDate(DateTime receivedAt, DateTimeOffset now)
    {
        var received = PragueTime.ToPrague(receivedAt);
        var today = PragueTime.ToPrague(now.UtcDateTime);
        return received.Date == today.Date ? received.ToString("HH:mm", Czech)
            : received.Year == today.Year ? received.ToString("d. M.", Czech)
            : received.ToString("dd.MM.yyyy", Czech);
    }

    /// <summary>"3 zprávy" (the number is part of the text).</summary>
    public static string Messages(int count) => CzechPlural.Format(count, "zpráva", "zprávy", "zpráv");

    /// <summary>"2 konverzace" (the number is part of the text).</summary>
    public static string Conversations(int count) => CzechPlural.Format(count, "konverzace", "konverzace", "konverzací");

    /// <summary>"Vybráno: 2 konverzace".</summary>
    public static string Selected(int count) => $"Vybráno: {Conversations(count)}";

    /// <summary>The sender as a person reads him: the name the sender wrote, otherwise the address.</summary>
    public static string Sender(string? name, string? address) =>
        !string.IsNullOrWhiteSpace(name) ? name.Trim()
        : !string.IsNullOrWhiteSpace(address) ? address.Trim()
        : UnknownSender;

    public static string Subject(string? subject) => string.IsNullOrWhiteSpace(subject) ? NoSubject : subject.Trim();

    /// <summary>"3 nepřečtené zprávy" (the number is part of the text).</summary>
    public static string Unread(int count) =>
        CzechPlural.Format(count, "nepřečtená zpráva", "nepřečtené zprávy", "nepřečtených zpráv");

    /// <summary>"2 nepřečtené", next to the number of the messages of a conversation.</summary>
    public static string UnreadShort(int count) => CzechPlural.Format(count, "nepřečtená", "nepřečtené", "nepřečtených");

    /// <summary>"1 nepřiřazená zpráva", of a conversation whose other messages belong somewhere.</summary>
    public static string Unassigned(int count) => CzechPlural.Format(count, "nepřiřazená zpráva", "nepřiřazené zprávy", "nepřiřazených zpráv");

    /// <summary>The start of the last message of a conversation; a sent one says so ("Odchozí: Dobrý den, …"; not "Odesláno", which is a state of the delivery).</summary>
    public static string LastMessage(MailThreadSummaryResponse thread) =>
        string.IsNullOrWhiteSpace(thread.LastMessagePreview) ? string.Empty
        : thread.LastMessageDirection == MailDirection.Sent ? $"Odchozí: {thread.LastMessagePreview}"
        : thread.LastMessagePreview;

    /// <summary>"2 přílohy".</summary>
    public static string Attachments(int count) => CzechPlural.Format(count, "příloha", "přílohy", "příloh");

    /// <summary>
    /// Who the sender of the e-mail is for the application a candidate stands for ("" when he is nobody of it). Only the e-mail of the parent's account is said to be the parent's: the address of a
    /// guardian is a text the parent wrote and nobody verified, so it is a suggestion with no trust (D-121).
    /// </summary>
    public static string SenderMatch(InboxSenderMatch match) => match switch
    {
        InboxSenderMatch.Parent => "Odesílatel je rodič",
        InboxSenderMatch.PrimaryGuardian or InboxSenderMatch.SecondaryGuardian => "Neověřená adresa zástupce",
        _ => string.Empty,
    };

    /// <summary>How the e-mail got where it belongs ("" when it is not assigned).</summary>
    public static string AssignmentSource(InboundAssignmentSource source) => source switch
    {
        InboundAssignmentSource.Thread => "podle vlákna e-mailů",
        InboundAssignmentSource.Manual => "ručně",
        _ => string.Empty,
    };

    /// <summary>
    /// What a failed action of the mailbox tells the organizer: the server's message (also of a status the contract does not declare, like the 409
    /// of a document already there, and the messages of an invalid field), a failed connection, otherwise the caller's text.
    /// </summary>
    public static string Failure(Exception exception, string fallback) =>
        exception is ApiException or FileDownloadException
            ? ApiServerError.MessageWithValidationOr(exception, fallback)
            : ApiServerError.Describe(exception, fallback).Message;

    /// <summary>"Ondřej Testový · Letní tábor" (either part may be missing).</summary>
    public static string ChildAndCamp(string? childName, string? campName) =>
        string.IsNullOrWhiteSpace(childName) ? campName ?? string.Empty
        : string.IsNullOrWhiteSpace(campName) ? childName
        : $"{childName} · {campName}";
}
