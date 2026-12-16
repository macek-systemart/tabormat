using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Tabormat.Application.Demo;
using Tabormat.Shared;

namespace Tabormat.Api.Demo;

/// <summary>
/// An endpoint only the public demo has: anywhere else (<see cref="IDemoMode"/>) it answers 404 <c>{ "error": "…" }</c> before the body is read or bound,
/// whatever the request says. The counterpart of <see cref="DemoBlockedAttribute"/>.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false)]
public sealed class DemoOnlyAttribute : Attribute, IAsyncResourceFilter
{
    public Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        if (context.HttpContext.RequestServices.GetRequiredService<IDemoMode>().IsEnabled)
        {
            return next();
        }

        context.Result = new ObjectResult(new { error = DemoTexts.OnlyOnTheDemo }) { StatusCode = StatusCodes.Status404NotFound };
        return Task.CompletedTask;
    }
}
