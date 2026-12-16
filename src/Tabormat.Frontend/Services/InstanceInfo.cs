using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.ApiClient;
using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Services;

/// <inheritdoc cref="IInstanceInfo"/>
public sealed class InstanceInfo(ITabormatApiClient apiClient) : IInstanceInfo
{
    private Task? _loading;
    private int _lastRead;
    private int _shownRead;

    /// <summary>The root cascading value of <see cref="Current"/>: every answer notifies only the components that take it.</summary>
    public CascadingValueSource<InstanceInfoResponse?> Cascade { get; } = new(value: null, isFixed: false);

    public InstanceInfoResponse? Current { get; private set; }

    public event Action? Changed;

    public async Task LoadAsync()
    {
        if (Current is not null)
        {
            return;
        }

        // Callers that come while the first read runs wait for it instead of asking again.
        _loading ??= FetchAsync();
        try
        {
            await _loading;
        }
        finally
        {
            _loading = null;
        }
    }

    public Task RefreshAsync() => FetchAsync();

    private async Task FetchAsync()
    {
        var read = ++_lastRead;
        InstanceInfoResponse answer;
        try
        {
            answer = await apiClient.GetInstanceAsync();
        }
        catch (Exception)
        {
            // The title, the footer and the brand are a convenience of the pages: without the facts they show the name of the software.
            return;
        }

        // An answer that comes after the one of a later read is old: on the demo it may be the brand of another account.
        if (read < _shownRead)
        {
            return;
        }

        _shownRead = read;
        Current = answer;

        await Cascade.NotifyChangedAsync(Current);
        Changed?.Invoke();
    }
}

public static class InstanceInfoServiceCollectionExtensions
{
    /// <summary>
    /// <see cref="IInstanceInfo"/> and the root cascading value of its answer (<c>InstanceInfoResponse?</c>), one per session; <c>InstanceInfoLoader</c> in
    /// <c>App.razor</c> starts the read.
    /// </summary>
    public static IServiceCollection AddInstanceInfo(this IServiceCollection services)
    {
        services.AddScoped<InstanceInfo>();
        services.AddScoped<IInstanceInfo>(sp => sp.GetRequiredService<InstanceInfo>());
        services.AddCascadingValue(sp => sp.GetRequiredService<InstanceInfo>().Cascade);
        return services;
    }
}
