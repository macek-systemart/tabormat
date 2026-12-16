using Tabormat.Application.Models;

namespace Tabormat.Application.Interfaces;

/// <summary>
/// The completeness of an application before it is sent (D-120), for the parent who owns it: what is still missing, in the words the form uses. It is what the MCP tool
/// <c>submit_application</c> checks before it sends, because the submission itself stops at the first thing it refuses, while the assistant tells the parent everything at once, and who
/// fills it in: some of it (the birth number, the insurer, the health text, the note) an assistant never writes.
/// </summary>
public interface IApplicationSubmissionChecklist
{
    /// <summary>The gaps of the application; another parent's application is refused like a missing one (the same answer as the other parent-side services).</summary>
    Task<(SubmissionChecklist? Response, string? Error, int StatusCode)> GetAsync(Guid applicationId, Guid parentUserId, bool isAdmin, CancellationToken cancellationToken = default);
}
