using Tabormat.Shared.DTOs;

namespace Tabormat.Tests.Shared;

/// <summary>
/// B10: the API never hands out the internal storage layout (relative paths such as "invoices/{applicationId}/{guid}.pdf").
/// A client gets a download URL (<c>FileUrl</c>, <c>PhotoUrl</c>, <c>LogoUrl</c>) or a file name instead.
/// </summary>
[TestFixture]
public class ResponseDtoStoragePathTests
{
    private static readonly string[] StoragePathNames = ["FilePath", "StoragePath", "PhotoPath", "LogoPath"];

    [Test]
    public void NoResponseDto_ExposesAStoragePath()
    {
        var dtos = typeof(LoginResponse).Assembly.GetTypes()
            .Where(t => t.Namespace == typeof(LoginResponse).Namespace && t.IsClass && t.Name.EndsWith("Response", StringComparison.Ordinal))
            .ToList();

        var exposed = dtos
            .SelectMany(t => t.GetProperties().Where(p => StoragePathNames.Contains(p.Name)).Select(p => $"{t.Name}.{p.Name}"))
            .ToList();

        Assert.That(dtos, Has.Count.GreaterThan(50), "the sweep must see the response DTOs");
        Assert.That(exposed, Is.Empty, "return a download URL or a file name instead of a storage path");
    }
}
