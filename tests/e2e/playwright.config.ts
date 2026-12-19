import { availableParallelism } from 'node:os';
import { defineConfig, devices, type Project } from '@playwright/test';
import { E2E } from './support/env';
import { GLOBAL_TIMEOUT_MS, scaled, workersFromEnv } from './support/timeouts';

// E2E proti docker stacku (bash tools/e2e-stack.sh up) nebo veřejnému demu (E2E_TARGET=demo, jen read-only smoke).
// Matice obrazovek běží ve dvou viewportech: desktop-light (1440 × 900, světlé téma) a mobile-dark (390 × 844, tmavé téma); flow testy
// (specs/flows) jen v desktop-light. V desktop-light je to specs/screens.spec.ts (každá routa startem z hlubokého odkazu), v mobile-dark
// specs/spa/screens.spec.ts (tytéž routy a kontroly s jedním startem aplikace na workera a roli a přechodem uvnitř SPA, D-148). Výraz
// /screens\.spec\.ts/ není ukotvený, takže totéž platí pro každý spec jmenující se `*screens.spec.ts` (ai-consent-screens,
// ai-assistant-screens): obrazovky s vlastním seedem do matice přibývají jen jménem souboru a v každém projektu startují z hlubokého odkazu.
// Počet workerů (E2E_WORKERS), násobitel časových limitů (TABORMAT_TIMEOUT_FACTOR) a celkový limit běhu (E2E_GLOBAL_TIMEOUT_MIN) jdou z prostředí,
// viz support/timeouts.ts.
// Projekt demo (specs/demo) běží proti druhé instanci stacku, veřejnému demu (E2E.demoUrl, služba tabormat-demo): vlastní baseURL, ukázkové účty
// a data ze seedu dema; ostatní projekty ho vynechávají.
// Proti veřejnému demu existuje jen projekt demo-smoke (specs/demo-smoke.spec.ts); lokálně se tento spec vynechá.
// Výstupy jdou do gitignored složek: test-results/, playwright-report/, ../../artifacts/e2e/.

const DEMO_SMOKE = /demo-smoke\.spec\.ts/;
const PLATFORM_WIDE = /flows[\\/](one-day-event|ai-settings|google-sign-in-settings)\.spec\.ts/;
const SCREENS_DEEP_LINK = /specs[\\/]screens\.spec\.ts/;
const SCREENS_SPA = /spa[\\/]screens\.spec\.ts/;
const DEMO = /specs[\\/]demo[\\/]/;
const MANUAL = /specs[\\/]manual[\\/]/;

const common = {
  locale: 'cs-CZ',
  timezoneId: 'Europe/Prague',
  // Jazyk UI Chromia: nativní ovládací prvky (input type=date, select) jinak kreslí anglicky (mm/dd/yyyy).
  launchOptions: { args: ['--lang=cs-CZ'] },
  trace: 'retain-on-failure' as const,
  screenshot: 'only-on-failure' as const,
};

// Screenshoty uživatelského návodu (tools/manual-screenshots.sh, E2E_MANUAL=1): nejsou testy a přepisují soubory webu, proto je běžný běh nezná.
// Obrázky z dema mají vlastní adresu ve scénáři. Okno je užší a ostřejší než u testů, aby byl text čitelný i po zmenšení do sloupce návodu.
const manualProjects: Project[] = [
  {
    name: 'manual',
    testMatch: MANUAL,
    fullyParallel: false,
    use: {
      ...devices['Desktop Chrome'],
      viewport: { width: 1200, height: 750 },
      deviceScaleFactor: 1.5,
      colorScheme: 'light',
      reducedMotion: 'reduce',
      // Pole data a času česky: na Linuxu o jazyku Chromia rozhoduje prostředí, ne `--lang`, a zkratky „dd.mm.rrrr“ má jen plné Chromium.
      channel: 'chromium',
      launchOptions: { env: { ...process.env, LANG: 'cs_CZ.UTF-8', LANGUAGE: 'cs' } as Record<string, string> },
    },
  },
];

const localProjects: Project[] = [
  { name: 'meta', testMatch: /routes-coverage\.spec\.ts/ },
  {
    name: 'desktop-light',
    testIgnore: [/routes-coverage\.spec\.ts/, DEMO_SMOKE, PLATFORM_WIDE, SCREENS_SPA, DEMO, MANUAL],
    use: { ...devices['Desktop Chrome'], viewport: { width: 1440, height: 900 }, colorScheme: 'light' },
  },
  {
    name: 'mobile-dark',
    // Matice obrazovek + dvě cesty přes celou aplikaci (journeys): pořadatel → platba a rodič (katalog, průvodce, dokumenty).
    testMatch: [/screens\.spec\.ts/, /journeys[\\/](organizer-to-payment|parent-extras)\.spec\.ts/],
    testIgnore: SCREENS_DEEP_LINK,
    use: { ...devices['Pixel 7'], viewport: { width: 390, height: 844 }, colorScheme: 'dark' },
  },
  {
    // B-234: specy, které mění typy akcí celé platformy (katalog), běží až po ostatních projektech,
    // aby slovo „tábory / akce“ v jiných specech nezávodilo s jejich dočasnou akcí. Totéž nastavení AI asistenta instance:
    // vypnutý AI asistent nebo nástroj by shodil specy, které MCP volají. A přihlášení přes Google: stránka nastavení ho vypne a zase zapne.
    name: 'platform-wide',
    testMatch: PLATFORM_WIDE,
    dependencies: ['meta', 'desktop-light', 'mobile-dark'],
    use: { ...devices['Desktop Chrome'], viewport: { width: 1440, height: 900 }, colorScheme: 'light' },
  },
  {
    // Veřejné demo: jiná instance a databáze, takže nezávodí s ostatními projekty a na žádném nezávisí.
    name: 'demo',
    testMatch: DEMO,
    use: { ...devices['Desktop Chrome'], viewport: { width: 1440, height: 900 }, colorScheme: 'light', baseURL: E2E.demoUrl },
  },
];

// Smoke proti instanci, jejíž DNS nebo certifikát ještě nejsou připravené: E2E_DEMO_RESOLVE=<IPv4> pošle Chromium pro hostitele dema na tuto
// adresu (jen prohlížeč, proto smoke čte odpovědi přes page.goto) a E2E_DEMO_INSECURE=1 přijme self-signed certifikát.
const demoResolve = process.env.E2E_DEMO_RESOLVE;
if (demoResolve !== undefined && !/^\d{1,3}(\.\d{1,3}){3}$/.test(demoResolve)) throw new Error('E2E_DEMO_RESOLVE musí být IPv4 adresa.');
const demoResolveArgs = demoResolve ? [`--host-resolver-rules=MAP ${new URL(E2E.baseUrl).hostname} ${demoResolve}`] : [];

const demoSmokeProjects: Project[] = [
  {
    name: 'demo-smoke',
    testMatch: DEMO_SMOKE,
    use: {
      ...devices['Desktop Chrome'],
      viewport: { width: 1440, height: 900 },
      colorScheme: 'light',
      ignoreHTTPSErrors: process.env.E2E_DEMO_INSECURE === '1',
      launchOptions: { args: [...common.launchOptions.args, ...demoResolveArgs] },
    },
  },
];

// Start Blazoru stojí kolem 2 s CPU a jeden worker s Chromiem využije skoro dvě jádra, takže běh je omezený procesorem: víc workerů než jader
// zrychlení nepřidá (D-137). `E2E_WORKERS` (nastavuje ho tools/hw-profile.mjs) počet určí; bez něj vychází z CPU (nejméně 2, nejvýš 6,
// zbytek zbývá stacku).
function localWorkers(): number {
  return Math.max(2, Math.min(availableParallelism(), 6));
}

export default defineConfig({
  testDir: './specs',
  // Organizace instance má uložené zásady OÚ dřív, než se rozběhne první test (veřejná stránka zásad ukazuje jen uložené), viz global-setup.ts.
  globalSetup: './global-setup.ts',
  outputDir: './test-results',
  timeout: scaled(60_000),
  expect: { timeout: scaled(15_000) },
  globalTimeout: GLOBAL_TIMEOUT_MS,
  fullyParallel: true,
  forbidOnly: true,
  retries: 0,
  workers: workersFromEnv() ?? (E2E.isLocal ? localWorkers() : 1),
  reporter: [['list'], ['html', { outputFolder: 'playwright-report', open: 'never' }]],
  use: { baseURL: E2E.baseUrl, ...common },
  projects: !E2E.isLocal ? demoSmokeProjects : process.env.E2E_MANUAL === '1' ? manualProjects : localProjects,
});
