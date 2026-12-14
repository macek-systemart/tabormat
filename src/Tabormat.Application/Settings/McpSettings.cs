using Tabormat.Application.Security;

namespace Tabormat.Application.Settings;

/// <summary>
/// The MCP server and the OAuth sign-in in front of it (section <c>Mcp</c>, D-108). The address of the server is not here: it is
/// <c>{PublicUrls:Api}/mcp</c> and the issuer of the sign-in is <c>PublicUrls:Api</c> (D-107). Environment variables <c>Mcp__…</c> (docs/ARCHITECTURE.md §9).
/// Every default is the value of production; the limits are per minute.
/// </summary>
public class McpSettings
{
    public const string SectionName = "Mcp";

    /// <summary>
    /// Whether the operator of this instance offers the MCP server at all (<c>Mcp__Enabled</c>, default true). Read by the state of the instance
    /// (<c>McpInstanceState</c>), which keeps MCP off on a demo whatever this says.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// The browser origins allowed to call <c>/mcp</c> (protection against DNS rebinding: the SDK does not check <c>Origin</c>). A request without
    /// <c>Origin</c> (native clients, server-side connectors) always passes. Replacing the list in an environment variable replaces it as a whole
    /// (<c>Mcp__AllowedOrigins__0</c>, <c>Mcp__AllowedOrigins__1</c>, …).
    /// </summary>
    public string[] AllowedOrigins { get; set; } = ["https://claude.ai", "https://chatgpt.com"];

    /// <summary>
    /// The exact https addresses an OAuth client may send the authorization code to (D-108, <see cref="OAuthRedirectUriPolicy"/>): the callbacks of the AI
    /// applications this instance trusts, compared as strings. Default: the callback of Claude and the fixed one of ChatGPT. Only the configuration sets them, no page
    /// of the application. Replacing the list in an environment variable replaces it as a whole (<c>Mcp__RedirectUris__0</c>, …); an empty value
    /// (<c>Mcp__RedirectUris=</c>) is the empty list. An address named here never proves the vendor of a client, only the built-in callbacks do (D-118).
    /// </summary>
    public string[] RedirectUris { get; set; } = [OAuthRedirectUriPolicy.ClaudeCallback, OAuthRedirectUriPolicy.ChatGptCallback];

    /// <summary>
    /// The https prefixes (each ending with <c>/</c>) under which one more path segment of safe characters is an allowed redirect address: the callbacks a vendor
    /// makes per connector. Default: <c>https://chatgpt.com/connector/oauth/</c>. Replaced as a whole like <see cref="RedirectUris"/>; an empty value is the empty list.
    /// </summary>
    public string[] RedirectUriPrefixes { get; set; } = [OAuthRedirectUriPolicy.ChatGptConnectorPrefix];

    /// <summary>
    /// Whether a native client on the user's own machine may receive the code on a loopback address (<c>http://localhost</c>, <c>127.0.0.1</c>, <c>[::1]</c> with any
    /// port, RFC 8252 §7.3): Claude Code, an inspector. Default true.
    /// </summary>
    public bool AllowLoopbackRedirects { get; set; } = true;

    /// <summary>Calls of the authorization endpoint per client network and minute (the browser of the user).</summary>
    public int AuthorizePermitLimit { get; set; } = 60;

    /// <summary>
    /// Calls of the token endpoint per client network and minute. The connectors of Claude and ChatGPT call it from the servers of their vendors, so
    /// all their users share a few networks: the limit stops abuse, it is not a budget of one user.
    /// </summary>
    public int TokenPermitLimit { get; set; } = 120;

    /// <summary>Dynamic registrations per client network and minute.</summary>
    public int RegisterPermitLimit { get; set; } = 30;

    /// <summary>Revocations per client network and minute.</summary>
    public int RevokePermitLimit { get; set; } = 60;

    /// <summary>Requests per minute and network to <c>GET api/mcp/links/{token}</c>, the anonymous address of a signed document link (D-113).</summary>
    public int LinkPermitLimit { get; set; } = 30;

    /// <summary>
    /// How many times one signed document link may be opened during its ten minutes (D-114). The browser of the user needs one opening, a download manager or a
    /// preview a second; whoever gets hold of the link cannot fetch the document without limit. Counted atomically in the database.
    /// </summary>
    public int LinkMaxOpens { get; set; } = 5;

    /// <summary>Requests of one grant per minute that read (every MCP request except the calls of a tool that writes).</summary>
    public int ReadPermitLimit { get; set; } = 120;

    /// <summary>Calls of tools that write per grant and minute.</summary>
    public int WritePermitLimit { get; set; } = 30;

    /// <summary>
    /// The largest number of OAuth clients the database holds. Registration is anonymous (dynamic registration, metadata documents), so a client row
    /// costs nothing to create; the cap, the expiry of unused clients and the budget per network (<see cref="NewClientsPerNetworkPerHour"/>) keep the table
    /// small. At the cap a new client makes room by removing the oldest client nobody has consented to (never used ones first); only when every client
    /// has a user behind it is the new one refused.
    /// </summary>
    public int MaxClients { get; set; } = 2000;

    /// <summary>
    /// New clients one client network may create per hour: dynamic registrations and first downloads of a metadata document (charged before the download).
    /// A refresh of the document of a known client is not charged: it is limited per client (a failed one is not repeated for 15 minutes).
    /// The server of a vendor registers a client for each of its users, so a network of <see cref="TrustedNetworks"/> gets
    /// <see cref="TrustedNetworkFactor"/> times as many.
    /// </summary>
    public int NewClientsPerNetworkPerHour { get; set; } = 60;

    /// <summary>
    /// Authorization requests one client network may leave open (the request lives ten minutes): the endpoint is anonymous and every request is a row, so
    /// this bounds what one network can store. A network of <see cref="TrustedNetworks"/> gets <see cref="TrustedNetworkFactor"/> times as many.
    /// </summary>
    public int OpenRequestsPerNetwork { get; set; } = 100;

    /// <summary>
    /// Requests per client network and minute to <c>/mcp</c> with a token that does not exist (a guess, a purged token). A valid token is never counted and
    /// never refused by this budget; a failing one over it is answered <c>429</c> instead of <c>401</c>. A network of <see cref="TrustedNetworks"/> gets
    /// <see cref="TrustedNetworkFactor"/> times as many.
    /// </summary>
    public int FailedAuthPerNetworkPerMinute { get; set; } = 60;

    /// <summary>
    /// The hosts whose client metadata documents are those of a vendor Tabormat knows (exact match of the host of the <c>client_id</c>, no subdomains: a
    /// subdomain is not the vendor's). The consent page shows such a client as verified; any other client, however it is named, is shown with its
    /// address as one nobody has verified. Replacing the list in an environment variable replaces it as a whole (<c>Mcp__VerifiedClientHosts__0</c>, …).
    /// </summary>
    public string[] VerifiedClientHosts { get; set; } = ["claude.ai", "chatgpt.com"];

    /// <summary>
    /// The sites a text written by an AI may link to besides the domain of this instance (the host of <c>Frontend:BaseUrl</c>, which is also the host of the API) and
    /// the web of the organizer (D-120, R3): hosts one by one, <c>www.</c> counted as the same host. Empty by default; any other address in such a text is refused and
    /// the person adds it in the application (<c>Mcp__TrustedLinkHosts__0</c>, …).
    /// </summary>
    public string[] TrustedLinkHosts { get; set; } = [];

    /// <summary>
    /// Networks (CIDR, for example <c>203.0.113.0/24</c> or <c>2001:db8::/32</c>) the servers of a vendor call from. All users of a connector share them, so
    /// the limits per network of the OAuth endpoints and the budgets above are <see cref="TrustedNetworkFactor"/> times higher there. Empty by default: the
    /// operator adds a range after the 429 answers in the log show that a vendor needs it (docs/ARCHITECTURE.md §9). Replacing the list replaces it as a whole.
    /// </summary>
    public string[] TrustedNetworks { get; set; } = [];

    /// <summary>The multiple of the per-network limits and budgets for a network of <see cref="TrustedNetworks"/>.</summary>
    public int TrustedNetworkFactor { get; set; } = 10;

    /// <summary>
    /// The largest number of live connections (grants with a token that works) one user may hold. A user connects a few applications; a stolen session
    /// could otherwise pile up connections that outlive the disconnection of the one the user knows. A new consent for an application the user has already
    /// connected replaces the old connection and does not count against the cap.
    /// </summary>
    public int MaxGrantsPerUser { get; set; } = 10;

    /// <summary>
    /// The most things (applications, invoices, messages, recipients) one call of a tool that acts on many may touch (D-120): the ids a call names and the people a bulk
    /// e-mail reaches. A call over the cap is refused with the count; the person does the rest in the application or in a second call.
    /// </summary>
    public int MaxBulkTargets { get; set; } = 100;

    /// <summary>
    /// The e-mails per hour that the tools of one user may cause (D-120), counted in recipients, not in calls: a bulk e-mail to 80 parents costs 80. It is the budget of the
    /// effects outside Tabormat (the REST API has no such limit for these actions), per user and not per grant, so a second connected application does not double it.
    /// </summary>
    public int EmailEffectsPerUserPerHour { get; set; } = 200;
}
