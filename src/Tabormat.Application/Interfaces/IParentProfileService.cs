using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

public interface IParentProfileService
{
    Task<(ParentProfileResponse? Profile, string? Error, int StatusCode)> GetAsync(Guid userId, CancellationToken ct);
    Task<(string? Error, int StatusCode)> UpdateAsync(Guid userId, ParentProfileRequest request, CancellationToken ct);
    Task<(string? Error, int StatusCode)> SendCodeAsync(Guid userId, DateTime? authenticatedAt, string email, CancellationToken ct);
    Task<(string? Error, int StatusCode)> SetContactAsync(Guid userId, DateTime? authenticatedAt, ParentContactRequest request, CancellationToken ct);
    Task<(string? Error, int StatusCode)> RemoveContactAsync(Guid userId, DateTime? authenticatedAt, CancellationToken ct);
}
