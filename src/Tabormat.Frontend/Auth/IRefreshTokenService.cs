using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Auth;

public interface IRefreshTokenService
{
    Task<LoginResponse?> TryRefreshTokenAsync();
}
