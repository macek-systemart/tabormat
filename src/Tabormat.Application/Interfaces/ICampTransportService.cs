using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

/// <summary>The ways to get to an event and home from it, which the organizer offers and a parent picks from in the application (D-145).</summary>
public interface ICampTransportService
{
    /// <summary>The options of an event: the organizer (with how many applications chose each) and the admin read them, and so does anybody who may read what the event asks of a parent (the choice is part of the application).</summary>
    Task<(List<TransportOptionResponse>? Response, string? Error, int StatusCode)> GetByCampIdAsync(
        Guid campId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default);

    Task<(TransportOptionResponse? Response, string? Error, int StatusCode)> CreateAsync(
        Guid campId, Guid userId, bool isAdmin, CreateTransportOptionRequest request, CancellationToken cancellationToken = default);

    Task<(TransportOptionResponse? Response, string? Error, int StatusCode)> UpdateAsync(
        Guid campId, Guid optionId, Guid userId, bool isAdmin, UpdateTransportOptionRequest request, CancellationToken cancellationToken = default);

    /// <summary>Deletes an option no application chose; a chosen one answers 409 (the choice of a parent is not taken away silently).</summary>
    Task<(string? Error, int StatusCode)> DeleteAsync(
        Guid campId, Guid optionId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default);
}
