using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

/// <summary>Who comes how (D-145): the children of an event grouped by the way there and the way back, for the organizer and the leaders (the screen, the PDF, the MCP tool).</summary>
public interface ITransportOverviewService
{
    /// <summary>The overview of the event; the organizer of the event and the admin read it. An event without options has no groups.</summary>
    Task<(TransportOverviewResponse? Response, string? Error, int StatusCode)> GetAsync(Guid campId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default);

    /// <summary>The overview as a PDF "Kdo jak přijede"; an event that offers no transport gets a sheet that says so.</summary>
    Task<(byte[]? Pdf, string? Error, int StatusCode)> GetPdfAsync(Guid campId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default);
}
