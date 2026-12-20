using Tabormat.Api.ApiKeys;
using Tabormat.Shared.DTOs;
using Tabormat.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Controllers;

[ApiController]
[Route("api/health-insurance-companies")]
public class HealthInsuranceCompaniesController : ControllerBase
{
    private readonly IHealthInsuranceCompanyService _service;
    private readonly ICurrentUserService _currentUserService;

    public HealthInsuranceCompaniesController(
        IHealthInsuranceCompanyService service,
        ICurrentUserService currentUserService)
    {
        _service = service;
        _currentUserService = currentUserService;
    }

    [AllowTeam]
    [HttpGet]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Číselník zdravotních pojišťoven")]
    [Authorize]
    [ProducesResponseType(typeof(List<HealthInsuranceCompanyResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetHealthInsuranceCompanies([FromQuery] bool includeInactive = false, CancellationToken cancellationToken = default)
    {
        var isAdmin = _currentUserService.IsAdmin;

        var (response, error, statusCode) = await _service.GetAllAsync(includeInactive, isAdmin, cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }
}
