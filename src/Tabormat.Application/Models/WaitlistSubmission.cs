namespace Tabormat.Application.Models;

/// <summary>A waiting application of an event and when it was submitted: what the order of the line (<c>WaitlistRules.Positions</c>) is computed from.</summary>
public sealed record WaitlistSubmission(Guid CampId, Guid ApplicationId, DateTime SubmittedAt);
