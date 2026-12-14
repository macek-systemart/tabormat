using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

public class BulkStatusChangeResponse
{
    public int TotalRequested { get; set; }
    public int SuccessCount { get; set; }
    public int FailureCount { get; set; }

    /// <summary>Applications already in the requested status: nothing to do, neither a success nor a failure.</summary>
    public int SkippedCount { get; set; }
    public List<BulkStatusChangeItemResult> Results { get; set; } = new();
}

public class BulkStatusChangeItemResult
{
    public Guid ApplicationId { get; set; }
    public bool Success { get; set; }

    /// <summary>The application is already in the requested status; <see cref="Error"/> says so. Not counted as a failure.</summary>
    public bool Skipped { get; set; }
    public string? Error { get; set; }
    public ApplicationStatus? NewStatus { get; set; }
}
