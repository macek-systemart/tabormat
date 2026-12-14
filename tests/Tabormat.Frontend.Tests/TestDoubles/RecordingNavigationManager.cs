using Microsoft.AspNetCore.Components;

namespace Tabormat.Frontend.Tests.TestDoubles;

/// <summary><see cref="NavigationManager"/> for effects tested without a bUnit context: records every navigation.</summary>
public sealed class RecordingNavigationManager : NavigationManager
{
    public RecordingNavigationManager() => Initialize("http://localhost/", "http://localhost/");

    public List<string> Navigations { get; } = new();

    protected override void NavigateToCore(string uri, bool forceLoad)
    {
        Navigations.Add(uri);
        Uri = ToAbsoluteUri(uri).ToString();
    }
}
