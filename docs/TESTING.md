# TESTING — testy, brány a e2e

Testy se píšou ke každé nové logice a opravě (oprava začíná testem, který chybu reprodukuje); build bez varování, žádné
skip/ignore. Pouštějí se cíleně podle toho, na co práce sahá; celá sada jen před vydáním. Závazná je lokální brána
`tools/gate.sh`, CI na GitHub Actions je jen pojistka.

## 1. Vrstvy
| Vrstva | Projekt | Co testuje |
|---|---|---|
| Unit (backend) | `tests/Tabormat.Tests` | služby, doména, PDF/QR (PdfPig), odesílání e-mailů (SMTP proti skriptovanému serveru), drift modelu proti migracím, pravidla OpenAPI (NUnit 5, Moq, EF InMemory) |
| Komponenty | `tests/Tabormat.Frontend.Tests` | Blazor stránky a komponenty, Fluxor, autorizace stránek (bUnit) |
| Integrační | `tests/Tabormat.Api.IntegrationTests` | ASP.NET pipeline nad PostgreSQL 17 v Testcontaineru: autorizace a vlastnictví, HTTP kódy, rate limiting, SQL a zámky, omezení DB, migrace, MCP, outbox e-mailů se skutečným dispatcherem (souběh, lease po pádu, chyba jedné zprávy); jinde outbox nahrazuje `RecordingEmailQueue`; zálohy a obnova s `pg_dump`/`pg_restore` 17 z kontejneru testů (`ContainerPostgresClientTools`) |
| E2E | `tests/e2e` (Playwright + axe) | uživatelské cesty všech rolí a matice obrazovek proti docker stacku `deploy/e2e` |
| Skript vydání | `tools/test-release-info.sh` | značky image a poznámky vydání (`tools/release-info.sh`) v dočasném repozitáři; ručně při změně skriptu, ve veřejném repu i v CI |
| Skript obnovy | `tools/test-restore-sh.sh` | obnova krabice `deploy/compose/restore.sh` s podvrženým dockerem; pouští ji `changed` při změně skriptu nebo testu a `full` |
| Skript instalace | `tools/test-install-sh.sh` | co `deploy/compose/install.sh` odmítne před zápisem `.env` (projekt Compose stejného jména, HTTP-only s portem mimo loopback bez proxy, rozsah `/0`) a co zapíše (odvozené hodnoty pro `compose.yml`, výchozí porty HTTP-only, `TABORMAT_IPV6` podle zkušební sítě, časovač `tabormat-prune` jen ve složce roota, nové vytvoření kontejnerů po změně sítě), čtení `.env` jako Compose a entrypoint Caddy z `compose.yml` (rozsahy s bránou), s podvrženým dockerem, stat a systemctl; pouští ji `changed` při změně skriptu nebo testu a `full` |
| Skript aktualizace | `tools/test-update-sh.sh` | rozhodnutí `deploy/compose/update.sh` s podvrženým dockerem a registrem (značky přes stránky, rozpracovaná záloha, převod `.env` staršího vydání včetně chybějícího `TABORMAT_IPV6` podle zkušební sítě, změna sítě projektu); pouští ji `changed` při změně skriptu nebo testu a `full` |

## 2. Brány a režim
| Kdy | Co |
|---|---|
| během práce | nový nebo změněný test sám: `dotnet test <projekt> --filter "FullyQualifiedName~<Třída>"`, jeden spec `bash tools/e2e-stack.sh test <spec> --project=desktop-light` |
| commit produkčního kódu | `bash tools/gate.sh step` |
| konec bloku, před předáním | `bash tools/gate.sh changed` (+ `--it`/`--e2e`, co výběr podle diffu nepozná) |
| před vydáním | `bash tools/gate.sh full` |

Dlouhé běhy (`changed`, `full`, e2e) pouští agent na pozadí a mezitím pracuje dál.

**Časy** (pracovní stanice s 22 vlákny, Docker Desktop, 2026-12-07): `step` 1:00–1:20, `changed` po změně jedné stránky 2:50, `full` 17 min
(Playwright 15 min na 405 testů, integrační 2 634 testů za 8:40 souběžně s ním). Server se 4 jádry (Docker Engine, 2026-12-12): `step` 3:06,
`full` 25 min (unit 2:56 ‖ integrační 2 658 testů ve 4 shardech 5:25, pak Playwright 14:30 na 344 testů se 2 workery).

- **`step`:** secrety v trackovaných souborech → brána proti úniku (`tools/leak-check.sh --git .` nad vším, co jde commitnout; bez gitignored
  `.leak-denylist` se viditelně přeskočí a kontroluje ji CI) → návod odpovídá aplikaci (§5.1) → build testovacích projektů (`tools/gate-step.slnf`, 0 varování) → unit ‖ bUnit.
- **`changed [--base <ref>] [--it "<filtr NUnit>"] [--e2e "<argumenty playwright test>"]`:** build celého řešení, unit ‖ bUnit celé, k tomu
  integrační třídy, e2e specy, strážci a drifty vybrané `tools/changed-tests.mjs` z diffu vůči poslední zelené značce `changed`/`full`
  (jinak `origin/main`), včetně necommitnutých souborů. Výběr páruje jména změněných souborů s třídami a specy a vypíše proč.
  Je fail-closed: backendový soubor bez shody spustí všechny integrační testy, frontendový bez shody celou matici obrazovek `desktop-light`,
  infrastruktura e2e (`deploy/e2e`, `Dockerfile`, `e2e-stack.sh`) navíc specy dema. Specy `specs/demo/` jdou do projektu `demo`, ne do `desktop-light`.
  Strážci běží vždy, když se sáhne na to, co hlídají: `AuthorizationMatrixTests` (controllery), MCP matice a zametací test (`Api/Mcp`),
  migrační testy (`Migrations/`), `DemoSeederTests` a `DemoOrganizersTests` (Application, Domain, Infrastructure mimo migrace: demo se seeduje
  přes služby a zkušební organizace je volá v jedné otevřené transakci), `routes-coverage` (`@page`), drift EF (Domain, Infrastructure) a OpenAPI (Api, Shared); test skriptu (soubor `test-*.sh` s řádkem `# changed-tests: <soubory>`,
  s `linux` jen na Linuxu) po souboru, který pokrývá, nebo po sobě. Testy krabice s Dockerem (`tools/test-install.sh`, `tools/test-upgrade.sh`) brána
  nespouští, jejich změna to jen poznamená. E2E stack nechá běžet:
  na konci úkolu `bash tools/e2e-stack.sh down` (na Linuxu běžící stack ubírá paměť profilu stroje).
- **`full`:** po buildu souběžně unit ‖ bUnit · integrační testy v shardech · image a stack e2e · drift EF a OpenAPI/NSwag, zranitelné
  balíčky .NET a npm (High/Critical, potřebuje síť); Playwright naskočí po unit a integračních testech (na stroji od 12 jader hned); nakonec
  všechny testy skriptů s řádkem `# changed-tests:`. Stack po sobě sundá.
- **Značka zeleného běhu:** zelený běh zapíše `<git common dir>/tabormat-gate/<režim>-<hash stromu>` (sha, čas, stroj). Hash bere pracovní strom
  bez ignorovaných souborů, po commitu se rovná `HEAD^{tree}`. Stejný strom v témže nebo slabším režimu skončí hned „už zelené“ (full kryje
  changed i step, changed kryje step); `--force` spustí znovu. Platí i ve worktree; sdílí-li se `.git` s jiným
  strojem (synchronizace složky), první běh na tom stroji pusť s `--force`.
- **Profil stroje** (`tools/hw-profile.mjs`, brána ho vypíše prvním řádkem): `IT_SHARDS` = min(CPU Dockeru, paměť Dockeru / 1,5 GB, 6),
  `E2E_WORKERS` = min(CPU Dockeru, paměť Dockeru − 4 GB, 6), `NUNIT_WORKERS` = polovina jader hosta, `TABORMAT_TIMEOUT_FACTOR` 1,5 na ≤ 4 jádrech
  nebo při loadavg nad počtem jader, `TABORMAT_BIG_HOST` od 12 jader. CPU a paměť Dockeru se berou z `docker info` (Docker Desktop je VM),
  na Linuxu nejvýš paměť, kterou má host volnou (vedle testů na něm mohou běžet jiné služby).
  Hodnota nastavená v prostředí se nepřepisuje. `node tools/hw-profile.mjs --json` ukáže vstupy. Víc než 6 workerů Playwrightu nepomáhá ani na stanici s 22 vlákny:
  s 10 trval Playwright 16,4 min místo 14,9 a integrační testy vedle něj 10:53 místo 8:37 (CPU je strop).
- **Nezaseknout se:** `dotnet test --blame-hang` (test nad 5 min, integrační nad 10 min vypíše a ukončí), časový limit každé větve brány
  (× `TABORMAT_TIMEOUT_FACTOR`; čekání na zámek se nepočítá, jen u Playwrightu ano), Playwright `globalTimeout`, při vypršení se zabije i kontejner Playwrightu.
  Selhání větve zastaví ostatní a vypíše konec jejího logu (`artifacts/gate/<větev>.log`); na konci tabulka fází s časy.
- **Zámek CPU** (`tools/cpu-lock.sh`, soubor `/tmp/tabormat-cpu.lock` sdílený všemi worktrees): Playwright výhradně, build, unit a integrační
  testy brány sdíleně, aby cizí běh nedusil Playwright (na 4 jádrech pak testy padají na limitech, ne na chybě). Čekající výhradní žádost
  předběhne nové sdílené; kdo čeká, vypisuje na koho (worktree, štítek, pid). Po `TABORMAT_CPU_LOCK_MAX_WAIT` minutách (výchozí 45) skončí
  exitem 75. Skripty brány berou zámek samy; jedna testová třída smí běžet bez něj, celá sada mimo bránu přes
  `bash tools/cpu-lock.sh shared <štítek> -- dotnet test …`. Bez funkčního `flock` (Git Bash na Windows má nefunkční z MSYS2,
  `bash tools/cpu-lock.sh --probe`) běží příkazy bez zámku. `TABORMAT_CPU_LOCK=off` zámek vypne.
- **Integrační shardy:** `node tools/it-shards.mjs run [N]` spustí N procesů `dotnet test` s disjunktními filtry tříd, každý nad vlastním
  PostgreSQL. Třídy dělí podle `tests/Tabormat.Api.IntegrationTests/shard-timings.tsv`; třída bez záznamu jde do posledního shardu, nic se neztratí.
  `plan N` vypíše filtry, `verify` ověří přes `--list-tests`, že shardy pokrývají každý test právě jednou, `update` obnoví časy z TRX
  posledního běhu (po větším přidání testů). Testy hostují API s BCryptem na work factoru 4 (jen prostředí IntegrationTests a E2E).
- **Instalace a aktualizace** (mimo bránu, Docker, uklidí po sobě): `bash tools/test-install.sh --image <image>` (`install.sh`, průvodce
  s tokenem, časovač `tabormat-prune-<projekt>` ve složce testu, HTTP-only za proxy s podvrženým `X-Forwarded-For` z loopbacku i z kontejneru,
  entrypoint Caddy proti rozsahům s bránou, HTTP-only s výchozími porty vedle obsazených 80 a 443,
  změna `TABORMAT_IPV6` opravená `update.sh` i `install.sh`, kanály `update.sh`, návrat, retence a obnova záloh; část s IPv6 potřebuje
  Docker, který síť s IPv6 vytvoří) a `bash tools/test-upgrade.sh --from <image> --to <image>` (aktualizace
  s daty z průvodce, logem v `/data/uploads`, akcí a přihláškou; nová migrace, dump aplikace před migrací a záloha `update.sh` obnovené
  do prázdného PostgreSQL 17, záloha `update.sh` vrácená `restore.sh --force` i s `data.tar`). Image musí mít značku (holé ID test odmítne).
  Oba testy jsou povinné před vydáním (`--from` předchozí vydání, `--to` kandidát; bez nové migrace zkušební image podle `--help`), výsledky
  patří do commitu vydání.
- Výstupy (`TestResults/`, `tests/e2e/test-results/`, `playwright-report/`, `artifacts/`) jsou gitignored; `git status` je po bráně čistý.

## 3. E2E (Playwright)
- **Stack:** `bash tools/e2e-stack.sh up` postaví image z kořenového `Dockerfile` (stejný jako produkční, žádná e2e varianta: Tailwind,
  publish API s frontendem, CSP s hashem importmapy) a spustí Postgres, Mailpit, GreenMail, falešný Google (`fake-google`), službu `tabormat` (API i frontend, jeden origin,
  `ASPNETCORE_ENVIRONMENT=E2E`) a `tabormat-demo`: tentýž image jako veřejné demo (`Demo__Enabled`, vlastní databáze
  `tabormat_demo`, kterou při startu nad prázdnou databází naplní `DemoSeeder`). Vrstvy drží Docker cache, takže změna zdrojů přestaví jen publish. `up` je idempotentní: zdravý
  stack se stejným otiskem vstupů (obsah `src/`, `Directory.*.props`, `global.json`, `Dockerfile`, `deploy/e2e`, i necommitnuté soubory) nechá
  být, jinak přestaví změněné image; `status` řekne, zda běžící stack odpovídá tomuto worktree. Data jsou v tmpfs (včetně `/data`), `down` je
  zahodí; přestavba s jiným otiskem založí znovu i Postgres, aby v databázi nezůstaly řádky se soubory, které zahodila. Porty: aplikace `15081` (frontend i API; `E2E.apiUrl` = `E2E.baseUrl`), demo `15082` (`E2E.demoUrl`), Mailpit `18025`, Postgres `15432`
  (`support/db.ts`), GreenMail REST `18081` a SMTP `13025`, falešný Google `18090` (`E2E.fakeGoogleUrl`).
- **Playwright v kontejneru** (`bash tools/e2e-stack.sh test [argumenty]`): obraz `mcr.microsoft.com/playwright:v<verze>-noble` (verze
  `@playwright/test` z `tests/e2e/package.json`, připnutá), v síti stacku, takže změny sítě hostu (VPN, Wi-Fi, jiné kontejnery) neshazují
  stránky s `net::ERR_NETWORK_CHANGED`. `tools/e2e-forward.mjs` v kontejneru drží stejné `localhost` porty (CORS, cookies, adresy v e-mailech
  platí beze změny; hlídá `E2eStackWiringTests`). Na ladění (`--headed`, `--ui`) jde i `cd tests/e2e && npx playwright test` na hostu.
- **Projekty** (`tests/e2e/playwright.config.ts`): `meta` (pokrytí rout), `desktop-light` (1440×900, všechny specy), `mobile-dark` (390×844,
  touch, tmavý režim: matice obrazovek a journeys `organizer-to-payment`, `parent-extras`), `platform-wide` (specy, které mění typy akcí celé
  platformy nebo nastavení AI asistenta instance, běží po ostatních), `demo` (`specs/demo`, 1440×900 světlý, `baseURL` = `E2E.demoUrl`: pruh
  a `noindex`, ukázkové účty na všech místech s přihlášením a přihlášení z průvodce přihláškou, vlastní pořadatel (průvodce, značka, odhlášení a návrat s údaji), nastavení pošty a změna hesla zamčené, AI vypnuté, zachycená pošta po schválení přihlášky, odmítnuté
  nahrání, rodič vidí jen svou poštu; ostatní projekty ho vynechávají). Hlídač problémů bere v projektu s vlastní aplikací za vlastní jen její
  origin. Registrace je v demu zavřená a stack se mezi běhy se stejným otiskem nemaže, proto spec dema přihlašuje ukázkové účty, přihlášku, kterou
  schvaluje, zakládá pokaždé novou a na konci ji zruší; zkušební organizace ve stacku zůstávají (limity má zvednuté `deploy/e2e/compose.yml`), takže je nic nesmí počítat. Locale `cs-CZ`, zóna `Europe/Prague`. Laptop 1366 a světlý mobil kontroluje UX review (§4).
- **Matice obrazovek** (`specs/screens.spec.ts` v `desktop-light`, `specs/spa/screens.spec.ts` v `mobile-dark`): každá routa z `routes.ts`
  v roli, pro kterou je. Na každé stránce 0 chyb konzole, výjimek, neočekávaných HTTP ≥ 400 a cizích požadavků (`support/problems.ts`), axe
  (WCAG 2.1 A/AA) bez serious/critical, bez horizontálního přetečení, viditelný nadpis; screenshot do `artifacts/e2e/<projekt>/`. Plus kontrola
  přístupu (anonym → login, cizí role nevidí chráněný obsah). `desktop-light` startuje každou routu z hlubokého odkazu, `mobile-dark` jednou na
  workera a roli a dál přechází uvnitř SPA (`support/screenHost.ts`); routy, které závisí na stavu z předchozí obrazovky, jsou v `DEEP_LINK_ONLY`.
- **Pokrytí rout** (`specs/routes-coverage.spec.ts`): každá `@page` je v `routes.ts` a naopak; stará adresa má `redirectsTo`.
- **Flow a journey testy** (`specs/flows`, `specs/journeys`): role a jejich cesty, e-maily přes Mailpit (`support/mailpit.ts`: odesílatel,
  Reply-To, hlavičky), příchozí pošta jen přes vlastní schránku pořadatele v GreenMailu (`support/greenmail.ts`; `support/inbox.ts`
  ji pořadateli připojí, doručí do ní zprávu SMTP GreenMailu a počká, až ji API stáhne, kolo každé 2 s), připojení AI přes OAuth klienta bez SDK (`support/oauth.ts`, `callMcpTool`, data nástroje `readMcpTool`), přihlášení rodičů přes falešný Google
  (služba `fake-google` z `deploy/e2e/fake-google`, bez závislostí; test na jeho stránce vybere e-mail, `sub` a `hd`, `support/google.ts`). Co v prohlížeči urychlit nejde
  (vypršení, souběh), kryjí integrační testy.
- **Data:** každý test si zakládá vlastní data s prefixem `e2e-` (`support/api.ts`, `support/world.ts`), testy jsou nezávislé. Jediný
  společný stav připraví `global-setup.ts` před prvním testem: organizace instance (nejstarší pořadatel) má uložené zásady OÚ, protože
  veřejná stránka zásad ukazuje jen uložené (prázdný stack ji založí, staršímu stacku zásady uloží za ni), a instance má aspoň dvě organizace,
  takže značka je neutrální (titulky „– Tabormat“, výchozí zelená), a přihlášení přes Google je zapnuté s klientem falešného Googlu; značku podstrčí odpověďmi API jen `flows/branding`. Výjimky
  z kontrol (`allowStatus`, `allowConsole`) jen pro chybu, kterou test vyvolává, s komentářem. Stránky s `iframe[sandbox]` povolují hlášku
  Chromia přes `allowSandboxFrameNotice`; axe takové rámy vynechá a jejich název kontroluje `seriousA11yViolations` sama (`frame-title`).
- **První nastavení:** `flows/setup` projde průvodce `/setup` na e2e stacku (token `E2E.setupToken` = `Setup__Token` v `deploy/e2e/compose.yml`,
  nový SMTP server je Mailpit, kód z e-mailu čte `waitForSetupCode`). Zavření po prvním nastavení e2e nezkouší, protože stack drží `/setup`
  otevřené (`AllowMultipleOrganizers`); kryjí ho integrační testy s vypnutým přepínačem (`FirstRunSetupTests`).
- **Účty:** registrace se ověřuje kódem z Mailpitu (`waitForVerificationCode`, `apiVerifyEmail`, ve formuláři `enterVerificationCode`), žádný
  testovací endpoint ani přepínač; pomocníci Mailpitu e-maily registrace vynechávají. Integrační testy stejně (`Sessions.Register*Async`).
- **Limity:** test 60 s, `expect` 15 s, obojí × `TABORMAT_TIMEOUT_FACTOR`, celý běh `E2E_GLOBAL_TIMEOUT_MIN` (výchozí 60 min); vlastní limit ve
  specu jen `test.setTimeout(scaled(…))` (`tests/e2e/support/timeouts.ts`), `test.slow()` jen u testu nad 30 s.
- **Smoke veřejného dema:** `cd tests/e2e && E2E_TARGET=demo npx playwright test specs/demo-smoke.spec.ts` (projekt `demo-smoke`, mimo bránu, přes
  `tools/cpu-lock.sh shared`): `/health`, verze, `X-Robots-Tag`, pruh, meta robots, ukázkové účty a „Vyplnit“, `/ukazka/posta`. Jen čte a nepřihlašuje
  se (přihlášení ukládá relaci). U instance, jejíž DNS nebo certifikát ještě nejsou připravené, `E2E_DEMO_RESOLVE=<IPv4>` pošle prohlížeč
  pro hostitele na danou adresu a `E2E_DEMO_INSECURE=1` přijme self-signed certifikát; odpovědi proto čte přes `page.goto`, ne přes `request`.

### 3.1 Demo data (seed)
Smyšlená data veřejného dema dělá `DemoSeeder` (`src/Tabormat.Infrastructure/Demo/`, data v `DemoData.cs`): ukázková organizace „Táborníci
z Vysočiny, z.s.“ (`poradatel@tabormat.test`), rodiče `rodic1@`–`rodic6@`, šest akcí (letní a příměstský tábor, den otevřených dveří zdarma, plná
víkendová výprava, rozpracovaný tábor, proběhlá akce) a 14 přihlášek ve všech stavech, které pořadatel vidí, s fakturami, dokumenty, čekací
listinou, žádostí o opravu a dvěma vlákny ve schránce (jedno o faktuře přihlášky, druhé mimo přihlášky, `DemoMailbox`). Účty a organizace jdou
přímo do DB, zbytek přes služby aplikace; termíny jsou relativní k dnešku v Praze. Heslo všech účtů je veřejné (`DemoAccounts.Password`), rodná čísla fiktivní. Zásady OÚ, texty souhlasů a podmínky akcí
jsou zjevně smyšlený zástupný text (`DemoData.*Placeholder`, „Ukázkový text … není právní vzor“); stejně e2e (`E2E_LEGAL` v `support/api.ts`)
a integrační testy (`CampFlow.ConsentTexts`).
- **Kdy vzniknou:** při startu instance s `Demo__Enabled=true` nad prázdnou databází (`DemoStartup`); po každém nočním `demo-reset`
  (`docs/ARCHITECTURE.md` §3.5). Lokálně: `Demo__Enabled=true` a `Instance__AllowMultipleOrganizers=false` nad prázdnou databází.
- **Zkušební organizace návštěvníka** (`zkouska-…@tabormat.test`) vzniká týmiž kroky (`DemoSteps`) z letního tábora a čtyř přihlášek; hlídá ji
  `DemoOrganizersTests` (obsah, izolace dvou zkušebních organizací navzájem i od ukázkové, značka, limit, strop, selhání uprostřed, reset a další start).
- **Testy:** `DemoSeederTests` (přesné počty stavů, data akcí ve dvou dnech kolem hranice 4. července, přihlášení všech účtů přihlašovací
  stránky, druhý start nic nepřidá, právní texty jen zástupné), `DemoResetTests` (kódy 0–3, co reset smaže a co nechá) a unit `DemoDataTests` (termíny a věkové hranice
  pro každý den tří let, platná rodná čísla; IČO a účet organizace záměrně neprojdou kontrolním součtem a telefony začínají +420 0). Brána `changed` pouští `DemoSeederTests` a `DemoOrganizersTests` při každé změně Application, Domain a Infrastructure (mimo migrace).

## 4. UX review (`ux-review`)
Při změně UI projde agent `.claude/agents/ux-review.md` dotčené obrazovky na 1440, 1366 a 390 px, světle i tmavě, opraví funkční UX
chyby (nejvýš 2 kola na oblast) a do `docs/BACKLOG.md` zapíše jen kritický zbytek jedním řádkem. Report je v jeho odpovědi, screenshoty jen
v `artifacts/ux/`. Náhled frontendu z worktree proti běžícímu stacku: `bash tools/ux-preview.sh <port>` (víc agentů nad jedním stackem).

## 5. Konvence testů
- Názvy popisují chování (`Metoda_Situace_Očekávání`), aserce `Assert.That`, async aserce vždy `await` (NUnit2059).
- Žádná pevná data vůči „dnešku“: čas přes `TimeProvider`, v testech `FakeTimeProvider` v diskriminujícím okamžiku (pražská půlnoc); žádné
  `Task.Delay`, souběh přes `TaskCompletionSource`.
- Sdílené dvojníky jen v `TestDoubles/` projektu: backend `InMemoryDb`, `TestData`, `TestEntities`, fixture služeb přihlášek; frontend
  `FakeTabormatApiClientBase` (nepřepsaný člen hází), `FakeState<T>`, `RecordingDispatcher`, `StubHttpMessageHandler`, `TestClock`.
- EF InMemory jen přes `InMemoryDb.Options` (transakce je no-op). Co závisí na skutečné transakci, zámku, indexu nebo cascade, patří do
  integračních testů nad PostgreSQL. Rušící migrace eviduje `MigrationsTests` (tamtéž `Model_HasNoChangesMissingFromMigrations`),
  `InitialMigrationTests` ověřuje migrace nad prázdným PostgreSQL (seed modelu a pravidla schématu, která drží databáze), datová úprava
  v migraci má test nad PostgreSQL.
- Jeden behaviorální test na scénář (`[TestCase]` tabulky); žádné testy stylingu, konstant ani zdrojového textu (výjimka: hlídací testy jako
  `Accessibility/`, `AsyncVoidGuardTests`, `FluxorRegistrationTests`, `SoftwareNameGuardTests`). bUnit aserce na roli, `aria-*`, text a `data-*`.
- Testy běží paralelně po třídách (`[assembly: Parallelizable(ParallelScope.Fixtures)]`, počet vláken `NUNIT_WORKERS`): třída nesmí sdílet
  měnitelný static, proměnné prostředí ani pevný port s jinou; co měří čas nebo sahá na globální stav, má `[NonParallelizable]`.
- **Matice autorizace** (`tests/Tabormat.Api.IntegrationTests/Authz`): každá chráněná akce má řádek v `AuthzMatrix.Rows` (sloveso, routa,
  minimální tělo, brána role, kdo smí) a test ji pošle jako anonym (401), role mimo bránu (403), cizí pořadatel či rodič (403, jinak zdůvodněno)
  a vlastník. Admin jen čte: zápis dostane 403 `ResourceAccess.AdminCannotAct`. Sweep `EveryEndpoint_HasARow_OrAnExplicitAllowListEntry`
  selže, když endpoint nemá řádek ani záznam v `CoveredElsewhere`/`AnonymousByDesign`. **Nový endpoint = řádek v `AuthzMatrix.Rows`.**
  `NestedIdRows` hlídá smíšená id (vlastní tábor, cizí potomek v URL nebo těle).
- **REST API s klíčem:** každá operace kontraktu má `[ApiKeyAllowed]`, nebo důvod v `ApiKeyCoverage`, a každé textové pole, které zní citlivě, značku `[SensitiveData]`, nebo
  důvod (`ApiKeyCoverageTests`, step). `ApiKeyMatrixTests` pošle každý řádek `AuthzMatrix.Rows` čtyřmi klíči (čtení, zápis, s citlivými údaji a bez) a hledá v odpovědích klíče bez
  citlivých údajů (i v ZIP a PDF) značky vložené do všech citlivých polí; `ApiKeyTests` hlídají vypršení, odvolání, změnu role, `/mcp`, limit, demo a log bez klíče. **Nový endpoint = rozhodnutí, jestli ho klíč smí.**
- **MCP:** každá operace REST má v `McpCoverage` nástroj nebo výjimku s důvodem; každý nástroj má záznam v `McpToolCases` (role a odmítnutí cizího tenanta; `McpReadToolMatrixTests`, `McpWriteToolMatrixTests`),
  zápisový nástroj navíc v `McpWriteReach` (`Closed`/`Opens`) a každý jeho argument v `McpTextChannels`; bez záznamu je červený
  `McpToolCatalogTests` (step) nebo zametací test. **Zametací test** `McpTextChannelSweepTests` vloží marker do každého textového argumentu
  a rozlišenou hodnotu do každého čísla a data, zavolá nástroje a pak všechny, které poštu nebo stav pro rodiče otevírají, a hledá je všude,
  kde čte rodič, jiná rodina, veřejnost a v e-mailech včetně PDF. Text, číslo nebo datum od volajícího MCP nebo cizího odesílatele se k rodiči
  ani veřejnosti nesmí dostat bez kliknutí člověka; nový nástroj, který by to dělal, jde jen jako návrh (`propose_*`, `draft_*`). Výstup MCP
  hlídá allowlist řetězců v `McpOutputTextTests`. Citlivá hodnota ve výstupu má atribut `McpSensitive` a je v seznamu v `McpToolCatalogTests`;
  matice čtení běží s vypnutým přístupem AI ke všem údajům, zapnutý stav (vlastník, cizí tenant, log a audity) ověřuje `McpAllDataTests` ve vlastní databázi.
- **Pošta:** IMAP a POP3 v unit testech přes skriptované servery `ScriptedImapServer`/`ScriptedPop3Server` po pojmenované rouře (antivirus na
  vývojovém stroji filtruje i loopback), integračně skutečný GreenMail v Testcontaineru; nic se neporovnává bajt po bajtu.
- Že nový test bez opravy selhává, se ověřuje exportem commitu před opravou (`git archive`), nikdy stashem sdíleným s ostatními worktrees.

### 5.1 Návod a jeho screenshoty
Návod na webu (`web/src/content/docs/dokumentace`) popisuje každou obrazovku a ukazuje ji na skutečném screenshotu.
- Kapitola má ve front matter `obrazovky:` se šablonami z `tests/e2e/routes.ts` a aspoň jeden `<DemoScreenshot name="…" alt="…" />`.
  Obrázek je `web/src/assets/screenshots/<jméno>.webp`; bez něj build webu spadne.
- Obrázek dělá jen scénář v `tests/e2e/specs/manual/*.spec.ts` voláním `shot(page, '<jméno>', { of, mark })` (`support/manual.ts`), nikdy ručně.
  `bash tools/manual-screenshots.sh` udělá všechny na čerstvém stacku, `-g "<název>"` jen vybrané. Data jsou z dema; co demo neukáže
  (`/setup`, registrace, souhlas AI, klíče), z hlavní instance stacku. Každý změněný obrázek si před commitem prohlédni.
- Na obrázku nesmí být rodné číslo (`shot` ho odmítne), zdravotní údaj, pojišťovna ani obsah souboru dítěte, ani smyšlený: takovou část vynech
  výřezem `of`.
- `node tools/manual.mjs --check` (brána `step` a výš, CI): každá routa má kapitolu nebo zdůvodněnou výjimku ve `web/src/data/manual.json`, každý
  obrázek soubor, právě jeden scénář a použití. `--changed` (brána `changed`, CI u pull requestu): se změněnou obrazovkou nebo komponentou se změní
  i kapitola nebo obrázek aspoň jedné stránky, která ji používá.
- Hlavní instance má účty pokaždé nové a organizací víc. `openMain` (`support/manualMain.ts`) ji proto na obrázku ukáže jako hotovou instalaci jedné
  organizace a `onPicture` přepíše na stránce jen hodnoty, které se s každým během mění (e-mail, kód, klíč, číslo přihlášky, velikost zálohy, adresa IP), na
  ukázkové. Stav, popisky ani chování aplikace se takhle nemění. Čas pořízení na obrázku zůstává.
- Když se změna na obrazovce neprojeví (refaktoring, oprava chyby), řekne to trailer commitu `Manual-Unchanged: <důvod>`.

## 6. Review checklist (review diffu v čerstvém kontextu)
Před sloučením větší změny: `/code-review high` nebo adversariální review advisorem. Nález = `soubor:řádek · CONFIRMED|PLAUSIBLE · Blocker|
Non-blocking · scénář selhání`. Blocker (ztráta dat, únik osobních údajů nebo secretu, obejití autorizace, špatné peníze, oslabený test) se
opraví i s testem; ostatní jde do BACKLOGu jen když je kritický. Jeden průchod diffu, jeden průchod oprav.

### 6.1 Autorizace a bezpečnost
- [ ] Nový endpoint: policy role **a** kontrola vlastnictví ve službě; řádek v `AuthzMatrix`. Anonymní jen `[AllowAnonymous]` a nic nemění.
- [ ] Žádný secret, token, rodné číslo ani zdravotní údaj v logu, URL, chybě ani screenshotu v repu.
- [ ] Uploady: limit, typ podle obsahu, id místo jmen; exporty neutralizují formule; HTML z uživatelských dat escapované; `returnUrl` jen relativní.

### 6.2 Peníze a doklady
- [ ] `decimal`, zaokrouhlení a DPH podle `docs/FEATURES.md`, test s haléřovými hranami; číslování dokladů unikátní i při souběhu.
- [ ] Webhook idempotentní a ověřuje částku; storno neztratí platbu; refund jen do výše zaplaceného.

### 6.3 Data a migrace
- [ ] Aplikované migrace neupravené, `has-pending-model-changes` čisté; rušící migrace se zálohou a evidencí v `MigrationsTests`, od 1.0
  jen v hlavní verzi; schéma mimo model (index nad výrazem) v `<migrace>.Sql.cs` s testem v `InitialMigrationTests`.
- [ ] Hot rows (kapacita, sloty, čítače) mají concurrency token nebo atomický update; soft-delete se nepromítá do katalogu ani exportů.

### 6.4 GDPR a e-maily
- [ ] Souhlasy s verzí a časem vynucuje server; rodné číslo a zdravotní údaje jen oprávněným rolím, maskování stejné v API, exportu i PDF.
- [ ] Selhání odeslání se neztratí tiše; dispatcher smaže zprávu z outboxu až po přijetí SMTP serverem a dva dispatchery neodešlou tutéž zprávu naráz.

### 6.5 Testy a e2e
- [ ] Žádné `[Ignore]`, `[Explicit]`, `test.skip/fixme/fail`, oslabené aserce ani rozšířený allowlist `support/problems.ts` bez souhlasu.
- [ ] Nová logika má test, nová routa záznam v `routes.ts`, nový endpoint řádek autorizace; žádná pevná data vůči dnešku.

### 6.6 Frontend a UX
- [ ] Texty česky, cs-CZ (`1 490 Kč`, `dd.MM.yyyy`); každý stav obrazovky (načítání, prázdný, chyba) má text.
- [ ] Tlačítko odeslání je během požadavku zablokované (dvojklik ≠ dvojí akce); klávesnice, viditelný focus, popisky, kontrast v obou režimech.
- [ ] Žádné CDN za běhu ani `console.log`; komponenty `IDisposable` odhlašují události.

## 7. Čerstvý klon: předpoklady a první spuštění
- **.NET SDK** podle `global.json`; `dotnet tool restore` (`dotnet-ef`, `nswag`) udělá brána sama.
- **Node.js 22 LTS** (Tailwind, Playwright); web `web/` (Astro) chce ≥ 22.23.4, starší Node build odmítne.
- **Docker** (Desktop na Windows, Engine na Linuxu) pro integrační testy a e2e; `tools/*.sh` běží v bashi (na Windows Git Bash).
- **Tailwind před prvním buildem:** `cd src/Tabormat.Frontend && npm ci` (jinak `TailwindBuild` stáhne přes `npx` verzi bez `@tailwindcss/forms`
  a build spadne). Brána dělá `npm ci` jen bez `node_modules`; po změně `package-lock.json` ho spusť ručně.
- **Playwright:** brána a `e2e-stack.sh test` ho pouštějí v kontejneru (obraz 2,5 GB se stáhne při prvním běhu); prohlížeč na hostu jen pro
  ruční ladění: `cd tests/e2e && npm ci && npx playwright install chromium`.
- **První spuštění lokální instance (AppHost):** nová databáze nemá pořadatele, založí ho `http://localhost:5269/setup` (frontend servíruje API, jeden origin). Setup token je ve výpisu API
  (řádek „The first-run setup is open“ v konzoli dashboardu nebo v Seq) a v souboru `src/Tabormat.Api/data/setup-token` (gitignored). V kroku SMTP
  je server `localhost`, port `1025`, zabezpečení STARTTLS, bez přihlášení (Mailpit z AppHostu, API má `MailSecurity__AllowPrivateHosts`); kód z e-mailu
  je v Mailpitu na `http://localhost:8025`. `Instance__AllowMultipleOrganizers=true` zůstává jen pro testy.
- **`.env.local`** (volitelné, gitignored): proměnné lokálních nástrojů (např. `SEED_PASSWORD`); `source tools/load-env-local.sh` je načte
  a hodnoty nevypíše.
- **Konce řádků:** `.gitattributes` normalizuje na LF; varování „CRLF will be replaced by LF“ u `TabormatApiClient.Generated.cs` je v pořádku.
- **Ověření stroje:** `bash tools/gate.sh step` zelený; `full` navíc potřebuje Docker a síť.
