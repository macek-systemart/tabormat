import type { Page } from '@playwright/test';
import * as api from '../../support/api';
import { useSession } from '../../support/auth';
import { E2E } from '../../support/env';
import { expect, test } from '../../support/fixtures';
import { expectNoHorizontalOverflow, seriousA11yViolations } from '../../support/quality';
import { waitForAppReady } from '../../support/ready';
import { toast } from '../../support/ui';

// Značka instance: jediná organizace instance je její značkou (název a logo v rozvržení, zkratka v titulku, barvy z `GET
// api/system/branding.css`, název a barva v manifestu), s žádnou nebo více organizacemi je značka neutrální (Tabormat, výchozí zelená).
// E2e stack má organizací víc (global-setup to zajistí), takže značku test podstrčí odpověďmi API; jak server značku určí a jaké barvy
// z ní odvodí, ověřují integrační testy BrandingTests a jednotkové BrandPaletteTests. Barva v profilu se ukáže hned jako náhled na celé
// stránce, který zmizí uložením nebo odchodem ze stránky.

/** Generovaný klient píše cestu podle kontraktu (`api/System/instance`), routování API velikost písmen nerozlišuje. */
const INSTANCE_REQUEST = /\/api\/system\/instance$/i;
const BRANDING_CSS = /\/api\/system\/branding\.css(\?.*)?$/;
const LOGO_REQUEST = /\/api\/organizers\/[^/]+\/logo(\?.*)?$/;
const LOGO_URL = '/api/organizers/00000000-0000-0000-0000-0000000000e2/logo?v=1';
const NEUTRAL_PRIMARY = '#13ec5b';

const BRAND = { organizationName: 'Orlíci Brno z.s.', shortName: 'Orlíci' };
/** Název, který se do záhlaví telefonu nevejde. */
const LONG_NAME = 'Turistický oddíl mládeže Orlíci při ZŠ Nové Město na Moravě, z.s.';
/** Barvy, které by server odvodil z modré: tady jen ověřitelné hodnoty, světlé a tmavé téma se liší v primary-strong. */
const BRAND_CSS =
  ':root{--color-primary:#1d4ed8;--color-on-primary:#ffffff;--color-primary-strong:#1d4ed8}' +
  ':root.dark{--color-primary:#1d4ed8;--color-on-primary:#ffffff;--color-primary-strong:#93c5fd}';

/** Instance s jedinou organizací Orlíci (nebo s jiným názvem, případně bez loga): její údaje, logo a stylopis značky. */
async function answerBrand(page: Page, brand: Partial<typeof BRAND> & { logoUrl?: string | null } = {}) {
  await page.route(INSTANCE_REQUEST, async (route) => {
    const real = await route.fetch();
    const body = (await real.json()) as Record<string, unknown>;
    await route.fulfill({ response: real, json: { ...body, ...BRAND, logoUrl: LOGO_URL, ...brand, brandColor: '#1D4ED8' } });
  });
  await page.route(LOGO_REQUEST, (route) => route.fulfill({ status: 200, contentType: 'image/png', body: api.tinyPng() }));
  await page.route(BRANDING_CSS, (route) => route.fulfill({ status: 200, contentType: 'text/css; charset=utf-8', body: BRAND_CSS }));
}

function token(page: Page, name: string): Promise<string> {
  return page.evaluate((n) => getComputedStyle(document.documentElement).getPropertyValue(`--color-${n}`).trim().toLowerCase(), name);
}

test('jediná organizace instance je její značkou v přihlášení, veřejném záhlaví, menu pořadatele, titulku i barvách', async ({ page, problems, world }) => {
  await answerBrand(page);

  await test.step('přihlášení: logo a název organizace místo stanu a Tabormatu, zkratka v titulku, tlačítko v barvě značky', async () => {
    await page.goto('/auth/login');
    await waitForAppReady(page);
    const logo = page.locator('a[data-auth-logo]');
    await expect(logo.locator('[data-brand-name]')).toHaveText(BRAND.organizationName);
    await expect(logo.locator('img[data-brand-logo]')).toHaveAttribute('src', LOGO_URL);
    await expect(logo.locator('[data-brand-icon]')).toHaveCount(0);
    await expect(page).toHaveTitle(`Přihlášení – ${BRAND.shortName}`);
    expect(await token(page, 'primary')).toBe('#1d4ed8');
    await expect(page.locator('button[type="submit"]')).toHaveCSS('background-color', 'rgb(29, 78, 216)');
    await expect(page.locator('button[type="submit"]')).toHaveCSS('color', 'rgb(255, 255, 255)');
  });

  await test.step('veřejné záhlaví', async () => {
    await page.goto('/');
    await waitForAppReady(page);
    await expect(page.locator('a[data-public-logo] [data-brand-name]')).toHaveText(BRAND.organizationName);
  });

  await test.step('menu pořadatele', async () => {
    await useSession(page, await world.session('organizer'));
    await page.goto('/organizer/dashboard');
    await waitForAppReady(page);
    await expect(page.locator('a[data-sidebar-logo] [data-brand-name]')).toHaveText(BRAND.organizationName);
    await expect(page).toHaveTitle(`Přehled – ${BRAND.shortName}`);
  });

  await test.step('AI asistent: konektor v Claude a texty nesou zkratku organizace', async () => {
    await page.goto('/ai-asistent');
    await waitForAppReady(page);
    await expect(page.locator('[data-ai-assistant-page]')).toContainText(`údaje v aplikaci ${BRAND.shortName}`);
    await expect(page.locator('[data-connector-name]')).toHaveText(BRAND.shortName);
    await expect(page.locator('[data-add-to-claude]')).toHaveAttribute('href', new RegExp(`[?&]connectorName=${encodeURIComponent(BRAND.shortName)}&`));
  });

  problems.assertClean();
});

// Záhlaví veřejných stránek: dlouhý název organizace ustoupí (vedle loga ho na telefonu nese jen odkaz pro čtečku, bez loga se zkrátí), přihlášení
// (a přihlášenému „Můj účet“) a přepínač tématu zůstanou celé ve viewportu telefonu. Neutrální „Tabormat“ se vejde vždy, proto to matice obrazovek nevidí.
test('dlouhý název organizace nevytlačí na telefonu přihlášení ze záhlaví', async ({ page, problems, request }) => {
  await page.setViewportSize({ width: 390, height: 844 });

  for (const logoUrl of [LOGO_URL, null]) {
    await page.unroute(INSTANCE_REQUEST);
    await answerBrand(page, { organizationName: LONG_NAME, logoUrl });
    for (const path of ['/', '/o-aplikaci']) {
      const where = `${path} ${logoUrl ? 's logem' : 'bez loga'}`;
      await page.goto(path);
      await waitForAppReady(page);
      await expect(page.locator('a[data-public-logo] [data-brand-name]')).toHaveText(LONG_NAME);
      await expect(page.locator('a[data-public-logo] img[data-brand-logo]')).toHaveCount(logoUrl ? 1 : 0);
      await expectNoHorizontalOverflow(page, `veřejné záhlaví ${where}`);
      await expect(page.locator('[data-login-link]'), `přihlášení na ${where}`).toBeInViewport({ ratio: 1 });
    }
  }

  await test.step('přihlášený rodič má celé „Můj účet“', async () => {
    await useSession(page, await api.registerParent(request));
    await page.goto('/o-aplikaci');
    await waitForAppReady(page);
    await expectNoHorizontalOverflow(page, 'veřejné záhlaví přihlášeného');
    await expect(page.locator('[data-dashboard-link]')).toBeInViewport({ ratio: 1 });
  });

  problems.assertClean();
});

// Stylopis značky stojí za app.css a jeho blok `:root.dark` přebije tmavé tokeny app.css (`.dark`), jinak by tmavé téma zůstalo zelené.
test('v tmavém tématu platí tmavé barvy značky', async ({ page, problems }) => {
  await answerBrand(page);
  await page.emulateMedia({ colorScheme: 'dark' });

  await page.goto('/auth/login');
  await waitForAppReady(page);
  await expect(page.locator('html')).toHaveClass(/\bdark\b/);
  expect(await token(page, 'primary-strong')).toBe('#93c5fd');
  expect(await token(page, 'primary')).toBe('#1d4ed8');

  problems.assertClean();
});

test('instance bez značky má výchozí zelenou, prázdný stylopis značky a manifest Tabormatu', async ({ page, problems, request }) => {
  await page.goto('/auth/login');
  await waitForAppReady(page);
  expect(await token(page, 'primary')).toBe(NEUTRAL_PRIMARY);
  await expect(page.locator('a[data-auth-logo] [data-brand-name]')).toHaveText('Tabormat');
  await expect(page.locator('a[data-auth-logo] [data-brand-icon]')).toBeVisible();
  await expect(page.locator('link#brand-css')).toHaveAttribute('href', 'api/system/branding.css');
  await expect(page.locator('link[rel="manifest"]')).toHaveAttribute('href', 'api/system/manifest.webmanifest');

  const css = await request.get(`${E2E.apiUrl}/api/system/branding.css`);
  expect(css.status()).toBe(200);
  expect(css.headers()['content-type']).toMatch(/^text\/css/);
  expect(await css.text(), 'bez značky nic nepřebíjí app.css').toBe('');

  const manifest = await request.get(`${E2E.apiUrl}/api/system/manifest.webmanifest`);
  expect(manifest.status()).toBe(200);
  expect(manifest.headers()['content-type']).toMatch(/^application\/manifest\+json/);
  expect(await manifest.json()).toMatchObject({ name: 'Tabormat', short_name: 'Tabormat', theme_color: NEUTRAL_PRIMARY, start_url: '/' });

  problems.assertClean();
});

test('barva organizace v profilu: náhled na celé stránce, varování u světlé, uložení a odchod náhled zruší', async ({ page, problems, request }) => {
  const org = await api.registerOrganizer(request);
  await useSession(page, org);
  await page.goto('/organizer/profile');
  await waitForAppReady(page);

  const look = page.locator('[data-profile-appearance]');
  const color = look.getByLabel(/^Barva organizace/);
  await expect(look.getByRole('heading', { level: 2, name: 'Vzhled' })).toBeVisible();
  await expect(color).toHaveValue('');

  await test.step('zvolená barva se hned ukáže na celé stránce', async () => {
    await color.fill('#B91C1C');
    await expect.poll(() => token(page, 'primary')).toBe('#b91c1c');
    await expect(page.locator('[data-save-profile]')).toHaveCSS('background-color', 'rgb(185, 28, 28)');
    expect(await seriousA11yViolations(page), 'axe-core: profil s náhledem barvy').toEqual([]);
  });

  await test.step('velmi světlá barva dostane varování, které uložení nebrání', async () => {
    await color.fill('#FFFFFF');
    await expect(look.locator('[data-brand-color-light]')).toContainText('Barva je hodně světlá');
    await color.fill('#1D4ED8');
    await expect(look.locator('[data-brand-color-light]')).toHaveCount(0);
  });

  await test.step('uložená barva je v profilu; instance s více organizacemi zůstane neutrální a náhled zmizí', async () => {
    await page.locator('[data-save-profile]').click();
    await expect(toast(page, 'Profil byl úspěšně uložen.', 'success')).toBeVisible();
    await expect(page.locator('style#brand-preview')).toHaveCount(0);
    await expect(page.locator('link#brand-css')).toHaveAttribute('href', /api\/system\/branding\.css\?v=\d+$/);
    await expect.poll(() => token(page, 'primary')).toBe(NEUTRAL_PRIMARY);
    await expect(color).toHaveValue('#1D4ED8');

    const profile = await (await api.call(request, 'GET', `/api/organizers/${org.organizerId}`, { session: org })).json();
    expect(profile.brandColor).toBe('#1D4ED8');
  });

  await test.step('neuložená barva nepřežije odchod ze stránky', async () => {
    await color.fill('#7C3AED');
    await expect.poll(() => token(page, 'primary')).toBe('#7c3aed');
    await page.locator('a[data-sidebar-logo]').click();
    await expect(page).toHaveURL(/\/organizer\/dashboard$/);
    await expect(page.locator('style#brand-preview')).toHaveCount(0);
    expect(await token(page, 'primary')).toBe(NEUTRAL_PRIMARY);
  });

  problems.assertClean();
});
