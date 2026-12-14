using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

/// <summary>One condition of opening a camp's registration and its state (B-027).</summary>
public class RegistrationConditionResponse
{
    public RegistrationCondition Condition { get; set; }

    public bool IsMet { get; set; }

    /// <summary>What the organizer has to do (unmet) or why the condition holds (met), in Czech.</summary>
    public string Message { get; set; } = string.Empty;
}
