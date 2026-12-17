using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tabormat.Api.ApiKeys;
using Tabormat.Application.Interfaces;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Controllers;

/// <summary>The public legal text of the instance: the privacy policy of the organization that runs it (the controller of the personal data).</summary>
[ApiController]
[Route("api/[controller]")]
public class LegalController : ControllerBase
{
    private readonly IOrganizerPrivacyPolicyService _privacyPolicyService;

    public LegalController(IOrganizerPrivacyPolicyService privacyPolicyService)
    {
        _privacyPolicyService = privacyPolicyService;
    }

    /// <summary>The privacy policy the organization of the instance saved; 404 while it has saved none and while the instance is not set up (two texts, see InstancePrivacyPolicy).</summary>
    [HttpGet("privacy-policy")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Zásady zpracování údajů instance")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(InstancePrivacyPolicyResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetInstancePrivacyPolicy(CancellationToken cancellationToken)
    {
        var (response, error, statusCode) = await _privacyPolicyService.GetInstancePolicyAsync(cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }
}
