using Tabormat.Frontend.Services;
using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Tests.TestDoubles;

/// <summary>What the instance offers as a test sets it: by default an ordinary instance (MCP on, no demo); <see cref="Demo"/> makes it the public demo.</summary>
public sealed class FakeInstanceFeatures : IInstanceFeatures
{
    public bool McpAvailable { get; set; } = true;

    public bool AiReadsAllData { get; set; }

    public DemoInfoResponse? Demo { get; set; }

    public bool GoogleSignIn { get; set; }

    public bool Passkeys { get; set; }

    public bool RegistrationNoticeRequired { get; set; }

    /// <summary>How many times a page asked to forget the kept answer.</summary>
    public int Invalidations { get; private set; }

    public Task<InstanceFeaturesResponse> GetAsync() =>
        Task.FromResult(new InstanceFeaturesResponse { McpAvailable = McpAvailable, AiReadsAllData = AiReadsAllData, GoogleSignIn = GoogleSignIn, Passkeys = Passkeys, Demo = Demo, RegistrationNoticeRequired = RegistrationNoticeRequired });

    public void Invalidate() => Invalidations++;
}
