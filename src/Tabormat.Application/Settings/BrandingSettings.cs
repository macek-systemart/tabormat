namespace Tabormat.Application.Settings;

/// <summary>What the instance shows about the software Tabormat (section <c>Branding</c>).</summary>
public class BrandingSettings
{
    public const string SectionName = "Branding";

    /// <summary>Whether the footer and the page About link to the support of the project (<c>Branding__ShowSupportLink</c>, default true).</summary>
    public bool ShowSupportLink { get; set; } = true;
}
