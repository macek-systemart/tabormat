namespace Tabormat.Api.Demo;

/// <summary>
/// The public demo tells search engines to keep away: <c>X-Robots-Tag: noindex, nofollow</c> on every response, the page and the files of the frontend, the
/// API and its errors alike (the page adds its <c>meta robots</c> too, <c>DemoBanner</c>). Registered only on a demo, before the frontend files, which end
/// the pipeline themselves (<see cref="DemoModeExtensions.UseDemoHeaders"/>).
/// </summary>
public sealed class DemoHeadersMiddleware(RequestDelegate next)
{
    public const string RobotsTagHeader = "X-Robots-Tag";

    public const string RobotsTag = "noindex, nofollow";

    public Task InvokeAsync(HttpContext context)
    {
        context.Response.Headers[RobotsTagHeader] = RobotsTag;
        return next(context);
    }
}
