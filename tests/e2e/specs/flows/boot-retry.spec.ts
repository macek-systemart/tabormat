import { expect, test } from '../../support/fixtures';
import { waitForAppReady } from '../../support/ready';

// D-136: start Blazoru (js/blazor-boot.js) stáhne zdroj aplikace podruhé a potřetí, když ho prohlížeč přeruší (net::ERR_NETWORK_CHANGED
// při přepnutí Wi-Fi a mobilních dat, „Failed to fetch“). Test přeruší každý zdroj `_framework/*.wasm` při prvním pokusu a aplikace se
// musí načíst; druhý test přeruší jeden zdroj napořád a ověří, že se zkusí právě třikrát, ne donekonečna.
// Jen jednoduché `page` bez hlídače problémů: přerušené požadavky jsou v testu záměr.

const FRAMEWORK_WASM = '**/_framework/*.wasm';

test('start aplikace přežije jednou přerušené stahování zdrojů a načte se', async ({ page }) => {
  const attempts = new Map<string, number>();
  await page.route(FRAMEWORK_WASM, async (route) => {
    const url = route.request().url();
    const count = (attempts.get(url) ?? 0) + 1;
    attempts.set(url, count);
    if (count === 1) {
      await route.abort('connectionreset');
    } else {
      await route.continue();
    }
  });

  await page.goto('/auth/login');
  await waitForAppReady(page);

  await expect(page.getByRole('heading', { name: 'Přihlášení' })).toBeVisible();
  expect(attempts.size, 'zdroje .wasm se opravdu stahovaly').toBeGreaterThan(5);
  expect([...attempts.values()].every((count) => count === 2), 'každý zdroj se stáhl na druhý pokus').toBe(true);
});

test('zdroj, který nejde stáhnout, se zkusí třikrát a pak start selže', async ({ page }) => {
  const attempts = new Map<string, number>();
  await page.route(FRAMEWORK_WASM, async (route) => {
    const url = route.request().url();
    attempts.set(url, (attempts.get(url) ?? 0) + 1);
    await route.abort('connectionreset');
  });

  await page.goto('/auth/login');
  // Aplikace zůstane na úvodní obrazovce „Načítání...“: start Blazoru selhal, nic se nevykreslilo.
  await expect.poll(() => [...attempts.values()].some((count) => count >= 3), { timeout: 20_000 }).toBe(true);
  await page.waitForTimeout(2_000);
  expect(Math.max(...attempts.values()), 'zdroj se zkusí nejvýš třikrát').toBe(3);
  await expect(page.locator('#app')).toContainText('Načítání...');
});
