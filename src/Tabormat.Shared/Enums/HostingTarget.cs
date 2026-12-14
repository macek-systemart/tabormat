using System.Text.Json.Serialization;

namespace Tabormat.Shared.Enums;

/// <summary>
/// Where the instance runs, as far as its environment tells (<c>GET api/system/update</c>): the page About explains the update for it.
/// <see cref="Railway"/> = the variables Railway gives every deployment (<c>RAILWAY_PROJECT_ID</c>, <c>RAILWAY_ENVIRONMENT_NAME</c>), <see cref="Render"/> =
/// <c>RENDER=true</c> of every service on Render, <see cref="Docker"/> = anything else (compose on a server of one's own).
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<HostingTarget>))]
public enum HostingTarget
{
    Docker,
    Railway,
    Render
}
