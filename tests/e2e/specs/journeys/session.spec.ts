import type { Page } from '@playwright/test';
import * as api from '../../support/api';
import { expiredAccessToken } from '../../support/auth';
import { newContextLikeProject } from '../../support/contexts';
import { E2E } from '../../support/env';
import { expect, test } from '../../support/fixtures';
import { watchForProblems } from '../../support/problems';
import { waitForAppReady } from '../../support/ready';
import { loginViaForm, toast } from '../../support/ui';

// Cesta přes relaci: prošlý access token se obnoví sám (refresh token), změna hesla odhlásí ostatní relace.
// Přihlašuje se formulářem a tokeny se mění přímo v localStorage (`useSession` by je při každém načtení dokumentu
// přepsal původními). Prošlý token je opravdový JWT s `exp` v minulosti (support/auth.ts): server ho odmítne s 401,
// frontend ho ale přečte, takže uživatel zůstává „přihlášený“ a obnovu spustí až první požadavek na API.

const tokens = (page: Page) =>
  page.evaluate(() => ({ access: localStorage.getItem('authToken'), refresh: localStorage.getItem('refreshToken') }));

/** Přepíše access token prošlým; refresh token zůstává. */
async function expireAccessToken(page: Page): Promise<string> {
  const { access } = await tokens(page);
  expect(access, 'uživatel je přihlášený').toBeTruthy();
  const expired = expiredAccessToken(access!);
  await page.evaluate((token) => localStorage.setItem('authToken', token), expired);
  return expired;
}

/** Zaznamená odpovědi obnovy relace (POST api/auth/refresh). */
function watchRefresh(page: Page): number[] {
  const statuses: number[] = [];
  page.on('response', (r) => {
    if (r.request().method() === 'POST' && r.url().toLowerCase().includes('/api/auth/refresh')) statuses.push(r.status());
  });
  return statuses;
}

const nav = (page: Page) => page.getByRole('navigation', { name: 'Hlavní navigace' });

test('prošlý access token se obnoví transparentně: stránka se načte, akce projde a tokeny se vymění', async ({ page, problems, request }) => {
  // Každý požadavek s prošlým tokenem dostane 401, na které frontend reaguje obnovou a opakováním požadavku — záměrné.
  problems.allowStatus('/api/', 401);
  const org = await api.seedOrganizerReadyToOpen(request);
  const camp = await api.seedOpenCamp(request, org);
  const application = await api.seedSubmittedApplication(request, camp);
  const refreshes = watchRefresh(page);

  await loginViaForm(page, application.parent.email, E2E.password, /\/parent\/camps$/);
  const first = await tokens(page);

  // 1) Načtení stránky s prošlým tokenem: seznam přihlášek se zobrazí bez přesměrování na přihlášení.
  const expired1 = await expireAccessToken(page);
  await page.goto('/parent/applications');
  await waitForAppReady(page);
  const row = page.locator(`tr[data-application-row][data-application-id="${application.applicationId}"]`);
  await expect(row, 'seznam se načetl i s prošlým access tokenem').toContainText(camp.name);
  await expect(page).toHaveURL(/\/parent\/applications$/);
  // Nadpis stránky je vidět hned, obnova relace (401 → refresh → opakování) doběhne asynchronně: počká se na ni.
  await expect.poll(() => refreshes, { message: 'relace se obnovila právě jednou, úspěšně' }).toEqual([200]);
  const second = await tokens(page);
  expect(second.access, 'access token není ten prošlý').not.toBe(expired1);
  expect(second.refresh, 'refresh token se otočil').not.toBe(first.refresh);
  const claims = JSON.parse(Buffer.from(second.access!.split('.')[1], 'base64url').toString('utf8')) as { exp: number };
  expect(claims.exp * 1000, 'nový access token platí').toBeGreaterThan(Date.now());

  // 2) Prošlý token uprostřed práce (bez znovunačtení): přechod na detail a zrušení přihlášky projdou.
  await expireAccessToken(page);
  await row.locator('a[data-open-detail]').click();
  await expect(page).toHaveURL(new RegExp(`/parent/applications/${application.applicationId}$`));
  await waitForAppReady(page);
  await expect(page.getByRole('heading', { level: 1, name: camp.name })).toBeVisible();
  await expireAccessToken(page);
  await page.locator('[data-cancel-application]').click();
  await page.getByRole('dialog', { name: 'Zrušení přihlášky' }).getByRole('button', { name: 'Ano, zrušit' }).click();
  await expect(toast(page, 'Přihláška byla zrušena.', 'success')).toBeVisible();
  await expect(page).toHaveURL(new RegExp(`/parent/applications/${application.applicationId}$`));
  await expect.poll(() => refreshes, { message: 'každé vypršení tokenu vyřešila jedna úspěšná obnova' }).toEqual([200, 200, 200]);
  const detail = await (await api.call(request, 'GET', `/api/applications/${application.applicationId}`, { session: application.parent })).json();
  expect(detail.status, 'akce provedená po obnově se opravdu uložila').toBe('Cancelled');
  problems.assertClean();
});

test('změna hesla v jednom prohlížeči odhlásí ostatní relace; změnu provádějící relace pokračuje', async ({ page, problems, request, browser }, testInfo) => {
  test.slow(); // D-148: trvá přes 30 s i v klidu (4 workery), limit 60 s by při cizí zátěži nemíval rezervu
  const parent = await api.registerParent(request);
  const newPassword = 'E2e-Nove-Heslo-456!';
  const otherContext = await newContextLikeProject(browser, testInfo);
  const other = await otherContext.newPage();
  const otherProblems = watchForProblems(other);
  // Druhý prohlížeč má po změně hesla odvolané tokeny: jeho požadavek s prošlým access tokenem i pokus o obnovu dostanou
  // 401 — záměrné.
  otherProblems.allowStatus('/api/', 401);
  const otherRefreshes = watchRefresh(other);
  const refreshes = watchRefresh(page);
  // Měnící prohlížeč pošle po ručním vypršení access tokenu jeden požadavek, který dostane 401 a po obnově se zopakuje — záměrné.
  problems.allowStatus('/api/', 401);

  await test.step('rodič je přihlášen ve dvou prohlížečích', async () => {
    await loginViaForm(page, parent.email, E2E.password, /\/parent\/camps$/);
    await loginViaForm(other, parent.email, E2E.password, /\/parent\/camps$/);
  });

  await test.step('v prvním prohlížeči změní heslo a zůstane přihlášený', async () => {
    await page.goto('/auth/change-password');
    await waitForAppReady(page);
    await page.getByLabel(/^Aktuální heslo/).fill(E2E.password);
    await page.getByLabel(/^Nové heslo/).fill(newPassword);
    await page.getByLabel(/^Potvrzení nového hesla/).fill(newPassword);
    await page.getByRole('button', { name: 'Změnit heslo' }).click();
    await expect(page).toHaveURL(/\/parent\/camps$/);
    await waitForAppReady(page);
    // Změna vydala volajícímu nový pár tokenů: i s prošlým access tokenem se relace obnoví a pokračuje.
    await expireAccessToken(page);
    await nav(page).getByRole('link', { name: 'Moje přihlášky' }).click();
    await expect(page).toHaveURL(/\/parent\/applications$/);
    await waitForAppReady(page);
    await expect(page.getByRole('heading', { level: 1, name: 'Moje přihlášky' })).toBeVisible();
    await expect.poll(() => refreshes, { message: 'relace měnícího hesla se obnovila novým refresh tokenem' }).toEqual([200]);
  });

  await test.step('druhý prohlížeč po vypršení access tokenu skončí na přihlášení a tokeny zmizí', async () => {
    // Změna hesla odvolala refresh tokeny druhé relace. Aby test nezávisel na tom, jestli server odmítne i její dosud
    // platný access token (razítko zabezpečení, D-042), vyrobí se prošlý: požadavek dostane 401, obnova selže a relace skončí.
    await expireAccessToken(other);
    await nav(other).getByRole('link', { name: 'Moje přihlášky' }).click();
    await expect(other).toHaveURL(/\/auth\/login\?returnUrl=%2Fparent%2Fapplications$/);
    await waitForAppReady(other);
    await expect(other.getByRole('heading', { name: 'Přihlášení' })).toBeVisible();
    // B-072: přihlášení řekne, proč tu uživatel je (relaci ukončil server, ne on sám).
    await expect(other.locator('[data-session-expired] p')).toHaveText('Platnost přihlášení vypršela, přihlaste se prosím znovu.');
    expect(otherRefreshes, 'obnova revokovaným refresh tokenem selhala').toHaveLength(1);
    expect(otherRefreshes[0]).toBeGreaterThanOrEqual(400);
    expect(await tokens(other), 'v odhlášeném prohlížeči nezůstaly žádné tokeny').toEqual({ access: null, refresh: null });
  });

  await test.step('staré heslo neplatí, nové přihlásí i druhý prohlížeč a vrátí ho na původní stránku', async () => {
    const old = await request.post(`${E2E.apiUrl}/api/auth/login`, { data: { email: parent.email, password: E2E.password } });
    expect(old.status(), 'staré heslo po změně neplatí').toBe(401);
    await other.getByLabel(/^E-mail/).fill(parent.email);
    await other.getByLabel(/^Heslo/).fill(newPassword);
    await other.getByRole('button', { name: 'Přihlásit se', exact: true }).click();
    await expect(other).toHaveURL(/\/parent\/applications$/);
    await waitForAppReady(other);
  });

  problems.assertClean();
  otherProblems.assertClean();
  await otherContext.close();
});
