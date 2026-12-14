using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

public interface ICustomFieldService
{
    Task<(CustomFieldResponse? Response, string? Error, int StatusCode)> CreateAsync(
        Guid campId,
        Guid userId,
        bool isAdmin,
        CreateCustomFieldRequest request,
        CancellationToken cancellationToken = default);

    Task<(List<CustomFieldResponse>? Response, string? Error, int StatusCode)> GetByCampIdAsync(
        Guid campId,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default);

    Task<(CustomFieldResponse? Response, string? Error, int StatusCode)> GetByIdAsync(
        Guid campId,
        Guid fieldId,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default);

    /// <param name="onlyTurnSensitivityOn">
    /// True for a caller that may mark a question sensitive but never un-mark it (an AI assistant, D-120): the stored flag is read and kept under the same save, so a
    /// question that became sensitive between the caller's read and the save stays so. The organizer in the application passes false and decides the flag himself.
    /// </param>
    Task<(CustomFieldResponse? Response, string? Error, int StatusCode)> UpdateAsync(
        Guid campId,
        Guid fieldId,
        Guid userId,
        bool isAdmin,
        UpdateCustomFieldRequest request,
        bool onlyTurnSensitivityOn = false,
        CancellationToken cancellationToken = default);

    Task<(string? Error, int StatusCode)> DeleteAsync(
        Guid campId,
        Guid fieldId,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default);
}
