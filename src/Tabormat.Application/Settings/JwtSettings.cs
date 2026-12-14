namespace Tabormat.Application.Settings;

public class JwtSettings
{
    public const string SectionName = "JwtSettings";

    /// <summary>
    /// The secret key used for signing JWT tokens.
    /// </summary>
    public string SecretKey { get; set; } = string.Empty;

    /// <summary>
    /// The issuer of the JWT token.
    /// </summary>
    public string Issuer { get; set; } = string.Empty;

    /// <summary>
    /// The audience of the JWT token.
    /// </summary>
    public string Audience { get; set; } = string.Empty;

    /// <summary>
    /// The expiration time of the JWT token in minutes.
    /// </summary>
    public int ExpirationMinutes { get; set; } = 60;
}
