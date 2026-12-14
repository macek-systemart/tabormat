using Tabormat.Frontend.ApiClient;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.TestDoubles;

/// <summary>
/// The calls of the first-run wizard: the two setup calls (<see cref="SendResult"/> or <see cref="SendException"/>, <see cref="CompleteResult"/> or
/// <see cref="CompleteException"/>), the profile of the new organizer (read and saved by the branding step) and the mailbox card of the step before it.
/// Every call is recorded, so a test also shows what was not asked.
/// </summary>
public sealed class FakeSetupApiClient : FakeTabormatApiClientBase
{
    public static readonly Guid OrganizerId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    public SetupSendCodeResponse SendResult { get; set; } = new() { Success = true, ExpiresAt = new DateTime(2026, 12, 10, 12, 15, 0, DateTimeKind.Utc) };

    public Exception? SendException { get; set; }

    public LoginResponse CompleteResult { get; set; } = new()
    {
        Token = "owner-token", RefreshToken = "owner-refresh", UserId = Guid.NewGuid(), Email = "vlastnik@orlici.example",
        Role = UserRole.Organizer, OrganizerId = OrganizerId
    };

    public Exception? CompleteException { get; set; }

    public OrganizerProfileResponse Profile { get; set; } = new()
    {
        OrganizerId = OrganizerId, OrganizationName = "Orlíci z.s.", ShortName = "Orlíci", Website = "https://orlici.example",
        ContactEmail = "vlastnik@orlici.example", ContactPhone = "+420 123 456 789"
    };

    public Exception? ProfileException { get; set; }

    public Exception? UpdateException { get; set; }

    public List<SetupSendCodeRequest> SendRequests { get; } = [];

    public List<SetupCompleteRequest> CompleteRequests { get; } = [];

    public List<UpdateOrganizerRequest> ProfileUpdates { get; } = [];

    public int ProfileReads { get; private set; }

    public override Task<SetupSendCodeResponse> SendSetupCodeAsync(SetupSendCodeRequest body, CancellationToken cancellationToken = default)
    {
        SendRequests.Add(body);
        return SendException is null ? Task.FromResult(SendResult) : Task.FromException<SetupSendCodeResponse>(SendException);
    }

    public override Task<LoginResponse> CompleteSetupAsync(SetupCompleteRequest body, CancellationToken cancellationToken = default)
    {
        CompleteRequests.Add(body);
        return CompleteException is null ? Task.FromResult(CompleteResult) : Task.FromException<LoginResponse>(CompleteException);
    }

    public override Task<OrganizerProfileResponse> GetOrganizerProfileAsync(Guid organizerId, CancellationToken cancellationToken = default)
    {
        ProfileReads++;
        return ProfileException is null ? Task.FromResult(Profile) : Task.FromException<OrganizerProfileResponse>(ProfileException);
    }

    public override Task<UpdateOrganizerResponse> UpdateOrganizerProfileAsync(Guid organizerId, UpdateOrganizerRequest body, CancellationToken cancellationToken = default)
    {
        ProfileUpdates.Add(body);
        return UpdateException is null
            ? Task.FromResult(new UpdateOrganizerResponse { OrganizerId = organizerId, OrganizationName = body.OrganizationName, BrandColor = body.BrandColor })
            : Task.FromException<UpdateOrganizerResponse>(UpdateException);
    }

    // The mailbox card of the step after the code: a mailbox that is not set up yet.
    public override Task<MailboxResponse> GetOrganizerMailboxAsync(Guid organizerId, CancellationToken cancellationToken = default) =>
        Task.FromResult(new MailboxResponse { Available = true, MaxMessageSizeMb = 25 });
}
