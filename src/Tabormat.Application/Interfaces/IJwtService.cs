using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Interfaces;

public interface IJwtService
{
    /// <summary>
    /// Generates a JWT token for the specified user.
    /// </summary>
    /// <param name="user">The user to generate a token for.</param>
    /// <param name="organizerId">Optional organizer ID to include in the token claims.</param>
    /// <param name="authenticatedAt">
    /// When the user entered the password this token follows from (the claim <c>auth_time</c>); null for a token that does not follow from a password
    /// (a renewal by a refresh token), which carries no such claim. A sensitive action (the consent to an AI application, D-119) asks for a fresh one.
    /// </param>
    /// <returns>The generated JWT token.</returns>
    string GenerateToken(User user, Guid? organizerId = null, string? fullName = null, DateTime? authenticatedAt = null, TeamRole? teamRole = null);

    /// <summary>
    /// Validates a JWT token and returns the claims if valid.
    /// </summary>
    /// <param name="token">The JWT token to validate.</param>
    /// <returns>A tuple containing: isValid, userId, email, role. If invalid, returns (false, null, null, null).</returns>
    (bool IsValid, Guid? UserId, string? Email, string? Role) ValidateToken(string token);
}
