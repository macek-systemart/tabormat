using System.Diagnostics;
using Aspire.Hosting;

var builder = DistributedApplication.CreateBuilder(args);

var postgresPassword = builder.AddParameter("postgres-password","postgres");
var postgresUser = builder.AddParameter("postgres-user","postgres");
// Image tag je připnutý na verzi z produkce (postgres:17); Aspire 13.4+ by jinak
// přešel na Postgres 18 a existující dev volume by nenastartoval (D-006).
var postgresServer = builder.AddPostgres("postgres", postgresUser, postgresPassword, 5435)
    .WithImageTag("17")
    .WithContainerName("tabormat-postgres")
    .WithDataVolume("tabormat-postgres-data")
    .WithLifetime(ContainerLifetime.Persistent);

var tabormatDb = postgresServer.AddDatabase("tabormatdb");

var seq = builder.AddContainer("seq", "datalust/seq", "2026.1")
    .WithHttpEndpoint(port: 5341, targetPort: 80, name: "ui")
    .WithEnvironment("ACCEPT_EULA", "Y")
    .WithVolume("tabormat-seq-data", "/data")
    .WithLifetime(ContainerLifetime.Persistent);

// Mailpit (nástupce nevyvíjeného MailHogu): UI http://localhost:8025, SMTP 1025, REST API /api/v1/messages.
var mailpit = builder.AddContainer("mailpit", "axllent/mailpit", "v1.31.6")
    .WithContainerName("tabormat-mailpit")
    .WithHttpEndpoint(port: 8025, targetPort: 8025, name: "web")
    .WithEndpoint(port: 1025, targetPort: 1025, name: "smtp", scheme: "tcp")
    .WithLifetime(ContainerLifetime.Persistent);

// The API serves the frontend too (one origin, http://localhost:5269): there is no resource of its own for it, the static web assets of the referenced
// project reach the API in Development.
var api = builder.AddProject<Projects.Tabormat_Api>("api")
    .WithEndpoint("http", e => e.Port = 5269)
    .WithReference(tabormatDb)
    .WaitFor(tabormatDb)
    .WithEnvironment("Seq__Url", "http://localhost:5341")
    // Veřejná adresa API (D-107): logo v podpisu e-mailů; shodná s portem výše a s adresou aplikace, která jde do odkazů v e-mailech (jeden origin).
    .WithEnvironment("PublicUrls__Api", "http://localhost:5269")
    .WithEnvironment("Frontend__BaseUrl", "http://localhost:5269")
    // První nastavení (`/setup`) zkouší vlastní SMTP server kódem v e-mailu: v lokálním vývoji je jím Mailpit na localhostu bez TLS, což stráž
    // před interní sítí jinak odmítne. Povolené jen v Development (validátor jinde API nenastartuje).
    .WithEnvironment("MailSecurity__AllowPrivateHosts", "true")
    // E-maily odesílá API samo (SMTP instance `Smtp__*` je v appsettings.Development.json: Mailpit na localhost:1025 bez TLS).
    .WaitFor(seq)
    .WaitFor(mailpit);

var app = builder.Build();

// Otevře dashboard v prohlížeči jen při interaktivním běhu na Windows (na headless Linuxu by Process.Start selhal).
if (OperatingSystem.IsWindows() && Environment.UserInteractive)
{
    _ = Task.Run(async () =>
    {
        await Task.Delay(5000);
        var dashboardUrl = Environment.GetEnvironmentVariable("ASPNETCORE_URLS")
            ?? "http://localhost:15178";
        var url = dashboardUrl.Split(';').First(u => u.StartsWith("http"));
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    });
}

app.Run();
