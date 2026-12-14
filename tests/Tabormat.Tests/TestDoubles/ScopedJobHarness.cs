using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace Tabormat.Tests.TestDoubles;

/// <summary>
/// Plánovaný background job, který si pro každý běh otevře scope a z něj vezme <typeparamref name="TService"/>.
/// Hlídá vytvoření a uvolnění scope (uvolní DbContext běhu) a zaznamenává log jobu.
/// </summary>
public sealed class ScopedJobHarness<TJob, TService> where TService : class
{
    public ScopedJobHarness()
    {
        var provider = new Mock<IServiceProvider>();
        provider.Setup(p => p.GetService(typeof(TService))).Returns(() => Service.Object);
        Scope.Setup(s => s.ServiceProvider).Returns(provider.Object);
        ScopeFactory.Setup(f => f.CreateScope()).Returns(Scope.Object);
    }

    public Mock<TService> Service { get; } = new();
    public Mock<IServiceScopeFactory> ScopeFactory { get; } = new();
    public Mock<IServiceScope> Scope { get; } = new();
    public RecordingLogger<TJob> Logger { get; } = new();
}
