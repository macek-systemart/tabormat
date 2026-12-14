using Tabormat.Application.Models;

namespace Tabormat.Application.Interfaces;

/// <summary>
/// The completeness of an application before it is sent (D-120), for the parent who owns it: what is still missing, in the words the form uses. It is what the MCP tool
/// <c>submit_application</c> checks before it sends, because the submission itself only needs the child row to exist, while the forms also demand the birth number of a Czech child and a health
/// insurance company, which an assistant never writes.
/// </summary>
public interface IApplicationSubmissionChecklist
{
    /// <summary>The gaps of the application; another parent's application is refused like a missing one (the same answer as the other parent-side services).</summary>
    Task<(SubmissionChecklist? Response, string? Error, int StatusCode)> GetAsync(Guid applicationId, Guid parentUserId, bool isAdmin, CancellationToken cancellationToken = default);
}
