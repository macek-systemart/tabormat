using Microsoft.EntityFrameworkCore;
using Tabormat.Application.Demo;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Infrastructure.Demo;

/// <inheritdoc cref="IDemoEmailService"/>
public sealed class DemoEmailService(TabormatDbContext db, IOrganizerRepository organizers, IDemoMode demo) : IDemoEmailService
{
    public const string NotADemoError = "Odeslaná pošta se ukazuje jen v ukázce Tabormatu.";

    public const string NotFoundError = "E-mail nenalezen.";

    public const int MaxPageSize = 50;

    /// <summary>The last page a caller may ask for: an <c>int.MaxValue</c> page would overflow the offset; nobody reaches it, the demo is reset every night.</summary>
    public const int MaxPage = 100_000;

    public async Task<(PaginatedResponse<DemoEmailListItemResponse>? Response, string? Error, int StatusCode)> ListAsync(
        Guid userId, int page, int pageSize, CancellationToken cancellationToken)
    {
        if (!demo.IsEnabled)
        {
            return (null, NotADemoError, 404);
        }

        page = Math.Clamp(page, 1, MaxPage);
        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);

        var query = await VisibleToAsync(userId, cancellationToken);
        var total = await query.CountAsync(cancellationToken);
        var rows = await query
            .OrderByDescending(e => e.CreatedAt).ThenByDescending(e => e.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(e => new { e.Id, e.Recipients, e.Subject, e.CreatedAt, e.AttachmentNames })
            .ToListAsync(cancellationToken);

        return (new PaginatedResponse<DemoEmailListItemResponse>
        {
            Items = rows.Select(e => new DemoEmailListItemResponse
            {
                Id = e.Id,
                Recipients = e.Recipients,
                Subject = e.Subject,
                CreatedAt = e.CreatedAt,
                AttachmentCount = NamesOf(e.AttachmentNames).Count,
            }).ToList(),
            Page = page,
            PageSize = pageSize,
            TotalCount = total,
        }, null, 200);
    }

    public async Task<(DemoEmailDetailResponse? Response, string? Error, int StatusCode)> GetAsync(Guid userId, Guid id, CancellationToken cancellationToken)
    {
        if (!demo.IsEnabled)
        {
            return (null, NotADemoError, 404);
        }

        var email = await (await VisibleToAsync(userId, cancellationToken)).FirstOrDefaultAsync(e => e.Id == id, cancellationToken);
        if (email is null)
        {
            return (null, NotFoundError, 404);
        }

        return (new DemoEmailDetailResponse
        {
            Id = email.Id,
            Recipients = email.Recipients,
            Subject = email.Subject,
            CreatedAt = email.CreatedAt,
            Html = EmailHtml.Sanitize(email.HtmlBody),
            Text = email.TextBody,
            AttachmentNames = NamesOf(email.AttachmentNames),
        }, null, 200);
    }

    /// <summary>
    /// An organizer reads the e-mails of his organization; the system e-mails of no organization only the one of the sample organization, the oldest (an e-mail to
    /// an account of a trial organization is not his even so). A parent (and an administrator, who never acts for others) only the e-mails sent to the address of
    /// the account. A caller whose account is gone reads none.
    /// </summary>
    private async Task<IQueryable<DemoEmail>> VisibleToAsync(Guid userId, CancellationToken cancellationToken)
    {
        var all = db.DemoEmails.AsNoTracking();
        var caller = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => new { u.Role, u.Email }).FirstOrDefaultAsync(cancellationToken);
        if (caller is null)
        {
            return all.Where(_ => false);
        }

        if (caller.Role == UserRole.Organizer)
        {
            var organizerId = await db.Organizers.Where(o => o.UserId == userId).Select(o => (Guid?)o.Id).FirstOrDefaultAsync(cancellationToken);
            var sample = await organizers.GetInstanceOrganizerAsync(cancellationToken);
            if (organizerId is null || organizerId != sample?.Id)
            {
                return all.Where(e => e.OrganizerId != null && e.OrganizerId == organizerId);
            }

            return all.Where(e => e.OrganizerId == organizerId
                || (e.OrganizerId == null && !e.RecipientsNormalized.Contains(";" + DemoTrial.Prefix)));
        }

        // The whole address between the separators, so a@x never finds ba@x; a parameter, no pattern of LIKE.
        var own = $";{caller.Email.Trim().ToLowerInvariant()};";
        return all.Where(e => e.RecipientsNormalized.Contains(own));
    }

    private static List<string> NamesOf(string? attachmentNames) =>
        string.IsNullOrEmpty(attachmentNames) ? [] : attachmentNames.Split(DemoEmail.AttachmentNameSeparator, StringSplitOptions.RemoveEmptyEntries).ToList();
}
