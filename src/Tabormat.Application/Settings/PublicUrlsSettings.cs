namespace Tabormat.Application.Settings;

/// <summary>
/// The public addresses of the platform the API writes into what leaves it (section <c>PublicUrls</c>, D-107, D-108): the logo in the signature of
/// an e-mail and later the issuer of the OAuth sign-in. Environment variable <c>PublicUrls__Api</c> (docs/ARCHITECTURE.md §9).
/// </summary>
public class PublicUrlsSettings
{
    public const string SectionName = "PublicUrls";

    /// <summary>
    /// The address the API is reached at from outside, absolute and without a closing slash (<c>https://tabory.example.cz</c>). The default is the API of the
    /// local development stack; outside the local environments <see cref="PublicUrlsSettingsValidator"/> refuses it.
    /// </summary>
    public string Api { get; set; } = "http://localhost:5269";
}
