using Tabormat.Application.Authorization;
using Tabormat.Shared.DTOs;
using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Application.Interfaces;

public interface IChildProfileService
{
    Task<(MyChildrenResponse? Response, string? Error, int StatusCode)> ListAsync(Caller caller, CancellationToken ct);
    Task<(ChildProfileDto? Response, string? Error, int StatusCode)> SaveAsync(Caller caller, Guid? id, ChildProfileDto request, CancellationToken ct);
    Task<AccessCheck> DeleteAsync(Caller caller, Guid id, CancellationToken ct);
    Task<(ChildProfileDto? Response, string? Error, int StatusCode)> LinkAsync(Caller caller, Guid applicationId, Guid? profileId, CancellationToken ct);
    Task<(ChildPrefillResponse? Response, string? Error, int StatusCode)> PrefillAsync(Caller caller, Guid profileId, ChildPrefillRequest request, CancellationToken ct);

    // Called after the application's write check; the link goes into the same unit of work as the child.
    Task<AccessCheck> PrepareDraftAsync(CampApplication application, bool hasChild, ChildProfileSelection selection, CancellationToken ct);
    Task<AccessCheck> CheckSubmissionAsync(CampApplication application, Guid? confirmedChildProfileId, CancellationToken ct);
}
