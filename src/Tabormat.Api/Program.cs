using System.Threading.RateLimiting;
using Tabormat.Api.ApiKeys;
using Tabormat.Api.Demo;
using Tabormat.Api.GoogleSignIn;
using Tabormat.Api.HealthChecks;
using Tabormat.Api.Hosting;
using Tabormat.Api.Mcp;
using Tabormat.Api.Middleware;
using Tabormat.Api.OAuth;
using Tabormat.Api.OpenApi;
using Tabormat.Api.RateLimiting;
using Tabormat.Api.Startup;
using Tabormat.Application;
using Tabormat.Application.Authorization;
using Tabormat.Infrastructure;
using Tabormat.Infrastructure.Backups;
using Tabormat.Infrastructure.Data;
using Tabormat.Infrastructure.Demo;
using Tabormat.Infrastructure.Services;
using Tabormat.ServiceDefaults;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Net.Http.Headers;
using Scalar.AspNetCore;
using Serilog;
using Serilog.Events;

// `dotnet Tabormat.Api.dll read-pdf <max length>`: the application reads the text of a PDF in this process of its own (PdfTextReader). Before the log: the output is the text.
if (args is [PdfTextCommand.Name, ..])
{
    return PdfTextCommand.Run(args[1..], Console.OpenStandardInput(), Console.OpenStandardOutput());
}

Log.Logger = new LoggerConfiguration()
    .WriteTo.Console()
    .CreateBootstrapLogger();

try
{
    // `dotnet Tabormat.Api.dll restore <zip|dump|-> [--force]`: the restore of a backup, without the web host (RestoreCommand).
    if (args is [RestoreCommand.Name, ..])
    {
        return await RestoreCommand.RunAsync(args[1..]);
    }

    var builder = WebApplication.CreateBuilder(args);

    // The keys an instance is not given by its environment are made at the first start and kept in <DataPath>/secrets.json (outside the local environments).
    // A backup of the instance carries the effective keys and says where they came from.
    var secretsSource = InstanceSecrets.Apply(builder.Configuration, builder.Environment);
    builder.Services.AddInstanceSecrets(secretsSource);
    // DATABASE_URL and the public address of a hosting platform (Railway, Render) where the instance does not set its own.
    HostingDefaults.Apply(builder.Configuration);

    builder.Host.UseSerilog((context, services, configuration) =>
    {
        configuration
            .ReadFrom.Configuration(context.Configuration)
            .ReadFrom.Services(services)
            .Filter.ByExcluding(Tabormat.Api.Mcp.McpCallLog.IsProtocolError)
            .Enrich.FromLogContext()
            .Enrich.With<RequestPathRedactionEnricher>()
            .Enrich.WithEnvironmentName()
            .Enrich.WithMachineName()
            .Enrich.WithThreadId()
            .Enrich.WithProperty("Application", "Tabormat.Api");

        // Seq only when its URL is configured; a localhost fallback made an environment without Seq buffer logs for nothing (C7).
        var seqUrl = context.Configuration["Seq:Url"];
        if (!string.IsNullOrWhiteSpace(seqUrl))
        {
            configuration.WriteTo.Seq(seqUrl);
        }
    });

    // Add Aspire service defaults (OpenTelemetry, health checks, resilience, service discovery).
    builder.AddServiceDefaults();

    // Add services to the container.
    builder.Services.AddApplication(builder.Configuration);
    builder.Services.AddInfrastructure(builder.Configuration);
    // The keys of DataProtection in <DataPath>/keys/dataprotection outside the local environments, so they outlive a new container.
    builder.Services.AddInstanceDataProtection(builder.Configuration, builder.Environment);
    builder.Services.AddAppVersion();
    // The public demo (Demo:Enabled): no mail server, only small PDF/JPG/PNG uploads, a smaller request body; nothing outside a demo.
    builder.Services.AddDemoGuards(builder.Configuration);

    builder.Services.AddReadinessHealthChecks();
    builder.Services.AddControllers(options =>
        // Datumy z query bez offsetu → UTC (jinak Npgsql vyhodí výjimku pro Kind=Unspecified u timestamptz)
        options.ModelBinderProviders.Insert(0, new Tabormat.Api.ModelBinding.UtcDateTimeModelBinderProvider()));

    // CORS – allow Blazor WASM frontend (runs on a different origin)
    builder.Services.AddCors(options =>
    {
        options.AddDefaultPolicy(policy =>
        {
            if (builder.Environment.IsDevelopment())
            {
                policy.AllowAnyOrigin()
                      .AllowAnyHeader()
                      .AllowAnyMethod()
                      .WithExposedHeaders(HeaderNames.ContentDisposition);
            }
            else
            {
                // Frontend:BaseUrl is always configured here: appsettings.json carries a default and outside local
                // environments FrontendSettingsValidator rejects the localhost default (C7).
                var frontendUrl = builder.Configuration["Frontend:BaseUrl"]
                    ?? throw new InvalidOperationException("Frontend:BaseUrl is not configured.");
                policy.WithOrigins(frontendUrl.TrimEnd('/'))
                      .AllowAnyHeader()
                      .AllowAnyMethod()
                      // Downloads (exports, invoice PDFs) take their file name from Content-Disposition; without
                      // exposing it the cross-origin fetch hides the header and every file gets a generic name.
                      .WithExposedHeaders(HeaderNames.ContentDisposition);
            }
        });
    });
    builder.Services.AddOpenApi(options =>
    {
        options.AddDocumentTransformer<BearerSecuritySchemeTransformer>();
        options.AddOperationTransformer<ActionNameOperationIdTransformer>();
        options.AddOperationTransformer<FormRequestBodyTransformer>();
        options.AddDocumentTransformer(RestApiDocument.FixTeamRoleEnum);
    });
    builder.Services.AddRestApiDocument();
    builder.Services.AddAuthorization(AuthorizationPolicyConfiguration.ConfigurePolicies);
    builder.Services.AddSingleton<Microsoft.AspNetCore.Authorization.IAuthorizationHandler, Tabormat.Api.Controllers.TeamRequirementHandler>();

    // MCP server and the OAuth sign-in of AI applications in front of it (D-108): its own authentication scheme (opaque tokens, never the JWT of the
    // SPA), policies, limits, CORS of the protocol endpoints and the tools. Needs PublicUrls:Api (the issuer), PublicUrlsSettings keeps it valid.
    builder.Services.AddTabormatMcp();

    // The keys of the REST API: their own scheme on the paths of the API, chosen by the prefix of the presented value, and the limit of requests of a key.
    builder.Services.AddApiKeys(builder.Configuration);

    // Auth endpointy: limit na klientskou IP (dřív jedno globální okno pro všechny = 10 požadavků za minutu
    // zablokovalo přihlášení celé instanci). IP je za reverzní proxy v X-Forwarded-For (viz UseForwardedHeaders níže);
    // IPv6 klient ovládá celou /64, proto se IPv6 počítá po /64 prefixech (ClientNetwork). Ochrana účtu proti
    // zkoušení hesel je zámek (e-mail, síť klienta) a strop neúspěšných pokusů e-mailu v AuthService (LoginLockout).
    var authPermitLimit = builder.Configuration.GetValue("RateLimiting:AuthPermitLimit", 10);
    var passwordCheckPermitLimit = builder.Configuration.GetValue("RateLimiting:PasswordCheckPermitLimit", 5);
    var smtpTestPermitLimit = builder.Configuration.GetValue("RateLimiting:SmtpTestPermitLimit", 5);
    var mailboxTestPermitLimit = builder.Configuration.GetValue("RateLimiting:MailboxTestPermitLimit", 10);
    builder.Services.AddSingleton(sp => new Tabormat.Api.RateLimiting.InboxReplyBudget(
        builder.Configuration.GetValue("RateLimiting:InboxReplyPermitLimit", 30), sp.GetRequiredService<TimeProvider>()));
    var inboxDownloadConcurrency = builder.Configuration.GetValue("RateLimiting:InboxDownloadConcurrency", 6);
    var applicationFileUploadPermitLimit = builder.Configuration.GetValue("RateLimiting:ApplicationFileUploadPermitLimit", 30);
    var passkeyRegisterPermitLimit = builder.Configuration.GetValue("RateLimiting:PasskeyRegisterPermitLimit", 10);
    var googleLinkStartPermitLimit = builder.Configuration.GetValue("RateLimiting:GoogleLinkStartPermitLimit", 10);
    builder.Services.AddRateLimiter(options =>
    {
        options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
        options.AddPolicy("auth", httpContext => RateLimitPartition.GetFixedWindowLimiter(
            Tabormat.Application.Services.ClientNetwork.PartitionKey(httpContext.Connection.RemoteIpAddress),
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = authPermitLimit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
        // Akce s ověřením hesla přihlášeného uživatele (změna hesla, výmaz účtu): rozpočet patří uživateli, ne adrese,
        // kterou lze měnit (audit B3). Limiter proto běží až za autentizací. Nepřihlášený požadavek se neomezuje: autorizace
        // ho odmítne 401 dřív, než se ověří jakékoli heslo, a omezením by se 401 po vypršení access tokenu (na něj frontend
        // reaguje obnovou tokenu a opakováním) změnila na 429. Počítá každý požadavek; zámek neúspěšných pokusů je v LoginLockout.
        options.AddPolicy("password-check", httpContext =>
            httpContext.User.Identity?.IsAuthenticated == true
            && httpContext.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value is { } userId
                ? RateLimitPartition.GetFixedWindowLimiter($"user:{userId}", _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = passwordCheckPermitLimit,
                    Window = TimeSpan.FromMinutes(15),
                    QueueLimit = 0
                })
                : RateLimitPartition.GetNoLimiter("anonymous"));
        // Test of the organizer's own SMTP server (D-097): every test opens a connection to a host the organizer names and sends an e-mail through it,
        // so the budget belongs to the user (5 tests per 10 minutes), like the password check. The limiter runs after the authentication.
        options.AddPolicy("smtp-test", httpContext =>
            httpContext.User.Identity?.IsAuthenticated == true
            && httpContext.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value is { } userId
                ? RateLimitPartition.GetFixedWindowLimiter($"smtp-test:{userId}", _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = smtpTestPermitLimit,
                    Window = TimeSpan.FromMinutes(10),
                    QueueLimit = 0
                })
                : RateLimitPartition.GetNoLimiter("anonymous"));
        // Test of the organizer's own mailbox and the request for a download now (E5, D-100): the test opens a connection to a host the organizer names,
        // so the budget belongs to the user (10 per 10 minutes). The limiter runs after the authentication.
        options.AddPolicy("mailbox-test", httpContext =>
            httpContext.User.Identity?.IsAuthenticated == true
            && httpContext.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value is { } userId
                ? RateLimitPartition.GetFixedWindowLimiter($"mailbox-test:{userId}", _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = mailboxTestPermitLimit,
                    Window = TimeSpan.FromMinutes(10),
                    QueueLimit = 0
                })
                : RateLimitPartition.GetNoLimiter("anonymous"));
        // The mailbox (E3a review, D-098): a download of an attachment or of the source reads the raw message, so the number of them at the same time is limited per user
        // (6, what a browser opens to one host), with the 429 and the Czech error. The replies are limited per hour by InboxReplyBudget, which only the
        // controller asks (the reply an AI assistant writes is a draft that a person sends there, D-120), so it is a singleton, not a policy here.
        options.AddPolicy(InboxRateLimits.Download, UserRateLimiterPolicy.Concurrency(
            InboxRateLimits.Download, inboxDownloadConcurrency, InboxRateLimits.DownloadError));
        options.AddPolicy(ConversationRateLimits.Send, UserRateLimiterPolicy.FixedWindow(
            ConversationRateLimits.Send, 60, TimeSpan.FromHours(1), "Odesíláte příliš mnoho zpráv. Zkuste to znovu za chvíli."));
        options.AddPolicy(ConversationRateLimits.Download, UserRateLimiterPolicy.Concurrency(
            ConversationRateLimits.Download, 6, InboxRateLimits.DownloadError));
        options.AddPolicy(ApplicationFileRateLimits.Upload, UserRateLimiterPolicy.FixedWindow(
            ApplicationFileRateLimits.Upload, applicationFileUploadPermitLimit, TimeSpan.FromHours(1), ApplicationFileRateLimits.UploadError));
        // The start of the registration of a passkey keeps a ceremony on the server: 10 per 15 minutes of one parent, apart from the budget of the passwords.
        options.AddPolicy(PasskeyRateLimits.Register, UserRateLimiterPolicy.FixedWindow(
            PasskeyRateLimits.Register, passkeyRegisterPermitLimit, TimeSpan.FromMinutes(15), PasskeyRateLimits.RegisterError));
        // The start of linking a Google account stores a one-time request and reads the client secret: 10 per 15 minutes of one parent, the same as the passkey.
        options.AddPolicy(GoogleLinkRateLimits.Start, UserRateLimiterPolicy.FixedWindow(
            GoogleLinkRateLimits.Start, googleLinkStartPermitLimit, TimeSpan.FromMinutes(15), GoogleLinkRateLimits.StartError));
        // The anonymous OAuth endpoints of the MCP sign-in (D-108): by the network of the client, limits from Mcp:*PermitLimit.
        OAuthRateLimits.AddPolicies(options);
        // The trial organizations of the public demo, by the network of the visitor; outside a demo nothing is counted.
        options.AddPolicy(DemoOrganizersRateLimit.Name, new DemoOrganizersRateLimit());
    });
    var app = builder.Build();

    // `dotnet Tabormat.Api.dll demo-reset`: the nightly reset of the public demo, without the web host and its hosted services (DemoReset).
    if (args is [DemoReset.CommandName, ..])
    {
        return await DemoReset.RunAsync(app.Services);
    }

    // Build-time generování OpenAPI (tools/gen-api-client.sh) spouští aplikaci nástrojem GetDocument.Insider bez
    // databáze; migrace a seed se v tom případě přeskočí.
    var isOpenApiGeneration = System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name == "GetDocument.Insider";

    // Ensure database is created and all migrations are applied.
    if (!isOpenApiGeneration)
    using (var scope = app.Services.CreateScope())
    {
        var dbContext = scope.ServiceProvider.GetRequiredService<TabormatDbContext>();
        // A database that has migrations and waits for more is dumped first (Backups:DumpBeforeMigrations, <DataPath>/backups/pre-migration-*.dump);
        // a dump that fails stops the start, so the database is never upgraded without a backup. The history of a new database is not read (MigrationHistory).
        var appliedMigrations = await MigrationHistory.AppliedAsync(dbContext.Database);
        var pendingMigrations = dbContext.Database.GetMigrations().Except(appliedMigrations).ToList();
        await scope.ServiceProvider.GetRequiredService<PreMigrationBackup>()
            .RunIfNeededAsync(appliedMigrations, pendingMigrations, dbContext.Database.GetConnectionString()!);
        await MigrationHistory.MigrateAsync(dbContext.Database);
        // A demo seeds an empty database and refuses to start over real data; an ordinary instance refuses the database of a demo (DemoStartup).
        await DemoStartup.EnsureAsync(scope.ServiceProvider);

        // The token of the first-run setup: made (and logged) while the instance has no organizer, kept in the data folder.
        var instanceOptions = scope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Options.IOptions<Tabormat.Application.Settings.InstanceSettings>>().Value;
        var setupOpen = instanceOptions.AllowMultipleOrganizers
            || await scope.ServiceProvider.GetRequiredService<Tabormat.Application.Interfaces.IOrganizerRepository>().CountAllAsync() == 0;
        scope.ServiceProvider.GetRequiredService<Tabormat.Application.Security.SetupTokenStore>().Initialize(setupOpen);
    }

    // Configure the HTTP request pipeline.
    // 0. Forwarded headers (must be first – fixes https:// URLs behind reverse proxy)
    //    Aplikace stojí za reverzní proxy (v krabici deploy/compose Caddy ze sítě projektu). Jako proxy se věří jen sítím
    //    z ForwardedHeaders:KnownNetworks (bez nastavení docker bridge 172.16.0.0/12, krabice nastaví všechny privátní rozsahy)
    //    a loopbacku, a jen poslednímu hopu. Jinak by RemoteIpAddress byla pro všechny stejná.
    var forwardedHeadersOptions = new ForwardedHeadersOptions
    {
        ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
        ForwardLimit = 1
    };
    var trustedProxyNetworks = app.Configuration.GetSection("ForwardedHeaders:KnownNetworks").Get<string[]>()
        ?? ["172.16.0.0/12"];
    foreach (var network in trustedProxyNetworks)
    {
        forwardedHeadersOptions.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
    }
    app.UseForwardedHeaders(forwardedHeadersOptions);

    // 0b. Security headers (after forwarded headers: HSTS needs the original https scheme; before the exception handler:
    //     error responses carry them too)
    app.UseMiddleware<SecurityHeadersMiddleware>();
    // 0b'. The public demo: X-Robots-Tag on every response, the files of the frontend too (they end the pipeline in 0c).
    app.UseDemoHeaders();

    // 0c. The frontend (static files, index.html for the routes of the application) answers before the exception handler and the request log: its files need
    //     neither, and the log would drown in the downloads of the runtime. index.html answers a GET or HEAD of a path that is not one of the API (a branch of the
    //     pipeline, not an endpoint: FrontendHosting.IsPageRequest), so a path of the API is left to the router.
    app.UseFrontendFiles();

    // 1. Global exception handler (catches all unhandled exceptions)
    app.UseMiddleware<GlobalExceptionHandlerMiddleware>();

    // 2. Correlation ID (enriches log context)
    app.UseMiddleware<CorrelationIdMiddleware>();

    // 3. Serilog request logging
    app.UseSerilogRequestLogging(options =>
    {
        options.EnrichDiagnosticContext = (diagnosticContext, httpContext) =>
        {
            var user = httpContext.User;
            if (user.Identity?.IsAuthenticated == true)
            {
                diagnosticContext.Set("UserId", user.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ?? string.Empty);
                diagnosticContext.Set("UserRole", user.FindFirst(System.Security.Claims.ClaimTypes.Role)?.Value ?? string.Empty);
                if (ApiKeyAuth.KeyIdOf(user) is { } apiKeyId)
                {
                    diagnosticContext.Set("ApiKeyId", apiKeyId);
                }
            }
        };

        options.GetLevel = RequestLogLevel.Get;

        // The id of an OAuth authorization request is a segment of the path of the consent endpoints and a secret while the request is open (D-108).
        options.GetMessageTemplateProperties = (httpContext, requestPath, elapsedMs, statusCode) =>
        [
            new LogEventProperty("RequestMethod", new ScalarValue(httpContext.Request.Method)),
            new LogEventProperty("RequestPath", new ScalarValue(RequestPathRedaction.Redact(requestPath))),
            new LogEventProperty("StatusCode", new ScalarValue(statusCode)),
            new LogEventProperty("Elapsed", new ScalarValue(elapsedMs)),
        ];
    });

    if (app.Environment.IsDevelopment())
    {
        app.MapOpenApi().AllowAnonymous();
        app.MapScalarApiReference().AllowAnonymous();
    }

    // The AI assistant turned off (the operator, the demo or the owner): its paths answer 404 before CORS and the authentication.
    app.UseMiddleware<McpAvailabilityMiddleware>();
    app.UseCors();
    // /mcp: a browser origin that is not on the list is refused before anything is looked up (D-108).
    app.UseMiddleware<McpOriginMiddleware>();
    // Za autentizací: politika password-check dělí rozpočet podle přihlášeného uživatele.
    app.UseAuthentication();
    // A request with a key of the REST API: 401 for a key that does not work, its limit, and default deny of every endpoint that is not marked for keys.
    app.UseMiddleware<ApiKeyGuardMiddleware>();
    app.UseRateLimiter();
    app.UseAuthorization();
    // /mcp: after the authorization the grant is known, the guard adds its budget and the 403 insufficient_scope for a tool that writes (D-108).
    app.UseMiddleware<McpGuardMiddleware>();

    app.MapControllers();
    app.MapTabormatMcp();
    app.MapOAuthEndpoints();
    app.MapGoogleSignInEndpoints();

    // Map health check endpoints (/health, /alive).
    app.MapDefaultEndpoints();

    app.Run();
    return 0;
}
catch (Exception ex) when (ex is not HostAbortedException)
{
    // Po zalogování znovu vyhodit: proces skončí nenulovým kódem (fail-fast, např. chybný JwtSettings:SecretKey)
    // místo tichého konce s kódem 0. HostAbortedException je řízené ukončení nástroji (dotnet ef), ne chyba.
    Log.Fatal(ex, "Aplikace se nepodařila spustit");
    throw;
}
finally
{
    Log.CloseAndFlush();
}

public partial class Program { }
