namespace Tabormat.Application.Settings;

/// <summary>Ověření e-mailu kódem po registraci (D-059).</summary>
public class EmailVerificationSettings
{
    public const string SectionName = "EmailVerification";

    /// <summary>Jak dlouho kód z e-mailu platí.</summary>
    public int CodeLifetimeMinutes { get; set; } = 30;

    /// <summary>Kolik pokusů o zadání kód snese; pak je potřeba nový kód.</summary>
    public int MaxAttempts { get; set; } = 5;

    /// <summary>Kolik kódů účet dostane za hodinu (registrace i „Poslat nový kód“); další se tiše neposílají.</summary>
    public int MaxCodesPerHour { get; set; } = 5;
}
