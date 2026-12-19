using Tabormat.Domain.Entities;

namespace Tabormat.Application.Interfaces;

/// <summary>
/// The brand of the instance: the name, the short name, the logo and the colour of its one organization (<c>Organizer</c>, written by the first-run setup and
/// the profile). The brand is the organization only while the instance has exactly one; with none (before the setup) or several (the tests and development,
/// <c>Instance:AllowMultipleOrganizers</c>) it is the neutral brand of the software, <see cref="BrandInfo.Neutral"/>. The public demo keeps the brand of its
/// sample organization (the oldest one) beside the trial organizations of its visitors.
/// </summary>
public interface IBrandingService
{
    /// <summary>
    /// The organization that is the brand of the instance (the public demo: its sample organization), or null when there is none or, outside the demo, several.
    /// What belongs to "the organization of the instance" besides the brand (the single event mode of the home page) reads it here, so it is one rule.
    /// </summary>
    Task<Organizer?> GetBrandOrganizerAsync(CancellationToken cancellationToken = default);

    /// <summary>The brand of the instance for everybody: the stylesheet, the manifest, the e-mails without an event and a visitor who is not signed in.</summary>
    Task<BrandInfo> GetAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// The brand the signed-in account <paramref name="email"/> sees: on the demo an account of a trial organization sees that organization, as it would on an
    /// instance of its own; anybody else (and everybody outside a demo) the brand of the instance.
    /// </summary>
    Task<BrandInfo> GetForAccountAsync(string? email, CancellationToken cancellationToken = default);
}

/// <summary>
/// The brand of the instance; all null = the neutral brand (the name Tabormat, the default green, no logo). <paramref name="LogoUrl"/> is the public address of
/// the logo with its version (<c>/api/organizers/{id}/logo?v=…</c>, a replaced logo gets a new one), <paramref name="BrandColor"/> <c>#RRGGBB</c> upper-case.
/// </summary>
public sealed record BrandInfo(string? Name, string? ShortName, string? LogoUrl, string? BrandColor)
{
    /// <summary>The name of the software: the name of an instance without a brand.</summary>
    public const string SoftwareName = "Tabormat";

    public static BrandInfo Neutral { get; } = new(null, null, null, null);

    /// <summary>The name of the organization, or of the software without a brand: the header and the sender of the e-mails of the instance.</summary>
    public string DisplayName => Name ?? SoftwareName;

    /// <summary>
    /// The name the instance goes by where it is short: the short name of the organization, its name, or the name of the software (the end of the title of
    /// a page, the name of the MCP resource and of the connector in an AI application).
    /// </summary>
    public string AppName => ShortName ?? Name ?? SoftwareName;
}
