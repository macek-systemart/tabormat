namespace Tabormat.Application.Settings;

/// <summary>
/// Cost of the BCrypt hashes of passwords. Production runs at <see cref="ProductionWorkFactor"/> (the default of the key, so a
/// stack that does not set it hashes at 12); the local environments (<see cref="StrictConfiguration"/>) may lower it, because
/// a hash at 12 costs 0.25 to 0.4 s of CPU and the integration and e2e tests register and sign in thousands of accounts
/// (D-135). <see cref="PasswordHashingSettingsValidator"/> keeps every other environment at 12 or more.
/// </summary>
public class PasswordHashingSettings
{
    public const string SectionName = "Security";

    /// <summary>The work factor of the hashes made in production; the stored hashes of the real accounts have it.</summary>
    public const int ProductionWorkFactor = 12;

    /// <summary>The lowest value BCrypt.Net accepts, used by the tests.</summary>
    public const int LowestWorkFactor = 4;

    /// <summary>The highest value BCrypt.Net accepts.</summary>
    public const int HighestWorkFactor = 31;

    /// <summary>Config key <c>Security:PasswordHashWorkFactor</c> (env <c>Security__PasswordHashWorkFactor</c>).</summary>
    public int PasswordHashWorkFactor { get; set; } = ProductionWorkFactor;
}
