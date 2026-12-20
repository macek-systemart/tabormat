import type { Page } from '@playwright/test';
import * as api from '../../support/api';
import { apiLogin } from '../../support/auth';
import { E2E, uniqueEmail } from '../../support/env';
import { catalogWords } from '../../support/eventWords';
import { expect, test } from '../../support/fixtures';
import {
  countMails,
  EXISTING_ACCOUNT_SUBJECT,
  expectSystemSender,
  waitForMailWithSubject,
  waitForNewMail,
  waitForVerificationCode,
} from '../../support/mailpit';
import { waitForAppReady } from '../../support/ready';
import { enterVerificationCode, loginViaForm, logoutViaMenu } from '../../support/ui';

// Autentizace přes UI: registrace rodiče (GDPR souhlas, validace; pořadatele zakládá první spuštění instance), přihlášení, odhlášení,
// zapomenuté heslo přes odkaz z e-mailu (Mailpit) a změna hesla.

async function openRegister(page: Page) {
  await page.goto('/auth/register');
  await waitForAppReady(page);
  await expect(page.getByRole('heading', { name: 'Registrace' })).toBeVisible();
}

async function fillCredentials(page: Page, email: string, password: string, confirm = password) {
  await page.getByLabel(/^E-mail/).fill(email);
  await page.getByLabel(/^Heslo/).fill(password);
  await page.getByLabel(/^Potvrzení hesla/).fill(confirm);
}

const consentDpa = (page: Page) => page.getByRole('checkbox', { name: /Zpracovatelskou smlouvou/ });
// Zásady platformy rodič ani pořadatel při registraci nepotvrzuje (jedna organizace na instanci): žádný takový checkbox neexistuje.
const consentPrivacy = (page: Page) => page.getByRole('checkbox', { name: /Zásadami ochrany osobních údajů/ });
const submitRegistration = (page: Page) => page.getByRole('button', { name: 'Zaregistrovat se' }).click();

test.describe('registrace', () => {
  test('registrace nabízí jen účet rodiče: bez volby role, polí pořadatele a zpracovatelské smlouvy', async ({ page, problems }) => {
    await openRegister(page);
    await expect(page.getByRole('radio'), 'žádná volba role').toHaveCount(0);
    await expect(page.getByRole('heading', { name: 'Profil organizace' })).toBeHidden();
    await expect(page.getByRole('heading', { name: 'Fakturační údaje' })).toBeHidden();
    await expect(consentDpa(page)).toBeHidden();
    await expect(page.getByLabel(/^Název organizace/)).toHaveCount(0);
    // Rodič při registraci nepotvrzuje nic: formulář nemá žádný souhlas.
    await expect(consentPrivacy(page)).toHaveCount(0);
    await expect(page.locator('form').getByRole('checkbox')).toHaveCount(0);
    problems.assertClean();
  });

  test('rodič: slabé heslo a neshodná hesla mají srozumitelné chyby, registrace nechce žádný souhlas, registrovaný e-mail odpoví jako nový', async ({ page, problems, request }) => {
    const existing = await api.registerParent(request);
    const email = uniqueEmail('parent');
    await openRegister(page);

    await fillCredentials(page, email, 'kratke');
    await submitRegistration(page);
    await expect(page.getByText('Heslo musí mít alespoň 8 znaků')).toBeVisible();

    await fillCredentials(page, email, E2E.password, `${E2E.password}x`);
    await submitRegistration(page);
    await expect(page.getByText('Hesla se neshodují')).toBeVisible();

    // Registrovaný e-mail (D-059, B-010): stejná odpověď a obrazovka jako pro nový e-mail (žádné 409, nic neprozradí);
    // jen majitel schránky dostane e-mail „Účet s tímto e-mailem už máte“.
    await fillCredentials(page, existing.email, E2E.password);
    await submitRegistration(page);
    await expect(page.getByRole('heading', { level: 1, name: 'Ověřte svůj e-mail' })).toBeVisible();
    await expect(page.locator('[data-register-verification]')).toContainText(existing.email);
    await expect(page).toHaveURL(/\/auth\/register$/);
    const notice = await waitForMailWithSubject(request, existing.email, EXISTING_ACCOUNT_SUBJECT);
    expect(notice.HTML, 'upozornění vede na přihlášení a zapomenuté heslo').toContain('/auth/forgot-password');
    // Účtové e-maily odcházejí z adresy instance bez Reply-To, ne s Reply-To pořadatele.
    await expectSystemSender(request, notice);

    // „Upravit registraci“ → oprava e-mailu → kód z e-mailu → rodič je ověřený a přihlášený v katalogu.
    await page.getByRole('button', { name: 'Zadali jste špatný e-mail? Upravit registraci' }).click();
    await fillCredentials(page, email, E2E.password);
    await submitRegistration(page);
    await expect(page.locator('[data-register-verification]')).toContainText(email);
    await enterVerificationCode(page, await waitForVerificationCode(request, email));
    await expect(page).toHaveURL(/\/parent\/camps$/);
    await waitForAppReady(page);
    await expect(page.getByRole('heading', { level: 1, name: `Katalog ${(await catalogWords(request)).genitive}` })).toBeVisible();
    problems.assertClean();
  });
});

test.describe('přihlášení a odhlášení', () => {
  test('špatné heslo ukáže chybu, správné přihlásí; odhlášení zruší přístup k chráněným stránkám', async ({ page, problems, request }) => {
    const parent = await api.registerParent(request);
    await page.goto('/auth/login');
    await waitForAppReady(page);

    // Prázdný formulář: klientská validace, žádný požadavek na API.
    await page.getByRole('button', { name: 'Přihlásit se', exact: true }).click();
    await expect(page.getByText('E-mail je povinný')).toBeVisible();
    await expect(page.getByText('Heslo je povinné')).toBeVisible();

    problems.allowStatus('/api/auth/login', 401); // záměrně špatné heslo
    await page.getByLabel(/^E-mail/).fill(parent.email);
    await page.getByLabel(/^Heslo/).fill('Spatne-Heslo-123!');
    await page.getByRole('button', { name: 'Přihlásit se', exact: true }).click();
    await expect(page.getByRole('alert').filter({ hasText: 'Neplatný e-mail nebo heslo' })).toBeVisible();
    await expect(page).toHaveURL(/\/auth\/login$/);

    await page.getByLabel(/^Heslo/).fill(E2E.password);
    await page.getByRole('button', { name: 'Přihlásit se', exact: true }).click();
    await expect(page).toHaveURL(/\/parent\/camps$/);
    await waitForAppReady(page);

    await logoutViaMenu(page);
    await expect.poll(() => page.evaluate(() => localStorage.getItem('authToken'))).toBeNull();

    // Po odhlášení chráněná stránka vede zpět na přihlášení (s návratovou adresou).
    await page.goto('/parent/applications');
    await expect(page).toHaveURL(/\/auth\/login\?returnUrl=%2Fparent%2Fapplications$/);
    await waitForAppReady(page);
    await expect(page.getByRole('heading', { name: 'Přihlášení' })).toBeVisible();
    // Odhlásil se sám: žádné „Platnost přihlášení vypršela“ (B-072).
    await expect(page.locator('[data-session-expired]')).toHaveCount(0);
    problems.assertClean();
  });

  test('návratová adresa: po přihlášení se uživatel vrátí na původně požadovanou stránku', async ({ page, problems, request }) => {
    const parent = await api.registerParent(request);
    await page.goto('/parent/applications');
    await expect(page).toHaveURL(/\/auth\/login\?returnUrl=/);
    await waitForAppReady(page);
    // Návštěvník žádnou relaci neměl: přihlášení nemluví o vypršení (B-072).
    await expect(page.locator('[data-session-expired]')).toHaveCount(0);
    await page.getByLabel(/^E-mail/).fill(parent.email);
    await page.getByLabel(/^Heslo/).fill(E2E.password);
    await page.getByRole('button', { name: 'Přihlásit se', exact: true }).click();
    await expect(page).toHaveURL(/\/parent\/applications$/);
    await waitForAppReady(page);
    await expect(page.getByRole('heading', { level: 1, name: 'Moje přihlášky' })).toBeVisible();
    problems.assertClean();
  });
});

test.describe('heslo', () => {
  test('zapomenuté heslo: odkaz z e-mailu funguje napoprvé, nastaví nové heslo a staré přestane platit', async ({ page, problems, request }) => {
    const parent = await api.registerParent(request);
    const newPassword = 'E2e-Nove-Heslo-456!';

    const before = await countMails(request, parent.email);
    await page.goto('/auth/forgot-password');
    await waitForAppReady(page);
    await page.getByLabel(/^E-mail/).fill(parent.email);
    await page.getByRole('button', { name: 'Odeslat odkaz' }).click();
    await expect(page.getByText('Pokud účet existuje, odeslali jsme odkaz na reset hesla.')).toBeVisible();
    const mail = await waitForNewMail(request, parent.email, before);
    expect(mail.Subject).toBe('Tabormat – žádost o reset hesla');
    const href = /href="([^"]*\/auth\/reset-password#token=[^"]+)"/.exec(mail.HTML)?.[1];
    expect(href, 'e-mail obsahuje odkaz na reset hesla').toBeTruthy();
    const link = href!.replace(/&amp;/g, '&');
    // B-155: token nese fragment, který prohlížeč serveru neposílá (access log, Referer), ne query string.
    expect(link.startsWith(`${E2E.appUrl}/auth/reset-password#token=`), `odkaz míří na frontend: ${link}`).toBe(true);
    // Token je Base64Url (256 bitů, bez '+', '/' a '='): v adrese se nic nepřekóduje, takže každý odkaz
    // funguje hned napoprvé — test proto žádost neopakuje.
    const token = link.slice(link.indexOf('#token=') + '#token='.length);
    expect(token, 'token je URL-safe Base64Url').toMatch(/^[A-Za-z0-9_-]{43}$/);
    // Co jde serveru: adresa bez fragmentu (Playwright ho k URL navigace přidává, prohlížeč ho neposílá) a Referer.
    const requestsWithToken: string[] = [];
    page.on('request', (r) => {
      if (r.url().split('#')[0].includes(token) || (r.headers()['referer'] ?? '').includes(token)) requestsWithToken.push(r.url());
    });

    await page.goto(link);
    await waitForAppReady(page);
    await expect(page.getByRole('heading', { name: 'Nastavení nového hesla' })).toBeVisible();
    await expect(page, 'stránka token z adresy smaže').toHaveURL(/\/auth\/reset-password$/);
    await page.getByLabel(/^Nové heslo/).fill(newPassword);
    await page.getByLabel(/^Potvrzení hesla/).fill(newPassword);
    await page.getByRole('button', { name: 'Nastavit nové heslo' }).click();
    await expect(page).toHaveURL(/\/auth\/login$/);

    // Použitý odkaz stránka odmítne hned při otevření (B-030), bez formuláře.
    await page.goto(link);
    await waitForAppReady(page);
    await expect(page.getByText('Odkaz vypršel nebo už byl použit – požádejte o nový.')).toBeVisible();
    await expect(page.getByRole('button', { name: 'Nastavit nové heslo' })).toHaveCount(0);

    await loginViaForm(page, parent.email, newPassword, '/parent/camps');
    const old = await request.post(`${E2E.apiUrl}/api/auth/login`, { data: { email: parent.email, password: E2E.password } });
    expect(old.status(), 'staré heslo po resetu neplatí').toBe(401);
    expect(requestsWithToken, 'token nejde v adrese ani v hlavičce Referer žádného požadavku').toEqual([]);
    problems.assertClean();
  });

  test('zapomenuté heslo bez e-mailu: klientská validace, žádný požadavek na API', async ({ page, problems }) => {
    let calls = 0;
    page.on('request', (r) => {
      if (/\/api\/auth\/forgot-password/i.test(r.url())) calls++;
    });
    await page.goto('/auth/forgot-password');
    await waitForAppReady(page);
    await page.getByRole('button', { name: 'Odeslat odkaz' }).click();
    await expect(page.getByText('E-mail je povinný')).toBeVisible();
    expect(calls).toBe(0);
    problems.assertClean();
  });

  // B-030: odkaz se ověří hned při otevření stránky (POST …/reset-password/validate odpoví 200 i pro neplatný token),
  // takže uživatel nevyplňuje hesla k odkazu, který už nejde použít.
  test('neplatný token pro reset hesla ukáže srozumitelnou chybu hned při otevření', async ({ page, problems }) => {
    await page.goto('/auth/reset-password#token=e2e-neplatny-token');
    await waitForAppReady(page);
    await expect(page.getByText('Odkaz vypršel nebo už byl použit – požádejte o nový.')).toBeVisible();
    await expect(page.getByRole('link', { name: 'Požádat o nový odkaz' })).toHaveAttribute('href', '/auth/forgot-password');
    await expect(page.getByLabel(/^Nové heslo/)).toHaveCount(0);
    await expect(page.getByRole('button', { name: 'Nastavit nové heslo' })).toHaveCount(0);
    problems.assertClean();
  });

  // Nový odkaz vložený do karty, kde stránka hlásí neplatný odkaz, mění jen fragment: prohlížeč stránku znovu nenačte a Blazor stránce bez
  // parametrů nic nenastaví, takže nový token si stránka musí vzít sama z adresy (dřív zůstala chyba starého odkazu a token v adresním řádku).
  test('nový odkaz otevřený přes stránku s neplatným odkazem se ověří a ukáže formulář', async ({ page, problems, request }) => {
    const parent = await api.registerParent(request);
    await page.goto('/auth/reset-password#token=e2e-neplatny-token');
    await waitForAppReady(page);
    await expect(page.getByText('Odkaz vypršel nebo už byl použit – požádejte o nový.')).toBeVisible();
    await expect(page).toHaveURL(/\/auth\/reset-password$/);

    const before = await countMails(request, parent.email);
    await request.post(`${E2E.apiUrl}/api/auth/forgot-password`, { data: { email: parent.email } });
    const mail = await waitForNewMail(request, parent.email, before);
    const link = /href="([^"]*\/auth\/reset-password#token=[^"]+)"/.exec(mail.HTML)![1].replace(/&amp;/g, '&');

    await page.evaluate(() => ((window as unknown as { e2eSameDocument: boolean }).e2eSameDocument = true));
    await page.goto(link);
    await expect(page.getByRole('button', { name: 'Nastavit nové heslo' })).toBeVisible();
    await expect(page.getByText('Odkaz vypršel nebo už byl použit – požádejte o nový.')).toHaveCount(0);
    await expect(page, 'stránka token z adresy smaže').toHaveURL(/\/auth\/reset-password$/);
    expect(await page.evaluate(() => (window as unknown as { e2eSameDocument?: boolean }).e2eSameDocument), 'stejný dokument, žádné nové načtení').toBe(true);
    problems.assertClean();
  });

  test('změna hesla: špatné aktuální heslo je odmítnuto, správné heslo změní', async ({ page, problems, request }) => {
    const org = await api.registerOrganizer(request);
    const newPassword = 'E2e-Zmenene-Heslo-789!';
    await loginViaForm(page, org.email, E2E.password, '/organizer/dashboard');
    await page.goto('/auth/change-password');
    await waitForAppReady(page);

    problems.allowStatus('/api/auth/change-password', 400); // záměrně špatné aktuální heslo
    await page.getByLabel(/^Aktuální heslo/).fill('Spatne-Heslo-123!');
    await page.getByLabel(/^Nové heslo/).fill(newPassword);
    await page.getByLabel(/^Potvrzení nového hesla/).fill(newPassword);
    await page.getByRole('button', { name: 'Změnit heslo' }).click();
    await expect(page.getByRole('alert').filter({ hasText: 'Aktuální heslo je nesprávné.' })).toBeVisible();

    await page.getByLabel(/^Aktuální heslo/).fill(E2E.password);
    await page.getByRole('button', { name: 'Změnit heslo' }).click();
    // Po změně aplikace vrací uživatele na jeho úvodní stránku.
    await expect(page).toHaveURL(/\/organizer\/dashboard$/);

    expect((await apiLogin(request, org.email, newPassword)).role).toBe('Organizer');
    const old = await request.post(`${E2E.apiUrl}/api/auth/login`, { data: { email: org.email, password: E2E.password } });
    expect(old.status(), 'staré heslo po změně neplatí').toBe(401);
    problems.assertClean();
  });
});
