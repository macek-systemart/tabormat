using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Tabormat.Application.Demo;

namespace Tabormat.Api.Demo;

/// <summary>
/// An endpoint the public demo refuses: on a demo (<see cref="IDemoMode"/>) it answers 403 <c>{ "error": "…" }</c> before the body is read or bound (a resource
/// filter), anywhere else it does nothing. For what would send anything out of the server to an address a visitor types (SMTP, mailbox, deploy hook,
/// webhooks: SSRF from a server shared with other services), change or delete an account of the demo, or hand out data (a backup). The attribute is in the
/// metadata of the endpoint, so a test can sweep the endpoints for it.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false)]
public sealed class DemoBlockedAttribute(string? message = null) : Attribute, IAsyncResourceFilter
{
    public const string DefaultMessage = "V ukázce tohle nejde. Data se každou noc mažou a ven se nic neposílá.";

    /// <summary>The Czech sentence of the refusal.</summary>
    public string Message { get; } = message ?? DefaultMessage;

    public Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        if (!context.HttpContext.RequestServices.GetRequiredService<IDemoMode>().IsEnabled)
        {
            return next();
        }

        context.Result = new ObjectResult(new { error = Message }) { StatusCode = StatusCodes.Status403Forbidden };
        return Task.CompletedTask;
    }
}
