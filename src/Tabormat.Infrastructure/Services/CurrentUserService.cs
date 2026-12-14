using System.Globalization;
using System.Security.Claims;
using Tabormat.Application.Interfaces;
using Tabormat.Shared.Enums;
using Microsoft.AspNetCore.Http;

namespace Tabormat.Infrastructure.Services;

public class CurrentUserService : ICurrentUserService
{
    private readonly IHttpContextAccessor _httpContextAccessor;

    public CurrentUserService(IHttpContextAccessor httpContextAccessor)
    {
        _httpContextAccessor = httpContextAccessor;
    }

    public Guid? UserId
    {
        get
        {
            var userIdClaim = _httpContextAccessor.HttpContext?.User?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            return Guid.TryParse(userIdClaim, out var userId) ? userId : null;
        }
    }

    public string? Email => _httpContextAccessor.HttpContext?.User?.FindFirst(ClaimTypes.Email)?.Value;

    public string? Role => _httpContextAccessor.HttpContext?.User?.FindFirst(ClaimTypes.Role)?.Value;

    public bool IsAuthenticated => _httpContextAccessor.HttpContext?.User?.Identity?.IsAuthenticated ?? false;

    public bool IsAdmin => string.Equals(Role, UserRole.Admin.ToString(), StringComparison.OrdinalIgnoreCase);

    public DateTime? AuthenticatedAt
    {
        get
        {
            var claim = _httpContextAccessor.HttpContext?.User?.FindFirst(JwtService.AuthTimeClaim)?.Value;
            return long.TryParse(claim, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) && seconds is >= 0 and <= 253402300799
                ? DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime
                : null;
        }
    }
}
