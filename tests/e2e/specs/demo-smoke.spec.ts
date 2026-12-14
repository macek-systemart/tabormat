import { expect, test, type Page, type Response } from '@playwright/test';
import { watchForProblems } from '../support/problems';
import { waitForAppReady } from '../support/ready';

// Read-only smoke veřejného dema (https://demo.tabormat.cz, jedna aplikace na jednom originu, data DemoSeederu).
// Spouští se jen s E2E_TARGET=demo (playwright.config.ts pak pustí jen tento spec, lokálně ho vynechá):
//   cd tests/e2e && E2E_TARGET=demo npx playwright test specs/demo-smoke.spec.ts
//   cd tests/e2e && npm run test:demo        # totéž, cíl nastaví samo (i v cmd.exe)
// Instance bez připraveného DNS nebo certifikátu: E2E_DEMO_RESOLVE=<IPv4> a E2E_DEMO_INSECURE=1 (self-signed certifikát), viz playwright.config.ts.
// Adresu mění jen prohlížeči, proto se odpovědi čtou přes page.goto, ne přes fixture `request` (ten si adresu hledá sám v Node).
// Nic nezakládá ani nemění, ani se nepřihlašuje (přihlášení ukládá relaci a počítadlo pokusů): jen GET a vyplnění formuláře bez
// odeslání. Proto používá čistý `test` z @playwright/test, ne support/fixtures.ts (worker fixture `world` seeduje účty a tábory).

const BANNER = 'Demo — data se každou noc mažou';
const ROBOTS = 'noindex, nofollow';
const ORGANIZER = 'poradatel@tabormat.test';
const PASSWORD = 'tabormat-demo';

async function open(page: Page, path: string): Promise<Response> {
  const res = await page.goto(path);
  expect(res, `odpověď na ${path}`).not.toBeNull();
  return res!;
}

test('/health odpovídá Healthy a verze je celé git SHA nasazeného commitu', async ({ page }) => {
  const health = await open(page, '/health');
  expect(health.status()).toBe(200);
  expect(await health.text()).toBe('Healthy');

  const version = await open(page, '/api/system/version');
  expect(version.status(), 'endpoint verze (SystemController)').toBe(200);
  expect(version.headers()['content-type']).toContain('application/json');
  const body = (await version.json()) as { gitSha?: unknown };
  // Demo běží z vydaného image, který release.yml staví s GIT_SHA označeného commitu (40 hex znaků); bez něj by endpoint vrátil `gitSha` „unknown“.
  expect(body.gitSha, 'verze je celé git SHA nasazeného commitu').toMatch(/^[0-9a-f]{40}$/);
});

// Tabormat žádné právní znění nedodává: veřejné zásady dema jsou zjevně smyšlený ukázkový text DemoData (projde až po nasazení a resetu dema).
test('veřejné zásady dema jsou ukázkový text, žádný právní vzor', async ({ page }) => {
  const res = await open(page, '/api/legal/privacy-policy');
  expect(res.status()).toBe(200);
  const policy = (await res.json()) as { content?: unknown };
  expect(policy.content).toMatch(/^Ukázkový text zásad ochrany osobních údajů\..*není právní vzor/s);
});

test('X-Robots-Tag: demo se schovává vyhledávačům na stránce, statickém souboru, API i /health', async ({ page }) => {
  for (const path of ['/', '/css/app.css', '/api/system/features', '/health']) {
    const res = await open(page, path);
    expect(res.status(), `GET ${path}`).toBe(200);
    // Hlavičku posílá jen aplikace (demo režim) a právě jednou; zdvojená by tu byla „noindex, nofollow, noindex, nofollow“.
    expect(res.headers()['x-robots-tag'], `X-Robots-Tag na ${path}`).toBe(ROBOTS);
  }
});

test('přihlášení: pruh dema, meta robots a ukázkové účty; „Vyplnit“ jen vyplní formulář, bez chyb konzole a sítě', async ({ page }) => {
  // Hlídá i cizí požadavky: frontend smí volat jen origin dema (ne CDN, ne jinou instanci).
  const problems = watchForProblems(page);
  await open(page, '/auth/login');
  await waitForAppReady(page);

  await expect(page.locator('[data-demo-banner]')).toContainText(BANNER);
  await expect(page.locator('meta[name="robots"]')).toHaveAttribute('content', ROBOTS);
  await expect(page.getByRole('heading', { name: 'Přihlášení' })).toBeVisible();

  const accounts = page.locator('[data-demo-accounts]');
  await expect(accounts.getByRole('heading', { name: 'Ukázkové účty' })).toBeVisible();
  await expect(accounts.locator('[data-demo-email]').first()).toHaveText(ORGANIZER);
  await expect(accounts.locator('[data-demo-password]').first()).toHaveText(PASSWORD);

  // Formulář se jen vyplní a neodešle: smoke se nepřihlašuje, aby v demu nic nezaložil.
  await accounts.getByRole('button', { name: 'Vyplnit účet Pořadatel (Táborníci z Vysočiny)' }).click();
  await expect(page.getByLabel(/^E-mail/)).toHaveValue(ORGANIZER);
  await expect(page.getByLabel(/^Heslo/)).toHaveValue(PASSWORD);
  await expect(page).toHaveURL(/\/auth\/login$/);
  await expect(page.getByRole('button', { name: 'Přihlásit se' })).toBeEnabled();
  problems.assertClean();
});

test('/ukazka/posta: stránka Odeslané pošty existuje, bez přihlášení vede na přihlášení a API pošty je chráněné', async ({ page }) => {
  const problems = watchForProblems(page);
  await open(page, '/ukazka/posta');
  await waitForAppReady(page);
  await expect(page).toHaveURL(/\/auth\/login\?returnUrl=%2Fukazka%2Fposta$/);
  await expect(page.locator('[data-demo-banner]')).toContainText(BANNER);
  await expect(page.getByRole('heading', { name: 'Přihlášení' })).toBeVisible();
  problems.assertClean();

  const emails = await open(page, '/api/demo/emails?page=1&pageSize=1');
  expect(emails.status(), 'zachycenou poštu dema čte jen přihlášený účet').toBe(401);
});
