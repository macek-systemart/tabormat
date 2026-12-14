using NUnit.Framework;
using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Tests.TestDoubles;

[TestFixture]
public class FakeTabormatApiClientBaseTests
{
    private sealed class LoginOnlyFake : FakeTabormatApiClientBase
    {
        public override Task<LoginResponse> LoginAsync(LoginRequest body, CancellationToken cancellationToken = default) =>
            Task.FromResult(new LoginResponse { Token = "token" });
    }

    [Test]
    public void MemberTheFakeDoesNotOverride_ThrowsNamingTheMember()
    {
        var fake = new LoginOnlyFake();

        var ex = Assert.Throws<NotImplementedException>(() => fake.ForgotPasswordAsync(new ForgotPasswordRequest()));

        Assert.That(ex!.Message, Is.EqualTo("ITabormatApiClient.ForgotPasswordAsync was called, but the test fake does not override it."));
    }

    [Test]
    public async Task OverriddenMember_ReturnsTheFakeResult()
    {
        var response = await new LoginOnlyFake().LoginAsync(new LoginRequest());

        Assert.That(response.Token, Is.EqualTo("token"));
    }
}
