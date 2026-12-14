using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Services;

/// <summary>
/// The public facts of the instance (<c>GET api/system/instance</c>: its brand, the build, the link to the support of the project) for the whole session.
/// <c>InstanceInfoLoader</c> in <c>App.razor</c> loads them once when the application starts and the root cascading value of <c>AddInstanceInfo</c> hands
/// <see cref="Current"/> to every page, so a component takes <c>[CascadingParameter] InstanceInfoResponse?</c> and falls back to the name of the software
/// without it. They are a convenience of the pages, never an
/// error: a failed read leaves <see cref="Current"/> null without a word.
/// </summary>
public interface IInstanceInfo
{
    /// <summary>What the server answered; null before the first answer and while it cannot be read.</summary>
    InstanceInfoResponse? Current { get; }

    /// <summary>Raised after every answer of the server, after the cascade has told the components that take it.</summary>
    event Action? Changed;

    /// <summary>Reads the facts unless they are known; a failure leaves them unknown (read again by the next call).</summary>
    Task LoadAsync();

    /// <summary>Reads the facts again, e.g. after the organization changed its brand; a failure keeps what is known.</summary>
    Task RefreshAsync();
}
