using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.TestDoubles;

/// <summary>
/// The two calls of the e-mail code entry (D-059, <c>EmailVerificationForm</c>): <c>verify-email</c> answers
/// <see cref="VerifyResult"/> or throws <see cref="VerifyException"/>, <c>resend-code</c> answers
/// <see cref="ResendMessage"/> or throws <see cref="ResendException"/>; both record what they were sent.
/// </summary>
public class FakeEmailVerificationApiClient : FakeTabormatApiClientBase
{
    public LoginResponse VerifyResult { get; set; } = new()
    {
        Token = "verified-token", RefreshToken = "verified-refresh", UserId = Guid.NewGuid(), Email = "novy@rodic.cz", Role = UserRole.Parent
    };

    public Exception? VerifyException { get; set; }

    public string ResendMessage { get; set; } =
        "Pokud účet s touto adresou čeká na ověření, poslali jsme na ni nový kód. Předchozí kód přestal platit.";

    public Exception? ResendException { get; set; }

    public InstancePrivacyPolicyResponse? RegistrationPolicy { get; set; }

    public override Task<InstancePrivacyPolicyResponse> GetInstancePrivacyPolicyAsync(CancellationToken cancellationToken = default) =>
        RegistrationPolicy is { } policy ? Task.FromResult(policy) : base.GetInstancePrivacyPolicyAsync(cancellationToken);

    public List<VerifyEmailRequest> VerifyRequests { get; } = [];

    public List<ResendVerificationCodeRequest> ResendRequests { get; } = [];

    public override Task<LoginResponse> VerifyEmailAsync(VerifyEmailRequest body, CancellationToken cancellationToken = default)
    {
        VerifyRequests.Add(body);
        return VerifyException is null ? Task.FromResult(VerifyResult) : Task.FromException<LoginResponse>(VerifyException);
    }

    public override Task<MessageResponse> ResendVerificationCodeAsync(ResendVerificationCodeRequest body, CancellationToken cancellationToken = default)
    {
        ResendRequests.Add(body);
        return ResendException is null
            ? Task.FromResult(new MessageResponse { Message = ResendMessage })
            : Task.FromException<MessageResponse>(ResendException);
    }
}
