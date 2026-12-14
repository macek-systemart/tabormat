using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Api.Demo;

namespace Tabormat.Api.IntegrationTests.Infrastructure;

/// <summary>The body of <see cref="DemoBlockedProbeController"/>: a required value, so a body that does not bind is a 400 of the model validation.</summary>
public sealed class DemoBlockedProbeRequest
{
    [Required]
    public string? Value { get; set; }
}

/// <summary>
/// Endpoints of the tests only, for the attribute <see cref="DemoBlockedAttribute"/> on a real pipeline. No host has them unless its test adds them with
/// <see cref="AddTo"/>, so the sweeps of the endpoints of the API never see them.
/// </summary>
[ApiController]
[Route("api/test/demo-blocked")]
[AllowAnonymous]
public sealed class DemoBlockedProbeController : ControllerBase
{
    public const string Path = "/api/test/demo-blocked";

    public const string CustomMessage = "V ukázce se tahle zkouška neprovádí.";

    /// <summary>Adds the controller to a host (<c>configureServices</c> of <see cref="TabormatApiFactory"/>).</summary>
    public static void AddTo(IServiceCollection services) =>
        services.AddControllers().AddApplicationPart(typeof(DemoBlockedProbeController).Assembly);

    [HttpPost]
    [DemoBlocked]
    public IActionResult Post([FromBody] DemoBlockedProbeRequest request) => Ok(new { request.Value });

    [HttpPost("custom")]
    [DemoBlocked(CustomMessage)]
    public IActionResult PostCustom() => StatusCode(StatusCodes.Status204NoContent);
}
