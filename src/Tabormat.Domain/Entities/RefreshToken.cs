namespace Tabormat.Domain.Entities;

public class RefreshToken
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    /// <summary>A concurrent rotation can commit after revocation. Only sessions predating stamp binding have no stamp.</summary>
    public Guid? UserSecurityStamp { get; set; }
    public string TokenHash { get; set; } = string.Empty;
    public DateTime ExpiresAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? RevokedAt { get; set; }

    /// <summary>
    /// Relace (přihlášení), do které token patří: rotace předá <see cref="FamilyId"/> dál. Opakované předložení
    /// odvolaného tokenu odvolá všechny aktivní tokeny rodiny (kradený token je po první rotaci vidět).
    /// </summary>
    public Guid FamilyId { get; set; }

    /// <summary>Absolutní konec relace: rotace ho jen kopíruje, takže relace nejde prodlužovat donekonečna.</summary>
    public DateTime SessionExpiresAt { get; set; }
    public User User { get; set; } = null!;
}
