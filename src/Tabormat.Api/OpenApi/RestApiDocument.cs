using System.Text.Json.Serialization.Metadata;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using Tabormat.Api.ApiKeys;
using Tabormat.Shared;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.OpenApi;

/// <summary>
/// The public description of the REST API: the operations a key may call (<see cref="ApiKeyAllowedAttribute"/>) and nothing else, with what the key needs for each of them. It is the second OpenAPI
/// document of the same endpoints; it is generated with the contract of the frontend (tools/gen-api-client.sh), committed next to it, embedded in the API and served at
/// <see cref="Route"/>, and the documentation web copies it. No client is generated from it.
/// </summary>
public static class RestApiDocument
{
    public const string Name = "rest";

    /// <summary>Where every instance publishes the description, without a sign-in.</summary>
    public const string Route = "api/openapi.json";

    /// <summary>The name of the embedded file (Tabormat.Api.csproj).</summary>
    public const string ResourceName = "Tabormat.Api.RestApi.json";

    /// <summary>What the key needs for the operation: <c>read</c> or <c>write</c>.</summary>
    public const string AccessExtension = "x-tabormat-access";

    /// <summary>The operation needs a key with the sensitive data.</summary>
    public const string SensitiveExtension = "x-tabormat-sensitive";

    private const string Description =
        """
        REST API jedné instance Tabormatu. Klíč založí pořadatel v aplikaci na stránce REST API a program ho posílá v hlavičce `Authorization: Bearer <klíč>` nebo `X-Api-Key: <klíč>`.

        - Klíč smí to, co pořadatel v aplikaci, a jen operace z tohoto popisu. Jiná operace odpoví 403.
        - `x-tabormat-access` říká, jaký klíč operace potřebuje: `read` stačí klíč jen pro čtení, `write` potřebuje klíč i pro zápis. Zápis platí hned, nic se nepotvrzuje.
        - `x-tabormat-sensitive` označuje operaci, která potřebuje klíč s citlivými údaji. Ostatní operace citlivé údaje klíči bez nich vynechají a jejich názvy vypíší v poli `hiddenFields`; rodná čísla v textech nahradí slovy „rodné číslo skryto“.
        - Neplatný, vypršený nebo odvolaný klíč dostane 401, klíč nad limitem požadavků za minutu 429 s hlavičkou `Retry-After`.
        - ID organizace vrátí `GET /api/Auth/me` v poli `organizerId`.
        """;

    public static IServiceCollection AddRestApiDocument(this IServiceCollection services) => services.AddOpenApi(Name, options =>
    {
        options.ShouldInclude = static description => description.ActionDescriptor.EndpointMetadata.OfType<ApiKeyAllowedAttribute>().Any();
        options.AddOperationTransformer<ActionNameOperationIdTransformer>();
        options.AddOperationTransformer<FormRequestBodyTransformer>();
        options.AddOperationTransformer(DescribeOperation);
        options.AddSchemaTransformer(DescribeSchema);
        options.AddDocumentTransformer(FixTeamRoleEnum);
        options.AddDocumentTransformer(DescribeDocument);
    });

    // A nullable reference already has its own null branch; leaving null in the shared enum makes oneOf reject null.
    public static Task FixTeamRoleEnum(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        if (document.Components?.Schemas?.TryGetValue(nameof(TeamRole), out var schema) == true && schema is OpenApiSchema role && role.Enum is not null)
            role.Enum = role.Enum.Where(value => value is not null).ToList();
        return Task.CompletedTask;
    }

    private static Task DescribeDocument(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        document.Info = new OpenApiInfo { Title = "Tabormat REST API", Version = "v1", Description = Description.ReplaceLineEndings("\n") };
        var components = document.Components ??= new OpenApiComponents();
        components.SecuritySchemes = new Dictionary<string, IOpenApiSecurityScheme>
        {
            [BearerScheme] = new OpenApiSecurityScheme { Type = SecuritySchemeType.Http, Scheme = "bearer", Description = "Klíč API v hlavičce Authorization." },
            [HeaderScheme] = new OpenApiSecurityScheme { Type = SecuritySchemeType.ApiKey, In = ParameterLocation.Header, Name = ApiKeyAuth.Header, Description = "Klíč API ve vlastní hlavičce." },
        };
        document.Security =
        [
            new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference(BearerScheme, document)] = [] },
            new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference(HeaderScheme, document)] = [] },
        ];
        return Task.CompletedTask;
    }

    private static Task DescribeOperation(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        var metadata = context.Description.ActionDescriptor.EndpointMetadata;
        var allowed = metadata.OfType<ApiKeyAllowedAttribute>().Single();
        operation.Summary = allowed.Summary;
        operation.Extensions ??= new Dictionary<string, IOpenApiExtension>();
        operation.Extensions[AccessExtension] = new JsonNodeExtension(allowed.Access == ApiKeyAccess.Read ? "read" : "write");
        if (metadata.OfType<ApiKeySensitiveAttribute>().Any())
        {
            operation.Extensions[SensitiveExtension] = new JsonNodeExtension(true);
        }

        // A public endpoint answers without a key too.
        if (metadata.OfType<IAllowAnonymous>().Any())
        {
            operation.Security = [];
        }

        return Task.CompletedTask;
    }

    /// <summary>An object with a sensitive property has the list of what was left out.</summary>
    private static Task DescribeSchema(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
    {
        if (schema.Properties is not null && context.JsonTypeInfo.Kind == JsonTypeInfoKind.Object && context.JsonTypeInfo.Properties.Any(IsSensitive))
        {
            schema.Properties[ApiKeyRedaction.HiddenFieldsProperty] = new OpenApiSchema
            {
                Type = JsonSchemaType.Array,
                Items = new OpenApiSchema { Type = JsonSchemaType.String },
                Description = "Názvy citlivých polí, která odpověď klíči bez citlivých údajů vynechala. Když se nic nevynechalo, pole chybí.",
            };
        }

        return Task.CompletedTask;
    }

    private static bool IsSensitive(JsonPropertyInfo property) => property.AttributeProvider?.IsDefined(typeof(SensitiveDataAttribute), inherit: true) == true;

    private const string BearerScheme = "ApiKeyBearer";
    private const string HeaderScheme = "ApiKeyHeader";
}
