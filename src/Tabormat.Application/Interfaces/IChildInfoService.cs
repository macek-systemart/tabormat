using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

public interface IChildInfoService
{
    Task<(UpsertChildInfoResponse? Response, string? Error, int StatusCode)> UpsertChildInfoAsync(
        Guid applicationId,
        Guid parentUserId,
        UpsertChildInfoRequest request,
        bool isAdmin = false,
        CancellationToken cancellationToken = default);

    Task<(GetChildInfoResponse? Response, string? Error, int StatusCode)> GetChildInfoAsync(
        Guid applicationId,
        Guid userId,
        string userRole,
        bool isAdmin,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Writes only the name, the date of birth, the gender and the nationality of the child (D-120), for the parent who owns the application; the birth number, the health insurance
    /// company and the health restrictions are never read, written or deleted here. A null in <paramref name="update"/> leaves the value as it is; a child that does not exist yet needs
    /// the name and the date of birth. The same rules as <see cref="UpsertChildInfoAsync"/> apply to what is written (editable status, lengths, nationality, date of birth, age range),
    /// and the date of birth of a Czech child whose birth number is on file is the one the number gives, so it cannot be changed here.
    /// </summary>
    Task<(GetChildInfoResponse? Response, string? Error, int StatusCode)> UpdateChildBasicsAsync(
        Guid applicationId,
        Guid parentUserId,
        Models.ChildBasicsUpdate update,
        bool isAdmin = false,
        CancellationToken cancellationToken = default);
}
