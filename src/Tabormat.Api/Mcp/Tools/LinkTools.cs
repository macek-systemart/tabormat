using System.ComponentModel;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.OAuth;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Mcp.Tools;

/// <summary>A short-lived link to a document. Give it to the user to open in a browser; it is not for the assistant to fetch.</summary>
/// <param name="Url">The address to open.</param>
/// <param name="ExpiresAt">When the link stops working (10 minutes after it was made).</param>
/// <param name="Note">What the link is and how to use it.</param>
public sealed record DocumentLink([property: McpVerbatim] string Url, DateTime ExpiresAt, string Note);

/// <summary>
/// The documents Tabormat generates (D-108, D-113): an invoice it made, the poster of an event. The result of a tool is text a
/// model reads, so a PDF is not returned; the tool returns a link that works for ten minutes for this user, tied to this one document, and the user opens it in
/// a browser. A file somebody uploaded has no link: a document, another file and an attachment of a mail are read by <c>get_file_content</c> when the owner allows it, an invoice the organizer attached is not reachable through MCP.
/// </summary>
[McpServerToolType]
public sealed class LinkTools(IMcpDocumentLinkService links, OAuthUrls urls, IOptions<McpSettings> settings, McpToolHost host)
{
    // The truth about the link (D-114): it is a bearer address. Whoever has it can open the document, without signing in, until it expires or has been opened the allowed
    // number of times; the checks of the user, the role and the connection are made when it is opened, but they are not a login of the person who opens it.
    private string Note => $"Open this link in a browser within {(int)McpDocumentLink.Lifetime.TotalMinutes} minutes to download the PDF. Anyone who has the link can open "
        + $"the document without signing in, until it expires or has been opened {settings.Value.LinkMaxOpens} times, so give it only to the user and do not paste it anywhere "
        + "others can read it. It is tied to this one document.";

    private async Task<CallToolResult> IssueAsync(McpCaller caller, McpDocumentKind kind, Guid targetId, CancellationToken cancellationToken)
    {
        if (caller.GrantId is not { } grantId)
        {
            return McpToolResult.Error(McpToolResult.NoUserText);
        }

        var (token, expiresAt, error, statusCode) = await links.IssueAsync(grantId, caller.UserId, caller.IsAdmin, kind, targetId, cancellationToken);
        return token is null
            ? McpToolResult.Lookup(error, statusCode)
            : McpToolResult.Ok(new DocumentLink($"{urls.Issuer}/api/mcp/links/{token}", expiresAt, Note));
    }

    [McpServerTool(Name = "get_invoice_document_link", Title = "Odkaz na fakturu (PDF)", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(DocumentLink))]
    [Description("Returns a link, valid for 10 minutes, to the PDF of an invoice that Tabormat generated; give it to the user to open in a browser. An invoice the "
        + "organizer uploaded as a file has no link. Only the parent of the application and the organizer of the event can get one.")]
    [Authorize(Policy = McpPolicies.Read)]
    [Authorize(Policy = McpPolicies.ParentOrOrganizer)]
    public Task<CallToolResult> GetInvoiceDocumentLink(ClaimsPrincipal user, [Description("Id of the invoice.")] Guid invoiceId, CancellationToken cancellationToken) =>
        host.RunAsync(user, caller => IssueAsync(caller, McpDocumentKind.Invoice, invoiceId, cancellationToken));

    [McpServerTool(Name = "get_camp_poster_link", Title = "Odkaz na plakát akce (PDF)", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(DocumentLink))]
    [Description("Returns a link, valid for 10 minutes, to the PDF poster of an event of the organizer; give it to the user to open in a browser.")]
    [Authorize(Policy = McpPolicies.Read)]
    [Authorize(Policy = McpPolicies.Organizer)]
    public Task<CallToolResult> GetCampPosterLink(ClaimsPrincipal user, [Description("Id of the event.")] Guid campId, CancellationToken cancellationToken) =>
        host.RunAsync(user, caller => IssueAsync(caller, McpDocumentKind.CampPoster, campId, cancellationToken));
}
