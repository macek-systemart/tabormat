namespace Tabormat.Domain.Entities;

public class OrganizerBillingInfo
{
    public Guid Id { get; set; }

    public Guid OrganizerId { get; set; }

    public string BillingName { get; set; } = string.Empty;

    public string? ICO { get; set; }

    public string? DIC { get; set; }

    public string Street { get; set; } = string.Empty;

    public string City { get; set; } = string.Empty;

    public string PostalCode { get; set; } = string.Empty;

    public string Country { get; set; } = "CZ";

    public string? BankAccount { get; set; }

    public string? BankAccountIBAN { get; set; }

    public Organizer Organizer { get; set; } = null!;
}
