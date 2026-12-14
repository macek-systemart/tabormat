using System.Globalization;
using Tabormat.Frontend;
using Fluxor;
using Fluxor.Blazor.Web.ReduxDevTools;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

// The API serves this application from the same origin (src/Tabormat.Api/Hosting), so every request is relative to where the page came from.
var apiBaseUrl = builder.HostEnvironment.BaseAddress;

// Every application service (Fluxor; Redux DevTools only in Development: its middleware injects scripts with `eval`,
// which the production CSP forbids (D-041), and it would expose the whole state to a browser extension)
builder.Services.AddTabormatFrontend(apiBaseUrl, fluxor =>
{
    if (builder.HostEnvironment.IsDevelopment())
    {
        fluxor.UseReduxDevTools();
    }
});

// Aplikace je jen česká: formát čísel, částek a dat nesmí záviset na jazyku prohlížeče (ICU data viz csproj).
var czech = new CultureInfo("cs-CZ");
CultureInfo.DefaultThreadCurrentCulture = czech;
CultureInfo.DefaultThreadCurrentUICulture = czech;

await builder.Build().RunAsync();
