namespace Tabormat.Shared.DTOs;

/// <summary>
/// Whether a camp's registration can be opened now, condition by condition (B-027): what the organizer still has to do
/// before opening it by hand or before a scheduled opening happens. Only reads; opening itself checks again.
/// </summary>
public class RegistrationReadinessResponse
{
    /// <summary>Every condition is met.</summary>
    public bool CanOpen { get; set; }

    /// <summary>The registration of the camp is open now (always false for a camp that is not created yet).</summary>
    public bool IsRegistrationOpen { get; set; }

    /// <summary>Every condition, met or not, in the order the opening checks them.</summary>
    public List<RegistrationConditionResponse> Conditions { get; set; } = new();
}
