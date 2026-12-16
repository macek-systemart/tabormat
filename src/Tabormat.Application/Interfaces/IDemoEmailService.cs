using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

/// <summary>
/// The e-mails the public demo kept instead of sending them (<c>DemoEmailSender</c>), for the page „Odeslaná pošta (ukázka)“. Only on a demo: anywhere else
/// every call answers 404. An organizer reads the e-mails of his organization (the sample one also those of nobody's organization), any other account only the
/// e-mails sent to its own address; an e-mail the caller may not read is a 404 like one that does not exist.
/// </summary>
public interface IDemoEmailService
{
    /// <summary>The e-mails the caller may read, newest first.</summary>
    Task<(PaginatedResponse<DemoEmailListItemResponse>? Response, string? Error, int StatusCode)> ListAsync(
        Guid userId, int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>One e-mail with its sanitized HTML.</summary>
    Task<(DemoEmailDetailResponse? Response, string? Error, int StatusCode)> GetAsync(Guid userId, Guid id, CancellationToken cancellationToken);
}
