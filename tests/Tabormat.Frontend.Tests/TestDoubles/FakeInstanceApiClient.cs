using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Tests.TestDoubles;

/// <summary>
/// <c>GET api/system/instance</c>: answers <see cref="Answer"/> or throws <see cref="Failure"/>; <see cref="Gate"/>, when set, holds the answer until the test
/// completes it. Counts the reads.
/// </summary>
public sealed class FakeInstanceApiClient : FakeTabormatApiClientBase
{
    public static InstanceInfoResponse Instance(string? organizationName = null, string? shortName = null) =>
        new(organizationName, shortName, LogoUrl: null, BrandColor: null, Version: "1.2.3", GitSha: "abc1234", ShowSupportLink: true);

    public InstanceInfoResponse Answer { get; set; } = Instance();

    public Exception? Failure { get; set; }

    public TaskCompletionSource? Gate { get; set; }

    public int Reads { get; private set; }

    public override async Task<InstanceInfoResponse> GetInstanceAsync(CancellationToken cancellationToken = default)
    {
        Reads++;
        if (Gate is not null)
        {
            await Gate.Task;
        }

        return Failure is null ? Answer : throw Failure;
    }
}
