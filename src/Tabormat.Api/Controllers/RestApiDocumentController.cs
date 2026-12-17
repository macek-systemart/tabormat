using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tabormat.Api.ApiKeys;
using Tabormat.Api.OpenApi;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Controllers;

/// <summary>The public description of the REST API of this version (<see cref="RestApiDocument"/>), for a program and for a person who writes one. It is not part of the contract of the frontend.</summary>
[ApiController]
[AllowAnonymous]
[ApiExplorerSettings(IgnoreApi = true)]
public class RestApiDocumentController : ControllerBase
{
    [HttpGet(RestApiDocument.Route)]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Tento popis REST API")]
    [ResponseCache(Duration = 3600)]
    public IActionResult GetRestApiDocument() =>
        File(typeof(RestApiDocument).Assembly.GetManifestResourceStream(RestApiDocument.ResourceName)!, "application/json; charset=utf-8");
}
