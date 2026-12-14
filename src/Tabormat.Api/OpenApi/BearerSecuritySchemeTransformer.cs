using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Tabormat.Api.OpenApi;

public sealed class BearerSecuritySchemeTransformer(
    IAuthenticationSchemeProvider authenticationSchemeProvider) : IOpenApiDocumentTransformer
{
    public async Task TransformAsync(
        OpenApiDocument document,
        OpenApiDocumentTransformerContext context,
        CancellationToken cancellationToken)
    {
        var authenticationSchemes = await authenticationSchemeProvider.GetAllSchemesAsync();
        if (!authenticationSchemes.Any(s => s.Name == "Bearer"))
            return;

        var components = document.Components ??= new OpenApiComponents();
        var securitySchemes = components.SecuritySchemes ??=
            new Dictionary<string, IOpenApiSecurityScheme>();
        securitySchemes["Bearer"] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            In = ParameterLocation.Header,
            Description = "Enter your JWT token"
        };

        var schemeReference = new OpenApiSecuritySchemeReference("Bearer", document);

        // Apply security requirement to operations based on endpoint metadata
        foreach (var group in context.DescriptionGroups)
        {
            foreach (var description in group.Items)
            {
                var metadata = description.ActionDescriptor.EndpointMetadata;

                var hasAuthorize = metadata.OfType<AuthorizeAttribute>().Any();
                var hasAllowAnonymous = metadata.OfType<AllowAnonymousAttribute>().Any();

                if (!hasAuthorize || hasAllowAnonymous)
                    continue;

                var relativePath = description.RelativePath;
                if (relativePath is null)
                    continue;

                var path = "/" + relativePath;
                if (!document.Paths.TryGetValue(path, out var pathItem))
                    continue;

                var method = description.HttpMethod;
                if (method is null)
                    continue;

                var httpMethod = new HttpMethod(method);

                if (pathItem.Operations is not null && pathItem.Operations.TryGetValue(httpMethod, out var operation))
                {
                    var security = operation.Security ??= new List<OpenApiSecurityRequirement>();
                    security.Add(new OpenApiSecurityRequirement
                    {
                        [schemeReference] = new List<string>()
                    });
                }
            }
        }
    }
}
