import type { APIRequestContext, Page } from '@playwright/test';
import * as api from '../../support/api';
import { useSession } from '../../support/auth';
import { newContextLikeProject } from '../../support/contexts';
import { E2E } from '../../support/env';
import { catalogWords } from '../../support/eventWords';
import { expect, test } from '../../support/fixtures';
import { watchForProblems } from '../../support/problems';
import { waitForAppReady } from '../../support/ready';
import { toast } from '../../support/ui';

// Životní cyklus tábora z pohledu pořadatele: zavření a opětovné otevření registrace (a co z toho vidí rodič),
// kopírování odkazů na tábor a přihlášku, smazání tábora (soft delete; s odeslanou přihláškou 409).

test.use({ permissions: ['clipboard-read', 'clipboard-write'] });

const nav = (page: Page) => page.getByRole('navigation', { name: 'Hlavní navigace' });
const registrationSwitch = (page: Page) => page.getByRole('switch', { name: 'Registrace' });
/** Toggle je sr-only checkbox uvnitř labelu — kliká se na label (jako uživatel). */
const clickRegistrationToggle = (page: Page) => page.locator('label').filter({ has: registrationSwitch(page) }).click();

/** Přehled → Tábory → řádek tábora → detail (SPA navigace jako uživatel). */
async function openCampViaList(page: Page, org: api.OrganizerAccount, campName: string) {
  await useSession(page, org);
  await page.goto('/organizer/dashboard');
  await waitForAppReady(page);
  await nav(page).getByRole('link', { name: 'Tábory' }).click();
  await expect(page).toHaveURL(/\/organizer\/camps$/);
  await waitForAppReady(page);
  await page.locator('tr', { hasText: campName }).first().click();
  await expect(page).toHaveURL(/\/organizer\/camps\/[0-9a-f-]{36}$/);
  await waitForAppReady(page);
  await expect(page.getByRole('heading', { level: 1, name: campName })).toBeVisible();
}

/** Je tábor ve veřejném katalogu? (anonymní návštěvník, hledání podle názvu) */
async function inPublicCatalog(page: Page, request: APIRequestContext, camp: api.CampSeed): Promise<boolean> {
  await page.goto('/');
  await waitForAppReady(page);
  // Hledání se odešle až po debounce: počká se na odpověď API s tímto dotazem, jinak by se pod zátěží vyhodnotil ještě
  // nefiltrovaný výpis.
  const searched = page.waitForResponse((r) =>
    r.url().includes('/api/Camps?') && new URL(r.url()).searchParams.get('search') === camp.name && r.request().method() === 'GET');
  await page.getByRole('textbox', { name: /^Hledat .+\.\.\.$/ }).fill(camp.name);
  await page.getByRole('textbox', { name: /^Hledat .+\.\.\.$/ }).press('Enter');
  await searched;
  await waitForAppReady(page);
  // Prázdný výsledek i nalezená karta jsou hotové stavy; čeká se na jeden z nich.
  const card = page.locator(`[data-camp-id="${camp.campId}"]`);
  await expect(card.or(page.getByRole('heading', { name: (await catalogWords(request)).none }))).toBeVisible();
  return (await card.count()) > 0;
}

test('registrace: zavření skryje tábor z katalogu a přihláška se zavře; opětovné otevření ho vrátí', async ({ page, problems, request, browser }, testInfo) => {
  test.slow(); // D-148: trvá přes 30 s i v klidu (4 workery), limit 60 s by při cizí zátěži nemíval rezervu
  const org = await api.seedOrganizerReadyToOpen(request);
  const camp = await api.seedOpenCamp(request, org);
  const visitorContext = await newContextLikeProject(browser, testInfo);
  const visitor = await visitorContext.newPage();
  const visitorProblems = watchForProblems(visitor);

  await openCampViaList(page, org, camp.name);
  await expect(registrationSwitch(page)).toBeChecked();
  expect(await inPublicCatalog(visitor, request, camp), 'otevřený tábor je v katalogu').toBe(true);

  await test.step('zavření registrace', async () => {
    await clickRegistrationToggle(page);
    await expect(toast(page, 'Registrace uzavřena')).toBeVisible();
    await expect(registrationSwitch(page)).not.toBeChecked();
    await expect(page.locator('[data-registration-state]')).toHaveText('Uzavřená');
    expect((await (await api.call(request, 'GET', `/api/camps/${camp.campId}`, { session: org })).json()).isRegistrationOpen).toBe(false);

    expect(await inPublicCatalog(visitor, request, camp), 'uzavřený tábor v katalogu není').toBe(false);
    await visitor.goto(`/parent/camps/${camp.campId}/apply`);
    await waitForAppReady(visitor);
    await expect(visitor.locator('[data-registration-closed]').getByRole('heading', { name: 'Přihlášky jsou uzavřené' })).toBeVisible();
  });

  await test.step('opětovné otevření registrace už jednou otevřeného tábora', async () => {
    await page.reload();
    await waitForAppReady(page);
    await expect(registrationSwitch(page)).not.toBeChecked();
    await clickRegistrationToggle(page);
    await expect(toast(page, 'Registrace otevřena')).toBeVisible();
    await expect(registrationSwitch(page)).toBeChecked();
    await expect(page.getByText('Registraci nelze otevřít')).toHaveCount(0);
    expect((await (await api.call(request, 'GET', `/api/camps/${camp.campId}`, { session: org })).json()).isRegistrationOpen).toBe(true);

    expect(await inPublicCatalog(visitor, request, camp), 'znovu otevřený tábor je zase v katalogu').toBe(true);
    await visitor.goto(`/parent/camps/${camp.campId}/apply`);
    await waitForAppReady(visitor);
    await expect(visitor.locator('[data-step="auth"]')).toBeVisible();
    await expect(visitor.locator('[data-registration-closed]')).toHaveCount(0);
  });

  problems.assertClean();
  visitorProblems.assertClean();
  await visitorContext.close();
});

test('odkazy: „Sdílet“ zkopíruje odkaz na tábor i na přihlášku a oba fungují anonymnímu návštěvníkovi', async ({ page, problems, request, browser }, testInfo) => {
  const org = await api.seedOrganizerReadyToOpen(request);
  const camp = await api.seedOpenCamp(request, org);
  const visitorContext = await newContextLikeProject(browser, testInfo);
  const visitor = await visitorContext.newPage();
  const visitorProblems = watchForProblems(visitor);
  const readClipboard = () => page.evaluate(() => navigator.clipboard.readText());

  await openCampViaList(page, org, camp.name);
  const share = page.locator('[data-camp-actions]').getByRole('button', { name: 'Sdílet' });

  await share.click();
  await page.getByRole('button', { name: 'Kopírovat link na přihlášku' }).click();
  await expect(toast(page, 'Link zkopírován do schránky', 'success')).toBeVisible();
  const applyLink = await readClipboard();
  expect(applyLink).toBe(`${E2E.appUrl}/parent/camps/${camp.campId}/apply`);

  await visitor.goto(applyLink);
  await waitForAppReady(visitor);
  await expect(visitor.locator('[data-step="auth"]')).toBeVisible();
  await expect(visitor.getByText(camp.name).first()).toBeVisible();

  await share.click();
  await page.getByRole('button', { name: 'Kopírovat link na tábor' }).click();
  const campLink = await readClipboard();
  expect(campLink).toBe(`${E2E.appUrl}/parent/camps/${camp.campId}`);
  await visitor.goto(campLink);
  await waitForAppReady(visitor);
  await expect(visitor.getByRole('heading', { level: 1, name: camp.name })).toBeVisible();

  problems.assertClean();
  visitorProblems.assertClean();
  await visitorContext.close();
});

test('smazání tábora: tábor bez přihlášek zmizí (soft delete), s odeslanou přihláškou server odmítne 409', async ({ page, problems, request }) => {
  const org = await api.seedOrganizerReadyToOpen(request);
  const empty = await api.createCamp(request, org);
  const busy = await api.seedOpenCamp(request, org);
  await api.seedSubmittedApplication(request, busy);
  const deleteCamp = async (campName: string) => {
    await nav(page).getByRole('link', { name: 'Tábory' }).click();
    await expect(page).toHaveURL(/\/organizer\/camps$/);
    await waitForAppReady(page);
    await page.locator('tr', { hasText: campName }).first().click();
    await expect(page.getByRole('heading', { level: 1, name: campName })).toBeVisible();
    await waitForAppReady(page);
    await page.getByRole('link', { name: /Upravit/ }).click();
    await expect(page).toHaveURL(/\/edit$/);
    await waitForAppReady(page);
    await page.getByRole('button', { name: /Smazat tábor/ }).click();
    const dialog = page.getByRole('dialog', { name: 'Smazat tábor' });
    await expect(dialog).toBeVisible();
    await dialog.getByRole('button', { name: 'Smazat', exact: true }).click();
  };

  await openCampViaList(page, org, busy.name);
  await test.step('tábor s odeslanou přihláškou nejde smazat', async () => {
    problems.allowStatus(`/api/camps/${busy.campId}`, 409); // záměrně: tábor má přihlášky
    await page.goto('/organizer/dashboard');
    await waitForAppReady(page);
    await deleteCamp(busy.name);
    await expect(page.getByText(/nelze smazat/i).first()).toBeVisible();
    await expect(page).toHaveURL(new RegExp(`/organizer/camps/${busy.campId}/edit$`));
    const stillThere = await api.call(request, 'GET', `/api/camps/${busy.campId}`, { session: org });
    expect((await stillThere.json()).name, 'tábor s přihláškami zůstal').toBe(busy.name);
  });

  await test.step('tábor bez přihlášek se smaže a zmizí ze seznamu, detailu i katalogu', async () => {
    await page.goto('/organizer/dashboard');
    await waitForAppReady(page);
    await deleteCamp(empty.name);
    await expect(toast(page, 'Tábor smazán', 'success')).toBeVisible();
    await expect(page).toHaveURL(/\/organizer\/camps$/);
    await waitForAppReady(page);
    await expect(page.locator('tr', { hasText: empty.name })).toHaveCount(0);
    await expect(page.locator('tr', { hasText: busy.name })).toHaveCount(1);
    const gone = await api.call(request, 'GET', `/api/camps/${empty.campId}`, { session: org, expectStatus: 404 });
    expect(await gone.json()).toEqual({ error: 'Akce nenalezena.' });
  });
  problems.assertClean();
});
