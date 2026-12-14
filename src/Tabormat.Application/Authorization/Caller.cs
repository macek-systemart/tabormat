namespace Tabormat.Application.Authorization;

/// <summary>Who calls a service operation: the signed-in user and whether it is the platform admin (<c>ICurrentUserService</c>).</summary>
public readonly record struct Caller(Guid UserId, bool IsAdmin);
