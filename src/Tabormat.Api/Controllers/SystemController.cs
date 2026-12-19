using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Tabormat.Api.ApiKeys;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Settings;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Controllers;

/// <summary>
/// Provozní informace bez autentizace: nasazená verze (ověření deploye), veřejné údaje instance pro titulky, patičku a značku a typy akcí, které veřejný
/// katalog nabízí (D-092).
/// </summary>
[ApiController]
[Route("api/system")]
[AllowAnonymous]
public class SystemController(ICampService campService, ISingleEventHomeService singleEventHome, IAppVersion appVersion, IOptions<BrandingSettings> branding, IBrandingService brand, ICurrentUserService currentUser) : ControllerBase
{
    [HttpGet("version")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Verze Tabormatu")]
    [ProducesResponseType(typeof(SystemVersionResponse), StatusCodes.Status200OK)]
    public IActionResult GetVersion() => Ok(new SystemVersionResponse(appVersion.Version, appVersion.GitSha));

    /// <summary>
    /// Veřejné údaje instance, které frontend načte jednou při startu: značka (název, zkratka, logo a barva jediné organizace instance, jinak neutrální
    /// <c>null</c>, <see cref="IBrandingService"/>), verze buildu a odkaz na podporu projektu. Nic z toho není údaj uživatele. Jen demo odpovídá podle
    /// přihlášeného: účet zkušební organizace dostane její značku, proto se frontend po přihlášení a odhlášení ptá znovu.
    /// </summary>
    [HttpGet("instance")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Název a značka instance")]
    [ProducesResponseType(typeof(InstanceInfoResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetInstance(CancellationToken cancellationToken)
    {
        var info = await brand.GetForAccountAsync(currentUser.Email, cancellationToken);
        return Ok(new InstanceInfoResponse(
            OrganizationName: info.Name,
            ShortName: info.ShortName,
            LogoUrl: info.LogoUrl,
            BrandColor: info.BrandColor,
            Version: appVersion.Version,
            GitSha: appVersion.GitSha,
            ShowSupportLink: branding.Value.ShowSupportLink));
    }

    /// <summary>
    /// Typy akcí, které veřejný katalog nabízí (D-092), a v režimu jedné akce i to, co domovská stránka a katalog rodiče ukážou místo katalogu
    /// (<see cref="CatalogInfoResponse.SingleEvent"/>; bez režimu null). Jen zobrazení: <c>GET api/camps</c> dál dává otevřené akce.
    /// </summary>
    [HttpGet("catalog")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Typy akcí ve veřejném katalogu a v režimu jedné akce to, co ukazuje úvodní stránka")]
    [ProducesResponseType(typeof(CatalogInfoResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetCatalog(CancellationToken cancellationToken) =>
        Ok(new CatalogInfoResponse(
            await campService.GetCatalogEventTypesAsync(cancellationToken),
            await singleEventHome.GetAsync(cancellationToken)));
}
