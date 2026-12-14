using Microsoft.Extensions.Options;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Settings;

namespace Tabormat.Api.Mcp;

/// <summary>
/// Builds what a text of a call may name (<see cref="McpTextAllowance"/>, D-120 R3) from the data of the caller, and judges the text arguments of a call against it. The platform
/// part needs no query: the domain of this instance (the host of <c>Frontend:BaseUrl</c>; since the one image it is also the host of the API, so that host is allowed as a whole)
/// and <c>Mcp:TrustedLinkHosts</c> (empty by default). A signed document link (<c>/api/mcp/links/</c>) on that host is still refused or warned of, by the check of the signed
/// link of its own (<see cref="McpOutboundTextGuard.ContainsSignedLink"/>), not by the list of hosts. The part of the organizer (the bank account and the IBAN of the billing
/// information, the web, the contact and login e-mail, the sender address of the own SMTP server) is read only when a text has something to explain, so an
/// ordinary call costs no query. MCP never writes the billing information or the mail settings (D-120, fourth correction round), and the organizer's web and contact
/// e-mail change only by a proposal of the profile that a person uses: the automatic use of proposals never uses one (<c>organizer_profile</c> is not
/// <see cref="Proposals.IMcpProposalKind.AutoApplicable"/>), so what the allowance is made of cannot be rewritten by the model that is judged by it.
/// </summary>
public sealed class McpTextAllowanceProvider(
    IOrganizerRepository organizers, IOrganizerBillingRepository billing, IUserRepository users, IOrganizerMailSettingsRepository mailSettings,
    IOptions<FrontendSettings> frontend, IOptions<PublicUrlsSettings> publicUrls, IOptions<McpSettings> settings)
{
    /// <summary>What every call may name: the domain of this instance and <c>Mcp:TrustedLinkHosts</c> (see the class). No query.</summary>
    public McpTextAllowance Platform()
    {
        var hosts = new[] { frontend.Value.BaseUrl }.Concat(settings.Value.TrustedLinkHosts);
        return McpTextAllowance.Empty.With([], hosts, []);
    }

    /// <summary>
    /// The host of the API of this installation: a signed document link on it is a signed link of the platform (warned of as such), not a foreign address. Since the one
    /// image it is the domain of the instance as well, which <see cref="Platform"/> allows as a whole.
    /// </summary>
    public HashSet<string> ApiHosts() =>
        new(new[] { McpOutboundTextGuard.HostOfAddress(publicUrls.Value.Api) }.OfType<string>(), StringComparer.Ordinal);

    /// <summary>The allowance of the caller: the platform's and the organizer's own.</summary>
    public Task<McpTextAllowance> ForCallerAsync(McpCaller caller, CancellationToken cancellationToken) =>
        ForOrganizerAsync(null, caller.UserId, cancellationToken);

    /// <summary>
    /// The allowance of an organizer: the platform's and the organizer's own. Without <paramref name="organizerId"/> it is the
    /// organizer of <paramref name="userId"/> (the caller of a tool); with it the organizer whose mailbox an administrator or the organizer reads (the draft of a reply, D-120).
    /// </summary>
    public async Task<McpTextAllowance> ForOrganizerAsync(Guid? organizerId, Guid userId, CancellationToken cancellationToken)
    {
        var allowance = Platform();
        var organizer = organizerId is { } id ? await organizers.GetByIdAsync(id, cancellationToken) : await organizers.GetByUserIdAsync(userId, cancellationToken);
        var user = await users.GetByIdAsync(organizer?.UserId ?? userId, cancellationToken);
        var mails = new List<string?> { user?.Email };
        var accounts = new List<string?>();
        var webs = new List<string?>();
        var links = new List<string?>();
        if (organizer is not null)
        {
            webs.Add(organizer.Website);
            mails.Add(organizer.ContactEmail);
            links.Add($"{publicUrls.Value.Api.TrimEnd('/')}/api/organizers/{organizer.Id}/logo");
            if (await billing.GetByOrganizerIdAsync(organizer.Id, cancellationToken) is { } billingInfo)
            {
                accounts.Add(billingInfo.BankAccount);
                accounts.Add(billingInfo.BankAccountIBAN);
            }

            mails.Add((await mailSettings.GetReadOnlyByOrganizerIdAsync(organizer.Id, cancellationToken))?.OwnFromEmail);
        }

        return allowance.With(accounts, webs, mails, links);
    }

    /// <summary>
    /// The first problem of the texts of a call, or none. Judged first against the platform alone, which settles the ordinary call without a query; a text that has something to
    /// explain is judged again against the allowance of the caller.
    /// </summary>
    public async Task<McpTextProblem> CheckAsync(McpCaller caller, IReadOnlyList<string> texts, bool birthNumberOnly, CancellationToken cancellationToken)
    {
        var platform = Platform();
        if (texts.All(text => McpOutboundTextGuard.Check(text, platform, birthNumberOnly) == McpTextProblem.None))
        {
            return McpTextProblem.None;
        }

        var allowance = await ForCallerAsync(caller, cancellationToken);
        foreach (var text in texts)
        {
            if (McpOutboundTextGuard.Check(text, allowance, birthNumberOnly) is var problem and not McpTextProblem.None)
            {
                return problem;
            }
        }

        return McpTextProblem.None;
    }
}
