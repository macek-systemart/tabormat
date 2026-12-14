using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Tabormat.Api.OpenApi;

/// <summary>
/// operationId = controller action name. NSwag names the frontend client methods after it (<c>GetCampDetailAsync</c>);
/// without an operationId it derives names from path segments and numbers duplicates (<c>CampsGET2Async</c>), so a new
/// endpoint renamed existing client methods. Action names must therefore be unique across all controllers
/// (OpenApiContractTests).
/// </summary>
public sealed class ActionNameOperationIdTransformer : IOpenApiOperationTransformer
{
    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        if (context.Description.ActionDescriptor is ControllerActionDescriptor action)
        {
            operation.OperationId = action.ActionName;
        }

        return Task.CompletedTask;
    }
}
