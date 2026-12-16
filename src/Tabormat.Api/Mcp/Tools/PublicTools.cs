using System.ComponentModel;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Tabormat.Application.Interfaces;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Mcp.Tools;

/// <summary>Counts of participants by gender.</summary>
public sealed record GenderCounts(int Male, int Female, int Other);

/// <summary>One event of the public catalog (what <c>search_public_camps</c> lists).</summary>
public sealed record PublicCampSummary(Guid Id, string Name, DateTime StartDate, DateTime EndDate, string? Location, int? MinAge, int? MaxAge, decimal Price,
    string Currency, bool IsRegistrationOpen, int? Capacity, int? CurrentApplicationCount, string OrganizerName, GenderCounts? GenderBreakdown);

/// <summary>One built-in field of the application of an event and whether the event asks for it: Hidden, Optional or Required.</summary>
public sealed record ApplicationFieldSetting(string Key, ApplicationFieldMode Mode);

/// <summary>
/// One event. The fields that only the organizer of the event is shown (<c>TotalApplications</c>, <c>PendingApplicationCount</c>, <c>GenderBreakdown</c>)
/// are null for everyone else; the long texts (<c>Description</c>, <c>TermsText</c>, the contacts) only with <c>detail=full</c>.
/// </summary>
public sealed record CampDetail(Guid Id, string Name, EventType EventType, DateTime StartDate, DateTime EndDate, string? Location, int? MinAge, int? MaxAge,
    decimal Price, string Currency, int Capacity, int? FreePlaces, bool IsFull, bool IsRegistrationOpen, DateTime? RegistrationOpenFrom, DateTime? RegistrationOpenTo,
    Guid OrganizerId, string OrganizerName, bool RequireBirthNumber, IReadOnlyList<ApplicationFieldSetting> ApplicationFields, bool HasCustomFields, bool HasRequiredDocuments, bool TermsEnabled, int? TotalApplications,
    int? PendingApplicationCount, GenderCounts? GenderBreakdown, string? Description, string? WebsiteUrl, string? OrganizerContactEmail, string? OrganizerWebsite,
    string? TermsText);

/// <summary>The privacy policy a parent consents to when signing a child up for an event.</summary>
public sealed record CampPrivacy(string OrganizerName, int Version, string Content);

/// <summary>
/// The public part of the server (D-113): what anybody who may use the MCP server can read about the catalog of events. No role policy, so a parent and an
/// organizer both get them.
/// </summary>
[McpServerToolType]
public sealed class PublicTools(
    ICampService campService, IOrganizerPrivacyPolicyService privacyPolicies, McpToolHost host)
{
    internal static GenderCounts? Map(GenderBreakdownResponse? gender) => gender is null ? null : new(gender.MaleCount, gender.FemaleCount, gender.OtherCount);

    [McpServerTool(Name = "search_public_camps", Title = "Veřejný katalog akcí", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(McpPage<PublicCampSummary>))]
    [Description("Searches the public catalog of events (camps, trainings) that organizers publish: by text, age of the child, dates and location. Returns one page; "
        + "pass nextCursor as cursor to get the next one." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Read)]
    public async Task<CallToolResult> SearchPublicCamps(
        [Description("Text to look for in the name and the description.")] string? search = null,
        [Description("Only events that accept a child of at least this age.")] int? minAge = null,
        [Description("Only events that accept a child of at most this age.")] int? maxAge = null,
        [Description("Only events that end on or after this date (yyyy-MM-dd).")] string? dateFrom = null,
        [Description("Only events that start on or before this date (yyyy-MM-dd).")] string? dateTo = null,
        [Description("Place of the event.")] string? location = null,
        [Description("The nextCursor of the previous page.")] string? cursor = null,
        [Description("Page size, 1 to 50 (default 20).")] int? limit = null,
        CancellationToken cancellationToken = default)
    {
        var (page, pageSize, pagingError) = McpPaging.Resolve(cursor, limit);
        var (from, fromError) = McpToolHost.ParseDate(dateFrom, "dateFrom");
        var (to, toError) = McpToolHost.ParseDate(dateTo, "dateTo");
        var error = pagingError ?? fromError ?? toError ?? McpToolHost.CheckText(search, "search", 100) ?? McpToolHost.CheckText(location, "location", 100);
        if (error is not null)
        {
            return McpToolResult.Error(error);
        }

        var answer = await campService.GetPublicCampsAsync(search, minAge, maxAge, from, to, location, page, pageSize, "createdAt", cancellationToken);
        return McpToolResult.From(answer, response => McpPaging.Of(response, c => new PublicCampSummary(c.Id, c.Name, c.StartDate, c.EndDate, c.Location,
            c.MinAge, c.MaxAge, c.Price, c.Currency, c.IsRegistrationOpen, c.Capacity, c.CurrentApplicationCount, c.OrganizerName, Map(c.GenderBreakdown))));
    }

    [McpServerTool(Name = "get_camp", Title = "Detail akce", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(CampDetail))]
    [Description("Returns one event (camp, training): dates, place, ages, price, free places, whether registration is open and who runs it. The organizer of the "
        + "event also gets the number of applications. detail=full adds the description, the terms and the contacts." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Read)]
    public Task<CallToolResult> GetCamp(
        ClaimsPrincipal user,
        [Description("Id of the event.")] Guid campId,
        [Description("concise (default) or full.")] string? detail = null,
        CancellationToken cancellationToken = default) =>
        host.RunAsync(user, async caller =>
        {
            var (full, detailError) = McpDetail.Parse(detail);
            if (detailError is not null)
            {
                return McpToolResult.Error(detailError);
            }

            var answer = await campService.GetCampDetailAsync(campId, caller.UserId, caller.IsAdmin, cancellationToken);
            return McpToolResult.From(answer, c => new CampDetail(c.Id, c.Name, c.EventType, c.StartDate, c.EndDate, c.Location, c.MinAge, c.MaxAge, c.Price,
                c.Currency, c.Capacity, c.FreePlaces, c.IsFull, c.IsRegistrationOpen, c.RegistrationOpenFrom, c.RegistrationOpenTo, c.OrganizerId, c.OrganizerName,
                c.RequireBirthNumber, [.. c.FieldSettings.Select(f => new ApplicationFieldSetting(f.Key, f.Value))], c.HasCustomFields, c.HasRequiredDocuments, c.TermsEnabled, c.TotalApplications, c.PendingApplicationCount,
                Map(c.GenderBreakdown), full ? c.Description : null, full ? c.WebsiteUrl : null, full ? c.OrganizerContactEmail : null,
                full ? c.OrganizerWebsite : null, full ? c.TermsText : null));
        });

    [McpServerTool(Name = "get_camp_privacy_policy", Title = "Zásady ochrany osobních údajů akce", ReadOnly = true, Idempotent = true, Destructive = false,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(CampPrivacy))]
    [Description("Returns the privacy policy of the organizer of an event, the one a parent consents to when signing a child up for it." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Read)]
    public async Task<CallToolResult> GetCampPrivacyPolicy([Description("Id of the event.")] Guid campId, CancellationToken cancellationToken) =>
        McpToolResult.From(await privacyPolicies.GetCampPrivacyInfoAsync(campId, cancellationToken),
            p => new CampPrivacy(p.OrganizerName, p.OrganizerPrivacyPolicyVersion, p.OrganizerPrivacyPolicyContent));
}
