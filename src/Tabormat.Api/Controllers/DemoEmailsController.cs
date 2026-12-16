using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tabormat.Application.Interfaces;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.Controllers;

/// <summary>
/// „Odeslaná pošta (ukázka)“: the e-mails the public demo kept instead of sending them. Any signed-in account reads what it may (an organizer the e-mails of
/// his organization, anybody else the e-mails to the address of the account); outside a demo every call is a 404, after the sign-in.
/// </summary>
[ApiController]
[Route("api/demo/emails")]
[Authorize]
public class DemoEmailsController(IDemoEmailService emails, ICurrentUserService currentUser) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(PaginatedResponse<DemoEmailListItemResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ListDemoEmails([FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken cancellationToken = default)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Unauthorized(new { error = "Uživatel není přihlášen." });
        }

        var (response, error, statusCode) = await emails.ListAsync(userId, page, pageSize, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(DemoEmailDetailResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetDemoEmail(Guid id, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Unauthorized(new { error = "Uživatel není přihlášen." });
        }

        var (response, error, statusCode) = await emails.GetAsync(userId, id, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }
}
