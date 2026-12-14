namespace Tabormat.Application.Interfaces;

/// <summary>The parent's unsent drafts (B-023).</summary>
public interface IApplicationDraftService
{
    /// <summary>
    /// Deletes an unsent draft of the parent with everything it holds (child, guardians, consents, answers, documents) and
    /// their files: "Začít znovu" in the application wizard. 409 once the application is submitted.
    /// </summary>
    Task<(string? Error, int StatusCode)> DeleteDraftAsync(
        Guid applicationId,
        Guid parentUserId,
        bool isAdmin = false,
        CancellationToken cancellationToken = default);
}
