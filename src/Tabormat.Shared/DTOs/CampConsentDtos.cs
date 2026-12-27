using System.ComponentModel.DataAnnotations;
using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

/// <summary>Missing settings on update stay unchanged. Custom, when supplied, replaces the selection, not the library.</summary>
public sealed class CampConsentSettings
{
    public ApplicationFieldMode? DataProcessing { get; set; }
    public ApplicationFieldMode? PrivacyPolicy { get; set; }
    public ApplicationFieldMode? Terms { get; set; }
    public List<CampCustomConsent>? Custom { get; set; }
}

public sealed record CampCustomConsent(Guid RevisionId, ApplicationFieldMode Mode);

/// <summary>Leave PreviousRevisionId empty for a new template; otherwise it must be its latest revision.</summary>
public sealed class CreateConsentRevisionRequest
{
    public Guid? PreviousRevisionId { get; set; }

    [Required(ErrorMessage = "Vyplňte název souhlasu."), StringLength(120, ErrorMessage = "Název smí mít nejvýše 120 znaků.")]
    public string Name { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vyplňte popisek souhlasu."), StringLength(500, ErrorMessage = "Popisek smí mít nejvýše 500 znaků.")]
    public string Description { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vyplňte znění souhlasu."), StringLength(10000, MinimumLength = 10, ErrorMessage = "Znění musí mít 10–10 000 znaků.")]
    public string Text { get; set; } = string.Empty;
}

public sealed record ConsentRevisionResponse(Guid RevisionId, Guid TemplateId, int Version, string Name, string Description, string Text);

public static class ConsentKeys
{
    public const string DataProcessing = "dataProcessing";
    public const string PrivacyPolicy = "privacyPolicy";
    public const string Terms = "terms";
}

/// <summary>Key is a built-in ConsentKeys value or the custom revision UUID. Description is the checkbox wording; Text is the full document.</summary>
public sealed record ConsentDefinition(string Key, ApplicationFieldMode Mode, string Name, string Description, string Text, int Version, int? PolicyVersion = null);

public sealed record ConsentAnswer(ConsentDefinition Definition, bool Accepted, DateTime? AcceptedAt);

/// <summary>Legacy submissions contain only the evidence still on file; missing wording and actor are not inferred.</summary>
public sealed record ConsentSubmission(DateTime SubmittedAt, Guid? SubmittedBy, List<ConsentAnswer> Answers, bool IsLegacy = false);
