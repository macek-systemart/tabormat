using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Services;

/// <inheritdoc cref="ICampParentInfoService"/>
public class CampParentInfoService(ICampRepository camps, IApplicationRepository applications, TimeProvider time) : ICampParentInfoService
{
    public const string CampNotFound = "Akce nenalezena.";

    public const string TooLongError = "Informace pro rodiče jsou příliš dlouhé (nejvýše 50 000 znaků).";

    public async Task<(CampParentInfoResponse? Response, string? Error, int StatusCode)> GetAsync(
        Guid campId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default)
    {
        var camp = await camps.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null)
        {
            return (null, CampNotFound, 404);
        }

        var caller = new Caller(userId, isAdmin);
        var isOrganizer = ResourceAccess.ForCamp(camp, caller, AccessIntent.Read).IsDenied is false;
        if (!isOrganizer && !await applications.ExistsLiveSubmittedForParentAsync(campId, userId, cancellationToken))
        {
            return (null, CampNotFound, 404);
        }

        return (Map(camp), null, 200);
    }

    public async Task<(CampParentInfoResponse? Response, string? Error, int StatusCode)> UpdateAsync(
        Guid campId, Guid userId, bool isAdmin, UpdateCampParentInfoRequest request, CancellationToken cancellationToken = default)
    {
        var camp = await camps.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null)
        {
            return (null, CampNotFound, 404);
        }

        var access = ResourceAccess.ForCamp(camp, new Caller(userId, isAdmin), AccessIntent.Write);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        var (html, error) = Clean(request.Html);
        if (error is not null)
        {
            return (null, error, 400);
        }

        camp.ParentInfoHtml = html;
        camp.UpdatedAt = time.GetUtcNow().UtcDateTime;
        await camps.SaveChangesAsync(cancellationToken);
        return (Map(camp), null, 200);
    }

    /// <summary>
    /// The text the way it is stored: at most the limit before and after <see cref="EmailHtml.Sanitize"/> (the cleaning may only shorten a text the editor wrote, but a text of another
    /// writer is held to the same limit both ways), and null where nothing visible is left (an empty text and a text of white space alone).
    /// </summary>
    public static (string? Html, string? Error) Clean(string? html)
    {
        if (html is { Length: > CampParentInfo.MaxLength })
        {
            return (null, TooLongError);
        }

        var cleaned = EmailHtml.Sanitize(html);
        if (cleaned.Length > CampParentInfo.MaxLength)
        {
            return (null, TooLongError);
        }

        return (HasVisibleContent(cleaned) ? cleaned : null, null);
    }

    /// <summary>True when the cleaned HTML shows something: a character that is not white space outside of tags, or an image. The empty paragraph an editor leaves after a text is cleared shows nothing.</summary>
    private static bool HasVisibleContent(string html)
    {
        var inTag = false;
        for (var i = 0; i < html.Length; i++)
        {
            var ch = html[i];
            if (inTag)
            {
                inTag = ch != '>';
            }
            else if (ch == '<')
            {
                if (string.Compare(html, i, "<img", 0, 4, StringComparison.OrdinalIgnoreCase) == 0)
                {
                    return true;
                }

                inTag = true;
            }
            else if (!char.IsWhiteSpace(ch) && ch != ' ')
            {
                if (ch == '&' && string.Compare(html, i, "&nbsp;", 0, 6, StringComparison.OrdinalIgnoreCase) == 0)
                {
                    i += 5;
                    continue;
                }

                return true;
            }
        }

        return false;
    }

    private static CampParentInfoResponse Map(Camp camp) => new()
    {
        CampId = camp.Id,
        CampName = camp.Name,
        // Cleaned again where it is given out (D-123): what a row holds is never trusted to have been cleaned.
        Html = Clean(camp.ParentInfoHtml) is { Error: null } cleaned ? cleaned.Html : null,
    };
}
