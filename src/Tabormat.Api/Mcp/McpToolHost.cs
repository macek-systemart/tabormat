using System.Globalization;
using System.Security.Claims;
using ModelContextProtocol.Protocol;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;

namespace Tabormat.Api.Mcp;

/// <summary>
/// What every tool of the MCP server shares (D-113), so a tool is its description, its arguments and the call of one service. It knows who the call acts for
/// (claims, never an argument), which organizer that user is, and answers the failures the same way everywhere (<see cref="McpToolResult"/>). A tool does not
/// catch exceptions: an unexpected one is the SDK's to report (its text carries no detail), and the call log records that it happened.
/// </summary>
public sealed class McpToolHost(IOrganizerRepository organizers)
{
    /// <summary>Runs <paramref name="body"/> for the caller of <paramref name="user"/>; a principal without a user or a role is told so, not run.</summary>
    public Task<CallToolResult> RunAsync(ClaimsPrincipal user, Func<McpCaller, Task<CallToolResult>> body) =>
        McpCaller.From(user) is { } caller ? body(caller) : Task.FromResult(McpToolResult.Error(McpToolResult.NoUserText));

    /// <summary>
    /// Runs <paramref name="body"/> for an organizer: the organizer is the one of the user of the grant, found here and never taken from an argument, so a tool
    /// of organizers cannot be pointed at another organizer. A user who has not set up the profile yet has no organizer, which is told.
    /// </summary>
    public async Task<CallToolResult> RunAsOrganizerAsync(ClaimsPrincipal user, Func<McpCaller, Guid, Task<CallToolResult>> body, CancellationToken cancellationToken)
    {
        if (McpCaller.From(user) is not { } caller)
        {
            return McpToolResult.Error(McpToolResult.NoUserText);
        }

        var organizer = await organizers.GetByUserIdAsync(caller.UserId, cancellationToken);
        return organizer is null ? McpToolResult.Error(McpToolResult.NoOrganizerText) : await body(caller, organizer.Id);
    }

    /// <summary>A date argument: <c>yyyy-MM-dd</c> (or a full ISO instant), read as UTC (Npgsql refuses an unspecified kind). Empty is none; anything else is the text for the model.</summary>
    public static (DateTime? Value, string? Error) ParseDate(string? text, string name)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return (null, null);
        }

        return DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var value)
            ? (DateTime.SpecifyKind(value, DateTimeKind.Utc), null)
            : (null, $"Parametr {name} musí být datum ve tvaru RRRR-MM-DD.");
    }

    /// <summary>
    /// The day of a submission (<c>submittedFrom</c>, <c>submittedTo</c>) as a bound of an instant: a day means the calendar day in Prague, the one the organizer is
    /// thinking of (an application sent at half past midnight on 5 July in Prague is stored as 4 July 22:30 UTC, and it belongs to the 5th). The lower bound is the
    /// start of that day, the upper one (<paramref name="endOfDay"/>) its last instant, both as UTC instants. Only the date is used: a full instant in the text is read as UTC first (as by <see cref="ParseDate"/>) and its UTC date taken, so the documented form is a plain date.
    /// </summary>
    public static (DateTime? Value, string? Error) ParseSubmissionDay(string? text, string name, bool endOfDay)
    {
        var (date, error) = ParseDate(text, name);
        if (date is not { } day)
        {
            return (null, error);
        }

        return (endOfDay ? PragueTime.StartOfDayUtc(day.Date.AddDays(1)).AddTicks(-1) : PragueTime.StartOfDayUtc(day.Date), null);
    }

    /// <summary>A free-text argument bounded to <paramref name="maxLength"/> characters (a search text, a filter): the text for the model when it is too long.</summary>
    public static string? CheckText(string? text, string name, int maxLength) =>
        text is { } t && t.Length > maxLength ? $"Parametr {name} smí mít nejvýše {maxLength} znaků." : null;
}
