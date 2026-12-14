namespace Tabormat.Shared.DTOs;

/// <summary>
/// What every visitor may know about the instance (<c>GET api/system/instance</c>, anonymous): its brand for the titles of the pages, the logo and the colours
/// (<paramref name="OrganizationName"/>, <paramref name="ShortName"/>, <paramref name="LogoUrl"/>, <paramref name="BrandColor"/> <c>#RRGGBB</c>), the build
/// for the footer and the page About (<paramref name="Version"/>, <paramref name="GitSha"/>) and whether the footer links to the support of the project
/// (<paramref name="ShowSupportLink"/>, <c>Branding__ShowSupportLink</c>). The brand fields are null while the instance has no brand (the brand is the one
/// organization of the instance; none or several of them = the neutral brand of the software).
/// </summary>
public sealed record InstanceInfoResponse(
    string? OrganizationName,
    string? ShortName,
    string? LogoUrl,
    string? BrandColor,
    string Version,
    string GitSha,
    bool ShowSupportLink);
