using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Security;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared.Enums;

namespace Tabormat.Infrastructure.OAuth;

/// <summary>
/// The signed links of the MCP server (D-108, D-113). The token is 256 random bits behind <see cref="OAuthTokens.LinkPrefix"/>; the database keeps only its hash.
/// A link is issued only after the user's right to read the document was checked and the document was found to be one Tabormat generates, and everything is
/// checked again when it is opened, from scratch: the link must be unexpired, its grant live, its user the same one with the same role and password stamp, and
/// the user still allowed to read the document by the service that owns it. Every failure on the way to a document is the same 404.
/// </summary>
public sealed class McpDocumentLinkService(
    TabormatDbContext db, TimeProvider time, IInvoiceQueryService invoices, ICampService camps, ICampRepository campRepository, IOptions<McpSettings> settings) : IMcpDocumentLinkService
{
    /// <summary>
    /// How many links a grant may have alive at once: a model asking for links in a loop gets no unbounded rows. A soft cap on purpose (D-114): the count and the
    /// insert are two statements, so parallel calls may overshoot it by as many as the read budget of the grant lets through in a minute (<c>Mcp:ReadPermitLimit</c>),
    /// and every link dies after ten minutes; an atomic cap would buy nothing a budget does not already give.
    /// </summary>
    public const int MaxLiveLinksPerGrant = 20;

    public const string NotFoundError = "Odkaz neexistuje nebo vypršel.";
    public const string UploadedInvoiceError = "Tuto fakturu nahrál pořadatel jako soubor, Tabormat ji nevygeneroval, a proto k ní nelze vytvořit odkaz.";
    public const string TooManyLinksError = "Příliš mnoho platných odkazů. Počkejte, až některé vyprší (platí 10 minut), a zkuste to znovu.";

    private const string Pdf = "application/pdf";

    private DateTime UtcNow => time.GetUtcNow().UtcDateTime;

    public async Task<(string? Token, DateTime ExpiresAt, string? Error, int StatusCode)> IssueAsync(
        Guid grantId, Guid userId, bool isAdmin, McpDocumentKind kind, Guid targetId, CancellationToken cancellationToken = default)
    {
        var (error, statusCode) = await CheckAsync(kind, targetId, userId, isAdmin, cancellationToken);
        if (error is not null)
        {
            return (null, default, error, statusCode);
        }

        var now = UtcNow;
        if (await db.McpDocumentLinks.CountAsync(l => l.GrantId == grantId && l.ExpiresAt > now, cancellationToken) >= MaxLiveLinksPerGrant)
        {
            return (null, default, TooManyLinksError, 429);
        }

        var token = OAuthTokens.NewToken(OAuthTokens.LinkPrefix);
        var link = new McpDocumentLink
        {
            Id = Guid.NewGuid(),
            TokenHash = OAuthTokens.Hash(token),
            GrantId = grantId,
            UserId = userId,
            Kind = kind,
            TargetId = targetId,
            CreatedAt = now,
            ExpiresAt = now + McpDocumentLink.Lifetime,
        };
        db.McpDocumentLinks.Add(link);
        await db.SaveChangesAsync(cancellationToken);
        return (token, link.ExpiresAt, null, 200);
    }

    public async Task<(McpDocumentFile? File, string? Error, int StatusCode)> OpenAsync(string token, CancellationToken cancellationToken = default)
    {
        var notFound = (File: (McpDocumentFile?)null, Error: (string?)NotFoundError, StatusCode: 404);
        if (!OAuthTokens.IsLinkShape(token))
        {
            return notFound;
        }

        var hash = OAuthTokens.Hash(token);
        var now = UtcNow;
        var row = await db.McpDocumentLinks.AsNoTracking()
            .Where(l => l.TokenHash == hash && l.ExpiresAt > now)
            .Select(l => new
            {
                l.GrantId,
                l.UserId,
                l.Kind,
                l.TargetId,
                GrantRole = l.Grant.Role,
                GrantStamp = l.Grant.SecurityStamp,
                GrantUserId = l.Grant.UserId,
                // The same rule as everywhere else a connection is judged alive (not revoked, not older than its 180 days, holding a token that works, D-119).
                Live = db.McpGrants.Where(McpGrant.IsLiveAt(now)).Any(g => g.Id == l.GrantId),
                UserRole = l.Grant.User.Role,
                UserStamp = l.Grant.User.SecurityStamp,
                l.Grant.User.DeletedAt,
            })
            .FirstOrDefaultAsync(cancellationToken);
        if (row is null || !row.Live || row.DeletedAt is not null || row.GrantUserId != row.UserId || row.UserRole != row.GrantRole || row.UserStamp != row.GrantStamp)
        {
            return notFound;
        }

        // One opening is taken atomically: the same statement that finds the link alive and not used up counts it, so parallel openings cannot pass the cap together.
        var maxOpens = settings.Value.LinkMaxOpens;
        var taken = await db.McpDocumentLinks.Where(l => l.TokenHash == hash && l.ExpiresAt > now && l.Opens < maxOpens)
            .ExecuteUpdateAsync(set => set.SetProperty(l => l.Opens, l => l.Opens + 1), cancellationToken);
        if (taken == 0)
        {
            return notFound;
        }

        var isAdmin = row.UserRole == UserRole.Admin;
        var (check, _) = await CheckAsync(row.Kind, row.TargetId, row.UserId, isAdmin, cancellationToken);
        if (check is not null)
        {
            return notFound;
        }

        var file = await FetchAsync(row.Kind, row.TargetId, row.UserId, isAdmin, cancellationToken);
        return file is null ? notFound : (file, null, 200);
    }

    /// <summary>The user may read the document and it is one Tabormat generates: the error and its status, or none. No bytes are made here.</summary>
    private async Task<(string? Error, int StatusCode)> CheckAsync(
        McpDocumentKind kind, Guid targetId, Guid userId, bool isAdmin, CancellationToken cancellationToken)
    {
        var caller = new Caller(userId, isAdmin);
        switch (kind)
        {
            case McpDocumentKind.Invoice:
            {
                var (invoice, error, statusCode) = await invoices.GetInvoiceDetailAsync(targetId, userId, isAdmin, cancellationToken);
                return invoice is null ? (error ?? NotFoundError, statusCode)
                    : invoice.IsGenerated ? (null, 200)
                    : (UploadedInvoiceError, 409);
            }

            case McpDocumentKind.CampPoster:
            {
                var camp = await campRepository.GetByIdWithOrganizerAsync(targetId, cancellationToken);
                if (camp is null)
                {
                    return (NotFoundError, 404);
                }

                var access = ResourceAccess.ForCamp(camp, caller, AccessIntent.Read);
                return access.IsDenied ? (access.Error, access.StatusCode) : (null, 200);
            }

            default:
                return (NotFoundError, 404);
        }
    }

    /// <summary>The bytes of the document, made by the service that owns it (which checks the user's right once more); null when it gives none.</summary>
    private async Task<McpDocumentFile?> FetchAsync(McpDocumentKind kind, Guid targetId, Guid userId, bool isAdmin, CancellationToken cancellationToken)
    {
        switch (kind)
        {
            case McpDocumentKind.Invoice:
            {
                var (bytes, name, _, _) = await invoices.GetInvoiceFileAsync(targetId, userId, isAdmin, cancellationToken);
                return bytes is null ? null : new McpDocumentFile(bytes, name ?? "faktura.pdf", Pdf);
            }

            case McpDocumentKind.CampPoster:
            {
                var (bytes, name, _, _) = await camps.GetCampPosterAsync(targetId, userId, isAdmin, cancellationToken);
                return bytes is null ? null : new McpDocumentFile(bytes, name ?? "plakat.pdf", Pdf);
            }

            default:
                return null;
        }
    }
}
