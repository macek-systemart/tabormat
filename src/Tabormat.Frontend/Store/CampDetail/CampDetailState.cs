using Tabormat.Shared.DTOs;
using Fluxor;

namespace Tabormat.Frontend.Store.CampDetail;

[FeatureState]
public record CampDetailState
{
    public bool IsLoading { get; init; }
    public CampDetailResponse? Camp { get; init; }
    public string? ErrorMessage { get; init; }
    public string ActiveTab { get; init; } = "overview";
    public bool IsTogglingRegistration { get; init; }

    /// <summary>The conditions of opening the registration of <see cref="Camp"/> (B-027); null until loaded.</summary>
    public RegistrationReadinessResponse? Readiness { get; init; }

    /// <summary>The readiness answers a refused opening: the header announces it.</summary>
    public bool ReadinessAnnounced { get; init; }
}
