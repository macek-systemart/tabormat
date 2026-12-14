namespace Tabormat.Application.Models;

/// <summary>One thing an application still lacks before it can be sent: a stable <see cref="Code"/>, a sentence for the person, and the names of the missing items where there are several.</summary>
public sealed record SubmissionGap(string Code, string Summary, IReadOnlyList<string> Items);

/// <summary>
/// What stands between an application and its submission (D-120). The checks are those of the submission and the rules of the forms (consents, birth number, health insurance),
/// read-only: <see cref="Gaps"/> is empty when the application can be sent. <see cref="CampId"/> is where the person continues in the application, and
/// <see cref="IsResubmission"/> says that the organizer asked for a completion (the wizard then opens with <c>?completion=</c>, otherwise with <c>?draft=</c>).
/// </summary>
public sealed record SubmissionChecklist(Guid ApplicationId, Guid CampId, IReadOnlyList<SubmissionGap> Gaps, bool IsResubmission = false);
