using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Services;

/// <summary>
/// One application a message is about: the child, the guardian and what the parent is still missing (the items of the readiness for the parent). <paramref name="Applies"/> is false for an application
/// the readiness does not apply to (a draft, a rejected, a cancelled one): its empty list is no "nothing is missing" but "there is nothing to complete".
/// </summary>
public sealed record ReplyRecipient(Guid ApplicationId, string? ChildName, string? GuardianName, IReadOnlyList<ReadinessItemResponse> Items, bool Applies = true);

/// <summary>
/// The values of the variables of a quick reply or a bulk e-mail (<see cref="ReplyVariables"/>, D-125) for one message. A message goes to one address: where a parent has more applications to the
/// event (siblings), one message covers all of them, so the names are listed ("Eliška a Tomáš"), what is missing is listed by child, and the link leads to the list of the applications.
/// </summary>
public static class ReplyVariableValues
{
    /// <summary>What <c>{{missingItems}}</c> says when nothing is missing, so a reminder never ends with an empty list.</summary>
    public const string NothingMissing = "Momentálně u přihlášky nic nechybí.";

    /// <summary>What <c>{{missingItems}}</c> says when none of the applications is in a state where anything is completed (a rejected or cancelled one): "nothing is missing" would be a claim about a place that is not his.</summary>
    public const string NothingToComplete = "U přihlášky se teď nic nedoplňuje.";

    public static Dictionary<string, string> For(Camp camp, IReadOnlyList<ReplyRecipient> recipients, string applicationUrl, string applicationsUrl) =>
        new()
        {
            [ReplyVariables.ChildName] = JoinNames(recipients.Select(r => r.ChildName)),
            [ReplyVariables.GuardianName] = recipients.Select(r => r.GuardianName).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)) ?? string.Empty,
            [ReplyVariables.CampName] = camp.Name,
            [ReplyVariables.CampTerm] = CzechFormat.Term(camp.StartDate, camp.EndDate),
            [ReplyVariables.MissingItems] = MissingItems(recipients),
            [ReplyVariables.ApplicationUrl] = recipients.Count == 1 ? applicationUrl : applicationsUrl,
        };

    /// <summary>"Eliška", "Eliška a Tomáš", "Eliška, Tomáš a Anna"; a name that is not known is left out.</summary>
    public static string JoinNames(IEnumerable<string?> names)
    {
        var list = names.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!.Trim()).Distinct(StringComparer.CurrentCultureIgnoreCase).ToList();
        return list.Count switch
        {
            0 => string.Empty,
            1 => list[0],
            _ => $"{string.Join(", ", list.Take(list.Count - 1))} a {list[^1]}",
        };
    }

    /// <summary>
    /// What the parent is missing as a list of lines, one "- sentence (detail)" per item the parent has to resolve; the items that wait for the organizer or are done are not asked of the parent.
    /// With several applications each child has a heading and only the children who lack something are listed.
    /// </summary>
    public static string MissingItems(IReadOnlyList<ReplyRecipient> recipients)
    {
        static IEnumerable<string> Lines(ReplyRecipient recipient) =>
            recipient.Items.Where(i => i.Severity == ReadinessSeverity.Missing).Select(Line);

        var nothing = recipients.Any(r => r.Applies) ? NothingMissing : NothingToComplete;
        if (recipients.Count == 1)
        {
            var lines = Lines(recipients[0]).ToList();
            return lines.Count == 0 ? nothing : string.Join('\n', lines);
        }

        var sections = recipients
            .Select(r => (Recipient: r, Lines: Lines(r).ToList()))
            .Where(x => x.Lines.Count > 0)
            .Select(x => $"{(string.IsNullOrWhiteSpace(x.Recipient.ChildName) ? "Přihláška" : x.Recipient.ChildName!.Trim())}:\n{string.Join('\n', x.Lines)}")
            .ToList();
        return sections.Count == 0 ? nothing : string.Join("\n\n", sections);
    }

    private static string Line(ReadinessItemResponse item)
    {
        var detail = item.Detail?.ReplaceLineEndings(" ").Trim();
        return string.IsNullOrEmpty(detail) ? $"- {item.Label}" : $"- {item.Label} ({detail})";
    }
}
