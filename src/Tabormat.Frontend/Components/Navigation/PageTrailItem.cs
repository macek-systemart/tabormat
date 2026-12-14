namespace Tabormat.Frontend.Components.Navigation;

/// <summary>A step of a <see cref="PageTrail"/>: the label, its link (none for the current page) and extra attributes of
/// the link (data-* hooks).</summary>
public sealed record PageTrailItem(string Label, string? Href = null, IReadOnlyDictionary<string, object>? Attributes = null);
