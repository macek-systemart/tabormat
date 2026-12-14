namespace Tabormat.Domain.Entities;

/// <summary>An adult the parent allows to collect the child (D-145): the name, the relationship in the parent's own words (grandmother, aunt) and the phone. Personal data of an adult, so only the organizer of the event and the owner parent read it.</summary>
public class AuthorizedPickupPerson
{
    public const int NameMaxLength = 100;

    public const int RelationshipMaxLength = 50;

    public const int PhoneMaxLength = 30;

    public Guid Id { get; set; }

    public Guid ApplicationLogisticsId { get; set; }

    public string Name { get; set; } = string.Empty;

    public string Relationship { get; set; } = string.Empty;

    public string Phone { get; set; } = string.Empty;

    public int SortOrder { get; set; }

    public ApplicationLogistics ApplicationLogistics { get; set; } = null!;
}
