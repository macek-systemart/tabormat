using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Tests.TestDoubles;

/// <summary>
/// Minimální platné entity pro testy repozitářů nad <see cref="InMemoryDb"/>. Každé volání dává nová Id a unikátní
/// e-maily, takže lze v jednom testu založit víc pořadatelů nebo rodičů. Vlastnosti, na kterých test stojí,
/// nastaví test sám po vytvoření.
/// </summary>
public static class TestData
{
    public static User User(UserRole role = UserRole.Parent) => new()
    {
        Id = Guid.NewGuid(), Email = $"{role.ToString().ToLowerInvariant()}-{Guid.NewGuid():N}@tabor.cz",
        PasswordHash = "hash", Role = role, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
    };

    /// <summary>Účet pořadatele, pořadatel a jeho tábor; uložit lze najednou přes <c>SeedAsync(o.Entities)</c>.</summary>
    public static OrganizerWithCamp OrganizerWithCamp(string campName = "Letní tábor")
    {
        var user = User(UserRole.Organizer);
        var organizer = new Organizer
        {
            Id = Guid.NewGuid(), UserId = user.Id, OrganizationName = "Oddíl Jestřáb", ContactEmail = user.Email,
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        };
        var camp = new Camp
        {
            Id = Guid.NewGuid(), OrganizerId = organizer.Id, Name = campName,
            StartDate = new DateTime(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc), EndDate = new DateTime(2026, 7, 14, 0, 0, 0, DateTimeKind.Utc),
            Capacity = 30, Price = 5000m, Currency = "CZK", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        };
        return new OrganizerWithCamp(user, organizer, camp);
    }

    public static CampApplication Application(Guid campId, Guid parentId, DateTime? submittedAt = null) => new()
    {
        Id = Guid.NewGuid(), CampId = campId, ParentId = parentId, Status = ApplicationStatus.New, SubmittedAt = submittedAt,
        CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
    };
}

public sealed record OrganizerWithCamp(User User, Organizer Organizer, Camp Camp)
{
    public object[] Entities => [User, Organizer, Camp];
}
