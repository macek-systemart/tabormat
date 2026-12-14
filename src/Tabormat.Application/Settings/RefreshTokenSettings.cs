namespace Tabormat.Application.Settings;

public class RefreshTokenSettings
{
    public const string SectionName = "RefreshTokenSettings";

    /// <summary>Platnost jednoho refresh tokenu (posouvá se rotací).</summary>
    public int ExpirationDays { get; set; } = 7;

    /// <summary>Absolutní strop relace od přihlášení: rotace ho nepřekročí.</summary>
    public int MaxSessionDays { get; set; } = 30;
}
