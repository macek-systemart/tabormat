using Tabormat.Shared.Enums;

namespace Tabormat.Domain.Entities;

// The parent's address book, not a participant record. Applications keep their own ChildInfo.
public sealed class ChildProfile
{
    public Guid Id { get; set; }
    public Guid ParentId { get; set; }
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public DateTime? DateOfBirth { get; set; }
    public Gender? Gender { get; set; }
    public string? Nationality { get; set; }
}

public sealed class ChildProfileLink
{
    public Guid ApplicationId { get; set; }
    public Guid ChildProfileId { get; set; }
    public Guid? SourceApplicationId { get; set; }
    public Application Application { get; set; } = null!;
    public ChildProfile Profile { get; set; } = null!;
}
