using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tabormat.Api.ApiKeys;
using Tabormat.Api.Mcp;
using Tabormat.Application.Demo;
using Tabormat.Application.Interfaces;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Controllers;

/// <summary>
/// What this instance offers, without sign-in: the frontend reads it once at the start to show or hide the AI assistant, to say what it reads, whether parents can sign in with
/// Google or a passkey and, on the public demo, the banner and the demo accounts of the login page. Nothing about a user or an organization; the password of the demo accounts is public by design.
/// </summary>
[ApiController]
[Route("api/system")]
[AllowAnonymous]
public class InstanceFeaturesController(McpInstanceState mcp, IDemoMode demo, ISignInSettingsService signIn, IOrganizerRepository organizers) : ControllerBase
{
    [HttpGet("features")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Které funkce má instance zapnuté")]
    [ProducesResponseType(typeof(InstanceFeaturesResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetInstanceFeatures(CancellationToken cancellationToken)
    {
        var snapshot = await mcp.GetAsync(cancellationToken);
        return Ok(new InstanceFeaturesResponse
        {
            McpAvailable = snapshot.Available,
            AiReadsAllData = snapshot.AllowSensitiveData,
            GoogleSignIn = await signIn.IsGoogleOnAsync(cancellationToken),
            // Passkeys need nothing set up; the demo signs nobody in with one (its accounts are the published ones).
            Passkeys = !demo.IsEnabled,
            RegistrationNoticeRequired = !demo.IsEnabled && (await organizers.GetRegistrationPolicyAsync(cancellationToken))?.RegistrationNotice is not null,
            Demo = demo.IsEnabled
                ? new DemoInfoResponse
                {
                    Accounts =
                    [
                        .. DemoAccounts.Accounts.Select(account => new DemoAccountResponse
                        {
                            Label = account.Label,
                            Role = account.Role,
                            Email = account.Email,
                            Password = DemoAccounts.Password,
                        }),
                    ],
                }
                : null,
        });
    }
}
