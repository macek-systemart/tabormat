import type { Page } from '@playwright/test';
import { useSession } from '../../support/auth';
import { expect, test } from '../../support/fixtures';
import { waitForAppReady } from '../../support/ready';

// Patička „Tabormat {verze} · MIT · Podpořit projekt“, stránka /o-aplikaci a upozornění na novou verzi. E2e stack je vývojové sestavení
// (0.0.0-dev) v prostředí E2E: kontrola nové verze tu neběží a instance běží v Dockeru bez deploy hooku. Novou verzi a Render proto test
// podstrčí odpovědí `GET api/system/update`; spuštění hooku jde na skutečné API, které bez hooku odpoví 409. Co kontrola posílá, jak
// porovnává verze a kdo smí co, rozhodují unit a integrační testy (UpdateCheckServiceTests, UpdateStatusTests, UpdateDeployHookTests).

const UPDATE_API = '/api/system/update';
/** Generovaný klient píše cestu podle kontraktu (`api/system/update`), routování API velikost písmen nerozlišuje. */
const UPDATE_REQUEST = /\/api\/system\/update$/i;
const DEPLOY_HOOK_API = '/api/system/update/deploy-hook';

function countUpdateReads(page: Page): () => number {
  let reads = 0;
  page.on('request', (r) => {
    if (UPDATE_REQUEST.test(r.url())) reads++;
  });
  return () => reads;
}

/** Odpověď skutečného API s podstrčenými poli (nová verze, Render). */
async function answerUpdate(page: Page, fields: Record<string, unknown>) {
  await page.route(UPDATE_REQUEST, async (route) => {
    const real = await route.fetch();
    const body = (await real.json()) as Record<string, unknown>;
    await route.fulfill({ response: real, json: { ...body, ...fields } });
  });
}

const newerVersion = (latestVersion: string) => ({
  checkEnabled: true,
  latestVersion,
  updateAvailable: true,
  checkedAt: '2027-01-15T09:00:00Z',
  releaseNotesUrl: `https://github.com/example/tabormat/releases/tag/v${latestVersion}`,
});

test('patička veřejných stránek nese verzi a licenci a vede na stránku O aplikaci', async ({ page, problems }) => {
  const reads = countUpdateReads(page);
  // Telefon: odkaz na licenci musí dojet na její sekci, i když stránka není celá vidět.
  await page.setViewportSize({ width: 390, height: 844 });

  await page.goto('/auth/login');
  await waitForAppReady(page);
  const loginFooter = page.locator('[data-legal-footer] [data-app-info-footer]');
  await expect(loginFooter).toContainText('Tabormat 0.0.0-dev · MIT · Podpořit projekt');
  await expect(loginFooter.getByRole('link', { name: /Podpořit projekt/ })).toHaveAttribute('target', '_blank');

  await page.goto('/');
  await waitForAppReady(page);
  const catalogFooter = page.locator('[data-legal-footer] [data-app-info-footer]');
  await expect(catalogFooter).toContainText('Tabormat 0.0.0-dev · MIT');

  await catalogFooter.getByRole('link', { name: 'Tabormat 0.0.0-dev' }).click();
  await expect(page).toHaveURL(/\/o-aplikaci$/);
  await waitForAppReady(page);
  await expect(page.getByRole('heading', { level: 1, name: 'O aplikaci' })).toBeVisible();
  await expect(page.locator('[data-about-version-number]')).toHaveText('0.0.0-dev');
  await expect(page.getByRole('heading', { level: 2, name: 'Žádná telemetrie' })).toBeVisible();
  await expect(page.locator('[data-about-updates]'), 'anonym aktualizaci nevidí').toHaveCount(0);

  await page.locator('[data-legal-footer]').getByRole('link', { name: 'Licence MIT' }).click();
  await expect(page).toHaveURL(/\/o-aplikaci#licence$/);
  await expect(page.getByRole('heading', { level: 2, name: 'Licence MIT a zdrojový kód' })).toBeInViewport();

  expect(reads(), 'anonym se na stav aktualizace neptá').toBe(0);
  problems.assertClean();
});

test('rodič vidí stránku O aplikaci bez aktualizace a na její stav se neptá', async ({ page, problems, world }) => {
  const reads = countUpdateReads(page);
  await useSession(page, await world.session('parent'));

  await page.goto('/o-aplikaci');
  await waitForAppReady(page);

  await expect(page.getByRole('heading', { level: 1, name: 'O aplikaci' })).toBeVisible();
  await expect(page.locator('[data-about-updates]')).toHaveCount(0);
  expect(reads()).toBe(0);
  problems.assertClean();
});

test('pořadatel má patičku pod kartou v menu a na stránce O aplikaci stav aktualizace vývojového sestavení', async ({ page, problems, world }) => {
  await useSession(page, await world.session('organizer'));
  await page.goto('/organizer/dashboard');
  await waitForAppReady(page);
  await expect(page.locator('[data-update-banner]'), 'vývojové sestavení novou verzi nehledá').toHaveCount(0);

  const sidebarFooter = page.locator('aside [data-app-info-footer]').first();
  await expect(sidebarFooter).toContainText('Tabormat 0.0.0-dev · MIT');
  await sidebarFooter.getByRole('link', { name: 'Tabormat 0.0.0-dev' }).click();
  await expect(page).toHaveURL(/\/o-aplikaci$/);
  await waitForAppReady(page);

  const updates = page.locator('[data-about-updates]');
  await expect(updates.getByRole('heading', { level: 2, name: 'Aktualizace' })).toBeVisible();
  await expect(updates.locator('[data-about-update-state]')).toHaveAttribute('data-about-update-state', 'dev-build');
  await expect(updates.locator('[data-about-update-guide]')).toContainText('./update.sh');
  await expect(updates.getByRole('button', { name: 'Aktualizovat teď' })).toHaveCount(0);
  problems.assertClean();
});

test('nová verze: upozornění na přehledu vede na návod a zavřené zůstane zavřené, dokud nevyjde další', async ({ page, problems, world }) => {
  await useSession(page, await world.session('organizer'));
  await answerUpdate(page, newerVersion('1.3.0'));
  // Telefon: odkaz musí dojet na sekci, i když stránka není celá vidět.
  await page.setViewportSize({ width: 390, height: 844 });

  await page.goto('/organizer/dashboard');
  await waitForAppReady(page);
  const banner = page.locator('[data-update-banner]');
  await expect(banner.getByRole('heading', { level: 2 })).toHaveText('Je k dispozici nová verze Tabormatu 1.3.0 (máte 0.0.0-dev).');

  await banner.getByRole('link', { name: 'Jak aktualizovat' }).click();
  await expect(page).toHaveURL(/\/o-aplikaci#aktualizace$/);
  await waitForAppReady(page);
  const updates = page.locator('[data-about-updates]');
  await expect(updates.getByRole('heading', { level: 2, name: 'Aktualizace' })).toBeInViewport();
  await expect(updates.locator('[data-about-update-state]')).toHaveText('Je k dispozici nová verze 1.3.0 (máte 0.0.0-dev).');

  await page.goto('/organizer/dashboard');
  await waitForAppReady(page);
  await banner.getByRole('button', { name: 'Skrýt upozornění na verzi 1.3.0' }).click();
  await expect(banner).toHaveCount(0);
  expect(await page.evaluate(() => window.localStorage.getItem('tm-update-dismissed'))).toBe('1.3.0');

  await page.reload();
  await waitForAppReady(page);
  await expect(page.getByRole('heading', { level: 1, name: 'Přehled' })).toBeVisible();
  await expect(banner, 'zavřená verze se neukáže znovu').toHaveCount(0);

  await page.unrouteAll({ behavior: 'wait' });
  await answerUpdate(page, newerVersion('1.4.0'));
  await page.reload();
  await waitForAppReady(page);
  await expect(banner.getByRole('heading', { level: 2 })).toHaveText('Je k dispozici nová verze Tabormatu 1.4.0 (máte 0.0.0-dev).');

  problems.assertClean();
});

test('na Renderu spustí pořadatel aktualizaci po potvrzení a odmítnutí serveru se dozví', async ({ page, problems, world }) => {
  await useSession(page, await world.session('organizer'));
  // Stránka věří stavu (Render s hookem), skutečná instance hook nemá: API odpoví 409 se svou hláškou, kterou stránka ukáže.
  await answerUpdate(page, { ...newerVersion('1.3.0'), hostingTarget: 'Render', deployHookConfigured: true });
  problems.allowStatus(DEPLOY_HOOK_API, 409);

  await page.goto('/o-aplikaci');
  await waitForAppReady(page);
  const updates = page.locator('[data-about-updates]');
  await expect(updates.locator('[data-about-update-guide]')).toContainText('Instalace běží na Renderu.');
  await updates.getByRole('button', { name: 'Aktualizovat teď' }).click();

  const dialog = page.getByRole('dialog', { name: 'Aktualizovat Tabormat?' });
  await expect(dialog).toBeVisible();
  const started = page.waitForResponse((r) => r.url().toLowerCase().endsWith(DEPLOY_HOOK_API) && r.request().method() === 'POST');
  await dialog.getByRole('button', { name: 'Aktualizovat teď' }).click();
  expect((await started).status()).toBe(409);

  await expect(updates.locator('[data-about-deploy-error]')).toContainText('Deploy hook Renderu není nastavený.');
  await expect(updates.locator('[data-about-deploy-started]')).toHaveCount(0);
  problems.assertClean();
});
