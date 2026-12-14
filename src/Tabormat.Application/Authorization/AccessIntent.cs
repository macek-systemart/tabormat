namespace Tabormat.Application.Authorization;

/// <summary>
/// What the caller does with a resource of the organizer side (camp, organizer, application seen by the organizer). The
/// organizer who owns the resource may do both; the admin only reads, <see cref="ResourceAccess"/> refuses his writes (D-050).
/// </summary>
public enum AccessIntent
{
    Read,
    Write,
}
