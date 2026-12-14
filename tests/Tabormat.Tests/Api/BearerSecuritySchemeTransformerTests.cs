using Tabormat.Api.OpenApi;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;
using Moq;

namespace Tabormat.Tests.Api;

[TestFixture]
public class BearerSecuritySchemeTransformerTests
{
    private Mock<IAuthenticationSchemeProvider> _authSchemeProviderMock = null!;
    private BearerSecuritySchemeTransformer _transformer = null!;

    [SetUp]
    public void SetUp()
    {
        _authSchemeProviderMock = new Mock<IAuthenticationSchemeProvider>();
        _transformer = new BearerSecuritySchemeTransformer(_authSchemeProviderMock.Object);
    }

    private void SetupBearerScheme()
    {
        var bearerScheme = new AuthenticationScheme("Bearer", "Bearer", typeof(IAuthenticationHandler));
        _authSchemeProviderMock
            .Setup(p => p.GetAllSchemesAsync())
            .ReturnsAsync(new[] { bearerScheme });
    }

    private static OpenApiDocument CreateDocument(params (string path, string method)[] endpoints)
    {
        var doc = new OpenApiDocument
        {
            Paths = new OpenApiPaths()
        };

        foreach (var (path, method) in endpoints)
        {
            if (!doc.Paths.ContainsKey(path))
            {
                doc.Paths[path] = new OpenApiPathItem
                {
                    Operations = new Dictionary<HttpMethod, OpenApiOperation>()
                };
            }

            doc.Paths[path].Operations![new HttpMethod(method)] = new OpenApiOperation();
        }

        return doc;
    }

    private static OpenApiDocumentTransformerContext CreateContext(
        params (string relativePath, string httpMethod, IList<object> metadata)[] descriptions)
    {
        var apiDescriptions = new List<ApiDescription>();

        foreach (var (relativePath, httpMethod, metadata) in descriptions)
        {
            var actionDescriptor = new ActionDescriptor
            {
                EndpointMetadata = metadata
            };

            apiDescriptions.Add(new ApiDescription
            {
                RelativePath = relativePath,
                HttpMethod = httpMethod,
                ActionDescriptor = actionDescriptor
            });
        }

        var group = new ApiDescriptionGroup("v1", apiDescriptions.AsReadOnly());

        return new OpenApiDocumentTransformerContext
        {
            DocumentName = "v1",
            DescriptionGroups = new List<ApiDescriptionGroup> { group }.AsReadOnly(),
            ApplicationServices = new ServiceCollection().BuildServiceProvider()
        };
    }

    [Test]
    public async Task TransformAsync_AddsBearerSecurityScheme_WhenBearerAuthConfigured()
    {
        // Arrange
        SetupBearerScheme();
        var document = CreateDocument();
        var context = CreateContext();

        // Act
        await _transformer.TransformAsync(document, context, CancellationToken.None);

        // Assert
        Assert.That(document.Components, Is.Not.Null);
        Assert.That(document.Components!.SecuritySchemes!.ContainsKey("Bearer"), Is.True);

        var scheme = document.Components.SecuritySchemes["Bearer"];
        Assert.That(scheme.Type, Is.EqualTo(SecuritySchemeType.Http));
        Assert.That(scheme.Scheme, Is.EqualTo("bearer"));
        Assert.That(scheme.BearerFormat, Is.EqualTo("JWT"));
        Assert.That(scheme.In, Is.EqualTo(ParameterLocation.Header));
    }

    [Test]
    public async Task TransformAsync_DoesNotAddScheme_WhenBearerAuthNotConfigured()
    {
        // Arrange
        _authSchemeProviderMock
            .Setup(p => p.GetAllSchemesAsync())
            .ReturnsAsync(Array.Empty<AuthenticationScheme>());

        var document = CreateDocument();
        var context = CreateContext();

        // Act
        await _transformer.TransformAsync(document, context, CancellationToken.None);

        // Assert
        Assert.That(document.Components?.SecuritySchemes?.ContainsKey("Bearer") ?? false, Is.False);
    }

    [Test]
    public async Task TransformAsync_MixedEndpoints_OnlyAuthorizedOnesReferenceTheBearerScheme()
    {
        // Arrange
        SetupBearerScheme();
        var document = CreateDocument(
            ("/api/auth/login", "POST"),
            ("/api/auth/register", "POST"),
            ("/api/auth/me", "GET"),
            ("/api/camps", "GET"),
            ("/api/camps/{campId}", "PUT")
        );
        var context = CreateContext(
            ("api/auth/login", "POST", new List<object>()),
            ("api/auth/register", "POST", new List<object>()),
            ("api/auth/me", "GET", new List<object> { new AuthorizeAttribute() }),
            ("api/camps", "GET", new List<object> { new AuthorizeAttribute() }),
            ("api/camps/{campId}", "PUT", new List<object> { new AuthorizeAttribute("RequireOrganizer") })
        );

        // Act
        await _transformer.TransformAsync(document, context, CancellationToken.None);

        // Assert - public endpoints have no security
        var loginOp = document.Paths["/api/auth/login"].Operations![HttpMethod.Post];
        Assert.That(loginOp.Security, Is.Null);

        var registerOp = document.Paths["/api/auth/register"].Operations![HttpMethod.Post];
        Assert.That(registerOp.Security, Is.Null);

        // Assert - authorized endpoints have security
        var meOp = document.Paths["/api/auth/me"].Operations![HttpMethod.Get];
        Assert.That(meOp.Security, Has.Count.EqualTo(1));

        var campsOp = document.Paths["/api/camps"].Operations![HttpMethod.Get];
        Assert.That(campsOp.Security, Has.Count.EqualTo(1));

        // A policy (RequireOrganizer) is still the bearer scheme, referenced from the document's components
        var updateOp = document.Paths["/api/camps/{campId}"].Operations![HttpMethod.Put];
        var scheme = updateOp.Security!.Single().Keys.Single();
        Assert.That(scheme, Is.InstanceOf<OpenApiSecuritySchemeReference>());
        Assert.That(((OpenApiSecuritySchemeReference)scheme).Reference.Id, Is.EqualTo("Bearer"));
    }

    [Test]
    public async Task TransformAsync_AllowAnonymousOverridesAuthorize()
    {
        // Arrange
        SetupBearerScheme();
        var document = CreateDocument(("/api/special", "GET"));
        var context = CreateContext(
            ("api/special", "GET", new List<object> { new AuthorizeAttribute(), new AllowAnonymousAttribute() })
        );

        // Act
        await _transformer.TransformAsync(document, context, CancellationToken.None);

        // Assert
        var operation = document.Paths["/api/special"].Operations![HttpMethod.Get];
        Assert.That(operation.Security, Is.Null);
    }

    [Test]
    public async Task TransformAsync_MultipleHttpMethods_EachGetsSecurityIndependently()
    {
        // Arrange
        SetupBearerScheme();
        var document = CreateDocument(
            ("/api/camps/{campId}", "GET"),
            ("/api/camps/{campId}", "PUT"),
            ("/api/camps/{campId}", "DELETE")
        );
        var context = CreateContext(
            ("api/camps/{campId}", "GET", new List<object> { new AuthorizeAttribute() }),
            ("api/camps/{campId}", "PUT", new List<object> { new AuthorizeAttribute("RequireOrganizer") }),
            ("api/camps/{campId}", "DELETE", new List<object>())
        );

        // Act
        await _transformer.TransformAsync(document, context, CancellationToken.None);

        // Assert
        var getOp = document.Paths["/api/camps/{campId}"].Operations![HttpMethod.Get];
        Assert.That(getOp.Security, Has.Count.EqualTo(1));

        var putOp = document.Paths["/api/camps/{campId}"].Operations![HttpMethod.Put];
        Assert.That(putOp.Security, Has.Count.EqualTo(1));

        var deleteOp = document.Paths["/api/camps/{campId}"].Operations![HttpMethod.Delete];
        Assert.That(deleteOp.Security, Is.Null);
    }
}
