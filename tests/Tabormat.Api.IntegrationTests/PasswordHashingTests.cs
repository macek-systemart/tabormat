using Microsoft.Extensions.DependencyInjection;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Interfaces;

namespace Tabormat.Api.IntegrationTests;

// D-135: the integration hosts hash at the cheapest BCrypt (Security:PasswordHashWorkFactor), production at 12. These tests prove the
// factor is wired into the real host both ways: the hosts of the tests use the lowered one, a strict environment keeps 12 when nothing
// is set and refuses to start with a lower one.
public class PasswordHashingTests
{
    private static Dictionary<string, string?> StageConfiguration(string? workFactor) => new()
    {
        ["Frontend:BaseUrl"] = "https://staging.tabormat.test",
        ["PublicUrls:Api"] = "https://api.staging.tabormat.test",
        ["Security:PasswordHashWorkFactor"] = workFactor,
    };

    private static string HashOf(TabormatApiFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<IPasswordHasher>().HashPassword("It-Heslo-123!");
    }

    [Test]
    public void TheHostOfTheTests_HashesAtTheLoweredWorkFactor()
    {
        using var factory = new TabormatApiFactory();
        factory.CreateClient();

        Assert.That(HashOf(factory), Does.StartWith($"$2a${TabormatApiFactory.TestPasswordHashWorkFactor:D2}$"));
    }

    // A null value leaves the key out of the host (a strict environment gets no lowered factor from the factory anyway): the section keeps its default, the production factor.
    [Test]
    public void AStrictEnvironmentWithoutTheKey_HashesAtTwelve()
    {
        using var factory = new TabormatApiFactory(StageConfiguration(null), environment: "Staging");
        factory.CreateClient();

        Assert.That(HashOf(factory), Does.StartWith("$2a$12$"));
    }

    [Test]
    public void AStrictEnvironmentWithTheKeyAtTwelve_Works()
    {
        using var factory = new TabormatApiFactory(StageConfiguration("12"), environment: "Staging");
        factory.CreateClient();

        Assert.That(HashOf(factory), Does.StartWith("$2a$12$"));
    }

    [TestCase("Staging", "4")]
    [TestCase("Production", "11")]
    [TestCase("Beta", "10")]
    public void AStrictEnvironmentWithALowerWorkFactor_DoesNotStart(string environment, string workFactor)
    {
        var configuration = StageConfiguration(workFactor);
        using var factory = new TabormatApiFactory(configuration, environment: environment);

        var failure = Assert.Catch(() => factory.CreateClient());

        Assert.That(failure!.ToString(), Does.Contain("Security:PasswordHashWorkFactor").And.Contain("Security__PasswordHashWorkFactor"));
    }

    [Test]
    public void AWorkFactorBCryptDoesNotAccept_DoesNotStartAnywhere()
    {
        using var factory = new TabormatApiFactory(new Dictionary<string, string?> { ["Security:PasswordHashWorkFactor"] = "3" });

        var failure = Assert.Catch(() => factory.CreateClient());

        Assert.That(failure!.ToString(), Does.Contain("Security:PasswordHashWorkFactor"));
    }
}
