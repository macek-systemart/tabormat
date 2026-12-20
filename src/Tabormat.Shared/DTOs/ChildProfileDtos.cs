using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

public sealed class ChildProfileDto
{
    public Guid Id { get; set; }
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public DateTime? DateOfBirth { get; set; }
    public Gender? Gender { get; set; }
    public string? Nationality { get; set; }
}

public sealed class MyChildrenResponse
{
    public List<ChildProfileDto> Profiles { get; set; } = [];
    public List<ChildApplicationSummary> Applications { get; set; } = [];
    public List<Guid> DraftsWithHandover { get; set; } = [];
}

public sealed class ChildApplicationSummary
{
    public Guid ApplicationId { get; set; }
    public Guid? ChildProfileId { get; set; }
    public Guid? DraftProfileId { get; set; }
    public Guid? SourceApplicationId { get; set; }
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string CampName { get; set; } = string.Empty;
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public int? Age { get; set; }
    public ApplicationStatus Status { get; set; }
    public bool IsDraft { get; set; }
}

public sealed class LinkChildApplicationRequest
{
    // Null creates a new profile from the application instead of linking an existing one.
    public Guid? ChildProfileId { get; set; }
}

public sealed class ChildProfileSelection
{
    public Guid ChildProfileId { get; set; }
    public Guid? SourceApplicationId { get; set; }
    public bool DocumentsConfirmed { get; set; }
    public long? ConfirmedDraftVersion { get; set; }
}

public sealed class ChildPrefillRequest
{
    public Guid CampId { get; set; }
    public Guid? IncludeSensitiveFromApplicationId { get; set; }
}

public sealed class ChildPrefillResponse
{
    public Guid? SourceApplicationId { get; set; }
    public string? SourceCampName { get; set; }
    public List<ApplicationCustomFieldValueItem> Answers { get; set; } = [];
    public List<string> AvailableSensitiveFields { get; set; } = [];
    // The sensitive fields are marked on GetChildInfoResponse itself. This envelope is never exposed to API keys.
    public GetChildInfoResponse? Sensitive { get; set; }
}
