using System.Net;
using Tabormat.Api.IntegrationTests.Infrastructure;

namespace Tabormat.Api.IntegrationTests;

// Regrese (security#11): appsettings.json obsahoval veřejný podpisový klíč JWT a aplikace ho bez kontroly použila
// v jakémkoli prostředí. Instance spuštěná bez JwtSettings__SecretKey by přijala útočníkem podepsaný token
// s rolí Admin. Mimo Development (testy běží v prostředí "IntegrationTests") se teď chybějící, krátký nebo
// veřejně známý klíč odmítne už při startu.
public class JwtSigningKeyTests
{
    [TestCase("", TestName = "Startup_MissingJwtKey_Fails")]
    [TestCase("kratky-klic-0123456789", TestName = "Startup_ShortJwtKey_Fails")]
    [TestCase("Tabormat-Super-Secret-Key-For-JWT-Token-Generation-2024-Must-Be-At-Least-32-Chars",
        TestName = "Startup_PublicJwtKeyFromRepository_Fails")]
    [TestCase("development-only-jwt-signing-key-never-use-outside-local-development-0123456789",
        TestName = "Startup_DevelopmentJwtKey_FailsOutsideDevelopment")]
    [TestCase("e2e-only-jwt-secret-key-not-used-anywhere-else-0123456789",
        TestName = "Startup_E2eJwtKey_FailsOutsideE2e")]
    public void Startup_OutsideDevelopment_RejectsUnsafeJwtKey(string key)
    {
        using var factory = new TabormatApiFactory(new Dictionary<string, string?> { ["JwtSettings:SecretKey"] = key });

        var exception = Assert.Catch(() => factory.CreateClient());

        Assert.That(Flatten(exception).Any(e => e.Message.Contains("JwtSettings:SecretKey", StringComparison.Ordinal)),
            Is.True, exception.ToString());
    }

    [Test]
    public async Task Startup_WithOwnSecretKey_Works()
    {
        using var factory = new TabormatApiFactory(new Dictionary<string, string?>
        {
            ["JwtSettings:SecretKey"] = "vlastni-tajny-klic-pro-integracni-test-0123456789abcdef",
        });

        var admin = await factory.LoginAdminAsync();
        var me = await admin.Client.GetAsync("/api/auth/me");

        Assert.That(me.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    private static IEnumerable<Exception> Flatten(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            yield return current;
            if (current is AggregateException aggregate)
            {
                foreach (var inner in aggregate.InnerExceptions.SelectMany(Flatten))
                {
                    yield return inner;
                }
            }
        }
    }
}
