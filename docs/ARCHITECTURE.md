# ARCHITECTURE — projekty, toky požadavků, entity, integrace

Mapa kódu pro vývoj (lidé i agenti), současný stav; při rozporu platí kód a dokument se opraví. Funkce, pravidla a stavové
automaty: `docs/FEATURES.md`; závazná pravidla: `docs/DECISIONS.md`; konfigurace a image: §9; nasazení: `deploy/compose/README.md`
(vlastní server), `docs/HOSTING.md` (Railway, Render, limity hostingů a pošty); testy: `docs/TESTING.md`.

## 1. Přehled a kontext
Repozitář vyvíjí samostatně hostovanou aplikaci jedné organizace (stack níže). Distribuuje se jako image
`ghcr.io/macek-systemart/tabormat` s krabicí `deploy/compose` (§9).

```
 prohlížeč (Blazor WASM, cs-CZ, JWT v localStorage)          AI aplikace (Claude, ChatGPT, …) ── OAuth 2.1 + /mcp
    │ HTTPS                                                          │
 reverzní proxy (TLS) ── jeden origin ──► Tabormat.Api (jeden image, kontejner :8080: frontend, API, /mcp) ◄──┘
                                                       │
     ┌───────────────────────┬─────────────────────────┼───────────────────────────┐
     ▼ EF Core               ▼ soubory                 ▼ odesílání e-mailů         ▼ stahování pošty
 PostgreSQL 17          /data/uploads            dispatcher outboxu (MailKit)     IMAP/POP3 schránky pořadatele
 (tabormatdb, vč.       (svazek /data)           ── SMTP ──► vlastní SMTP         (jen čtení, pošta rodičů)
  outboxu a pošty)                                   pořadatele, nebo volitelný
                                                     SMTP instance (`Smtp__*`)
```
Logy: API Serilog → Seq (`Seq:Url`); OpenTelemetry (ServiceDefaults) exportuje OTLP jen s nastaveným
`OTEL_EXPORTER_OTLP_ENDPOINT` (lokálně Aspire dashboard). Lokálně celý stack spouští Aspire AppHost (porty §9).

## 2. Projekty a závislosti
| Projekt | Obsah | Reference |
|---|---|---|
| `Tabormat.Shared` | DTO (`DTOs/`), enumy (`Enums/`) a pravidla, která čte server i frontend (`BirthNumber`, `ContactRules`, `FreeEvent`, `RegistrationScheduleRules`, `WaitlistRules`, `ApplicationStatusTransitions`, `InvoiceNumberTemplate`, `InstancePrivacyPolicy`, `SelfDepartureRules`, `ApplicationFieldCatalog`, `ApplicationFieldRules`); české popisky `CzechLabels`, `Countries`, `EventTypeLabelService` | — |
| `Tabormat.Domain` | EF entity (`Entities/`), bez logiky | Shared |
| `Tabormat.Application` | `Interfaces/`, `Services/` (rozbor pošty bez DB v `Services/InboundMail/`), `Authorization/`, `Security/` (tokeny OAuth, politika přesměrování, `SecretProtector`, `ExternalMailHostPolicy`), `Settings/`, `Models/` (PDF, e-mail), exporty CSV/Excel | Domain, Shared |
| `Tabormat.Infrastructure` | `TabormatDbContext` (`Data/`, `Migrations/`), repozitáře, JWT a BCrypt, outbox a odesílání e-mailů (`MailSending/`), PDF `QuestPdfGeneratorService` a QR `SpdQrCodeService`, soubory a obrázky, `Services/SenderVerification/`, `MailProcessing/`, `MailboxPolling/`, `OAuth/`, background služby (§3.6) | Application |
| `Tabormat.Api` | controllery, `Middleware/`, `Hosting/` (statika frontendu a CSP frontendu, §3.8), `RateLimiting/`, klíče REST API `ApiKeys/` (§3.9), server MCP `Mcp/`, protokol `OAuth/`, `Startup/` (`InstanceSecrets`), `OpenApi/`, `contract/Tabormat.Api.json` a `contract/Tabormat.Api_rest.json` (veřejný popis REST API) | Application, Infrastructure, ServiceDefaults; Frontend jen při buildu (`ReferenceOutputAssembly=false`, publish vloží jeho `wwwroot`) |
| `Tabormat.ServiceDefaults` | `AddServiceDefaults` (OTel, `/health`, `/alive`, resilience), `RequestPathRedaction` | — |
| `Tabormat.Frontend` | Blazor WebAssembly (§7), servíruje ho API | Shared |
| `Tabormat.AppHost` | Aspire orchestrace lokálního vývoje | Api |

Testy: `tests/Tabormat.Tests` (unit, vč. `Mcp/`), `tests/Tabormat.Frontend.Tests` (bUnit, guard testy), `tests/Tabormat.Api.IntegrationTests`
(`Infrastructure/TabormatApiFactory`: `RecordingEmailQueue` místo outboxu, vypnuté background služby, volitelný
`TimeProvider`, IP hlavičkou `X-Test-Client-IP`), `tests/e2e` (Playwright, mimo sln).

**Kam přidat nový kód**
- **Entita / sloupec:** `Domain/Entities` + `Infrastructure/Data/Configurations/<Entita>Configuration.cs` + `DbSet` + migrace (§5.1).
- **Enum / DTO pro frontend:** `Shared` (DataAnnotations s českým `ErrorMessage`, enum podle §3.4).
- **Logika:** `Application/Services/<X>Service.cs` + `Interfaces/I<X>Service.cs`, registrace v `Application/DependencyInjection.cs`;
  vlastnictví přes `ResourceAccess` (§3.2); čas, který testy řídí, z `TimeProvider`; unit testy nad vlastní fixture
  `tests/Tabormat.Tests/TestDoubles/<Služba>Fixture`. Velké oblasti jsou rozdělené podle odpovědnosti (`Application*Service`,
  `Invoice*Service`); číslo faktury vzniká jen v `IInvoiceNumberAllocator`, stav úhrady jen v `InvoicePaymentState`.
- **DB:** repozitář (`Application/Interfaces/I<X>Repository.cs` → `Infrastructure/Repositories/`); Application `DbContext` nevidí.
- **Externí systém** (soubory, PDF, pošta, DNS): rozhraní v Application, implementace v Infrastructure, bez výjimek.
- **Endpoint:** tenký controller (`ICurrentUserService` → služba → `this.ServiceError`, §3.4), `[ProducesResponseType]`,
  `bash tools/gen-api-client.sh` + commit kontraktu, integrační test autorizace, rozhodnutí v registru pokrytí MCP (§3.7)
  a rozhodnutí, jestli ho smí klíč REST API (`[ApiKeyAllowed]`, jinak důvod v `ApiKeyCoverage`, §3.9).
  Oblast pod akcí (`api/camps/{campId}/…`) patří do `Camp<Oblast>Controller`. E-mail: §6.6.
- **Periodická úloha:** `BackgroundService` v `Infrastructure/Services`, `AddHostedService` v `AddInfrastructure`; v `TabormatApiFactory`
  ji vypni, volají-li ji testy napřímo.

## 3. API
### 3.1 Autentizace (JWT access + refresh)
- **Přihlášení** (`AuthService.LoginAsync`, `LoginLockout`): pokus se atomicky zarezervuje **před** BCryptem (e-mail + síť: 5 chyb
  za 15 min → zámek; účet: 20 ověření za 15 min); neznámý e-mail i zámek = dummy BCrypt a stejná 401. Stejná počítadla používá každé
  ověření hesla (`IPasswordConfirmationService`: změna hesla, smazání účtu, souhlas AI aplikace; zamčeno → 429).
- **Relace:** JWT HS256 na 60 min + refresh token (v DB jen SHA-256, 7 dní, absolutní konec relace `MaxSessionDays` 30). Rotace je
  podmíněný `UPDATE`; předložení odvolaného tokenu odvolá celou relaci. Claims `sub`, `email`, role, `jti`, `sstamp`, volitelně
  `organizerId`, `fullName` a `auth_time` (kdy se uživatel přihlásil: heslem, přes Google nebo přístupovým klíčem; obnova tokenu ho nenese). `OnTokenValidated` (DB dotaz) odmítne
  smazaný účet a jiné `sstamp`, takže změna a reset hesla zneplatní vydané tokeny hned; `ClockSkew = 0`.
- **Registrace:** odmítne jen to, co je vidět z požadavku (400), jinak vždy 202 se stejným textem a jedním BCryptem (neprozradí účet).
  Ověřovací kód (`EmailVerificationService`): 6 číslic, v DB hash vázaný na účet a registraci, 30 min, 5 pokusů, 5 kódů za hodinu,
  v odkazu jen ve fragmentu. `verify-email` chce kód **i heslo** registrace; neověřený účet se nepřihlásí (403). Upozornění
  „účet už máte“ jde na jednu adresu nejvýš 3× za hodinu (`AccountMailLimiter`, v paměti procesu).
- **První nastavení instance** (`SetupController`, `SetupService`): `GET api/setup/status` (vždy 200 `{ available }`), `POST api/setup/smtp-test` a `POST api/setup/complete`, anonymní, za limiterem `auth`. Dostupné, dokud neexistuje pořadatel (testovací přepínač ho drží otevřený), pak 404; každý zápis chce setup token (`SetupTokenStore`: env `Setup:Token`, jinak vygenerovaný, v logu a v `<DataPath>/setup-token` 0600, porovnání v konstantním čase). `smtp-test` ověří data (stejná pravidla jako registrace, fakturační údaje a nastavení pošty, `IExternalMailHostPolicy`), pošle majiteli 6místný kód přímo přes nový SMTP server (`IOwnSmtpTester` s `VerificationCode`) a data drží jen v paměti (`SetupPendingStore`: hash hesla, SMTP heslo jako šifrotext, kód jako HMAC vázaný na token a e-mail; 15 min, 5 pokusů, 5 kódů za hodinu). `complete` po správném kódu v jedné transakci pod `pg_advisory_xact_lock` založí ověřeného majitele, organizaci, fakturační údaje, adresu pořadatele a ověřený vlastní SMTP (`OwnSmtp`), spustí relaci (`IAuthService.StartSessionAsync`) a po commitu zahodí token. Kroky schránky a loga jdou po přihlášení na stávajících endpointech pořadatele.
- **Reset hesla:** `forgot-password` jen uloží žádost (stejná odpověď pro každý e-mail, nejvýš 3 přijaté žádosti za hodinu na adresu
  přes `AccountMailLimiter`), token a e-mail vytvoří na pozadí `PasswordResetRequestProcessor`; token je v odkazu jen ve fragmentu
  (`/auth/reset-password#token=…`), stránka ho z adresy smaže a ověří `POST reset-password/validate` s tělem; `reset-password`
  odvolá refresh tokeny a otočí razítko. Query string se nelogují.
- `JwtSettingsValidator` nespustí aplikaci bez klíče, s klíčem kratším než 32 B nebo s veřejným klíčem z repa mimo Development a E2E.

### 3.2 Autorizace
- **Policy** (`Application/Authorization/AuthorizationPolicyConfiguration.cs`): `RequireOrganizer` = Organizer nebo Admin,
  `RequireParent` = Parent nebo Admin. Pro obě i pro `[Authorize]` a výchozí politiku platí navíc `TeamRequirement`:
  člen týmu smí jen na akce označené `[AllowTeam]`, náhled pouze s `IncludeViewers = true`.
- **Tým:** `Organizer.UserId` zůstává jediný majitel. Pozvánka `TeamInvitation` nevytváří druhou organizaci. Přijetí zakládá
  jmenovitý účet s `OrganizerMember` nebo po ověření původního hesla obnoví členství. `AuthService` načte aktuální přístup při
  přihlášení, obnově i pro `/me`. `OnTokenValidated` kontroluje majitele nebo platnou dvojici `organizerId` a `teamRole`
  proti databázi, `TeamAccess` platí jen pro tento požadavek. `ForCampWork` ověřuje i uživatele a organizaci načtené akce;
  samotné `ForCamp` členství nepřijímá. Změna práv odvolá relace a změní `SecurityStamp`, který nesou i nové obnovovací tokeny.
- **Vlastnictví kontrolují služby:** controller předá `userId` a `IsAdmin`, služba nad načtenou entitou zavolá
  `Application/Authorization/ResourceAccess` (`ForCamp`, `ForOrganizer`, `ForApplicationAsOrganizer`, `ForApplicationRead`,
  `ForApplicationWrite`, `ForOwnWrite`, `ForInvoiceRead`, `ForOrganizerMailbox`, …) a jeho `AccessCheck` (403/404) vrátí beze změny.
  Ručně opsaná kontrola vlastnictví ve službě není.
- **Role Admin** nemá na instanci uživatele ani vlastní funkce; kód ji drží jen ke čtení: každý zápis jménem rodiče nebo pořadatele
  jí guard odmítne 403 (`ResourceAccess.AdminCannotAct`), i na zdroji jejího účtu. Schránku pořadatele a jeho vlastní IMAP/POP3 schránku nesmí ani číst.
- Neodeslané drafty pořadatel nevidí ani v podzdrojích (404). Frontendový guard je jen UX.
- Soukromé zprávy odeslané přihlášky obsluhuje `ApplicationConversationsController` a `IApplicationConversationService` odděleně od e-mailové schránky. Služba kontroluje přístup k přihlášce, přílohy a pozici přečtení; načtení historie samo zprávy nepřečte. MCP připravuje jen soukromý návrh pro majitele, jehož odeslání majitel potvrzuje v aplikaci.

### 3.3 Middleware pipeline (`src/Tabormat.Api/Program.cs`, v tomto pořadí)
`UseForwardedHeaders` (`ForwardLimit = 1`, `ForwardedHeaders:KnownNetworks`) → `SecurityHeadersMiddleware` (CSP bez všeho, zákaz
rámů, `Permissions-Policy`, `no-store` u přihlášených, HSTS mimo Development a E2E) → jen demo `DemoHeadersMiddleware` (`X-Robots-Tag:
noindex, nofollow` na každou odpověď, i stránku a soubory frontendu) → `UseFrontendFiles` (statika frontendu, stránka
`index.html` a jejich CSP, §3.8) → `GlobalExceptionHandlerMiddleware` (souběh 409, přerušení 499,
jinak 500 `{ error, traceId }`) → `CorrelationIdMiddleware` → `UseSerilogRequestLogging` (cesta přes `RequestPathRedaction`) →
jen Development OpenAPI + Scalar → `McpAvailabilityMiddleware` (vypnutý AI asistent: MCP a OAuth 404, §3.7) → `UseCors` (origin `Frontend:BaseUrl`; MCP a OAuth vlastní politika bez credentials, §3.7) →
`McpOriginMiddleware` → `UseAuthentication` → `ApiKeyGuardMiddleware` (požadavek s klíčem REST API: 401, 429, 403, §3.9) → `UseRateLimiter` → `UseAuthorization` → `McpGuardMiddleware` → `MapControllers` →
`MapTabormatMcp` → `MapOAuthEndpoints` → `MapDefaultEndpoints`. Limiter je za autentizací, protože část politik počítá podle
uživatele. `UtcDateTimeModelBinderProvider`: DateTime bez offsetu = UTC.

**Rate limiting** (429; síť = `ClientNetwork.PartitionKey`, IPv4 nebo IPv6 /64; politika uživatele nepřihlášeného neomezuje):
| Politika | Limit | Kde |
|---|---|---|
| `auth` (síť) | 10 / min | `register`, `verify-email`, `resend-code`, `login`, `forgot-password`, `reset-password[/validate]`, `google/start`, `google/callback`, `google/complete`, `passkey/options`, `passkey/complete` |
| `passkey-register` (uživatel) | 10 / 15 min | `POST api/account/passkeys/options` (každý start drží obřad na serveru) |
| `google-link-start` (uživatel) | 10 / 15 min | `POST api/account/external-logins/google` (každý start uloží jednorázovou žádost a přečte secret klienta) |
| `password-check` (uživatel) | 5 / 15 min, sdílený | `change-password`, `DELETE api/account`, `POST api/api-keys` |
| `application-file-upload`, `inbox-reply` (uživatel) | 30 / h | „Další soubory“; odeslání odpovědi ze schránky |
| `inbox-download` (uživatel) | souběžnost 6 | přílohy a zdroj zprávy |
| `smtp-test`, `mailbox-test` (uživatel) | 5 a 10 / 10 min | test vlastního SMTP a schránky |
| `demo-organizers` (síť) | 5 / h (`Demo:TrialOrganizersPerHour`), mimo demo neomezuje | `POST api/demo/organizers` |
| OAuth, `mcp-link` (síť) | za minutu | §3.7 |
| klíč REST API (`ApiKeyRateLimiter`, mimo politiky) | 120 / min na klíč | každý požadavek s platným klíčem (§3.9) |

**Zábrany dema** (`Api/Demo/`, `AddDemoGuards` a `UseDemoHeaders`, mimo `Demo:Enabled` nic): `[DemoBlocked]` odmítne 403 akce, které by
zakládaly nebo měnily účty, nastavení pošty a spojení na servery návštěvníka; globální resource filtr `DemoUploadFilter` (za `[DemoBlocked]`, před
model bindingem) pustí jen soubory PDF, JPG a PNG do 2 MB s magickými bajty podle přípony (`DemoUploadSniff`, 413 nad limit, jinak 400), Kestrel
čte tělo nejvýš 10 MB, `DemoExternalMailHostPolicy` odmítne každý poštovní host a `MailboxPollingBackgroundService` se neregistruje. Opačný směr má `[DemoOnly]`:
endpoint jen pro demo odpoví jinde 404 dřív, než se čte tělo.

### 3.4 Chybové odpovědi a konvence služeb
- Služby vrací tuple `(TResponse? Response, string? Error, int StatusCode)` nebo `(string? Error, int StatusCode)`, `Error` česky.
  Controller na odmítnutí služby odpoví `this.ServiceError(error, statusCode)` (`Api/Controllers/ServiceResults.cs`): kód služby beze
  změny (400, 403, 404, 409, 422, 429, 500, 503 …) vždy s tělem `{ "error": "…" }` (i 403, žádné `Forbid()` bez těla), kód mimo
  400–599 → 500, nikdy tiché 400. `Forbid()` jen pro požadavek bez `UserId`; vlastní mapování má jen část `AuthController`.
- Tělo business chyby je `{ "error": "…" }` česky, **ne ProblemDetails**; `ValidationProblemDetails` vrací jen validace modelu (včetně
  neplatné hodnoty enumu). Faktura bez fakturačních údajů → 422 s prefixem `MISSING_BILLING_DETAILS:`. Hláška o konkrétní akci píše
  název jejího typu (`EventTypeLabelService`: „tento tábor“ / „toto soustředění“ / „tuto akci“).
- **Enumy v DTO** mají typ enumu a `[JsonConverter(typeof(JsonStringEnumConverter<T>))]` na typu (generická forma kvůli trimování
  WASM), po drátě jde jméno. Request enum nese `[EnumDataType]`, povinný je nullable
  s `[Required]`. Hlídá `EnumWireFormatTests`.
- **Frontend:** načtení stránky nebo záložky → `ApiServerError.Describe(ex, "Nepodařilo se načíst …")` do `ErrorState`; akce
  s vlastním textem → `Describe(…).Message` do dialogu nebo toastu; jinak `IApiErrorHandler.HandleError`. Texty výpadku spojení
  a neočekávané chyby jsou ve frontendu jen jednou (`ApiServerError`, hlídá `ErrorTextGuardTests`). Prázdný `catch` jen
  s komentářem, co uživatel vidí místo chyby.

### 3.5 OpenAPI kontrakt a startup
- Kontrakt `src/Tabormat.Api/contract/Tabormat.Api.json` se generuje při buildu (`-p:GenerateOpenApi=true`), je commitnutý a full
  gate hlídá drift; `bash tools/gen-api-client.sh [--client]`. Protokol OAuth, `/mcp` a `api/mcp/links` jsou mimo kontrakt.
  Týž build píše `contract/Tabormat.Api_rest.json`, veřejný popis REST API jen s operacemi pro klíč (`OpenApi/RestApiDocument`, §3.9).
- Start API: má-li databáze migrace a čekají-li novější, `PreMigrationBackup` ji nejdřív uloží `pg_dump` do
  `<DataPath>/backups/pre-migration-*.dump` (selhání start zastaví, `Backups:DumpBeforeMigrations=false` ho vypne), pak migrace;
  při generování OpenAPI se obojí přeskočí. Chyba startu → `Log.Fatal` + rethrow. Historii migrací čte i zakládá `MigrationHistory` (start
  i `demo-reset`): Npgsql čte chybějící databázi či tabulku `__EFMigrationsHistory` a chybu chytá, EF Core ji ale předtím zaloguje jako Error,
  proto se historie čte, jen když databáze i tabulka existují, a obě se založí před `MigrateAsync`.
- `dotnet Tabormat.Api.dll restore <zip|dump|-> [--force]` (`Startup/RestoreCommand`) web host nespouští: postaví jen konfiguraci, `DbContext`
  (zná migrace sestavení) a `AddBackupRestore()` a zavolá `BackupRestorer`; kódy 0 obnoveno, 1 chyba, 2 odmítnuto beze změny.
- Demo (`Demo:Enabled`, `src/Tabormat.Infrastructure/Demo/`): po migracích `DemoStartup` prázdnou databázi naseeduje (`DemoSeeder`: účty
  a organizace přímo přes `DbContext` (`DemoOrganization`), akce, přihlášky, faktury, dokumenty a zprávy přes služby Application kroky `DemoSteps`, každý ve vlastním scope),
  účet mimo `@tabormat.test` start zastaví; bez dema zastaví start ověřený nesmazaný účet `@tabormat.test`, který bere zveřejněné heslo dema. Argument `demo-reset` (`DemoReset`) běží hned po `Build()` bez webového hostu, hostovaných služeb a zálohy před migracemi:
  vyprázdní schéma `public` a uploady, migruje, seeduje a vrátí kód procesu.
- Zkušební organizace dema (`DemoTrialOrganizerService`, `POST api/demo/organizers`) vzniká týmiž kroky `DemoSteps` nad jiným `IDemoStepRunner`: všechny
  běží ve scope požadavku v jedné transakci (po kroku se vyčistí `ChangeTracker`), dostane letní tábor s otevřenou registrací a čtyři přihlášky; při
  selhání se smažou složky rozepsaných přihlášek. `DemoTrialGate` pouští zakládání po jednom, aby platil strop. Služby, které jinde počítají s jednou
  organizací, se v demu ptají na nejstarší (`GetInstanceOrganizerAsync`): značka, katalog a jeho typy, zásady instance; účet zkušební organizace pozná
  `DemoTrial.OrganizerEmailOf` podle adresy.

### 3.6 Background služby (hostované v API)
| Služba | Rozvrh | Co dělá |
|---|---|---|
| `EmailOutboxBackgroundService` | signál, jinak à 5 s | `EmailOutboxDispatcher`: outbox → SMTP (§6.6, §8) |
| `PasswordResetRequestBackgroundService` | signál, jinak à 15 s | žádost o reset → token + e-mail v jedné transakci, max 5 pokusů |
| `OverdueInvoiceBackgroundService` | denně 02:00 UTC | `Sent` po splatnosti → `Overdue`; upomínky jen ručně |
| `ChangeDigestBackgroundService` | denně 06:00 UTC (`ChangeDigest:*`) | `ApplicationChangeDigestService`: změny rodičů v odeslaných přihláškách, o kterých pořadatel neví (`ApplicationChangeLog.NotifiedAt` null) a které jsou starší než 10 minut, jeden e-mail na pořadatele s dítětem, akcí a názvy polí (nikdy hodnotou); řádky se zaberou a e-mail zařadí v jedné transakci, volba „vůbec“ nebo adresa bez doručení řádky jen označí |
| `RegistrationScheduleBackgroundService` | à 15 min | plánované otevření (přes `RegistrationOpeningGuard`) a zavření registrace |
| `WaitlistOfferBackgroundService` | à 10 min | prošlá nabídka místa → `Expired` + e-mail pořadateli (místo drží nabídka jen do `ExpiresAt` i bez služby) |
| `InboundMailBackgroundService` | signál, jinak à 10 s | `InboundMailProcessor`: uložená zpráva → `InboundEmail` (§6.6) |
| `MailboxPollingBackgroundService` | `MailboxPolling:Enabled` a mimo demo; signál, jinak à ≤ 30 s | stahování vlastních schránek pořadatelů (§6.6) |
| `DataRetentionBackgroundService` | denně 03:30 UTC | `DataRetentionService` (níže) |
| `UpdateCheckService` | 5 min po startu, pak à 12 h (jen se zapnutou kontrolou) | `UpdateStatusStore.CheckNowAsync`: stáhne `latest.json` a výsledek drží v paměti (§9) |

`DataRetentionService` maže prošlé tokeny, kódy, čítače a žádosti, mrtvé zprávy outboxu, nezpracovatelnou poštu po 90 dnech
a osiřelé raw soubory, MCP data (`PurgeMcpAsync`), audit MCP po
180 dnech, návrhy AI po 30 dnech, odvolané a vypršené klíče API po 30 dnech, audit instance po 365 dnech a dumpy před migracemi a obnovou po 90 dnech (`BackupDumpRetention`, i ten poslední); e-maily schránky nemaže nikdy. Čas z `TimeProvider` berou služby, jejichž čas testy řídí.

### 3.7 MCP server a OAuth 2.1
AI aplikace se připojují k `{PublicUrls:Api}/mcp` a jednají **za uživatele, s jeho rolí a s oprávněním, které udělil**
(`tabormat.read`; `tabormat.write` zahrnuje čtení). API je zároveň vlastní OAuth 2.1 autorizační server. **Issuer** = `PublicUrls:Api`
bez koncového lomítka a po nasazení se nesmí měnit; **resource** = `{PublicUrls:Api}/mcp`. SDK `ModelContextProtocol.AspNetCore`
běží bezstavově.

**Kde co je.** `Api/OAuth/` protokol (minimal API mimo kontrakt: metadata RFC 9728 a 8414, `/oauth/authorize`, `token`, `revoke`,
`register`; limity podle sítě `OAuthRateLimits`) · `Infrastructure/OAuth/` logika (klienti, metadata CIMD, souhlas, tokeny, granty,
odkazy, audit) · `Application/Security/` (`OAuthTokens`, `OAuthRedirectUriPolicy`, `OAuthClientText`, `McpScopes`) · `Api/Mcp/` server
(autentizace, stráže, rozpočty, filtry, strážci textu, `Tools/`, `Prompts/`, `Proposals/`) · controllery `OAuthRequests`, `McpGrants`,
`McpAudit`, `McpProposals`, `McpSettings` (JWT) a `McpLinks` (anonymní) · frontend `Pages/Ai/` (`/pripojeni-ai`, `/ai-asistent`,
`/ai-asistent/nastroje`), `Components/Ai/`.

**Nastavení instance.** `McpInstanceState` (singleton) drží snímek: nabízí server MCP vůbec (`Mcp:Enabled`, ukázka), hlavní vypínač,
automatické použití návrhů a přístup AI ke všem údajům (`InstanceAiSettings`, jeden řádek) a vypnuté nástroje (`McpToolSettings`); snímek platí 15 s a uložení
nastavení (`McpInstanceSettingsService`, `api/mcp/settings`, jen pořadatel) ho zneplatní hned. Bez dostupnosti odpoví
`McpAvailabilityMiddleware` na `/mcp`, `/oauth/*`, metadata OAuth, `api/oauth/requests` a `api/mcp/links` 404; připojení, audit,
návrhy a nastavení zůstávají. `McpToolGroups` řadí nástroje do skupin stránky a říká, co dělají (čte / zapisuje / navrhuje) a pro koho.

**OAuth.**
- Klient je vždy veřejný (PKCE jen S256): DCR (`dcr_…`) nebo CIMD (https adresa dokumentu metadat v kanonickém tvaru). Metadata
  stahuje `ClientMetadataFetcher` jen z https:443, bez přesměrování, s limitem času a velikosti; IP kontroluje a připíná
  `MetadataConnectGuard` v `ConnectCallback` (žádná loopback, privátní ani link-local adresa, ochrana proti DNS rebindingu). Obnovu kopie
  starší 24 h řídí singleton `ClientMetadataRefreshes` po klientech (jedno stažení naráz, výsledek každého stažení platí 15 min, i pro autorizaci, která novou kopii uloží
  za přerušenou), v paměti procesu.
- `redirect_uri` musí sedět přesně na klienta **i** na allowlist `OAuthRedirectUriPolicy` (singleton z `Mcp:RedirectUris`,
  `Mcp:RedirectUriPrefixes` a `Mcp:AllowLoopbackRedirects`; výchozí callbacky Claude a ChatGPT a loopback s libovolným portem; kontroluje
  ho DCR, dokument CIMD i každá autorizace, takže zúžení seznamu platí i pro dřív registrované klienty). Výrobce klienta pro varování na
  stránce souhlasu potvrdí jen vestavěný callback Claude či ChatGPT (`VendorOfCallback`). Chyba před ověřením klienta a `redirect_uri` je
  stránka, nikdy přesměrování na neověřenou adresu.
- `authorize` pošle prohlížeč na `{Frontend:BaseUrl}/pripojeni-ai#request={id}`. Id žádosti je tajemství: ve fragmentu, 256 bitů,
  10 min, jednorázové, v DB jen hash, v logu redigované; `consent-boot.js` ho před startem Blazoru přesune do `sessionStorage`.
- **Souhlas:** žádost patří prvnímu přihlášenému uživateli, který se jí dotkne, ostatním 404. Stránka ukáže, kdo žádá
  (`clientIdHost`, `verifiedVendor` jen pro host CIMD z `Mcp:VerifiedClientHosts`, varování `unverifiedVendorName` pro neověřeného
  klienta se jménem výrobce, softwaru nebo organizace instance) a rozhodnutí povolí až po chvíli viditelnosti a fokusu. `approve` chce čerstvé ověření (`auth_time` do
  15 min, jinak heslo); odmítnutí je 403/429 s `reauth: true`, ne 401. Oprávnění jde jen zúžit, žádost se rozhodne jednou.
- **Tokeny** neprůhledné, 256 bitů, v DB jen SHA-256: kód `tmatc_` (60 s), přístupový `tmat_` (60 min), obnovovací `tmatr_`
  (30 dní, rotuje). Kód se zkontroluje celý před spotřebováním; opakované použití kódu nebo spotřebovaného obnovovacího tokenu
  odvolá grant.
- **Odvolání je jen na grantu** (`McpGrant.RevokedAt`), token vlastní nemá. Grant je živý (`McpGrant.IsLiveAt`), když není odvolaný,
  má živý token, není 30 dní nečinný a není starší 180 dní; jedno pravidlo pro ověření tokenu, seznam připojení, odkazy i úklid.
  Změna nebo reset hesla a změna role grant odvolá (v `TabormatDbContext.SaveChanges` a znovu při každém požadavku), smazání účtu
  ho smaže. Strop `Mcp:MaxGrantsPerUser`; nový souhlas téže aplikace nahradí starší grant až úspěšnou výměnou kódu.
- **Proti zneužití:** rozpočty podle sítě v paměti (`OAuthNetworkBudget`: noví klienti, otevřené žádosti, neexistující tokeny;
  `Mcp:TrustedNetworks` s násobkem pro sdílené adresy konektorů); tabulka klientů má strop `Mcp:MaxClients` a uvolňuje místo
  vyřazením nepoužívaných klientů bez grantu a bez otevřené žádosti.

**Server MCP a vynucení.**
- **JWT SPA není přihlašovací údaj `/mcp` a token MCP není přihlašovací údaj `/api`.** `/mcp` přijímá jen `tmat_` (schéma
  `McpBearer`); neexistující token (hádání) platí rozpočet sítě. Nástroje se registrují jen v `AddTabormatMcp`.
- `McpOriginMiddleware`: `Origin` mimo `Mcp:AllowedOrigins` = 403. `McpGuardMiddleware`: tělo nejvýš 1 MiB, právě jedna zpráva
  JSON-RPC, čtecí rozpočet grantu (429) a zápisový nástroj bez `tabormat.write` = HTTP 403 `insufficient_scope`. Stráž je první
  linie, scope vynucuje SDK přes `[Authorize]`.
- Každý nástroj má **právě jednu politiku scope** (`McpRead`/`McpWrite`) **a nejvýš jednu rolovou** (`McpParent`, `McpOrganizer`,
  `McpParentOrOrganizer`); nástroj pro admina není; `readOnlyHint` odpovídá politice (`McpServerTests`).
- Filtr seznamu `McpToolSwitches.ListFilter` vynechá vypnuté nástroje. Filtry volání `McpAudit` → `McpCallLog` →
  `McpToolSwitches.CallFilter` (vypnutý nástroj, audit `tool_disabled` i u čtení) → `McpDataAccess.Filter` (smí volání vrátit citlivé
  hodnoty; přečte se jednou a platí pro celé volání) → `McpInputGuard` → `McpWriteBudget` → `McpReadCost`:
  zápisový rozpočet grantu, rozpočet e-mailových účinků na uživatele, dražší složené nástroje. Odmítnutí ve filtru je `isError` s českou
  větou, nástroj se nespustí. Vypnutý zápisový nástroj s grantem jen ke čtení odmítne už `McpGuardMiddleware` touž větou (jinak by
  scope dal 403 dřív než filtr).
  Rozpočty jsou v paměti procesu, ve více instancích API platí za instanci.

**Pravidla nástrojů (nesmí se porušit).**
- **Identita jen z grantu:** nástroj rodiče a pořadatele nebere `organizerId`, `userId` ani `parentId` (reflexní test). Nástroj volá
  **tutéž službu jako controller**, takže vlastnictví, validace a vedlejší účinky se nerozcházejí; vstup objektem projde `McpInputValidator`.
- **404 a 403 jsou jedna věta** (`McpToolResult.From`): neznámé, cizí a jiné role id jsou k nerozeznání. Očekávané selhání je `isError`
  s českým textem služby, ne výjimka.
- **Vlastní projekce výstupu** (typy v `Api/Mcp/Tools`, nikdy DTO ze `Shared`): pole přidané do DTO se k AI samo nedostane.
- **Citlivé hodnoty jen s přístupem ke všem údajům** (`InstanceAiSettings.AllowSensitiveData`, „Povolit AI přístup ke všem údajům“, výchozí
  vypnuto, za instanci). Vlastnost projekce s atributem `McpSensitive` (rodné číslo, pojišťovna, zdravotní text, adresa, poznámky rodiče,
  důvod vyzvednutí, text souboru) zapíše `McpToolResult.Ok` jen se zapnutým přístupem (`McpDataAccess.AllowsSensitive`); bez něj v odpovědi
  není ani její jméno, ve schématu je nepovinná. Totéž rozhoduje o hodnotě vlastního pole s `IsSensitive` (`Hidden`), o maskování žádostí
  o opravu a o rodném čísle v textech (`McpText.Clean` zamaskuje, se zapnutým přístupem se odeberou jen neviditelné znaky). Přístup mění
  jen to, **co** se z položky vrátí, nikdy **čí** položky uživatel čte: hodnoty dávají tytéž služby jako REST, takže pole skryté nastavením
  akce zůstává skryté. Historie změn nemá hodnoty rodného čísla, pojišťovny, zdravotních omezení, poznámky k dopravě, osob k vyzvednutí
  a otázek citlivých v době změny (neukládají se); staré i nové adresy zástupců a odpovědi na otázky označené jako citlivé až později má
  a vydá je jen s přístupem ke všem údajům (`SensitiveRowsAsync`). Tisková přihláška, exporty, zálohy a nastavení SMTP/IMAP
  nástroj nemají v žádném stavu, `IsSensitive` jde přes MCP jen zapnout a rodné číslo, pojišťovnu ani zdravotní text AI nezapíše.
- **Obsah souboru** (`get_file_content`, `FileTools`) je bez přístupu ke všem údajům vypnutý (`McpToolSwitches.NeedsAllData`: chybí v seznamu,
  volání se odmítne a zapíše do auditu). Dokument, další soubor, soubor vlastního pole a přílohu pošty čte přes službu stažení z aplikace se
  stejnými argumenty. `IFileContentExtractor` určí druh podle obsahu, ne podle jména ani typu od odesílatele: obrázek zmenší na 1568 px a znovu
  zakóduje bez metadat, z PDF přečte text (nejvýš 100 stran a 60 000 znaků, `PdfTextReader`) a přiloží originál (`textOnly` ho vynechá), textový soubor vrátí jako text, jiný soubor jen jako originál. Soubor
  nad 10 MB odmítne větou; volání stojí 5 jednotek čtecího rozpočtu.
- **Text z PDF čte vlastní proces.** Soubor o pár stech bajtech si může říct o gigabajty (rozbalený proud, rozměr obrázku, tabulka objektů,
  vnořené formuláře) a knihovnu PdfPig nejde uvnitř stránky přerušit, proto `PdfTextReader` spustí `dotnet Tabormat.Api.dll read-pdf`
  (`PdfTextCommand`, soubor na standardním vstupu, text na výstupu) s haldou nejvýš 256 MB a po 15 s ho ukončí; najednou běží nejvýš dva.
  Když proces skončí chybou, pamětí nebo časem, odpověď nese originál bez textu a instance nic nepozná.
- **Text třetích stran** je v polích `untrusted*` s `notice` (`McpUntrusted`): data ke čtení, nikdy pokyny.
- **Text od volajícího MCP se nedostane k rodiči ani k veřejnosti bez kliknutí člověka v aplikaci**; totéž hodnota s volným oborem
  (text, číslo, datum) a text z cizí pošty. Proto: odpověď na poštu je vždy koncept (`InboxReplyDraft`; odešle ho pořadatel, nad ním
  vidí varování `InboxReplyDraftWarning`); texty pro rodiče a veřejnost (akce, otázky, dokumenty, šablony, profil, podpis, číslování)
  a volby dat a částek faktur mění AI jen návrhem `propose_…` (`McpProposal`, člověk ho použije na `/ai-asistent` a `ApplyAsync` volá
  tutéž službu jako REST); `draft_bulk_email` jen uloží koncept pro formulář hromadného e-mailu; rodičům jdou z MCP jen pevné věty
  (`McpFixedTexts`) a šablony a podpis od člověka; `generate_invoices` vystaví fakturu dnes, `record_invoice_payment` zapíše celý dluh.
  Jediná výjimka je automatické použití návrhů, které pořadatel zapne po varování a s heslem (`McpProposalService.ProposeAsync` s `autoApply`):
  návrh se hned použije týmž `ApplyCoreAsync`, ledaže druh má `AutoApplicable = false` (platby, faktury, číslování, hromadný e-mail,
  nová akce, datum vystavení dokumentu, profil organizace, vlastní otázky a požadované dokumenty přihlášky), návrh nastavuje pole, které
  není text (`McpProposalField.IsAutoApplicable`; text podmínek akce, se kterými rodič souhlasí, se za text nepočítá), maže hodnotu, strážce textu v něm našel varování nebo se cíl od návrhu změnil; pak čeká
  a výsledek nástroje říká proč.
- **Strážce textu** (`McpInputGuard` → `McpOutboundTextGuard`, tři pohledy na text) odmítne rodné číslo, cizí účet nebo IBAN, odkaz mimo
  doménu instance (host `Frontend:BaseUrl`, zároveň host API), web pořadatele a `Mcp:TrustedLinkHosts` (výchozí prázdné), podepsaný
  odkaz aplikace (i na doméně instance) a skrytý znak; povolené účty a hosty jen z údajů pořadatele a instance.
- MCP dokument **neschválí** (jen zamítne), ani když ho přečte. Příloha z pošty se uloží k přihlášce jen od ověřeného odesílatele, jehož `From` je e-mail
  účtu rodiče.
- **Hromadné nástroje:** `dryRun` je výchozí `true`, provedení chce jednorázový `previewToken` z náhledu (`McpPreviewToken`, HMAC, 10 min,
  váže nástroj, uživatele, grant, argumenty a otisk náhledu; zabraný token je v paměti procesu, takže jednorázovost platí pro jednu
  instanci API, B-385); strop `Mcp:MaxBulkTargets`.
- **Změny po odeslání, doprava a předání:** `ChangeRequestTools`, `TransportTools`, `LogisticsTools` a `propose_transport_option` (`ProposalTools`, druhy `TransportOptionCreateProposalKind` a `TransportOptionUpdateProposalKind`) volají tytéž služby jako REST a role nástroje říká přesně, kdo ho smí volat. Pole žádosti o opravu s `birthNumber`, `healthInsurance` nebo `ValuesHidden` má `Masked` a žádné hodnoty (`ChangeRequestTools.IsMasked`; s přístupem ke všem údajům jen `ValuesHidden`: rodné číslo dá služba jen pořadateli v žádostech jedné přihlášky, dokud žádost čeká) a `review_change_request` žádost s maskovaným polem neschválí; `LogisticsTools.BuildUpdate` skládá požadavek z uloženého stavu, takže souhlas se samostatným odjezdem nenastaví a uložený posílá s verzí, kterou rodič četl; poznámka a důvod dřívějšího vyzvednutí jsou `McpSensitive` (bez přístupu jen `HasNote`, `HasReason`), telefon osoby k vyzvednutí jen s `detail=full` a admin je odmítnut službou i ke čtení (`ResourceAccess.ForApplicationHandover`).
- **PDF od Tabormatu jen přes podepsané odkazy** (`McpDocumentLinkService`, `GET api/mcp/links/{token}`): jen dokument vygenerovaný Tabormatem,
  10 min, omezený počet otevření, vázaný na dokument, uživatele a grant; při otevření se vše ověří znovu, každé selhání = stejné 404.

**Audit a logy.** `McpAuditEntry` zapíše každé volání zápisového nástroje (nástroj, cíl, výsledek, důvod `McpAuditReasons`), **nikdy
argument ani hodnotu**; uživatel ho čte přes `GET api/mcp/audit`. `McpCallLog` zapíše jen nástroj, grant, výsledek a trvání. Tokeny,
kódy, argumenty ani těla `/oauth/*` se nelogují nikdy; id žádosti a token odkazu rediguje `RequestPathRedaction` v cestě požadavku
i v OpenTelemetry a `RequestPathRedactionEnricher` v každé vlastnosti logu. `ModelContextProtocol` a `ControllerActionInvoker` mají v konfiguraci úroveň nad Debug.

**Testy, které hranice drží:** `McpCoverage` (každá operace REST kontraktu je nástroj, nebo výjimka s důvodem; nová operace test
shodí), `McpReadToolMatrixTests` a `McpWriteToolMatrixTests` (každý nástroj každou rolí proti dvěma pořadatelům: cizí = „nenalezeno“
a data beze změny, bez přístupu ke všem údajům žádné citlivé markery), `McpAllDataTests` (totéž se zapnutým přístupem: vlastník dostane, co
mu dá REST, cizí nic, log a audity bez hodnot, po vypnutí stejné odpovědi jako předtím), `McpToolCatalogTests` (seznamy podle rolí, typy
výstupů, seznam vlastností `McpSensitive`), registry `McpTextChannels`
a `McpWriteReach` (každý zápisový nástroj musí mít záznam) a `McpTextChannelSweepTests` (marker z argumentů ani z cizí pošty se nesmí
objevit u rodiče, jiné rodiny, veřejnosti ani v e-mailu mimo pořadatele a admina). Zbytkové kanály odvozených hodnot
(`docs/DECISIONS.md`) omezují rozpočty připojení, audit a krok člověka v aplikaci.

### 3.8 Hostování frontendu (`Hosting/`)
- API servíruje Blazor WebAssembly z `wwwroot` (jeden origin, frontend volá API na adresu stránky, `HostEnvironment.BaseAddress`; žádný `appsettings` frontendu).
  V Development dodá `wwwroot` projektu Frontend `UseStaticWebAssets`, v publishi cíl `PublishFrontendFiles` v `Tabormat.Api.csproj` publikuje
  frontend a jeho `wwwroot` (s `index.html` po zpracování SDK: importmapa, otisky souborů) vloží do publish výstupu API.
- **Stránka `index.html`** je větev pipeline (`MapWhen`), ne fallback endpoint: odpovídá na GET a HEAD cesty bez přípony mimo
  `FrontendHosting.ApiPathPrefixes` (`api`, `health`, `alive`, `mcp`, `oauth`, `.well-known`, `openapi`, `scalar`); stránku nedostane ani cesta, která se tak
  jen tváří (`//api/x`, `/api;x`, `/%61pi/x`, `/api%2Fx`: první segment se čte po dekódování procent a bez částí za `;`). Co větev nevezme, jde dál na router
  jako dřív: neznámá cesta pod předponou API je 404 (anonymní volající dostane 401 od `FallbackPolicy`, přihlášený 404, i při zápisu), chybějící soubor
  s příponou také. Endpoint by byl kandidátem každého požadavku: router by na nejpodrobnější úrovni logoval hodnoty cesty zamítnuté constraintem (id žádosti
  o souhlas) a fallback jen na GET by dal zápisu na neznámou cestu 405. Nová předpona API se přidá do `ApiPathPrefixes`, jinak ji `FrontendHostingTests`
  (každá namapovaná cesta začíná předponou) shodí.
- **CSP podle cesty:** API odpovědi mají přísnou CSP z `SecurityHeadersMiddleware`; soubory frontendu a stránka ji přepíšou CSP frontendu
  (`FrontendContentSecurityPolicy`: skripty jen `'self'` a `'wasm-unsafe-eval'` a hash importmapy, styly `'unsafe-inline'`, `connect-src 'self'`). Hash
  se počítá za běhu z `index.html`, který API servíruje (SHA-256 těla `<script type="importmap">`, CRLF jako LF), takže odpovídá `dotnet run` i
  publikovanému image. Chybí-li `index.html` nebo importmapa, API to zaloguje a CSP je bez hashe (prohlížeč importmapu zablokuje a aplikace se nespustí, selže bezpečně).
  Soubory `_framework` mají otisk v názvu a hlavičku cache nedostávají; všechno ostatní (`index.html`, `css/`, `js/`, fonty, ikony) má
  `Cache-Control: no-cache`, protože si jméno drží i v nové verzi a prohlížeč by jinak podle `Last-Modified` používal starý skript s novou aplikací.
  Verze 1.0.0 a 1.1.0 hlavičku neposílaly: první vydání, které po nich změní další takový soubor (`js/rich-text.js`, `js/*-boot.js`,
  font, ikonu), mu dá novou adresu (`?v=2`) jako `css/app.css` a `js/tabormat.js`.
- **Značka v `index.html`:** za `css/app.css` stojí `<link id="brand-css" href="api/system/branding.css">` (bloky `:root{…}` a `:root.dark{…}` přebijí
  tokeny `@theme` i `.dark`; bez značky prázdný) a manifest je `api/system/manifest.webmanifest`. Oba endpointy jsou `no-cache` s ETag, takže změna barvy
  platí při dalším načtení stránky; `<title>` je do startu „Načítání…“ a spinner bere `var(--color-primary)`.

### 3.9 REST API s přístupovým klíčem (`ApiKeys/`)
Cizí program volá **tytéž endpointy jako frontend** s klíčem pořadatele; druhá vrstva API není, role, vlastnictví i validace jsou stejný kód.
- **Přihlášení:** klíč `tbm_…` (256 bitů) v `Authorization: Bearer` nebo `X-Api-Key`, v DB jen SHA-256 (`ApiKey.KeyHash`). Schéma `ApiKey` vybírá podle předpony
  `ForwardDefaultSelector` schématu JWT, takže JWT i `McpBearer` fungují beze změny a `/mcp` klíč odmítne (401). Principal je pořadatel klíče s claimy klíče
  (id, rozsah, citlivé údaje). Dva různé klíče nebo klíč s JWT v jednom požadavku = 401.
- **`ApiKeyGuardMiddleware`** hned za autentizací: neplatný klíč 401 i na anonymním endpointu, limit klíče 429 s `Retry-After`, endpoint bez `[ApiKeyAllowed]` 403
  (default deny), zápis klíčem pro čtení 403, `[ApiKeySensitive]` bez citlivých údajů 403. Požadavku bez klíče se netýká.
- **`[ApiKeyAllowed(rozsah, "popis")]`** na akci ji klíči otevře a nese její český popis pro veřejný popis API. Zavřené zůstávají hesla a účty, zálohy, klíče, nastavení
  AI, OAuth, `/setup`, hesla k poště, výmaz rodiče, deploy hook, demo a operace jen pro rodiče; důvody drží `ApiKeyCoverage` v testech.
- **Citlivé údaje** bez zaškrtnutí u klíče: soubory, exporty, tisk přihlášky a PDF faktury jsou `[ApiKeySensitive]` (403). Vlastnosti DTO s `[SensitiveData]`
  (`When` = podle jiné vlastnosti, třeba otázka označená jako citlivá) vynechá `ApiKeyRedactionFilter` pro každý controller a jejich jména vypíše v `hiddenFields`
  objektu; rodná čísla v ostatních textech maskuje a neviditelné znaky odebere jako MCP (`McpText.Clean`), kromě čísel dokladů, účtů a adres URL. HTML e-mailu
  (`SafeHtml`) je citlivé celé, protože značka nebo entita rodné číslo rozdělí; u zprávy, která nic jiného nemá, dostane klíč její text (`ApiKeyMail`, ve schránce i v konverzacích). Výsledek, který filtr neumí přepsat, je
  500, ne nezakrytá odpověď. Historie změn se čte jako pro AI bez přístupu ke všem údajům a klíč nezruší otázce označení za citlivou.
- **Správa** (`api/api-keys`, jen JWT pořadatele): založení s heslem (limit `password-check`, e-mail `api_key_created`, audit instance), klíč je jen v té jedné odpovědi; nejvýš
  20 platných. Odvolání platí hned. Změna ani reset hesla klíč neruší, jejich odpověď nese počet platných klíčů (`WorkingApiKeys`) a stránka na ně upozorní; smazaný účet nebo jiná role ho odvolá natrvalo. Poslední použití se zapisuje nejvýš jednou za 5 minut.
  Odvolané a vypršené klíče smaže retence po 30 dnech. Log nese jen id klíče (`ApiKeyId`).
- **Popis API:** anonymní `GET /api/openapi.json` vydá soubor `contract/Tabormat.Api_rest.json` vložený do sestavení; web z něj při buildu dělá `/rest-api/openapi.json`.

## 4. Inventář controllerů
„V“: S = vlastnictví kontroluje služba, — = není potřeba. `Camp*` jsou oblasti pod akcí s třídní route `api/Camps`.

| Controller | Base route | Hlavní endpointy | Role | V |
|---|---|---|---|---|
| `Auth` | `api/auth` | `register`, `verify-email`, `resend-code`, `login`, `forgot-password`, `reset-password[/validate]`, `refresh`; `me`, `change-password`, `revoke` | anonym; poslední tři `[Authorize]` | — |
| `PasskeySignIn` | `api/auth/passkey` | `options` (volby `navigator.credentials.get` bez účtu), `complete` (odpověď klíče → relace); `[DemoBlocked]` | anonym | S |
| `GoogleSignIn` | `api/auth/google` | `start`, `complete` (lístek + vazba záložky); návrat od Googlu `GET api/auth/google/callback` je minimal API mimo OpenAPI (`GoogleSignInEndpoints`) | anonym | S |
| `Account` | `api/account` | `DELETE` (heslo, u účtu bez hesla čerstvé přihlášení; jen rodič), `GET sign-in-methods`, `POST password` (první heslo účtu bez hesla), `POST`/`DELETE external-logins/google` a `POST external-logins/google/complete` (propojení s Googlem), `POST passkeys/options`, `POST passkeys` a `DELETE passkeys/{id}` (přístupové klíče rodiče, seznam v `sign-in-methods`) | `[Authorize]` | S |
| `Camps` | `api/camps` | `GET /`, `{campId}`, `photo`, `privacy-policy` (anonym); `POST`, `PUT`/`DELETE`, `PATCH registration`, `registration-readiness`, `poster` | Organizer | S |
| `CampParticipants` | `…/{campId}/participants` | seznam, exporty, `bulk-status`, `bulk-email` (+ `recipients`, `preview`), `missing-documents-reminder` (`GET` náhled, `POST` odeslání) | Organizer | S |
| `CampCheckIn` | `…/{campId}/check-in` | nástupní kontrola, `pdf?mode=entry\|return` | Organizer (admin čte) | S |
| `CampApplications` | `…/{campId}/applications` | `POST` (založení přihlášky) | Parent | — |
| `CampRequiredDocuments`, `CampCustomFields`, `CampEmailTemplates`, `CampInvoices`, `CampParentInfo` | `…/{campId}/…` | definice přihlášky (i `document-settings`), šablony e-mailů, faktury a řada akce, informace pro rodiče | Organizer (čtení definic `[Authorize]`) | S |
| `Applications` | `api/applications` | čtení (rodič i pořadatel); kroky, nahrání (`issuedOn`), znovupoužití dokumentu (`documents/reusable`, `reusable-documents`, `…/reuse`), `submit`, `cancel`, smazání draftu (Parent); `status`, review dokumentu (`AcceptInvalid`), `issued-on`, `original`, faktury, `emails`, `print-form` (Organizer) | podle endpointu | S |
| `ApplicationFiles` | `api/applications/{id}/files` | „Další soubory“ (pořadatel i rodič) | podle endpointu | S |
| `Invoices` | `api/invoices` | `GET {id}`, `file`, `qr`; `send[-bulk]`, `payments`, `send-reminder`, `cancel`, `refund` | `[Authorize]` / Organizer | S |
| `Organizers` | `api/organizers` | profil, dashboard, akce, zásady OÚ, fakturace, logo, řada faktur, `home-page` (`GET`, `PUT` `[DemoBlocked]`: režim jedné akce a text bez akce, `IOrganizerHomePageService`), `mail-settings` (+ `smtp-test`, `signature`, `mailbox`) | Organizer (admin čte, `mailbox` ne) | S |
| `OrganizerOverviews`, `Readiness` | `api/organizers/{id}/…`, `…/readiness` | přehledy napříč akcemi; připravenost přihlášek | Organizer / podle endpointu | S |
| `Inbox`, `ReplySnippets` | `api/organizers/{id}/inbox`, `reply-snippets` | schránka (seznam, detail, `threads`, přiřazení, přílohy, `reply`, `reply-draft`, `bulk`); rychlé odpovědi | Organizer (schránka: admin 403) | S |
| `ApplicationMailThreads` | `api/applications/{id}/mail-threads` | pošta přihlášky po vláknech (odeslané e-maily, přiřazené zprávy a odpovědi na ně) | Organizer (admin 403) | S |
| `Waitlist` | `api` | `Camps/{campId}/waitlist`, `Applications/{id}/waitlist-offer[/accept\|/decline]` | Organizer / Parent | S |
| `ApplicationEdit`, `ApplicationChangeRequests` | `api/Applications/{id}`, `api/Camps/{id}`, `api/ChangeRequests` | `edit-state`, `change-log`, `parent-edit-deadline` (`GET`, `PUT`); žádosti o opravu: `change-requests` (podání, seznamy akce a pořadatele), `approve`, `reject`, `withdraw` | podle endpointu | S |
| `CampTransport`, `ApplicationLogistics` | `api/Camps/{campId}`, `api/Applications/{id}` | `transport-options` (CRUD), `transport-overview[/pdf]`; `logistics`, `early-pickup` (podání, zrušení, `confirm`) | podle endpointu (admin čte dopravu, předání ne) | S |
| `Parents` | `api/parents` | `GET me/applications` | Parent | S |
| `OrganizerParentErasure`, `OrganizerMailStatus`, `OrganizerConsentTexts` | `api/organizers/{id}` | `parent-erasure` (`POST`, e-mail rodiče); `mail-status` (`GET`, počty bez obsahu); `consent-texts` (`GET` `[Authorize]`, `PUT` tři texty souhlasů pořadatele) | Organizer (vlastník; admin čte, zápis 403) | — |
| `OAuthRequests`, `McpGrants`, `McpAudit`, `McpProposals` | `api/oauth/requests`, `api/mcp/…` | souhlas, připojené aplikace, akce AI, návrhy (`apply`, `DELETE`) | `[Authorize]` | S |
| `McpSettings` | `api/mcp/settings` | `GET`, `PUT`, `PUT tools` (nastavení AI asistenta instance, sdílené pořadateli) | Organizer (admin 403) | — |
| `SignInSettings` | `api/instance/sign-in` | `GET`, `PUT` (Client ID a secret OAuth klienta Google, secret se nevrací), `DELETE` (vypnutí); zápis `[DemoBlocked]` | Organizer (admin 403) | — |
| `ApiKeys` | `api/api-keys` | `GET` seznam, `POST` založení (heslo; `[DemoBlocked]`), `DELETE {keyId}` odvolání (§3.9) | Organizer (admin 403) | S |
| `RestApiDocument` | `api/openapi.json` | veřejný popis REST API (mimo OpenAPI aplikace) | anonym | — |
| `McpLinks` | `api/mcp/links` | `GET {token}` (mimo OpenAPI) | anonym | — |
| `DemoEmails` | `api/demo/emails` | `GET` (stránkovaný seznam), `GET {id}` (detail se sanitizovaným HTML): pošta, kterou demo zachytilo; mimo demo 404 | `[Authorize]` (pořadatel poštu své organizace, ukázková i systémovou, ostatní jen e-maily na svou adresu) | S |
| `DemoOrganizers` | `api/demo/organizers` | `POST` založí zkušební organizaci návštěvníka (název, zkratka, barva) a vrátí přihlášení a údaje k návratu; mimo demo 404, plná ukázka 409, zaneprázdněná 503 | anonym, limit `demo-organizers` | — |
| `Backups` | `api/backups` | `GET` přehled stránky Zálohy; `POST download-link` (heslo, limit `password-check`) vydá jednorázový odkaz; `GET download/{token}` (mimo OpenAPI, limit `mcp-link`) streamuje ZIP nebo dump před aktualizací; celý controller `[DemoBlocked]` | Organizer (admin 403) / odkaz anonym | — |
| `Legal` | `api/legal` | `GET privacy-policy`: zásady, které uložila organizace instance (nejstarší pořadatel s nesmazaným účtem); bez nich 404 „nezveřejnila“, bez organizace 404 „není nastavená“ (`InstancePrivacyPolicy`) | anonym | — |
| `Updates` | `api/system/update` | `GET` stav aktualizace (`UpdateStatusResponse`: kontrola zapnutá, verze, nejnovější verze z poslední kontroly, cíl nasazení, je deploy hook); `POST deploy-hook` spustí deploy hook Renderu (`[DemoBlocked]`, admin 403, bez hooku 409, jednou za 10 min, jinak 429, odmítnutí Renderu 502) | Organizer (admin jen čte) | — |
| `HealthInsuranceCompanies`, `System`, `InstanceFeatures` | …, `api/system` | pojišťovny, `version` (`{version, gitSha}` z `IAppVersion`), `instance` (veřejné údaje instance pro titulky, patičku a značku: název, zkratka, logo a barva jediné organizace z `IBrandingService`, jinak `null`; v demu ukázkové organizace, účtu zkušební organizace té jeho), `catalog` (typy akcí katalogu a `singleEvent` z `ISingleEventHomeService`: karta jedné akce nebo text pořadatele a web organizace, jen s jedinou organizací a zapnutým režimem, jinak `null`; pravidlo výběru akce v DECISIONS), `features` (nabízí instance MCP, čte AI všechny údaje `aiReadsAllData`, na demu ukázkové účty) | anonym / `[Authorize]` | — |
| `Branding` | `api/system` | `branding.css` (proměnné barev značky z `BrandPalette`, bez značky prázdné) a `manifest.webmanifest` (jméno organizace, jinak Tabormat); obojí `no-cache` s ETag, mimo OpenAPI (načítá je prohlížeč z `index.html`, ne klient SPA) | anonym | — |

Mimo controllery: `GET /health` (PostgreSQL; žádný broker a SMTP, nedostupná pošta e-maily jen zdrží) a `GET /alive`, anonymní; protokol OAuth a `/mcp` (§3.7).

## 5. Data
### 5.1 DbContexty a migrace
- `TabormatDbContext` (`Infrastructure/Data`, `ConnectionStrings:tabormatdb`): `SaveChanges*` převede každý `DateTime` na `Kind=Utc`
  a odvolá MCP granty uživatele se změněným heslem nebo rolí. Entita `Application` koliduje s namespace → alias
  `using CampApplication = Tabormat.Domain.Entities.Application;`.
- Migrace v `Infrastructure/Migrations`: historie začíná jednou `Initial` (starší řetězec migrací je do ní sloučený). Schéma, které model
  nevyjádří, je v `Initial.Sql.cs`: unikátní index `IX_Users_EmailNormalized` nad `lower(btrim("Email"))`. Databázi ze starého
  řetězce aplikace nepovýší: `Migrate()` nad ní skončí chybou na existujících tabulkách (42P07) a nic nezmění; lokální volume
  AppHostu `tabormat-postgres-data` ze starého řetězce se proto smaže (`docker rm -f tabormat-postgres`, `docker volume rm
  tabormat-postgres-data`). Aplikovaná migrace se nemění; rušící (drop, rename) jen s rozhodnutím v `docs/DECISIONS.md` a zálohou;
  datové úpravy přes `migrationBuilder.Sql` s testem. Gate hlídá `has-pending-model-changes` kontextu. Seed `HasData`: systémové
  šablony e-mailů a pojišťovny. Hlavička obou layoutů šablon je `{{organizerName}}`; účtovým
  a systémovým e-mailům bez pořadatele ji `EmailTemplateRendererService` doplní ze značky (`IBrandingService`: jediná organizace,
  jinak „Tabormat“), u účtových e-mailů i v předmětu a `<title>`.
- Souběh řeší PostgreSQL-specifický kód bez větví pro testy (ověřují ho integrační testy; EF InMemory ho nespouští): `xmin` jako
  `Version`, `SELECT … FOR UPDATE` akce (odeslání přihlášky, nabídka místa), `pg_advisory_xact_lock` prvního nastavení, podmíněné
  `ExecuteUpdate`, `INSERT … ON CONFLICT`, `FOR UPDATE SKIP LOCKED` u front. Stavy a role jsou enumy v `Shared/Enums`.

### 5.2 Entity a vazby
| Oblast | Entity | Účel a klíčové vazby |
|---|---|---|
| Účty | `User` | unikátní e-mail, BCrypt hash, `HasPassword` (false = účet založený přes Google s nepoužitelným náhodným hashem; výchozí true), `SecurityStamp`, `Role`, `EmailVerifiedAt` (null = nepřihlásí se), `DeletedAt` (anonymizovaný) |
| | `ExternalLogin`, `ExternalSignInRequest` | propojení účtu s Googlem (`Provider` + `Subject` = `sub` z ID tokenu, unikátní; nejvýš jedno na účet a poskytovatele; kaskáda s User) a rozpracované přihlášení přes Google (hash `state`, hash vazby na prohlížeč, PKCE verifier a nonce do návratu od Googlu, výsledek s `sub` a security stampem účtu, hash jednorázového ticketu; platí 10 minut, ticket 2 minuty) |
| | `PasskeyCredential`, `PasskeyChallenge` | přístupový klíč rodiče (`CredentialId` bytea unikátní napříč instancí, veřejný klíč COSE, čítač podpisů, název, transporty, příznaky zálohy, AAGUID, přidání a poslední použití; kaskáda s User) a rozpracovaný obřad WebAuthn (hash id žádosti, druh registrace/přihlášení, u registrace účet a jeho security stamp, volby v JSON, platí 5 minut, spotřebuje se jednou) |
| | `InstanceSignInSettings` | přihlášení rodičů instance: jeden řádek (`Id = 1`), Client ID a šifrotext Client secretu OAuth klienta Google (`ISecretProtector`, klíč `MailSecrets:Key`); obě hodnoty = zapnuto |
| | `RefreshToken`, `PasswordResetToken`, `EmailVerificationCode`, `PasswordResetRequest`, `Login*Throttle`, `LoginResetGrant` | v DB jen hashe; čítače `LoginLockout` |
| Pořadatel | `Organizer` | 1:1 User; kontakt, logo, barva organizace `BrandColor` (`#RRGGBB` velkými písmeny, barva značky instance), plátce DPH, šablona řady faktur, úvodní stránka: `SingleEventMode` (výchozí vypnutý) a `NoEventText` (nejvýš 2 000 znaků, null = výchozí věta) |
| | `OrganizerMember`, `TeamInvitation` | členství v jedné organizaci, úroveň přístupu a jednorázová pozvánka; vlastnictví určuje dál `Organizer.UserId` |
| Rodina | `ParentProfile`, `ChildProfile`, `ChildProfileLink` | soukromé údaje rodiče, předvolby doručení, základní údaje dětí a výslovná vazba na přihlášku; `ChildInfo` je samostatná kopie. `Application.DraftProfileId` chrání zápis do konceptu a vyžaduje kontrolu i po smazání profilu. Při odeslání se vynuluje. Zápis dítěte a změny souborů konceptu mění i verzi přihlášky (`xmin`), ke které se váže potvrzení souborů při výběru profilu. Výmaz účtu odstraní profily i vazby |
| Pořadatel | `OrganizerBillingInfo` | IČO, DIČ, adresa, účet; zdroj jen pro **nové** doklady, vystavený doklad nese vlastní kopii |
| | `OrganizerPrivacyPolicy`, `OrganizerPrivacyPolicyRevision` | zásady OÚ s neměnnými verzemi (souhlas rodiče drží číslo verze) |
| | `OrganizerConsentTexts`, `OrganizerConsentRevision` | Vestavěné texty souhlasů a knihovna neměnných revizí vlastních souhlasů pořadatele |
| | `OrganizerMailSettings`, `OrganizerMailbox`, `OrganizerMailboxSeenUid` | odesílání a odpovědi, podpis, upozornění, volba upozornění na změny přihlášek (`ChangeNotification`); vlastní IMAP/POP3 schránka (kurzor, zámek kola); hesla jen šifrotext |
| | `OrganizerReplySnippet` | rychlé odpovědi s proměnnými |
| Akce | `Camp` | N:1 Organizer; termín, kapacita, cena, plán registrace, `FieldSettings` (jsonb klíč → režim pole přihlášky jako text, null = výchozí) a `RequireBirthNumber` (= režim „povinné“ rodného čísla), řada faktur, `ParentInfoHtml`, čekací listina, `ParentEditDeadline`, `DeletedAt` |
| | `CampPhoto`, `CampParentInfoAttachment` | veřejné fotky s pořadím (`Camp.PhotoPath` zůstává titulní), veřejný plakát v `Camp.CustomPosterPath`; přílohy pokynů se čtou jen po ověření vztahu k akci |
| | `CampRequiredDocument`, `CustomField` (`IsSensitive`, `EditableAfterSubmit`), `CustomFieldOption`, `CampEmailTemplate` | konfigurace přihlášky a e-mailů |
| | `CampTransportOption` | možnost dopravy akce: N:1 Camp (kaskáda), `Direction` (tam, zpět; po vzniku se nemění), název, místo, hodina; nejvýš 30 na akci |
| Přihláška | `Application` | N:1 Camp a rodič; `Status`, `SubmittedAt` (null = draft), zamítnutí a doplnění, `RejectedFromWaitlist`, `Version` |
| | `ChildInfo`, `PrimaryGuardian`, `SecondaryGuardian`, `ApplicationConsents` | 1:1; řádek zástupce nemusí být a datum narození i vztah mohou chybět (podle `FieldSettings`); souhlasy uchovávají odpovědi a historii s verzemi a zněním |
| | `ApplicationDocument`, `CustomFieldValue`, `ApplicationEmailLog`, `ApplicationFile`, `WaitlistOffer` | dokumenty, odpovědi, odeslané e-maily (text `BodyText`, názvy příloh, `ThreadKey`, `EmailMessageId`, `DeliveryStatus`, `MailTarget` a u kontaktní adresy otisk vázaný na zprávu), „Další soubory“, nabídka místa (nejvýš jedna otevřená) |
| | `ApplicationChangeLog`, `ApplicationChangeRequest` | historie změn odeslané přihlášky (aktér, čas, pole, staré a nové hodnoty, u citlivých polí bez hodnot, `NotifiedAt` = upozornění čeká) a žádost rodiče o opravu jádra dítěte (`Status`, nejvýš jedna čekající; rodné číslo jen na čekajícím řádku, rozhodnutí ho vymaže) |
| | `ApplicationLogistics`, `AuthorizedPickupPerson` | 1:1 doprava a předání: volba tam a zpět (`NoAction` na `CampTransportOption`, aby smazání akce neselhalo na dvou cestách kaskády) nebo vlastní doprava, poznámka, dřívější vyzvednutí a souhlas se samostatným odjezdem s verzí a zněním textu pořadatele; nejvýš 6 osob k vyzvednutí (osobní údaje dospělých, čte je jen pořadatel akce a rodič) |
| Fakturace | `Invoice`, `Payment`, `InvoiceNumberCounter` | faktura (číslo unikátní u pořadatele, VS, `PaidAmount`, kopie dodavatele, `Version`); platby a vrácení; atomické čítače řad |
| Instance | `EmailTemplate`, `EmailSendLog` | systémové šablony; log hromadných e-mailů |
| | `InstanceAuditEntry` | audit instance (`IInstanceAuditService`): akce (`InstanceAuditActions`: odkaz na zálohu, stažení, přerušení, špatné heslo, spuštění aktualizace, zapnutí a vypnutí automatického použití návrhů AI a špatné heslo u něj, zapnutí a vypnutí přístupu AI ke všem údajům, založení a odvolání klíče API a špatné heslo u něj, uložení a vypnutí přihlášení přes Google), uživatel (`SetNull`; stránka Zálohy ukáže jeho e-mail, smazaný nebo anonymizovaný účet jako „smazaný účet“), krátký popis bez dat, síť klienta; drží se 365 dní |
| REST API | `ApiKey` | N:1 User (kaskáda): název, otisk, `Access`, `SensitiveData`, `ExpiresAt`, `LastUsedAt`, `RevokedAt` (§3.9) |
| AI přístup | `OAuthClient`, `OAuthAuthorizationRequest`, `McpGrant`, `McpToken`, `McpDocumentLink` | §3.7; grant drží `Role` a `SecurityStamp` z doby souhlasu, tokeny a odkazy jen hash |
| | `McpAuditEntry`, `McpProposal` | audit bez argumentů; neměnné návrhy s `TargetFingerprint` (strop čekajících na uživatele), `AppliedAutomatically` |
| | `InstanceAiSettings`, `McpToolSettings` | nastavení AI asistenta instance: jeden řádek (`Id = 1`, hlavní vypínač, automatické použití návrhů, kdo a kdy ho změnil, přístup AI ke všem údajům `AllowSensitiveData`) a stav nástrojů podle jména (chybějící = zapnutý) |
| Pošta | `InboundMessage` | fronta stažené pošty: raw `.eml`, zdroj (IMAP, POP3), stav, pokusy; patří jednomu pořadateli |
| | `InboundEmail`, `InboundEmailAttachment`, `InboundEmailReply`, `InboxReplyDraft` | zpracovaná zpráva (hlavičky vlákna a `ThreadKey`, přiřazení, ověření odesílatele, `Preview`); přílohy jen metadata; odpovědi; koncept od AI |
| Outbox | `EmailOutboxMessage`, `EmailOutboxAttachmentSet` | zprávy k publikaci (pokusy, `DeadAt`); sada příloh sdílená zprávami jednoho požadavku |
| Demo | `DemoEmail` | kopie e-mailu, který demo zachytilo místo odeslání (`MessageId`, `OrganizerId` bez FK (i u systémového upozornění pořadateli), příjemci a `RecipientsNormalized` `;adresa;` pro hledání celé adresy, předmět, HTML jak vzniklo, text, jen názvy příloh); mimo demo prázdná |

### 5.3 Soft delete a anonymizace
`Camp.DeletedAt` (akce s odeslanými přihláškami → 409). Globální query filtr není: `CampRepository` filtruje `DeletedAt == null` ručně
a nový dotaz na akce ho musí přidat. Smazaný účet se anonymizuje na místě (`deleted-{id}@deleted.tabormat.invalid`); na `.invalid`
outbox nic nezařadí. Jinde jen `IsActive` (`HealthInsuranceCompany`, `CampEmailTemplate`, `CustomFieldOption`),
jinak fyzické mazání s kaskádami.

### 5.4 Soubory
`IFileStorageService` → `LocalFileStorageService`: kořen `FileStorage:BasePath` (v kontejneru `/app/uploads`), podadresáře `logos/`,
`photos/`, `posters/`, `parent-info/`, `documents/`, `invoices/`, `custom-fields/`, `application-files/`, `mail/raw/{rok}/{měsíc}/`; v DB relativní cesta. Typ
souboru ověřuje server z přípony **a signatury obsahu**, `Content-Type` klienta se nevěří. Logo a fotka projdou `UploadedImage`
(SkiaSharp: mez rozměrů před alokací, zmenšení, orientace z EXIF, nové zakódování bez metadat). Soubory vydává jen API (`…/logo`,
`…/photo`, stahované soubory jako `attachment` + `nosniff`); mazání souborů běží až po commitu.

**Zálohy** (`Infrastructure/Backups`, `AddBackups()`): `pg_dump`/`pg_restore` jako podprocesy (`ProcessPostgresClientTools`, argumenty
`PostgresToolCommands` po jednom, heslo jen v `PGPASSWORD`, TLS režim Npgsql jako `PGSSLMODE`, locale `C`; do logu jde jen kód a řádky
nástroje (`pg_dump: `, `pg_restore: ` a jméno souboru z `Backups__PgDumpPath`/`__PgRestorePath`, např. `pg_dump17: `, jen prosté jméno s malým písmenem; řádky serveru v jakémkoli jazyce a jiných programů ne), každý useknutý na první uvozovce (i typografické), po prvním řádku se závažností serveru (`: ERROR:  `, `: CHYBA:  `) z dalších jen nástroj a úroveň (`pg_restore: warning: …`), nejvýš 2 kB). `BackupArchiveWriter` (`IBackupArchiveWriter`, jedna záloha naráz) zapíše ZIP
formátu `tabormat-backup` v1 jen asynchronními zápisy (proud odpovědi Kestrelu): `database.dump` bez komprese, `uploads/**` bez odkazů a bez
souborů datové složky, `secrets.json` s účinnými klíči (`IInstanceSecrets`, zdroj z `InstanceSecrets.Apply`) a `manifest.json` na konec.
`BackupArchiveReader` pustí jen položky formátu (jednou, bez `..`, absolutních cest, `\` a `:`, nejvýš 500 000). `PreMigrationBackup`
(`IPreMigrationBackups`) dumpuje před migracemi a drží retenci; `BackupRestorer` obnovu (§9 Zálohy a obnova); `NpgsqlBackupDatabase` se ptá
databáze (verze, poslední migrace, velikost, stav cíle obnovy) a vyprazdňuje ji. Cesty `BackupPaths`: `<DataPath>/backups`, kořen uploadů.
Stažení (`AddBackupDownloads()`): `BackupService` (`IBackupService`) ověří heslo přes `IPasswordConfirmationService` a vydá odkaz
`/api/backups/download/tmatb_…` z `BackupDownloadTokenStore` (singleton v paměti: jen hash, 5 minut, jednou, nejvýš 3 živé na uživatele,
po restartu neplatí); `BackupsController` pak zapíše ZIP nebo dump přímo do odpovědi (hlavičky `attachment`, `no-store` až s prvními bajty,
aby chyba nebyla uloženým souborem) a dokončení či přerušení zapíše do auditu instance. `RequestPathRedaction` token v logu skryje.

## 6. Hlavní toky
### 6.1 Registrace a přihlášení
1. `Pages/Auth/Register.razor` → `AuthEffects` → `register` (§3.1) → `Components/Special/EmailVerificationForm` (i v průvodci, po 403
   na přihlášení a na `Pages/Auth/VerifyEmail.razor` z odkazu) → `verify-email` → přihlášení jako login.
2. `Login.razor` (`returnUrl` jen přes `SafeReturnUrl`) → `TabormatAuthStateProvider.LoginAsync` (tokeny do localStorage).
3. Každý 401 s tokenem jde přes `RefreshTokenService` (jedna sdílená obnova, požadavek se jednou zopakuje). Relaci ukončí jen
   odmítnutí refresh tokenu serverem; síťová chyba, 5xx a 429 tokeny ponechají. `AuthSessionSync` pak vyčistí stav.

### 6.2 Akce a otevření registrace
`CampService`: začátek v budoucnosti, plán registrace podle `Shared/RegistrationScheduleRules` (čte ho i průvodce). Otevření
(`PATCH …/registration` i plánované) projde `RegistrationOpeningGuard`: jen vyplněné zásady OÚ (`RegistrationCondition.PrivacyPolicy`).
`…/registration-readiness` vrací tutéž podmínku ke čtení a nic nemění.

### 6.3 Přihláška rodiče
1. Katalog a detail akce (anonymně) → průvodce `Pages/Parent/ApplicationWizard.razor` (§7) → `POST …/applications` = draft (`New`,
   `SubmittedAt = null`, kapacitu nedrží). Průvodce pokračuje v neodeslaném draftu; „Začít znovu“ ho smaže i se soubory.
2. Kroky `PUT …/child` (`BirthNumberValidator`, `BirthNumberPolicy`), `guardians`, `consents` (verze zásad, snímek podmínek),
   `custom-fields`, nahrání souborů. Zápis jen vlastník a podle `ParentEditWindow` (krok 5). Která vestavěná pole akce chce, řekne
   `camp.FieldModes()` (`EventFieldModes`; `ApplicationFieldModes` ze `Shared`: uložené nastavení přes výchozí z `ApplicationFieldCatalog`, skrytá sekce skryje
   svá pole); služby zápisů skryté pole ignorují a povinné vynucují přes `ApplicationFieldRules`. Odpovědi akce nesou `fieldSettings` se všemi
   klíči, klient z nich složí totéž přes `ApplicationFieldModes.FromResponse`. Nové pole = klíč v katalogu, pravidlo a text v `ApplicationFieldRules`
   a řádek v `ApplicationFieldEnforcementTests`.
3. `submit` → `ApplicationLifecycleService`: povinná data (`IApplicationSubmissionValidator`, seznam chybějících polí `RequiredApplicationFields` sdílí s checklistem MCP), kapacita pod zámkem akce
   (`ExecuteWithCampLockAsync`; místo drží odeslané `New|PendingCompletion|Approved` a živé nabídky). Plná akce s čekací listinou →
   `Waitlisted`; nový zájemce nepředběhne náhradníky (`WaitlistRules`). Znovuodeslání z `PendingCompletion` vrátí přihlášku do `New`.
4. Doplnění: průvodce `?completion={id}` pracuje nad odeslanou přihláškou; odeslaný dokument jde nahradit jen po zamítnutí.
5. Změny po odeslání: `ParentEditWindow.ModeOf` je jediné místo, které se služby zápisů rodiče (`GuardianService`, `ChildInfoService`, `ConsentsService`, `CustomFieldValueService`, doprava a předání) ptají: `Full` (koncept, `PendingCompletion`), `AfterSubmit` (odeslaná `New` či `Approved` do `Camp.ParentEditDeadline`, pražský den včetně) a `Closed`. V `AfterSubmit` jdou jen kontakty zástupců, odpovědi s `EditableAfterSubmit` (ne souborové) a doprava; jádro dítěte odmítne `ChildInfoService` větou `CoreByRequestError`. Každou takovou změnu rodiče, změnu dopravy pořadatelem a schválenou opravu zapíše `IApplicationChangeLogService.RecordAsync` před uložením a u změny rodiče `NotifyAsync` po něm (upozornění pořadatele podle `ChangeNotification`). `ApplicationEditController`: `edit-state`, `change-log`, `parent-edit-deadline`.
   Žádosti o opravu jádra (`ApplicationChangeRequestService`): podání, vzetí zpět, schválení a zamítnutí pořadatelem; schválení zapíše hodnoty do `ChildInfo` a do historie (aktér `Correction`, bez upozornění) a rodiči pošle `IParentNoticeMailer` e-mail pevného textu (identita pořadatele, podpis, záznam v `ApplicationEmailLog`; selhání fronty rozhodnutí nevrací). `DashboardResponse.PendingChangeRequests` počítá čekající žádosti; stránka `Organizer/PendingChangeRequestList` je nad `OverviewListPage` jako ostatní přehledy.
6. Doprava a předání: `CampTransportService` vede možnosti akce, `ApplicationLogisticsService` volbu, poznámku, osoby k vyzvednutí, souhlas a dřívější vyzvednutí. Přístup řeší `ResourceAccess.ForApplicationHandover` (admin odmítnut i ke čtení), pořadatel zapisuje jen volbu dopravy, poznámka a osoby jdou do historie bez hodnot (`HideValues`) a potvrzení dřívějšího vyzvednutí pošle rodiči `IParentNoticeMailer` (`early_pickup_confirmed`, bez důvodu). Souhlas nese verzi textu pořadatele (`OrganizerConsentTexts.SelfDepartureVersion`) a ukládá si jeho znění; jinou verzi server odmítne 409, bez textu pořadatele 400. Vizard má krok `ApplicationWizardSteps.Logistics` jen u akce s `CampDetailResponse.HasTransportOptions`; stejnou kartu (`ApplicationLogisticsCard`) má záložka Změny.

### 6.4 Správa přihlášek pořadatelem
- Pořadatel čte jen odeslané přihlášky (`ParticipantQueryService`); přehledy napříč akcemi `OrganizerOverviewService` (stejné řádky
  jako dlaždice dashboardu).
- Změna stavu (`UpdateApplicationStatusAsync`): matice `Shared/ApplicationStatusTransitions`, e-mail a `ApplicationEmailLog`, souběh 409;
  zrušení přihlášky pořadatelem a vystavení faktury drží do konce transakce stejný řádkový zámek přihlášky (`FOR NO KEY UPDATE`, u dávky v pořadí ID), který neblokuje kontrolu cizího klíče při zápisu platby.
  Majitel při zrušení stornuje faktury bez platby, vedoucímu se takové zrušení nepovolí. Náhradníka jde jen zamítnout nebo zrušit.
- Čekací listina (`WaitlistService`): pořadí se počítá (`WaitlistRules.Positions`), nic se nepřečísluje. Nabídka pod zámkem akce založí
  `WaitlistOffer`, přijetí převede přihlášku na `New`. Volné místo = kapacita − aktivní přihlášky − živé nabídky.
- „Další soubory“ (`IApplicationFileService`): z e-mailu, od pořadatele i rodiče; poznámku vidí jen pořadatel.
- Hromadný e-mail (`BulkEmailService`): tělo čistí `EmailHtml.Sanitize`, vykresluje se pro každého příjemce (§6.6), náhled běží týmž kódem.
- Dokumenty: platnost `DocumentValidityRules` (čistá funkce, při čtení), znovupoužití `DocumentReuseRules` + `ApplicationDocumentService.ReuseDocumentAsync`
  (kopie souboru stejnou cestou jako nahrání, `ReusedFromDocumentId`), potvrzení `document_received` v transakci s dokumentem, originál `SetOriginalAsync`.
- Nástupní kontrola (`CampCheckInService`): pevný počet dotazů na akci, přídavné sloupce přes `ICheckInColumnSource`, tisk `IPdfGeneratorService.GenerateCheckInPdf`.
- Urgence chybějícího dokumentu (`BulkEmailService.MissingDocuments.cs`): sdílí seskupení, frontu a log hromadného e-mailu, příjemce bere z `IApplicationReadinessService`.
- Připravenost: `ApplicationReadinessCalculator` (čistá funkce) + `ApplicationReadinessService` (celá akce bez N+1) = jedno pravidlo pro
  rodiče, pořadatele, e-mail (`{{missingItems}}`) i AI. Položka `TransportMissing` bere volbu dopravy přes `TransportReadiness` (možnosti akce a řádek dopravy).
- Doprava pro pořadatele: `ParticipantTransport` (interní, jediné místo, které z řádku dopravy a možností skládá text, klíč a „nevybráno“) krmí `ParticipantQueryService` (sloupec a filtr), `ParticipantExportService`, `ApplicationReadinessCalculator` a `TransportOverviewService` (`GET api/Camps/{campId}/transport-overview` a `…/pdf`, `IPdfGeneratorService.GenerateTransportOverviewPdf`); žádný z nich nečte poznámku, osoby ani souhlas.

### 6.5 Fakturace rodičům
1. Vystavení (`InvoiceIssuingService`): akce není zdarma (`FreeEventInvoices`), přihláška `Approved`, fakturační údaje s IČO (jinak
   422), nejvýš jedna nestornovaná faktura.
2. Číslo a VS jen z `InvoiceNumberAllocator` (řada akce nebo pořadatele, čítač `UPDATE … RETURNING`, souběh chytí unikátní index).
   PDF (`QuestPdfGeneratorService`, SPD QR) vzniká jednou a nepřegenerovává se; faktura nese kopii dodavatele (`BillingSnapshot`)
   a všichni čtou ji. Data jsou pražská kalendářní data (`PragueTime`); DPH jen u plátce. Alternativa: nahrané PDF.
3. Odeslání (`InvoiceDeliveryService`) → `Sent`. Platby a vrácení (`InvoicePaymentService`, pravidla jen v `InvoicePaymentState`):
   částečné platby, souběh hlídá `xmin`. Storno jen bez platby. Upomínka jen ručně; `Overdue` nastavuje služba na pozadí.

### 6.6 E-maily
1. **Vykreslení:** `IEmailTemplateRenderer.RenderAsync(code, campId, vars)` — systémová šablona přebitá šablonou akce, jinak fallback
   z kódu. Proměnné se v HTML escapují, HTML pořadatele čistí allow-list `EmailHtml.Sanitize`, předmět je jeden řádek prostého textu.
   Hodnoty do HTML jen přes renderer nebo `EmailHtml.Encode`, prostý text `EmailHtml.TextToHtml`. Odpovědi a hromadné e-maily mají
   vlastní sadu proměnných (`ReplyVariables`, `ReplyVariableValues`; sourozenci jednoho rodiče = jeden e-mail). Podpis
   (`IEmailSignatureService`) se čistí při uložení i složení; systémové a účtové e-maily se nepodepisují.
2. **Odeslání = outbox:** `IEmailQueueService.PublishEmailAsync` se volá uvnitř `IUnitOfWork.ExecuteInTransactionAsync` spolu se
   změnou dat a výsledek `false` (bez příjemce, `.invalid`) se nikdy neignoruje. Dispatcher dostane signál až po commitu a odesílá
   zprávy po jedné podle priority (reset hesla první): zabere ji leasem (`FOR UPDATE SKIP LOCKED` jen na dobu zabrání, `LeaseUntil` a
   `LeaseToken` řádku), odešle ji přes SMTP (§8) a řádek podle leasu smaže; při selhání odloží další pokus (2^n s, strop 300 s)
   a po `MaxAttempts` nastaví `DeadAt`. Chyba jedné zprávy dávku nezastaví. Dva dispatchery (dvě instance API při nasazení)
   nikdy neodešlou tutéž zprávu naráz; dispatcher, který zhasl při zpracování, nechá lease vypršet a zpráva odejde znovu
   (doručení aspoň jednou). Zastavení API před předáním odesílateli lease pustí; neočekávaná chyba při čtení nebo volbě trasy je selhání jen té zprávy (pokus, odklad, `DeadAt`), dávka jde dál.
3. **Odesílatel:** `IOrganizerMailIdentityService` je jediný zdroj Reply-To, jména odesílatele a `OrganizerId` e-mailů pořadatele rodičům
   (hlídá `OrganizerMailIdentityUsageTests`): Reply-To je kontaktní e-mail organizace, při `MailReplyMode.OwnMailbox` adresa odesílatele
   vlastního SMTP. From určí cesta (§8): vlastní server pořadatele jeho adresu, SMTP instance `Smtp:FromEmail`.
4. **Vlastní SMTP pořadatele:** heslo jen jako šifrotext (`ISecretProtector`, klíč `MailSecrets:Key`), nikdy se nevrací. Host a port
   projdou `IExternalMailHostPolicy` při uložení, testu i každém spojení (veřejné adresy, ověřená IP, povinné TLS); použije se jen
   ověřené nastavení. Server se vybírá až při odeslání (`MailRouteResolver`), zpráva v outboxu nese jen `OrganizerId`, nikdy heslo.
   Selhání serveru pořadatele = další pokus téhož serveru po odkladu a jistič na 15 min, **žádná záloha jinou cestou**. E-mail bez
   použitelné cesty se neztratí a čeká na nastavení pošty (§8). **Text cizího serveru se nikdy neloguje ani neukládá**, jen kategorie.
   Výsledek zpracuje `IEmailEventProcessor` ve stejném procesu a zapíše ho do `ApplicationEmailLog.DeliveryStatus`.
5. **Vlastní schránka** (jediný příjem pošty) (`Infrastructure/MailboxPolling/`): IMAP nebo POP3 **jen pro čtení** (`ReadOnly`, `BODY.PEEK`, žádné `DELE`),
   stahuje se jen pošta po zapnutí. Kolo drží zámek `LeaseUntil`, který je zároveň plotem jeho zápisů; zpráva a kurzor jsou jedna
   transakce; velikost se hlídá při přenosu. Selhání se třídí podle typu výjimky (`MailboxFailureClassifier`), po sérii se stahování
   vypne a pořadatel dostane e-mail.
6. **Zpracování** (`InboundMailProcessor`): po jedné zprávě, rozbor MimeKitem s mezemi (`MailProcessing`), smyčky
   a vlastní automatické zprávy se zahodí, deduplikace (SHA-256; `Message-ID` jen u dvou ověřených kopií téhož odesílatele), ověření
   odesílatele, přiřazení `InboundMailRouter` (jen vlákno `In-Reply-To`/`References` na e-mail aplikace včetně odpovědi ze schránky, vždy v rámci
   pořadatele), `ThreadKey` podle `MailThreadResolver` (starší poštu doplnila migrace `MailThreads` stejným pravidlem v SQL, `MailThreadBackfill`), jedna transakce
   `InboundEmail` + metadata příloh; bajty příloh se čtou vždy znovu z raw souboru. Pak upozornění pořadateli (nejvýš za 30 min).
7. **Ověření odesílatele** (`ISenderVerifier` → `SenderVerifier`: SPF, DKIM, DMARC; výpadek DNS = `Unknown`) je **jen varování pro
   pořadatele, nikdy podmínka přijetí zprávy**.
8. **Schránka** (`IInboxService`): každý dotaz je omezený `OrganizerId` vlastníka; admin dostane 403 dřív, než se cokoli přečte.
   Počty bez obsahu ukazuje pořadateli Nastavení pošty (`IOrganizerMailStatusService`). HTML zprávy jen přes `EmailHtml.SanitizeInbound` a ve frontendu jen v `iframe
   sandbox=""`. Uložení přílohy k přihlášce rozhoduje obsah, ne odesílatel. Odpověď (`IInboxReplyService`) jde outboxem s vláknem.
   **Vlákna** (`IMailThreadService`): `InboundEmail` s odpověďmi `InboundEmailReply` a `ApplicationEmailLog` se stejným `ThreadKey`, řazená podle poslední
   zprávy oběma směry. Seznam schránky vrací vlákna zpráv, které by se stejnými filtry vrátil `GET inbox`; vlákno přihlášky obsahuje jen zprávy,
   které k ní patří. Odpověď je v přihlášce i v historii, ve vláknu jednou (shoda `EmailMessageId`), hromadný e-mail o více přihláškách
   ve schránce taky. Zprávy vlákna se stránkují od nejnovější a u e-mailu bez uloženého textu je `IsTextStored=false`.
9. **Upozornění o změnách a pevné e-maily rodiči:** upozornění pořadatele na změny přihlášek (`application_change_notice`, `application_change_digest`) zabere řádky historie a zařadí e-mail v jedné transakci (`ExecuteInTransactionAsync`, odmítnutý e-mail ji vrátí zpět); e-maily rodiči o rozhodnutí o žádosti o opravu (`application_change_request_approved` a `_rejected`) a potvrzení dřívějšího vyzvednutí odesílá `IParentNoticeMailer` pevným textem z identity pořadatele a s podpisem, bez šablony v seedu.

### 6.7 Exporty
`ParticipantExportService` (popisky `CzechLabels`): CSV (UTF-8 s BOM, `CsvField` neutralizuje vzorce), Excel (ClosedXML), tiskové
přihlášky jako ZIP nejvýš 1000 PDF; plakát akce. Stránkování `Paging` (max 100).

### 6.8 GDPR
- Právní znění vkládá pořadatel. `CampConsentSettings` nastavuje vestavěné i vlastní souhlasy jako skryté, nepovinné nebo povinné; vlastní znění mají knihovnu neměnných revizí `OrganizerConsentRevision`. `CampConsents` sestaví aktuální definice a ověří jejich shodu při odeslání. Historie uchovává odpovědi, znění a verze; starší neúplné záznamy se nedoplňují odhadem. Pro otevření registrace akce jsou potřeba zásady a texty zapnutých vestavěných souhlasů.
- Volitelný text potvrzení při registraci rodiče je součástí nastavení zásad. `RegistrationNotice` porovnává verzi textu i zásad a u nového účtu uloží znění, verze a čas. Při registraci přes Google se účet založí nebo nahradí až při uplatnění lístku v původní záložce. Platí nastavení v okamžiku dokončení registrace, nikoli při návratu od Googlu.
- **Rodné číslo a zdravotní údaje nikdy do logu, auditu ani URL**, přes MCP jen s přístupem AI ke všem údajům (§3.7); rodné číslo vidí pořadatel jen u akce, která se na něj ptá (`BirthNumberPolicy`).
- Výmaz (`AccountDeletionService`): rodič `DELETE api/account` (heslo; 409 při odeslané přihlášce na neskončenou akci); pořadatel
  `POST api/organizers/{id}/parent-erasure` (bez hesla, rodič musí mít u něj odeslanou přihlášku a žádnou u jiného pořadatele, 409;
  vlastnictví hlídá služba; jádro výmazu je s `DELETE api/account` společné, odlišné jsou jen hlášky; `EraseApplicationData` navíc ve stejné transakci
  anonymizuje údaje dítěte a rodiny v odeslaných přihláškách rodiče, soubory maže po commitu). Účet pořadatele aplikace nemaže
  (`DELETE api/account` mu vrátí 400): organizace údaje vymaže sama, až aplikaci přestane používat. Retence: §3.6 a §8.

## 7. Frontend (`src/Tabormat.Frontend`)
- **Start:** `Program.cs` (`ApiBaseUrl` = adresa stránky `HostEnvironment.BaseAddress`, `AddTabormatApiAuth`, Fluxor, kultura `cs-CZ` natvrdo, Release
  `PublishTrimmed`); `App.razor` (`StoreInitializer`, `AuthSessionSync`, `InstanceInfoLoader`, `GlobalErrorBoundary`, `AuthorizeRouteView`: anonym →
  `RedirectToLogin`, jiná role → `AccessDenied` a URL zůstává; `FocusOnNavigate` na `h1`).
- **Údaje instance a titulky:** `InstanceInfoLoader` jednou načte `GET api/system/instance` (`IInstanceInfo`, chyba = údaje neznámé bez hlášky,
  `RefreshAsync` po změně značky); odpověď dostávají komponenty jako `[CascadingParameter] InstanceInfoResponse?` z kořenové kaskádové hodnoty
  (`AddInstanceInfo`, `CascadingValueSource`), která překreslí jen komponenty s tímto parametrem, ne router a stránku. Bez ní (bUnit, chvíle před odpovědí)
  komponenta jmenuje software. Titulek stránky je vždy `<AppPageTitle Text="…" />` („{Text} – {zkratka, název organizace, nebo Tabormat}“, `PageTitleGuardTests`).
  Logo rozvržení (`AuthFrame`, `PublicPageLayout`, `Sidebar`) je `Layout/BrandMark` (logo organizace, jinak stan na `bg-primary`, a název; logo, které se
  nenačte, nahradí stan). `IBrandStyles` mění barvy bez obnovení stránky: `PreviewAsync` (náhled barvy v profilu, `<style id="brand-preview">` s CSS
  z `BrandPalette`), `ClearPreviewAsync` a `ApplySavedAsync` (po uložení profilu a na konci prvního nastavení: `RefreshAsync`, nové načtení `brand-css`,
  zrušení náhledu); JS je v `wwwroot/js/tabormat.js`.
- **Patička, O aplikaci a nová verze:** `AppInfoFooter` (verze z kaskády, MIT, podpora podle `showSupportLink`) je druhý řádek `LegalFooter` a blok pod kartou
  uživatele v `Sidebar`; `Pages/About.razor` (`/o-aplikaci`, veřejná) čte `GET api/system/update` jen pro roli Organizer nebo Admin (`StateChangeListener`),
  kotvy `#licence` a `#aktualizace` stojí tam, kde nad nimi stránka při načítání neroste. `UpdateBanner` na Přehledu čte stav sám a zavřenou verzi drží
  v `localStorage` (`tm-update-dismissed`, `IBrowserStorage`); chyba čtení = žádný banner.
- **Layouty:** `AppShell` (přihlášené role, vykreslí až po `AuthState.IsStoreInitialized`), `PublicLayout` + `AuthFrame`, `PublicPageLayout`, `CampPageLayout` (detail akce a průvodce
  volí layout jednou na stránku, aby průvodce neztratil data). Všechny nesou `DemoBanner` (jen na demu podle `IInstanceFeatures`: pruh a `<meta name="robots">`);
  stránky, které demo nedovolí, čtou totéž a ukážou důvod z `Shared/DemoTexts` (stejná věta jako odmítnutí API) nad vypnutým formulářem.
- **Demo ve frontendu:** `Components/Demo/DemoAccountsCard` (ukázkové účty, filtr `Role`) má na stránce s formulářem `OnFill`, jinak odkaz
  `DemoLogin.UrlFor` (`/auth/login?demoAccount=<e-mail>&returnUrl=…`, bez hesla), přihlášenému tlačítko, které nejdřív pošle `LogoutAction`
  (nové přihlášení v `AuthEffects` počká, až odhlášení po `revoke` smaže staré tokeny);
  `DemoInvitation` je výzva na úvodu a detailu akce, `DemoTrialLink` odkaz na založení vlastního pořadatele (`Pages/Demo/DemoOrganizer`, kroky jako
  `/setup`; odpověď přihlásí `EmailVerifiedAction`, logo jde až potom běžným nahráním). Všechny si demo zjistí samy a mimo ně nic nevykreslí.
  `DemoBrandSync` v `App.razor` drží značku podle přihlášeného: po změně účtu (až jsou tokeny uložené nebo smazané) zavolá `IBrandStyles.ShowAccountBrandAsync`,
  který načte `api/system/instance` znovu a barvy účtu vloží jako `<style id="brand-account">` nad společný `branding.css` a pod náhled; mimo demo nic nedělá. `InstanceFeatures` drží jedno
  společné čtení `api/system/features`, neúspěšné dvakrát zopakuje (0,3 a 1 s) a neúspěch si nepamatuje: další stránka i `DemoBanner`
  (při změně adresy) se zeptají znovu.
- **Stránky** `Pages/{Ai,Auth,Demo,Organizer,Parent}` a `Pages/Setup.razor`; každá routa patří do `tests/e2e/routes.ts`. Velká stránka je **rám**
  (drobečky, nadpis, načtení, záložky s `?tab=`), části jsou v `Components/<Oblast>/<Stránka>/` (např. `Organizer/CampDetail/`,
  `Organizer/ApplicationDetail/`, `Parent/ApplicationWizard/`, `Organizer/Inbox/`). **Každá záložka si data načte sama, když se
  zobrazí**; chyba části je `InlineLoadError` s opakováním, chyba stránky `ErrorState`.
- **Komponenty** `Components/{Ai,Data,Feedback,Forms,Layout,Navigation,Organizer,Parent,Setup,Special}`. Prefix `Tm` mají jen
  formulářové (`TmEditForm`, `TmFileDropZone`, `TmValidationMessage`, `TmValidationSummary`, `TmRichTextEditor`; formuláře mají
  `novalidate`). `TmRichTextEditor` je contenteditable s `wwwroot/js/rich-text.js` bez knihovny (psát jde až po `init` a `setHtml` modulu); HTML čistí server. Dialogy obsluhuje
  `wwwroot/js/tabormat.js` (fokus dovnitř, Tab uvnitř, Escape, návrat fokusu); `Navigation/Tabs` a `DropdownMenu` podle WAI-ARIA.
- **Fluxor** `Store/<Feature>/` (`*State`, `*Actions`, `*Reducers`, `*Effects`). **Store jen pro stav, který čte víc stromů
  komponent** (`Auth`, `UI`, `Catalog`, `CampDetail`, `Inbox`) **nebo který přežívá navigaci či drží vícekrokový tok**
  (`ApplicationWizard`, `CampForm`, `CampCreate`, `CampEdit`, `ApplicationNavigation`); jinak lokální stav stránky
  a `ITabormatApiClient`. Na změnu stavu se reaguje přes `StateChangeListener`, nikdy `async void` (`AsyncVoidGuardTests`).
- **Úvodní stránka v režimu jedné akce:** `Index` (`/`) i `CampCatalog` (`/parent/camps`) čtou `CatalogState.SingleEvent` (odpověď `GET api/system/catalog`, načtená při startu a znovu při každém otevření stránky přes `RefreshCatalogAction`, jen když už store odpověď má, takže start se nezdvojuje; stará odpověď zůstává, dokud nepřijde nová) a místo katalogu vykreslí `SingleEventView` (karta `CampCard`, nebo text pořadatele, a odkaz na web, `WebUrl.Safe` ze `Shared`); dokud store neví (`IsResolved`), ukazují kostru karet, aby katalog nepřeskočil na kartu. Seznam katalogu se načítá dál, jen se neukazuje. Záložka „Úvodní stránka“ profilu (`HomePageCard`) se vytvoří při prvním otevření a drží rozepsané změny.
- **Průvodce akce** (`Store/CampForm`, `Components/Organizer/CampForm/`): kroky jen jménem z `CampFormStep`. Krok Přihláška kreslí pole z
  `ApplicationFieldCatalog` (`CampApplicationFields`); vlastní otázky nové akce drží stav do založení (`CampCustomFieldDrafts`), u existující je
  `CustomFieldPanel` ukládá hned, formulář otázky je jeden (`CustomFieldDialog`). Odchod z rozepsané stránky hlídá `UnsavedChangesGuard`.
- **Pole přihlášky podle akce:** komponenty dostanou `ApplicationFieldModes` z `fieldSettings` akce a vlastní pravidlo si nepíší. V průvodci
  přihláškou je drží `ApplicationWizardContext.Fields`; co se podle nich kreslí, kontroluje a odesílá, skládá `ApplicationWizardFields`
  (skryté pole jde na server prázdné, i když ho koncept má). Detail a seznamy řádek nebo sloupec vynechají jen u skrytého pole bez hodnoty (`IsShown`).
- **ApiClient:** `ApiClient/TabormatApiClient.Generated.cs` (NSwag, `bash tools/gen-api-client.sh --client`) + jediný ruční
  `TabormatApiClient.InvoiceUpload.partial.cs`; DTO ze Shared. Přímý `HttpClient` jen pro binární stahování a multipart (hromadný
  e-mail, `InboxReplyClient`), každé místo s komentářem.
- **Auth** (`Auth/`): `TabormatAuthStateProvider` (claims z JWT), `AuthorizationMessageHandler`, `RefreshTokenService`, `SafeReturnUrl`
  (jen relativní cesty aplikace).
- **Služby** (`Services/`): `ApiServerError`, `ApiErrorHandler` (§3.4), `ToastService`, `FileDownloadService`, `FileUploadService`;
  formátování `CzechPlural`, `Money`, `PragueTime`, `FileSize`; popisky enumů jen ze `Shared/CzechLabels` (tytéž jako server).
- **První nastavení** (`Pages/Setup.razor`, `/setup`, anonymní, v `AuthFrame` široké karty): průvodce o šesti krocích (token, organizace, vlastník,
  SMTP s kódem, schránka, logo a barva), kroky jsou komponenty `Components/Setup/`, data drží `SetupWizardModel`. Před založením účtu se server
  volá jen `smtp-test` (pošle kód) a `complete` (kód zpět); stránka při načtení čte jen stav (`ISetupAvailability`, jediná služba, která si
  `GET api/setup/status` pamatuje na dobu relace; chyba čtení = „není otevřeno“, jen `/setup` samo ji ukáže s opakováním). Po `complete` se
  vlastník přihlásí (`EmailVerifiedAction`) a poslední dva kroky běží s ním na stávajících endpointech pořadatele (karta schránky z Nastavení pošty,
  nahrání loga, profil s barvou `BrandColorField`, sdíleným s profilem); konec kroku načte značku znovu (`IBrandStyles.ApplySavedAsync`). Odkaz `SetupOpenNotice` na `/setup` je na přihlášení, registraci a úvodu jen anonymovi a jen dokud je nastavení otevřené.
- **Konverzace pošty** (`Components/Organizer/Inbox/MailThreadConversation`) je jedna komponenta pro detail Pošty i záložku E-maily: stránky po 20
  zprávách, nejnovější dole, přijatou zprávu po rozbalení dočte z `GET inbox/{id}` (kopie, uložení příloh, koncept AI) a označí za přečtenou (`PATCH`).
  Zprávu kreslí `MailThreadMessage` (sbalená = jedno tlačítko), citace odděluje `Shared/MailQuotation`, tentýž kód jako náhled na serveru. Adresa
  `/organizer/inbox/{EmailId}` jmenuje zprávu, ne vlákno: stránka načte ji, pak její konverzaci, a když se konverzace nenačte, zůstane zpráva
  s odpověďmi a `InlineLoadError`. Záložka načítá vlákna a historii odeslaných e-mailů (stav doručení) zvlášť; správce a chyba vláken mají jen historii.
- **Cizí obsah** (HTML z pošty, návrhy AI) jen v `iframe sandbox=""`, nikdy přímo v DOM aplikace.
- **Styly:** Tailwind 4 (`Styles/app.css` → `wwwroot/css/app.css`, gitignored, potřebuje `npm ci`), tokeny v `@theme`
  (`--color-primary` jen jako pozadí; barvy značky za běhu přebije `api/system/branding.css`, §3.8), dark mode třídou `.dark` ze `wwwroot/js/theme-boot.js` před prvním vykreslením, fonty
  ve `wwwroot/fonts`, žádné CDN.

## 8. Odesílání e-mailů (`Infrastructure/MailSending`)
E-maily odesílá API samo, bez brokeru a bez samostatného workeru; jediná fronta je outbox v hlavní DB (§6.6).
- **Cesta e-mailu** (`MailRouteResolver`, volá ji dispatcher při každém odeslání, nastavení čte z DB s krátkou mezipamětí jednoho kola):
  e-mail pořadatele (`EmailMessage.OrganizerId`) jde přes jeho vlastní SMTP, je-li použitelný (server, port a adresa odesílatele, ověřený test, heslo
  a `MailSecrets:Key`); systémový e-mail bez pořadatele přes vlastní SMTP pořadatele instance, jen na uzavřené instanci (`Instance:AllowMultipleOrganizers` vypnuté) s právě jedním pořadatelem, který ho používá; jinak přes
  volitelný SMTP instance `Smtp__*` (v krabici prázdný, `SmtpSettings.IsConfigured` = zapnutý a s hostem); jinak žádná. Server pořadatele
  se zadá do `EmailMessage.Transport` až dispatcherem při odeslání (`[JsonIgnore]`, v outboxu není).
- **Demo** (`Demo:Enabled`): `AddInfrastructure` nahradí odesílač `DemoEmailSender` a trasy `DemoMailRouteResolver` (vždy trasa `Demo`,
  `InstanceConfigured` true, žádný vlastní server), takže nic neotevře spojení ani nečeká na nastavení pošty. Odesílač uloží kopii do
  `DemoEmails` (texty oříznuté na sloupce) a vrátí `EmailRoute.Demo`; dispatcher z ní udělá událost `CapturedInDemo` a historie stav
  `EmailDeliveryStatus.Demo`. `OrganizerMailSettingsService` v demu nehlásí `MailNotConfigured`. Kopie čte `DemoEmailService`
  (`api/demo/emails`, HTML přes `EmailHtml.Sanitize` až při čtení), stránka `/ukazka/posta` ji ukáže v `iframe` s prázdným `sandbox`.
- **Bez cesty** se zpráva neodešle a nezahodí: dispatcher ji zaparkuje (`EmailOutboxMessage.AwaitsMailSetup`) a uvolní ji, jakmile pošta
  nastavená je (`ReleaseWaitingAsync` na začátku kola). Pořadatel vidí upozornění „Pošta není nastavená“ (`MailSettingsResponse.MailNotConfigured`,
  `WaitingEmailCount`) s odkazem na `/organizer/mail-settings`.
- **Odeslání:** `SmtpEmailSender` (MailKit). `From` vždy `Smtp:FromName` <`Smtp:FromEmail`>, prázdné `FromName` doplní značka; `InReplyTo`/`References`
  jen přísně ověřené `id@host`; vlastní hlavičky jen `Auto-Submitted` a `X-Tabormat-*`. Nová pole `EmailMessage` jsou nullable.
- **Vlastní SMTP:** `OwnSmtpMailer` (jeden pokus přes `ExternalMailHostPolicy` a `MailSocketConnector`, povinné TLS) a
  `OwnSmtpCircuitBreaker` (jeden objekt pro všechny e-maily); odmítnutý příjemce se nezkouší jinde. Bez `MailSecrets:Key` se vlastní server
  nepoužije (heslo nejde přečíst), takže e-mail pořadatele jde přes SMTP instance, a když ho instance nemá, čeká na nastavení pošty.
- **Chyby:** trvalá (neplatná zpráva, SMTP 5xx odmítnutí příjemce nebo zprávy) → hned `DeadAt`; ostatní odklad do `MaxAttempts`;
  pokus odložený jističem pokus nespotřebuje. `LastError`, log i události nesou jen kategorii a druh chyby (`OwnSmtpMailer.Describe`).
- **Události doručení:** `EmailEvent` (`Sent`, `SentViaOwnSmtp`, `CapturedInDemo`, `AttemptFailed`, `Failed`) zpracuje `IEmailEventProcessor` v procesu dispatcheru,
  bez adresy, předmětu a textu: konečný výsledek mění `ApplicationEmailLog.DeliveryStatus`, selhaný pokus vlastního serveru jen zvedne
  upozornění pořadatele (`OrganizerMailSettings.LastFailureAt`, `LastFailureCategory`).
- **Retence:** odeslaná zpráva se z outboxu maže hned, mrtvá 90 dní po úmrtí, zaparkovaná (nikdy neodešlá) 90 dní od vzniku (`DataRetentionService`).
- Není přenesené: omezení počtu e-mailů za minutu a samostatná prioritní fronta (jen řazení v outboxu), viz B-549.

## 9. Konfigurace
- Vrstvy: `appsettings.json` → `appsettings.{Development|Production}.json` → proměnné prostředí (`Sekce__Klíč`, tabulka
  níže); třídy v `Application/Settings` (`IOptions<T>`, `SectionName`). Instance běží jako `Production` (`appsettings.Production.json`
  nenese žádnou adresu ani klíč).
- Výchozí hodnoty jen v kódu: `EmailOutbox`, `DataRetention`, `RateLimiting`, `EmailVerification`, `Mcp`, `MailVerification`,
  `MailProcessing`, `MailboxPolling`. Validátor při startu (chybná hodnota API nespustí) mají `JwtSettings`,
  `EmailOutbox`, `Mcp`, `PublicUrls`, `MailVerification`, `MailProcessing`, `MailboxPolling`, `MailSecrets`,
  `MailSecurity`, `Smtp` (SMTP instance je volitelný, ale zapnutý musí mít shodný port a režim TLS) a `Backups` (retence 1–50, neprázdné cesty k `pg_dump`
  a `pg_restore`; dump před migracemi bez hodnoty zapnutý mimo lokální prostředí). `Branding:ShowSupportLink` (výchozí `true`) se předá v `GET api/system/instance` a frontend podle něj ukáže odkaz na podporu projektu. `Instance:AllowMultipleOrganizers` (výchozí `false`) smí být `true` jen v Development, E2E a
  integračních testech (`InstanceSettingsValidator`), jinde API nenastartuje. `Instance:DataPath` (výchozí `data` od content rootu, v kontejneru
  `/data`) je složka souborů instance; mimo lokální prostředí do ní každý start ukládá klíče DataProtection (`keys/`), ostatní soubory jen
  když je co číst nebo zapsat.
- **Aktualizace** (`Infrastructure/Updates`, `UpdatesSettings` s validátorem): kontrola nové verze běží jen se zapnutou `Updates:CheckEnabled`
  (bez hodnoty ve striktních prostředích), mimo demo a v sestavení, jehož verze není `…-dev` (`UpdateStatusStore.CheckEnabled`). Kontrola je jeden `GET` s `User-Agent: Tabormat-UpdateCheck` bez verze, identifikátoru instance a cookies (žádná
  telemetrie, prohlížeč nic nestahuje), poprvé 5 minut po startu, pak à 12 h. Kontrakt
  `latest.json` je `{"version":"1.2.3","publishedAt":"…"}`; čte se jen `version` (`SemVersion` ze Shared, release bez prerelease a build metadat),
  nejvýš 64 kB, jen 200 do 10 s, bez přesměrování, cookies a hlavičky `traceparent` (`UpdatesHttpClient`, vlastní `SocketsHttpHandler` mimo
  `IHttpClientFactory`, aby se na požadavek nevázala resilience ServiceDefaults), single-flight; selhání nechá poslední dobrou odpověď. Odkaz na poznámky k vydání skládá
  aplikace (`ProjectLinks.ReleaseNotes`). Cíl nasazení určí `HostingTargetDetector` z proměnných platformy (`RAILWAY_PROJECT_ID` nebo
  `RAILWAY_ENVIRONMENT_NAME` = Railway, `RENDER=true` = Render, jinak Docker). Deploy hook (`Updates:RenderDeployHookUrl`, validátor připustí jen
  `https://api.render.com/deploy/…`) volá `UpdateService` jedním `POST` bez těla a bez opakování; zábor 10 minut drží `UpdateStatusStore`
  v paměti (jedna instance API) a neúspěch ho uvolní; každé volání hooku jde do `IInstanceAuditService` (`update.deploy-hook`) bez adresy hooku.
- **Přihlášení přes Google** (`Infrastructure/GoogleSignIn`): Client ID a Client secret zadává pořadatel v aplikaci (`InstanceSignInSettings`, secret
  šifrovaný `MailSecrets:Key`), takže secret je i v zálohách databáze a obnova bez klíče instance přihlášení přes Google vypne. Konfigurace nese jen
  adresy Googlu pro lokální stacky: `GoogleSignIn:AuthorizationEndpoint`, `GoogleSignIn:TokenEndpoint` a `GoogleSignIn:Issuer` (falešný Google
  e2e stacku); `GoogleSignInSettingsValidator` kterýkoli z nich mimo Development, E2E a integrační testy odmítne (API nenastartuje, chyba jmenuje
  klíč, ne hodnotu). Bez nich platí adresy Googlu v kódu (`GoogleSignInSettings`).
  Tok (`GoogleSignInService`): `start` uloží `ExternalSignInRequest` (hash `state` a vazby, PKCE verifier, nonce, návratová cesta jen v rámci aplikace)
  a vrátí adresu Googlu se `scope=openid email`, `prompt=select_account` a S256. Návrat podmíněným `UPDATE` spotřebuje `state` (opakovaný nebo
  cizí = `expired`), kód vymění `GoogleTokenClient` přes holý `GoogleHttpClient` (bez opakování, kód platí jednou) a ID token zkontroluje bez podpisu
  (přišel přímo z token endpointu přes TLS, OpenID Connect Core 3.1.3.7): issuer, `aud`/`azp` = Client ID, `exp`, `iat`, nonce. Účet vybere ve
  stejné transakci podle `sub`, pak e-mailu (viz FEATURES), a vydá lístek; SPA ho na `/auth/google` vymění s vazbou ze `sessionStorage` za
  relaci (`IAuthService.StartSessionAsync`, token s `auth_time`). Propojení přihlášeného rodiče má v žádosti `LinkUserId`; návrat jen ověří a
  lístek propojí až `CompleteLinkAsync` téhož uživatele. Žádost nese `UserSecurityStamp` účtu (propojení od startu, přihlášení od návratu) a návrat
  propojení i obě výměny lístku ho porovnají s účtem teď; přihlášení navíc chce, aby účet byl stále propojený s `sub` z návratu. Reset, změna
  i nastavení hesla (nový stamp), smazání (`DeletedAt`) i výmaz (kaskáda) tak rozpracované žádosti zneplatní bez vlastního úklidu. `User.HasPassword` = false: smazání účtu, první heslo i souhlas s AI chtějí
  `RecentSignIn` (15 minut, `auth_time`) místo hesla; `ResetPasswordAsync` smaže `ExternalLogin` účtu v uložení nového hesla. Výmaz účtu
  smaže jeho propojení i žádosti, retence žádosti den po vypršení; fragment `#ticket=` z přesměrování maskuje `RequestPathRedaction`.
- **Přístupové klíče** (`Infrastructure/Passkeys`, knihovna Fido2NetLib, balíček `Fido2`): relying party je frontend, RP ID = host
  `Frontend:BaseUrl`, jediný origin = jeho origin (oba v ASCII, mezinárodní doménu v Punycode jako prohlížeč), jméno = krátký název značky
  instance, jinak název, jinak „Přihlášky“ (nikdy „Tabormat“), obřad 5 minut. Nic se nenastavuje; demo klíče nenabízí. Volby chtějí jen
  ES256 (-7) a RS256 (-257), `residentKey: required` (přihlášení bez
  e-mailu), `userVerification: preferred` a atestaci `none`; user handle je 16 bajtů id účtu. Každý start uloží `PasskeyChallenge` (hash id
  žádosti, volby `ToJson`), dokončení ho spotřebuje podmíněným `UPDATE` (druh, účet u registrace, nepoužitý, neprošlý). Odpověď prohlížeče
  nejdřív přečte `PasskeyKeyCheck` (`System.Formats.Cbor`, striktní režim jako knihovna): registrace jen s atestací `none` nebo `packed` bez
  certifikátu a s klíčem EC2 P-256/ES256 nebo RSA/RS256, přihlášení bez attested credential data. Knihovna totiž klíč staví už při čtení
  odpovědi a klíč Ed25519 (OKP) nebo certifikát by načetl NSec a nativní libsodium, které aplikace nepotřebuje; integrační test hlídá, že
  libsodium v procesu není. Registrace chce rodiče s `RecentSignIn` (15 minut), porovná security stamp ze startu (reset i změna hesla ji
  ukončí) a `credentialId` musí být unikátní v celé instanci (409). Přihlášení chce user handle (bez něj nebo cizí = odmítnutí), účet rodiče
  neodstraněný a s ověřeným e-mailem, podpis ověří knihovna a čítač podpisů se zapíše podmíněným `UPDATE` (jen když roste; klíč bez čítače,
  0, dostane jen čas použití). Relace přes `IAuthService.StartSessionAsync` (token s `auth_time`). Každé odmítnutí přihlášení má jednu
  větu; log nese důvod a id účtu, ne klíč. `ResetPasswordAsync` smaže klíče účtu v uložení nového hesla, výmaz účtu klíče i obřady, retence
  prošlé obřady. Prohlížeč: modul `wwwroot/js/passkey.js` (import až při potřebě, `parseCreationOptionsFromJSON`/`toJSON` s ruční záložní
  cestou base64url), komponenta `PasskeySignInButton` a sekce v `SignInMethodsCard`.
- **Tajné klíče:** `InstanceSecrets.Apply` (hned po `CreateBuilder`, jen mimo lokální prostředí) doplní prázdný `JwtSettings:SecretKey` a
  `MailSecrets:Key` z `<DataPath>/secrets.json` (při prvním startu je vygeneruje a uloží s právy 0600, zápis přes dočasný soubor);
  prostředí má přednost a validátory se nemění (vygenerovaný klíč není mezi veřejně známými). Vrací, odkud klíče jsou (`file` jen když oba
  ze souboru), a `AddInstanceSecrets` z toho a z účinných options registruje `IInstanceSecrets` pro zálohy; formát souboru je
  `Application/Security/InstanceSecretsFile` (zapisuje ho i obnova). Vývojový `MailSecrets:Key` je veřejný a platí jen v Development; `MailSecurity:AllowPrivateHosts` jen
  v Development, E2E a integračních testech.
- **Klíče DataProtection:** `AddAuthentication` registruje ASP.NET Core DataProtection, která při každém startu načte (a poprvé vytvoří) klíč;
  výchozí místo `/home/app/.aspnet/DataProtection-Keys` je uvnitř kontejneru a nový kontejner (`update.sh`) by klíče ztratil. `DataProtectionKeys`
  (jen mimo lokální prostředí) je proto ukládá do `<DataPath>/keys/dataprotection` (složky `keys/` i `dataprotection/` 0700) s pevným jménem
  aplikace `Tabormat`; nezapisovatelná složka start nezastaví (varování, klíče zůstanou na výchozím místě). Dnes na nich nic trvalého nestojí: JWT
  podepisuje `JwtSettings:SecretKey`, hesla pošty šifruje `MailSecrets:Key`, tokeny resetu hesla, ověření e-mailu, refresh a OAuth jsou náhodné
  hodnoty s hashem v DB, odkazy záloh jsou v paměti a cookies, antiforgery ani session API nemá. Šifrované v klidu nejsou: klíč šifrování by ležel ve stejném svazku nebo v prostředí vedle nich, chrání je práva složky
  jako `secrets.json`; každý nový klíč (po 90 dnech) zaloguje varování ASP.NET Core „No XML encryptor configured“.
- **Hodnoty hostingu:** `HostingDefaults.Apply` (hned po `InstanceSecrets`) převede `DATABASE_URL` (`postgresql://` nebo `postgres://`,
  Railway a Render) přes `PostgresUrl` na `ConnectionStrings:tabormatdb` (dekódovaný uživatel, heslo a databáze, výchozí port 5432,
  `sslmode`, `channel_binding`, `connect_timeout` a `application_name`, bez `sslmode` výchozí Prefer Npgsql) a z `RENDER_EXTERNAL_URL`, nebo
  `https://` + `RAILWAY_PUBLIC_DOMAIN` udělá `Frontend:BaseUrl` i `PublicUrls:Api`. Použije je jen tam, kde hodnotu nedává jiný zdroj než soubory
  appsettings (ty nesou vývojové výchozí hodnoty); adresu jen když nejsou nastavené obě. Nepoužitelná `DATABASE_URL` API nespustí s českou chybou,
  která z adresy nic necituje.
- E2E (`ASPNETCORE_ENVIRONMENT=E2E`) nemá vlastní appsettings, vše dodává `deploy/e2e/compose.yml`. Frontend žádnou konfiguraci nemá.
- Aspire AppHost: API a frontend **5269** (jeden origin), PostgreSQL 17 **5435**, Seq **5341**, Mailpit **8025** /
  SMTP **1025**, dashboard **15178**.

**Image** (kořenový `Dockerfile`, `docker build -t tabormat .`, multi-arch `docker buildx build --platform linux/amd64,linux/arm64`):
- Jeden image je aplikace i frontend; běží jako uživatel `app` (uid **1654**, ne root) na portu `8080` (`ASPNETCORE_HTTP_PORTS`;
  `ASPNETCORE_URLS` se nenastavuje, přebil by ho), `HEALTHCHECK` na `/health` (připravenost: databáze; první start nové verze čeká na
  migrace). `--build-arg APP_VERSION=<x.y.z[-rc.N]>` přebije `<Version>` z `Directory.Build.props`, `--build-arg GIT_SHA=<sha>` jde do
  `InformationalVersion`. Image nese `/app/THIRD-PARTY-NOTICES.md` a `pg_dump` 17 (musí být stejné nebo vyšší verze než server).
- **Svazek `/data`** (`Instance__DataPath`): `uploads/` (`FileStorage__BasePath=/data/uploads`), `secrets.json`, `setup-token`, `keys/`
  (klíče DataProtection) a zálohy.
  Pojmenovaný svazek Dockeru vlastníka zdědí z image; svazek z hostu (bind mount) musí patřit uid 1654 (`chown 1654:1654`), jinak aplikace
  nenastartuje nebo nic nezapíše. Složka `src/Tabormat.Api/data/` lokálního běhu do image nepatří (`.dockerignore`).
- Nasazení image: krabice `deploy/compose` (Tabormat, PostgreSQL 17 a Caddy, `install.sh`, `update.sh`; `deploy/compose/README.md`),
  Railway (`deploy/railway/README.md`) a Render (`render.yaml`); co který hosting umí a co blokuje, `docs/HOSTING.md`.

**Zálohy a obnova** (každé nasazení image: krabice `deploy/compose`, hostingy s kontejnerem):
- **Záloha před migracemi:** start, který najde databázi s migracemi a čekající novější, ji nejdřív uloží `pg_dump -Fc` do
  `<Instance__DataPath>/backups/pre-migration-<UTC yyyyMMddTHHmmssZ>-<poslední migrace>.dump` (v kontejneru `/data/backups`, práva složky 0700,
  souborů 0600) a teprve pak migruje; prázdná databáze ani start bez čekajících migrací nic neukládá. Před dumpem se kontroluje verze serveru proti
  `pg_dump` a volné místo (velikost databáze × 1,2). Selhání (chybí `pg_dump`, novější server, málo místa, chyba dumpu) **zastaví start**
  s vysvětlením v logu: databáze se bez zálohy neaktualizuje; vědomě jde dump vypnout `Backups__DumpBeforeMigrations=false`. Zůstává
  `Backups__RetainBeforeMigrations` nejnovějších (výchozí 5) a žádný déle než 90 dní: denní retence dat (`DataRetention__RunHourUtc`) smaže starší
  dumpy před migracemi i před obnovou, i ten poslední; cizí soubory ve složce se nemažou. Nedokončené dočasné soubory `.tmp-*` smaže další start.
- **ZIP zálohy** (formát `tabormat-backup` verze 1, zapisuje ho `IBackupArchiveWriter`; stahuje ho vlastník na stránce Zálohy `/organizer/backups`
  jako `tabormat-zaloha-<UTC>.zip`, `Backups__DownloadEnabled=false` stažení vypne): `manifest.json` (čas, verze a git SHA aplikace, poslední
  migrace, verze serveru a `pg_dump`, odkud byly klíče `file`/`environment`, počet položek), `database.dump` (`pg_dump -Fc`, uložený bez komprese),
  `uploads/**` (soubory z `FileStorage__BasePath`) a `secrets.json` (účinné `JwtSecret` a `MailSecretsKey`). Nese osobní údaje dětí i klíče:
  patří jen vlastníkovi instance a na šifrované úložiště. `setup-token`, `keys/` (klíče DataProtection: nic trvalého na nich nestojí,
  obnovená instance má své) ani složka `backups/` v něm nejsou, ani když je `FileStorage__BasePath` datová složka sama.
- **Obnova** příkazem image `dotnet Tabormat.Api.dll restore <zip|dump|-> [--force]` (`-` = ze standardního vstupu; bere i holý `pg_dump -Fc`, pak
  jen databázi) se stejnou konfigurací jako aplikace (`ConnectionStrings__tabormatdb`, `Instance__DataPath`, `FileStorage__BasePath`,
  `MailSecrets__Key`). Aplikace musí stát; po obnově ji spustit. Všechny kontroly jsou před první změnou a odmítnutí (kód **2**) nic nemění:
  neznámý formát, migrace novější, než verze zná („nainstalujte aspoň verzi, ze které záloha je“), jiný `MAIL_SECRETS_KEY` v prostředí než
  v záloze (uložená hesla k poště by nešla přečíst), databáze s účty nebo jinými daty a neprázdná složka souborů bez `--force`, málo místa.
  Instance po prvním startu bez účtu (`/setup` neproběhl) `--force` nepotřebuje. S `--force` se databáze s daty nejdřív uloží do
  `<DataPath>/backups/pre-restore-<UTC>.dump` (vrátí ji `restore <ten soubor> --force`; po 90 dnech ho smaže retence). Pak se schéma `public`
  vyprázdní (ukončí ostatní spojení jen do této databáze), `pg_restore --no-owner --no-privileges --exit-on-error --single-transaction`, nahrané
  soubory se nahradí (soubory datové složky zůstanou), `secrets.json` ze zálohy se zapíše s právy 0600 a smaže se `setup-token`. Jiný `JWT_SECRET`
  v prostředí jen odhlásí uživatele (varování). Kód **0** obnoveno, **1** chyba (celý výstup `pg_restore` jde jen na konzoli příkazu, do logu
  nikdy, může citovat data). Databáze musí existovat (prázdná).
- **Krabice `deploy/compose`:** `restore.sh <záloha.zip | backups/JMÉNO> [--force]` pod zámkem instalace zastaví aplikaci, pustí `restore`
  v kontejneru (`docker compose run --rm --no-deps -T tabormat restore - …`) a spustí aplikaci, až odpoví `/health`. Bere ZIP z aplikace i zálohu
  `update.sh` (`tabormat.dump`, `data.tar` s celým `/data` kromě `backups/`, tedy i `keys/`, `env`, `manifest.txt`: ověří sha256, databázi
  obnoví příkazem `restore`, pak nahradí `/data` kromě `backups/`). `.env` nikdy nepřepíše: jiný `MAIL_SECRETS_KEY` než v záloze (`env` nebo `secrets.json` v `data.tar`) odmítne, jiný `JWT_SECRET`
  jen ohlásí. Odmítnutí (kód 2) aplikaci znovu spustí; selhání po změně ji nechá zastavenou s návodem. Zálohy `update.sh` v `backups/`:
  posledních `TABORMAT_BACKUP_KEEP` (výchozí 10) a žádná starší než 90 dní podle času v názvu složky; stáří kontroluje každé spuštění
  `update.sh`, i bez nové verze, a denně časovač systemd `tabormat-prune` (`update.sh prune`, jiný projekt `tabormat-prune-<projekt>`), který
  `install.sh` nainstaluje a zapne jen ve složce, kterou smí měnit jen root (`--no-prune-timer`, bez systemd nebo jinde vypíše řádek pro cron).
- **Railway a Render (neověřeno):** shell do běžící služby (`railway ssh`, v Renderu záložka Shell), ZIP nahrát do `/data`,
  `cd /app && dotnet Tabormat.Api.dll restore /data/<záloha>.zip [--force]`, ZIP smazat a službu restartovat. Aplikace během obnovy běží, proto
  jen na instanci bez provozu (nejlépe hned po prvním startu, kdy `--force` netřeba).
- **Podporovaný je jen PostgreSQL 17** (image nese klienta 17); spravovaná databáze 18+ se zálohuje jejími nástroji mimo aplikaci.

**Proměnné prostředí instance** (výchozí hodnota v závorce; meze hlídá validátor při startu):

| Proměnná | Význam |
|---|---|
| `ASPNETCORE_ENVIRONMENT` | `Production` na instanci; `Development`, `E2E` a `IntegrationTests` jen pro vývoj a testy (`appsettings.{env}.json`) |
| `ConnectionStrings__tabormatdb` | PostgreSQL aplikace; potřebuje rozšíření `unaccent` (image `postgres:17` ho má a smí ho založit vlastník DB; jinde ho správce doinstaluje před startem API) |
| `DATABASE_URL` | PostgreSQL jako URL (`postgresql://uživatel:heslo@server:port/databáze?sslmode=…`, Railway, Render); použije se jen, když `ConnectionStrings__tabormatdb` není zadaný prostředím. Uživatel, heslo a databáze procentově kódované, výchozí port 5432, z parametrů jen `sslmode`, `channel_binding`, `connect_timeout` a `application_name`; jiný tvar API nespustí (hláška adresu necituje) |
| `RENDER_EXTERNAL_URL`, `RAILWAY_PUBLIC_DOMAIN` | veřejná adresa, kterou dává Render (celé URL), nebo Railway (jméno, doplní se `https://`); použije se jako `Frontend__BaseUrl` i `PublicUrls__Api`, když prostředí nezadá ani jednu z nich |
| `JwtSettings__SecretKey` | podpisový klíč JWT (≥ 32 znaků); odvozuje se z něj i klíč `previewToken` AI asistenta; prázdný = API ho při prvním startu vygeneruje do `<Instance__DataPath>/secrets.json` |
| `Security__PasswordHashWorkFactor` | work factor BCryptu nových hesel; výchozí 12 = minimum mimo `Development`, `E2E` a `IntegrationTests`, rozsah 4–31; na instanci se nenastavuje |
| `Frontend__BaseUrl` | URL aplikace (CORS, odkazy v e-mailech); jeden origin s `PublicUrls__Api`. **Povinná** (bez ní API nenastartuje), na Renderu a Railway ji doplní adresa hostingu |
| `PublicUrls__Api` | veřejná `https://` adresa API bez lomítka na konci (u jednoho originu shodná s `Frontend__BaseUrl`): logo v podpisu e-mailů, issuer OAuth a resource `{PublicUrls__Api}/mcp`. **Povinná** (bez ní API nenastartuje), na Renderu a Railway ji doplní adresa hostingu. **Neměnit** (zneplatní tokeny, registrace klientů a metadata MCP) |
| `Mcp__Enabled` | nabízí instance MCP server (AI asistenta), výchozí `true`; `false` odpoví na `/mcp` a OAuth 404, ohlásí `GET api/system/features` jako `mcpAvailable: false` a pořadatel AI asistenta v aplikaci nezapne (s `true` ho vypíná a zapíná sám na `/ai-asistent/nastroje`) |
| `Mcp__AllowedOrigins__0…` | původy prohlížeče pro `/mcp` a CORS `/mcp`, `/.well-known/*`, `/oauth/token`, `/oauth/register`, `/oauth/revoke`; jiný `Origin` = 403, bez `Origin` projde. Výchozí `https://claude.ai`, `https://chatgpt.com`; nastavená položka nahradí celý seznam |
| `Mcp__AuthorizePermitLimit`, `__TokenPermitLimit`, `__RegisterPermitLimit`, `__RevokePermitLimit` | za minutu na klientskou síť: `/oauth/authorize` 60, `/oauth/token` 120, `/oauth/register` 30, `/oauth/revoke` 60 (1–100 000), pak 429 |
| `Mcp__ReadPermitLimit`, `__WritePermitLimit` | za minutu na připojení: požadavky na `/mcp` 120 (pak 429), zapisující nástroje 30 (pak `isError`); `triage_inbox` stojí 10, `get_event_readiness` 5 |
| `Mcp__MaxBulkTargets` | nejvíc položek jednoho hromadného volání nástroje (100, 1–100); hromadné nástroje mají `dryRun` a provedení chce `previewToken` z náhledu (10 min) |
| `Mcp__EmailEffectsPerUserPerHour` | e-mailů (příjemců) za hodinu, které smějí způsobit nástroje AI jednoho uživatele (200, 1–100 000); volání nad zbytek se odmítne celé (audit `email_budget`) |
| `Mcp__LinkMaxOpens` | otevření jednoho podepsaného odkazu na dokument za jeho 10 minut (5, 1–100) |
| `Mcp__LinkPermitLimit` | požadavků na `GET api/mcp/links/{token}` z jedné sítě za minutu (30, 1–100 000), pak 429 |
| `Mcp__MaxClients` | nejvíc OAuth klientů v DB (2 000, 10–1 000 000); pak se vyřadí nejstarší nepoužívaní bez grantu, jinak 503. Úklid: nepoužitý klient po hodině, použitý 180 dní po posledním použití |
| `Mcp__NewClientsPerNetworkPerHour` | nových klientů z jedné sítě za hodinu, DCR i první stažení metadat (60, 1–100 000), pak 429; obnova metadat známého klienta se nepočítá (omezuje ji 15min odklad po neúspěchu u klienta) |
| `Mcp__OpenRequestsPerNetwork` | otevřených žádostí o souhlas z jedné sítě (100, 1–100 000), pak `temporarily_unavailable` |
| `Mcp__FailedAuthPerNetworkPerMinute` | požadavků na `/mcp` s neexistujícím tokenem z jedné sítě za minutu (60, 1–100 000), pak 429 místo 401 |
| `Mcp__TrustedNetworks__0…`, `Mcp__TrustedNetworkFactor` | CIDR sítí výrobců AI aplikací (výchozí prázdné) a násobek všech limitů podle sítě (10, 1–100); rozsahy doplňovat jen z publikovaných seznamů výrobce podle pozorovaných 429 (`rate_limited` v logu API) |
| `Mcp__RedirectUris__0…` | přesné návratové adresy OAuth, kam smí AI aplikace dostat autorizační kód: seznam důvěryhodných klientů, porovnává se doslovně. Výchozí callback Claude (`https://claude.ai/api/mcp/auth_callback`) a ChatGPT (`https://chatgpt.com/connector_platform_oauth_redirect`); nastavená položka nahradí celý seznam, prázdná hodnota (`Mcp__RedirectUris=`) ho vyprázdní. Jen absolutní `https` v kanonickém tvaru (host malými písmeny, bez portu, jména uživatele, `?`, `#`, `%`, `\`, mezer a prázdných či tečkových segmentů), nejvýš 20 položek; jinak API nenastartuje. Vlastní adresa neověří jméno výrobce (klient „Claude“ s ní dostane na stránce souhlasu varování). Zúžení platí pro každou další autorizaci, hotová připojení zůstávají |
| `Mcp__RedirectUriPrefixes__0…` | předpony návratových adres, za kterými smí být jeden segment cesty (callbacky konektorů); výchozí `https://chatgpt.com/connector/oauth/`, stejná pravidla jako `Mcp__RedirectUris` a navíc koncové `/`; prázdná hodnota ho vyprázdní |
| `Mcp__AllowLoopbackRedirects` | návrat na `http://localhost`, `127.0.0.1` a `[::1]` s libovolným portem pro aplikace na počítači uživatele (Claude Code, inspektor); výchozí `true`. Když jsou oba seznamy prázdné a loopback vypnutý, API při startu zaloguje varování, že se nepřipojí žádná AI aplikace |
| `Mcp__TrustedLinkHosts__0…` | další weby, na které smí odkazovat text napsaný AI, vedle domény instance (host `Frontend__BaseUrl`, zároveň host API) a webu pořadatele; výchozí prázdné (host malými písmeny, bez schématu, portu a cesty) |
| `Mcp__VerifiedClientHosts__0…` | hosty metadat ověřených klientů (výchozí `claude.ai`, `chatgpt.com`); ostatní klienti jsou na stránce souhlasu neověření, se jménem výrobce s varováním |
| *(bez proměnné)* | pevné lhůty AI připojení: přístupový token 60 min, obnovovací 30 dní nečinnosti, připojení nejdéle 180 dní od souhlasu, čerstvé přihlášení pro schválení 15 min; změna = změna kódu |
| `Mcp__MaxGrantsPerUser` | živých připojení AI aplikací jednoho uživatele (10, 1–1 000), pak 409 |
| `FileStorage__BasePath` | adresář nahraných souborů (v image `/data/uploads`); musí patřit uživateli `app` (uid 1654) |
| `Instance__AllowMultipleOrganizers` | testovací přepínač registrace dalšího pořadatele, výchozí `false`; `true` mimo Development, E2E a integrační testy API nenastartuje (`deploy/e2e/compose.yml` ho zapíná); nechává také otevřený setup `/setup`, i když pořadatel existuje |
| `Demo__MaxTrialOrganizers`, `Demo__TrialOrganizersPerHour` | zkušební organizace návštěvníků dema: kolik jich demo drží do nočního resetu (50) a kolik jich za hodinu založí jedna síť (5); obojí aspoň 1, mimo demo bez účinku |
| `Demo__Enabled` | veřejné demo, výchozí `false`; jen na instanci s fiktivními účty `@tabormat.test`, nikdy se skutečnými daty (účet mimo tuto doménu start zastaví); databázi dema nejde po vypnutí používat naostro (ukázkový účet se zveřejněným heslem start bez dema zastaví). Demo má vždy vypnuté MCP (bez ohledu na `Mcp__Enabled`), neodešle žádný e-mail (zachytí je do „Odeslané pošty (ukázka)“, `Smtp__*` se nepoužije), endpointy s `[DemoBlocked]` vrací 403 a `GET api/system/features` zveřejní ukázkové účty s heslem. Demo se nepřipojí k žádnému SMTP, IMAP ani POP3 serveru a schránky nestahuje (`MailboxPolling__Enabled` se nečte), přijme jen soubory PDF, JPG a PNG do 2 MB a tělo požadavku do 10 MB a každá odpověď nese `X-Robots-Tag: noindex, nofollow`. Nejde spolu s `Instance__AllowMultipleOrganizers=true` (API nenastartuje); noční reset je příkaz image `demo-reset` (§3.5) |
| `Setup__Token` (v krabici `SETUP_TOKEN`) | setup token prvního nastavení, aspoň 16 znaků (`openssl rand -base64 24`); prázdný = instance při startu bez pořadatele vygeneruje token, vypíše ho jedním řádkem do logu API (na platformě bez shellu je to jediná cesta k němu; zadaný token se nikdy neloguje) a do `<Instance__DataPath>/setup-token` a po dokončení setupu soubor smaže |
| `Instance__DataPath` | datová složka instance (výchozí `data` od content rootu API, v image `/data`): `secrets.json` (vygenerované klíče), `setup-token`, `keys/` (klíče DataProtection) a `backups/` (dumpy před migracemi a obnovou); musí být zapisovatelná uživatelem `app` (uid 1654) a trvalá (svazek) |
| `Branding__ShowSupportLink` | odkaz „Podpořit projekt“ softwaru Tabormat v patičce a na `/o-aplikaci` (výchozí `true`, `false` ho skryje); pole `showSupportLink` v `GET api/system/instance` |
| `Updates__CheckEnabled` | kontrola nové verze (bez hodnoty zapnutá mimo `Development`, `E2E` a `IntegrationTests`); `false` ji vypne. Nikdy neběží na demu ani v sestavení s verzí `…-dev` |
| `Updates__LatestJsonUrl` | adresa `latest.json` (výchozí `https://tabormat.cz/latest.json`); absolutní, bez jména, hesla a kotvy, mimo lokální prostředí jen `https` |
| `Updates__RenderDeployHookUrl` | deploy hook služby na Renderu (`https://api.render.com/deploy/srv-…?key=…`, zkopírovat z nastavení služby), jiná adresa API nespustí; prázdný = bez tlačítka „Aktualizovat teď“. Je to tajemství: nepatří do repa ani do logu |
| `Backups__DumpBeforeMigrations`, `__RetainBeforeMigrations`, `__PgDumpPath`, `__PgRestorePath`, `__DownloadEnabled` | zálohy v aplikaci (níže **Zálohy a obnova**): `__DumpBeforeMigrations` = dump databáze před čekajícími migracemi (bez hodnoty zapnutý mimo `Development`, `E2E` a `IntegrationTests`; `false` ho vědomě vypne; demo ho nedělá nikdy), `__RetainBeforeMigrations` kolik takových dumpů zůstane (1–50, výchozí 5), `__PgDumpPath`/`__PgRestorePath` nástroje (výchozí `pg_dump`, `pg_restore` z `PATH`); `__DownloadEnabled` (výchozí `true`) dovolí vlastníkovi stáhnout zálohu na stránce Zálohy, `false` stažení vypne (stránka ukáže proč, odkazy vydané předtím už nic neotevřou) |
| `RateLimiting__AuthPermitLimit` | auth endpointy za minutu na IP (10) |
| `RateLimiting__PasswordCheckPermitLimit` | změna hesla a výmaz účtu za 15 min na uživatele (5) |
| `RateLimiting__PasskeyRegisterPermitLimit` | začátky přidání přístupového klíče za 15 min na uživatele (10) |
| `RateLimiting__GoogleLinkStartPermitLimit` | začátky propojení s Googlem za 15 min na uživatele (10) |
| `RateLimiting__SmtpTestPermitLimit` | testy vlastního SMTP pořadatele za 10 min na uživatele (5) |
| `RateLimiting__MailboxTestPermitLimit` | testy a „Stáhnout hned“ vlastní schránky za 10 min na uživatele (10) |
| `RateLimiting__ApplicationFileUploadPermitLimit` | soubory přidané k přihlášce za hodinu na uživatele (30) |
| `RateLimiting__InboxReplyPermitLimit` | odpovědi ze schránky odeslané v aplikaci za hodinu na uživatele (30); AI ukládá jen koncept |
| `RateLimiting__ApiKeyPermitLimit` | požadavky jednoho klíče REST API za minutu (120) |
| `RateLimiting__InboxDownloadConcurrency` | souběžná stažení příloh a zdroje zprávy na uživatele (6); všechny `RateLimiting__*` bez fronty, nad limit 429 |
| `ForwardedHeaders__KnownNetworks__0…` | sítě důvěryhodných proxy (výchozí `172.16.0.0/12`; krabice `deploy/compose` dává všechny privátní rozsahy i `fd00::/8` a Caddy posílá jen adresu návštěvníka; síť krabice má IPv6 (`TABORMAT_IPV6=true`), jen když ji Docker umí, jinak předá spojení přes IPv6 z brány sítě; v režimu HTTP-only Caddy publikuje port 80 jen na 127.0.0.1 a věří `X-Forwarded-For` jen z brány sítě projektu (`TABORMAT_TRUSTED_PROXIES=gateway`, zjistí ji při startu), proxy jiného stroje jen z adres v `TABORMAT_TRUSTED_PROXIES`); bez nich API ignoruje `X-Forwarded-*` (společný rate limit, žádné HSTS) |
| `ASPNETCORE_FORWARDEDHEADERS_ENABLED` | `true` přidá před čtení `X-Forwarded-For` ještě jeden krok (ASP.NET Core zpracuje poslední adresu sám, z jakékoli sítě); jen za dvěma proxy, kde adresa návštěvníka je předposlední (Render za Cloudflare, nastavuje ho `render.yaml`). Za jednou proxy nenastavovat: návštěvník by mohl svou adresu podvrhnout |
| `Smtp__Host`, `__Port`, `__UseSsl`, `__Username`, `__Password`, `__FromEmail`, `__FromName`, `__Enabled`, `__TimeoutSeconds` | volitelný SMTP instance, kterým API odesílá e-maily bez vlastního SMTP pořadatele (odesílatel vždy `__FromName` <`__FromEmail`>; `__FromEmail` je s `__Host` povinný, adresa z domény, ze které server smí odesílat; prázdné `__FromName` = název organizace instance); výchozí prázdný (bez `__Host` e-maily čekají na nastavení pošty, pořadatel vidí upozornění); port 465 s `UseSsl=true`, jinak STARTTLS (587) |
| `MailVerification__Enabled` | ověření SPF, DKIM a DMARC příchozí pošty (výchozí `true`; jen varování, zpráva se přijme vždy) |
| `MailVerification__DnsServers__0…` | IP adresy DNS serverů pro ověření; prázdné = systémové |
| `MailVerification__DnsQueryTimeoutSeconds`, `__SpfTimeoutSeconds`, `__TotalTimeoutSeconds`, `__DnsCacheMinutes` | DNS dotaz 2 s, SPF 5 s, celé ověření 10 s, cache 5 min |
| `MailProcessing__PollIntervalSeconds`, `__BatchSize`, `__MaxAttempts`, `__RetryDelaySeconds`, `__StuckAfterMinutes` | zpracování uložené pošty: interval 10 s, dávka 20, pokusy 5, čekání po chybě 60 s, uvízlá zpráva po 10 min |
| `MailProcessing__MaxParts`, `__MaxDepth`, `__MaxHeaders`, `__MaxHeaderLength`, `__MaxTextChars`, `__MaxHtmlChars` | meze rozboru: části 500, hloubka 20, hlavičky 5 000, hlavička 65 536 B, text 500 000 znaků (zkrátí se), HTML 1 000 000 (neuloží se) |
| `MailProcessing__SystemDomains__0…` | další domény systémové pošty (typicky doména `Smtp__FromEmail`); automatická zpráva z nich je smyčka a zahodí se |
| `MailSecrets__Key` (v krabici `MAIL_SECRETS_KEY`) | AES-256-GCM klíč hesel vlastního SMTP a schránky pořadatele, base64 z 32 bajtů (`openssl rand -base64 32`); prázdný = API ho při prvním startu vygeneruje do `<Instance__DataPath>/secrets.json`, neplatný = start selže. Ztracený klíč = pořadatel zadá hesla znovu |
| `MailSecrets__PreviousKeys__0…` | starší klíč po rotaci (jen dešifruje): nový do `MailSecrets__Key`, starý sem, po přepsání hesel odebrat |
| `MailSecurity__AllowPrivateHosts` | jen vývoj a e2e: vlastní SMTP smí do privátní sítě, na nestandardní port a bez TLS; na instanci se nenastavuje |
| `MailboxPolling__Enabled` | stahování z vlastních schránek pořadatelů (IMAP, POP3; výchozí `true`): jen nová pošta, nic nemaže; bez `MailSecrets__Key` se schránka nedá uložit |
| `MailboxPolling__Interval`, `__MaxBackoff` | čtení schránky `00:05:00` (1 s – 24 h), nejdelší čekání po selháních `00:30:00` (zdvojuje se) |
| `MailboxPolling__ConnectTimeoutSeconds`, `__RoundTimeoutSeconds` | spojení 15 s (1–300), kolo jedné schránky 120 s (5–3 600) |
| `MailboxPolling__MaxMessagesPerRound`, `__MaxConcurrency`, `__MaxConsecutiveFailures`, `__Pop3MaxMessages`, `__Pop3ForgetAfter` | zpráv za kolo 50, souběžných schránek 4, selhání v řadě před vypnutím 10, nejvíc zpráv POP3 schránky 50 000, zapomenutí chybějícího UIDL po `7.00:00:00` |
| `MailboxPolling__MaxMessageSizeMB` | největší stahovaná zpráva 25 MB (1–100; větší stahování přeskočí); součin s `MailboxPolling__MaxConcurrency` smí být nejvýš 1024 MB (zprávy jsou celé v paměti), jinak API nenastartuje |
| `OwnSmtp__TimeoutSeconds`, `__TotalTimeoutSeconds`, `__BreakerMinutes` | vlastní SMTP pořadatele: odpověď 15 s, celý pokus 60 s, po selhání jistič 15 min (e-mail čeká a zkusí se znovu, jinou cestou neodejde) |
| `EmailOutbox__PollIntervalSeconds`, `__BatchSize`, `__MaxRetryDelaySeconds`, `__MaxAttempts`, `__LeaseSeconds`, `__SendTimeoutSeconds`, `__AttachmentSetGraceMinutes` | odesílání z outboxu: kolo à 5 s, dávka 50, odklad 2^n s do 300 s, mrtvá zpráva po 30 pokusech (zhruba 2 h), lease zabrané zprávy 300 s (musí být větší než odeslání), jedno odeslání 120 s, přílohy hromadného e-mailu po 60 min; hodnota pod 1 = start selže |
| `Seq__Url` | Seq server logů; bez něj jen konzole (`docker compose logs`) |

**Kontrola při startu.** Chybná hodnota = API nenastartuje a chyba jmenuje klíč (nikdy hodnotu). Ve všech prostředích se kontroluje tvar
domén, IP a CIDR, `MailSecrets` (32 bajtů base64, `PreviousKeys` jen s `Key`, veřejný klíč z `deploy/e2e/compose.yml` jen v `E2E`) a číselné
meze `Mail*__*` a `Mcp__*`, návratové adresy `Mcp__RedirectUris__N` a `Mcp__RedirectUriPrefixes__N`, `Smtp__FromEmail` u vyplněného `Smtp__Host`, že
`Demo__Enabled=true` není spolu s `Instance__AllowMultipleOrganizers=true`, tvar `Updates__LatestJsonUrl` a že `Updates__RenderDeployHookUrl` je
prázdný nebo deploy hook Renderu. Mimo `Development`, `E2E` a `IntegrationTests` navíc: `Frontend__BaseUrl` absolutní a ne localhost;
`Updates__LatestJsonUrl` jen `https`; `PublicUrls__Api` a `Mcp__AllowedOrigins__N` jen `https` a ne localhost; `Instance__AllowMultipleOrganizers` jen `false`;
`Smtp__Port=465` ⇔ `Smtp__UseSsl=true`, jinak STARTTLS, který odesílač vyžaduje (server bez STARTTLS e-mail nedostane; nekontroluje se při
`Smtp__Enabled=false`); zakázané `MailSecurity__AllowPrivateHosts=true` a work factor pod 12. Seq sink se přidá jen s `Seq__Url`.

**Jedna instance API.** Rozpočty AI (`Mcp__*`), použité `previewToken` hromadných nástrojů a jistič vlastního SMTP jsou v paměti procesu,
takže API běží v jedné instanci (žádné repliky); ve více instancích platí rozpočty za instanci a jednorázovost `previewToken` jen v rámci
jedné (B-385).
