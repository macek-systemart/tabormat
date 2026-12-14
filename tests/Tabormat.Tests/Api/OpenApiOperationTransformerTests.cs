using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;
using Tabormat.Api.OpenApi;

namespace Tabormat.Tests.Api;

[TestFixture]
public class OpenApiOperationTransformerTests
{
    private static OpenApiOperationTransformerContext Context(ActionDescriptor action) => new()
    {
        DocumentName = "v1",
        Description = new ApiDescription { ActionDescriptor = action },
        ApplicationServices = new ServiceCollection().BuildServiceProvider()
    };

    private static ControllerActionDescriptor Action(string name, params object[] metadata) => new()
    {
        ActionName = name,
        ControllerName = "Applications",
        EndpointMetadata = metadata.ToList()
    };

    private static OpenApiSchema Properties(params (string Name, JsonSchemaType Type, string? Format)[] properties) => new()
    {
        Type = JsonSchemaType.Object,
        Properties = properties.ToDictionary(
            p => p.Name, p => (IOpenApiSchema)new OpenApiSchema { Type = p.Type, Format = p.Format })
    };

    private static OpenApiOperation FormOperation(string mediaType, params OpenApiSchema[] allOf) => new()
    {
        RequestBody = new OpenApiRequestBody
        {
            Content = new Dictionary<string, OpenApiMediaType>
            {
                [mediaType] = new() { Schema = new OpenApiSchema { Type = JsonSchemaType.Object, AllOf = allOf.Cast<IOpenApiSchema>().ToList() } }
            }
        }
    };

    [Test]
    public async Task OperationId_IsTheControllerActionName()
    {
        var operation = new OpenApiOperation();

        await new ActionNameOperationIdTransformer().TransformAsync(operation, Context(Action("UploadDocument")), CancellationToken.None);

        Assert.That(operation.OperationId, Is.EqualTo("UploadDocument"));
    }

    [Test]
    public async Task OperationId_IsLeftUnset_ForNonControllerEndpoints()
    {
        var operation = new OpenApiOperation();

        await new ActionNameOperationIdTransformer().TransformAsync(operation, Context(new ActionDescriptor()), CancellationToken.None);

        Assert.That(operation.OperationId, Is.Null);
    }

    [Test]
    public async Task FormBody_MergesAllOfMembersIntoOneObjectWithEveryField()
    {
        var operation = FormOperation("multipart/form-data",
            Properties(("requiredDocumentId", JsonSchemaType.String, "uuid")),
            Properties(("file", JsonSchemaType.String, "binary")));

        await new FormRequestBodyTransformer().TransformAsync(operation, Context(Action("UploadDocument")), CancellationToken.None);

        var schema = (OpenApiSchema)((OpenApiRequestBody)operation.RequestBody!).Content!["multipart/form-data"].Schema!;
        Assert.Multiple(() =>
        {
            Assert.That(schema.AllOf, Is.Null.Or.Empty);
            Assert.That(schema.Type, Is.EqualTo(JsonSchemaType.Object));
            Assert.That(schema.Properties!.Keys, Is.EqualTo(new[] { "requiredDocumentId", "file" }));
            Assert.That(schema.Properties["requiredDocumentId"].Format, Is.EqualTo("uuid"));
            Assert.That(schema.Properties["file"].Format, Is.EqualTo("binary"));
        });
    }

    [Test]
    public async Task FormBody_UsesTheMediaTypeDeclaredByConsumes()
    {
        // [FromForm] IFormFileCollection gives ApiExplorer no request formats, so the document fell back to urlencoded.
        var operation = FormOperation("application/x-www-form-urlencoded",
            Properties(("Subject", JsonSchemaType.String, null)));

        await new FormRequestBodyTransformer().TransformAsync(
            operation, Context(Action("BulkSendEmail", new ConsumesAttribute("multipart/form-data"))), CancellationToken.None);

        var content = ((OpenApiRequestBody)operation.RequestBody!).Content!;
        Assert.That(content.Keys, Is.EqualTo(new[] { "multipart/form-data" }));
        Assert.That(((OpenApiSchema)content["multipart/form-data"].Schema!).Properties!.Keys, Is.EqualTo(new[] { "Subject" }));
    }

    [Test]
    public async Task JsonBody_IsLeftUnchanged()
    {
        var schema = new OpenApiSchema { AllOf = new List<IOpenApiSchema> { Properties(("name", JsonSchemaType.String, null)) } };
        var operation = new OpenApiOperation
        {
            RequestBody = new OpenApiRequestBody
            {
                Content = new Dictionary<string, OpenApiMediaType> { ["application/json"] = new() { Schema = schema } }
            }
        };

        await new FormRequestBodyTransformer().TransformAsync(
            operation, Context(Action("CreateCamp", new ConsumesAttribute("multipart/form-data"))), CancellationToken.None);

        var content = ((OpenApiRequestBody)operation.RequestBody!).Content!;
        Assert.That(content.Keys, Is.EqualTo(new[] { "application/json" }));
        Assert.That(content["application/json"].Schema, Is.SameAs(schema));
    }
}
