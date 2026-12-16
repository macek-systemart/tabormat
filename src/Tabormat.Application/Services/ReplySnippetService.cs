using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Services;

/// <inheritdoc cref="IReplySnippetService"/>
public class ReplySnippetService(
    IReplySnippetRepository snippets,
    IOrganizerRepository organizers,
    IApplicationRepository applications,
    IChildInfoRepository children,
    IPrimaryGuardianRepository guardians,
    IApplicationReadinessService readiness,
    IEmailTemplateRenderer urls,
    TimeProvider time) : IReplySnippetService
{
    private async Task<(Organizer? Organizer, string? Error, int StatusCode)> OrganizerAsync(
        Guid organizerId, Guid userId, bool isAdmin, AccessIntent intent, CancellationToken cancellationToken)
    {
        var organizer = await organizers.GetByIdAsync(organizerId, cancellationToken);
        if (organizer is null)
        {
            return (null, "Pořadatel nenalezen.", 404);
        }

        var access = ResourceAccess.ForOrganizer(organizer, new Caller(userId, isAdmin), intent);
        return access.IsDenied ? (null, access.Error, access.StatusCode) : (organizer, null, 200);
    }

    public async Task<(ReplySnippetListResponse? Response, string? Error, int StatusCode)> ListAsync(
        Guid organizerId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default)
    {
        var (organizer, error, status) = await OrganizerAsync(organizerId, userId, isAdmin, AccessIntent.Read, cancellationToken);
        return organizer is null ? (null, error, status) : (await BuildListAsync(organizerId, cancellationToken), null, 200);
    }

    private async Task<ReplySnippetListResponse> BuildListAsync(Guid organizerId, CancellationToken cancellationToken)
    {
        var items = await snippets.GetByOrganizerIdAsync(organizerId, cancellationToken);
        var names = items.Select(s => s.Name.Trim()).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        return new ReplySnippetListResponse
        {
            Items = [.. items.Select(ToResponse)],
            Suggested = [.. ReplySnippetDefaults.All.Where(d => !names.Contains(d.Name)).Select(d => new SuggestedReplySnippetResponse { Key = d.Key, Name = d.Name, Body = d.Body })],
            MaxCount = OrganizerReplySnippet.MaxPerOrganizer,
        };
    }

    private static ReplySnippetResponse ToResponse(OrganizerReplySnippet snippet) => new()
    {
        Id = snippet.Id,
        Name = snippet.Name,
        Body = snippet.Body,
        SortOrder = snippet.SortOrder,
        AiClientName = snippet.AiClientName,
        UnknownVariables = [.. ReplyVariables.Unknown(snippet.Body)],
        UpdatedAt = snippet.UpdatedAt,
    };

    /// <summary>The text of a quick reply is plain text for a person to read: no control characters beyond the line breaks and the tab (the database would refuse a NUL).</summary>
    private static string? Problem(string? name, string? body)
    {
        if (name is not null)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return "Název rychlé odpovědi je povinný.";
            }

            if (name.Trim().Length > OrganizerReplySnippet.NameMaxLength)
            {
                return $"Název rychlé odpovědi smí mít nejvýše {OrganizerReplySnippet.NameMaxLength} znaků.";
            }

            if (name.Any(char.IsControl))
            {
                return "Název rychlé odpovědi obsahuje nepovolený znak.";
            }
        }

        if (body is not null)
        {
            if (string.IsNullOrWhiteSpace(body))
            {
                return "Text rychlé odpovědi je povinný.";
            }

            if (body.Trim().Length > OrganizerReplySnippet.BodyMaxLength)
            {
                return $"Text rychlé odpovědi smí mít nejvýše {OrganizerReplySnippet.BodyMaxLength} znaků.";
            }

            if (body.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t')))
            {
                return "Text rychlé odpovědi obsahuje nepovolený znak.";
            }
        }

        return null;
    }

    public async Task<(ReplySnippetResponse? Response, string? Error, int StatusCode)> CreateAsync(
        Guid organizerId, Guid userId, bool isAdmin, string name, string body, string? aiClientName, CancellationToken cancellationToken = default)
    {
        var (organizer, error, status) = await OrganizerAsync(organizerId, userId, isAdmin, AccessIntent.Write, cancellationToken);
        if (organizer is null)
        {
            return (null, error, status);
        }

        if (Problem(name, body) is { } problem)
        {
            return (null, problem, 400);
        }

        var existing = await snippets.GetByOrganizerIdAsync(organizerId, cancellationToken);
        if (existing.Count >= OrganizerReplySnippet.MaxPerOrganizer)
        {
            return (null, $"Rychlých odpovědí může být nejvýše {OrganizerReplySnippet.MaxPerOrganizer}. Některou smažte.", 400);
        }

        var now = time.GetUtcNow().UtcDateTime;
        var snippet = new OrganizerReplySnippet
        {
            Id = Guid.NewGuid(),
            OrganizerId = organizerId,
            Name = name.Trim(),
            Body = body.Trim(),
            SortOrder = existing.Count == 0 ? 0 : existing.Max(s => s.SortOrder) + 1,
            AiClientName = aiClientName,
            CreatedAt = now,
            UpdatedAt = now,
        };
        await snippets.AddAsync(snippet, cancellationToken);
        await snippets.SaveChangesAsync(cancellationToken);
        return (ToResponse(snippet), null, 201);
    }

    private async Task<(OrganizerReplySnippet? Snippet, string? Error, int StatusCode)> OwnAsync(
        Guid organizerId, Guid snippetId, Guid userId, bool isAdmin, CancellationToken cancellationToken)
    {
        var (organizer, error, status) = await OrganizerAsync(organizerId, userId, isAdmin, AccessIntent.Write, cancellationToken);
        if (organizer is null)
        {
            return (null, error, status);
        }

        // A reply of another organizer is not found, whatever the id: the address of a reply says nothing about whose it is.
        var snippet = await snippets.GetByIdAsync(snippetId, cancellationToken);
        return snippet is null || snippet.OrganizerId != organizerId ? (null, "Rychlá odpověď nenalezena.", 404) : (snippet, null, 200);
    }

    public async Task<(ReplySnippetResponse? Response, string? Error, int StatusCode)> UpdateAsync(
        Guid organizerId, Guid snippetId, Guid userId, bool isAdmin, string? name, string? body, string? aiClientName, CancellationToken cancellationToken = default)
    {
        var (snippet, error, status) = await OwnAsync(organizerId, snippetId, userId, isAdmin, cancellationToken);
        if (snippet is null)
        {
            return (null, error, status);
        }

        if (name is null && body is null)
        {
            return (null, "Není co změnit: zadejte název nebo text.", 400);
        }

        if (Problem(name, body) is { } problem)
        {
            return (null, problem, 400);
        }

        snippet.Name = name?.Trim() ?? snippet.Name;
        snippet.Body = body?.Trim() ?? snippet.Body;
        snippet.AiClientName = aiClientName;
        snippet.UpdatedAt = time.GetUtcNow().UtcDateTime;
        await snippets.SaveChangesAsync(cancellationToken);
        return (ToResponse(snippet), null, 200);
    }

    public async Task<(bool Deleted, string? Error, int StatusCode)> DeleteAsync(
        Guid organizerId, Guid snippetId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default)
    {
        var (snippet, error, status) = await OwnAsync(organizerId, snippetId, userId, isAdmin, cancellationToken);
        if (snippet is null)
        {
            return (false, error, status);
        }

        snippets.Remove(snippet);
        await snippets.SaveChangesAsync(cancellationToken);
        return (true, null, 200);
    }

    public async Task<(ReplySnippetListResponse? Response, string? Error, int StatusCode)> ReorderAsync(
        Guid organizerId, Guid userId, bool isAdmin, IReadOnlyList<Guid> ids, CancellationToken cancellationToken = default)
    {
        var (organizer, error, status) = await OrganizerAsync(organizerId, userId, isAdmin, AccessIntent.Write, cancellationToken);
        if (organizer is null)
        {
            return (null, error, status);
        }

        var existing = await snippets.GetByOrganizerIdAsync(organizerId, cancellationToken);
        if (ids.Count != existing.Count || ids.Distinct().Count() != ids.Count || existing.Select(s => s.Id).Except(ids).Any())
        {
            return (null, "Pořadí musí obsahovat všechny rychlé odpovědi právě jednou.", 400);
        }

        var byId = existing.ToDictionary(s => s.Id);
        for (var i = 0; i < ids.Count; i++)
        {
            byId[ids[i]].SortOrder = i;
        }

        await snippets.SaveChangesAsync(cancellationToken);
        return (await BuildListAsync(organizerId, cancellationToken), null, 200);
    }

    public async Task<(RenderedReplySnippetResponse? Response, string? Error, int StatusCode)> RenderAsync(
        Guid organizerId, Guid snippetId, Guid? applicationId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default)
    {
        // Reading a reply is what the organizer's own screens do; the admin may read, too.
        var (organizer, error, status) = await OrganizerAsync(organizerId, userId, isAdmin, AccessIntent.Read, cancellationToken);
        if (organizer is null)
        {
            return (null, error, status);
        }

        var snippet = await snippets.GetByIdAsync(snippetId, cancellationToken);
        if (snippet is null || snippet.OrganizerId != organizerId)
        {
            return (null, "Rychlá odpověď nenalezena.", 404);
        }

        var unknown = ReplyVariables.Unknown(snippet.Body);
        if (applicationId is null)
        {
            return (new RenderedReplySnippetResponse { Text = snippet.Body, UnknownVariables = [.. unknown] }, null, 200);
        }

        var application = await applications.GetByIdWithCampAndOrganizerAsync(applicationId.Value, cancellationToken);
        if (application is null || application.Camp.OrganizerId != organizerId)
        {
            return (null, ResourceAccess.ApplicationNotFound, 404);
        }

        var access = ResourceAccess.ForApplicationRead(application, new Caller(userId, isAdmin), ResourceAccess.AccessDenied);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        var ids = new List<Guid> { application.Id };
        var child = (await ParticipantLookups.LoadChildInfosAsync(children, ids, cancellationToken)).GetValueOrDefault(application.Id);
        var guardian = (await ParticipantLookups.LoadPrimaryGuardiansAsync(guardians, ids, cancellationToken)).GetValueOrDefault(application.Id);
        IReadOnlyList<ReadinessItemResponse> items = snippet.Body.Contains(ReplyVariables.MissingItems, StringComparison.Ordinal)
            ? (await readiness.GetItemsAsync(application.Camp, [application], ReadinessAudience.Parent, cancellationToken)).GetValueOrDefault(application.Id) ?? []
            : [];
        var values = ReplyVariableValues.For(
            application.Camp,
            [new ReplyRecipient(application.Id, FullName(child?.FirstName, child?.LastName), ApplicationContact.NameOf(guardian), items, ApplicationReadinessCalculator.Applies(application))],
            urls.BuildParentApplicationUrl(application.Id),
            urls.BuildParentApplicationsUrl());

        // A name the application does not have (no guardian filled in yet) stays in the text for the person to fill in, instead of leaving a hole in the greeting. At an event that does not ask
        // for the name of the guardian there is nobody to fill it in, so the greeting goes without it.
        if (child is null)
        {
            values.Remove(ReplyVariables.ChildName);
        }

        if (ApplicationContact.NameOf(guardian) is null && !application.Camp.FieldModes().IsHidden(ApplicationFieldCatalog.PrimaryGuardianName))
        {
            values.Remove(ReplyVariables.GuardianName);
        }

        return (new RenderedReplySnippetResponse { Text = ReplyVariables.Render(snippet.Body, values, keepUnfilled: true), UnknownVariables = [.. unknown] }, null, 200);
    }

    private static string? FullName(string? first, string? last)
    {
        var name = $"{first} {last}".Trim();
        return name.Length == 0 ? null : name;
    }
}
