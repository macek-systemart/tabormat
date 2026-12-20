using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Tabormat.Api.OpenApi;

/// <summary>
/// Describes form request bodies the way clients can consume them. ASP.NET Core emits one <c>allOf</c> member per
/// form parameter (<c>requiredDocumentId</c> + <c>file</c>), and NSwag then generates only one of them as a client
/// parameter; this merges the members into one object schema. An action whose files are bound with <c>[FromForm]</c>
/// gets no request formats from ApiExplorer and is described as <c>application/x-www-form-urlencoded</c>; the media
/// types of its <see cref="ConsumesAttribute"/> are used instead. Only the document changes, never the binding.
/// </summary>
public sealed class FormRequestBodyTransformer : IOpenApiOperationTransformer
{
    private static readonly string[] FormMediaTypes = ["multipart/form-data", "application/x-www-form-urlencoded"];

    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        if (operation.RequestBody is not OpenApiRequestBody { Content: { } content })
        {
            return Task.CompletedTask;
        }

        var formMediaType = FormMediaTypes.FirstOrDefault(content.ContainsKey);
        if (formMediaType is null)
        {
            return Task.CompletedTask;
        }

        var media = content[formMediaType];
        if (media.Schema is OpenApiSchema { AllOf.Count: > 0 } schema && schema.AllOf.All(member => member is OpenApiSchema))
        {
            var merged = new OpenApiSchema { Type = JsonSchemaType.Object, Properties = new Dictionary<string, IOpenApiSchema>() };
            foreach (var member in schema.AllOf.Cast<OpenApiSchema>())
            {
                foreach (var (name, property) in member.Properties ?? new Dictionary<string, IOpenApiSchema>())
                {
                    // ApiExplorer drops the null type on optional form values. NSwag then throws instead of omitting the field.
                    if (property is OpenApiSchema value && context.Description.ActionDescriptor.Parameters.Any(p =>
                            p.Name == name && Nullable.GetUnderlyingType(p.ParameterType) is not null))
                        value.Type |= JsonSchemaType.Null;
                    merged.Properties[name] = property;
                }

                foreach (var required in member.Required ?? new HashSet<string>())
                {
                    (merged.Required ??= new HashSet<string>()).Add(required);
                }
            }

            media.Schema = merged;
        }

        var declared = context.Description.ActionDescriptor.EndpointMetadata
            .OfType<ConsumesAttribute>()
            .SelectMany(consumes => consumes.ContentTypes)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (declared.Count > 0)
        {
            content.Clear();
            foreach (var mediaType in declared)
            {
                content[mediaType] = media;
            }
        }

        return Task.CompletedTask;
    }
}
