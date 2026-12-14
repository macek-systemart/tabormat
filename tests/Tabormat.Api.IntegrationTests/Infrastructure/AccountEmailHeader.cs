using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;

namespace Tabormat.Api.IntegrationTests;

/// <summary>
/// The header of the layout of the account and system e-mails names the brand of the instance: the senders of those e-mails know no organizer, the
/// renderer fills it in (the seed does not say "Tabormat"). A header with that name also proves the e-mail is the rendered template, not the plain fallback text
/// a sender writes when the template cannot be rendered.
/// </summary>
public static partial class AccountEmailHeader
{
    public static string Of(string body) => Header().Match(body).Groups[1].Value;

    /// <summary>
    /// The header the renderer writes now: the name of the one organization of the instance (encoded as every value), the name of the software with none or
    /// several of them (the shared database of these tests).
    /// </summary>
    public static async Task<string> ExpectedAsync(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var brand = await scope.ServiceProvider.GetRequiredService<IBrandingService>().GetAsync();
        return EmailHtml.Encode(brand.DisplayName);
    }

    [GeneratedRegex("<h1[^>]*>([^<]*)</h1>")]
    private static partial Regex Header();
}
