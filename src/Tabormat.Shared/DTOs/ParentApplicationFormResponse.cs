namespace Tabormat.Shared.DTOs;

/// <summary>Current saved answers, not a snapshot of the submission. The parent tab and its PDF show the same fields.</summary>
public sealed record ParentApplicationFormResponse(
    string CampName, string OrganizerName, DateTime StartDate, DateTime EndDate, DateTime? SubmittedAt,
    List<ParentFormSection> Sections);

public sealed record ParentFormSection(string Title, List<ParentFormField> Fields);

public sealed record ParentFormField(string Label, string Value);
