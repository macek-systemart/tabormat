using Microsoft.Extensions.Options;
using Tabormat.Application.Settings;

namespace Tabormat.Application.Demo;

/// <inheritdoc cref="IDemoMode"/>
public sealed class DemoMode(IOptions<DemoSettings> settings) : IDemoMode
{
    public bool IsEnabled { get; } = settings.Value.Enabled;
}
