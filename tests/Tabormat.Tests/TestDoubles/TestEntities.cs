using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Tests.TestDoubles;

/// <summary>
/// Sdílené buildery entit pro unit testy služeb. Vyplní povinné vlastnosti rozumnými výchozími hodnotami;
/// test přepisuje jen to, na čem jeho scénář závisí (vlastník, stav, data tábora…).
/// </summary>
public static class TestEntities
{
    /// <summary>
    /// Pevný okamžik, od kterého se odvozují výchozí data a razítka entit (nikdy reálné hodiny). Test, jehož scénář
    /// závisí na vztahu k hodinám služby (tábor v budoucnosti, splatnost…), zadává data explicitně podle svého Now.
    /// </summary>
    public static readonly DateTime Anchor = new(2026, 6, 1, 8, 0, 0, DateTimeKind.Utc);

    public static User User(Guid id, UserRole role, string email = "user@example.com") => new()
    {
        Id = id,
        Email = email,
        PasswordHash = "hash",
        Role = role,
        CreatedAt = Anchor,
        UpdatedAt = Anchor
    };

    public static User Parent(Guid id, string email = "parent@example.com") => User(id, UserRole.Parent, email);

    /// <param name="withUser">Naváže i účet pořadatele (služby, které čtou e-mail nebo roli z Organizer.User).</param>
    public static Organizer Organizer(
        Guid userId,
        Guid? id = null,
        string organizationName = "Test Org",
        string contactEmail = "org@test.com",
        bool withUser = false) => new()
    {
        Id = id ?? Guid.NewGuid(),
        UserId = userId,
        OrganizationName = organizationName,
        ContactEmail = contactEmail,
        CreatedAt = Anchor,
        UpdatedAt = Anchor,
        User = withUser ? User(userId, UserRole.Organizer, contactEmail) : null!
    };

    /// <summary>Otevřený tábor (30 míst, 3 000 Kč) za měsíc na 14 dní; s pořadatelem, je-li zadán.</summary>
    public static Camp Camp(
        Guid id,
        Organizer? organizer = null,
        string name = "Test Camp",
        DateTime? startDate = null,
        int capacity = 30,
        decimal price = 3000m,
        bool allowWaitlist = true)
    {
        var start = startDate ?? Anchor.AddMonths(1);
        return new Camp
        {
            Id = id,
            OrganizerId = organizer?.Id ?? Guid.NewGuid(),
            Organizer = organizer!,
            Name = name,
            StartDate = start,
            EndDate = start.AddDays(14),
            Capacity = capacity,
            Price = price,
            Currency = "CZK",
            IsRegistrationOpen = true,
            AllowWaitlist = allowWaitlist,
            CreatedAt = Anchor,
            UpdatedAt = Anchor
        };
    }

    public static Camp CampWithOrganizer(Guid campId, Guid ownerUserId, Guid? organizerId = null, string name = "Test Camp") =>
        Camp(campId, Organizer(ownerUserId, organizerId), name);

    /// <summary>Přihláška k táboru; <paramref name="submittedAt"/> null = neodeslaný koncept.</summary>
    public static CampApplication Application(
        Guid id,
        Camp camp,
        Guid parentUserId,
        ApplicationStatus status = ApplicationStatus.New,
        DateTime? submittedAt = null,
        bool withParent = false) => new()
    {
        Id = id,
        CampId = camp.Id,
        Camp = camp,
        ParentId = parentUserId,
        Parent = withParent ? Parent(parentUserId) : null!,
        Status = status,
        SubmittedAt = submittedAt,
        // Den stará, aby testy změn poznaly posun UpdatedAt
        CreatedAt = Anchor.AddDays(-1),
        UpdatedAt = Anchor.AddDays(-1)
    };

    /// <summary>Fakturační údaje pořadatele (neplátce DPH s DIČ a českým účtem).</summary>
    public static OrganizerBillingInfo BillingInfo(Guid organizerId) => new()
    {
        Id = Guid.NewGuid(),
        OrganizerId = organizerId,
        BillingName = "Tábory s.r.o.",
        ICO = "12345678",
        DIC = "CZ12345678",
        Street = "Hlavní 1",
        City = "Praha",
        PostalCode = "110 00",
        Country = "Česká republika",
        BankAccount = "123456/0100"
    };
}
