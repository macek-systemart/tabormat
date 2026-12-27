import { expect, test } from '@playwright/test';
import { call, registerOrganizer, registerParent } from '../../support/api';
import { apiLogin } from '../../support/auth';
import { querySql } from '../../support/db';
import { E2E, uniqueEmail } from '../../support/env';
import { waitForMailWithSubject, waitForVerificationLink } from '../../support/mailpit';
import { shot } from '../../support/manual';
import { onPicture, openMain, PHONE, SAMPLE } from '../../support/manualMain';
import { blur } from '../../support/manualOrganizer';
import { waitForAppReady } from '../../support/ready';

// Demo účty nezakládá ani nemění, proto je celá kapitola z hlavní instance stacku.

const card = '[data-auth-card]';

test('účet: registrace a ověření e-mailu', async ({ page, request }) => {
  await page.setViewportSize(PHONE);
  const email = uniqueEmail('parent');
  await openMain(page, '/auth/register');
  const submit = page.getByRole('button', { name: 'Zaregistrovat se' });
  await page.getByLabel(/^E-mail/).fill(email);
  await page.getByLabel(/^Heslo/).fill(E2E.password);
  await page.getByLabel(/^Potvrzení hesla/).fill(E2E.password);
  await blur(page);
  await onPicture(page, { [email]: SAMPLE.parent });
  await shot(page, 'ucet-registrace', { of: page.locator(card), mark: submit });

  await submit.click();
  const code = page.getByLabel(/^Ověřovací kód/);
  await code.fill('482913');
  await blur(page);
  await onPicture(page, { [email]: SAMPLE.parent });
  await shot(page, 'ucet-kod', { of: page.locator(card), mark: code });

  await page.setViewportSize({ width: 1200, height: 750 });
  await page.goto(await waitForVerificationLink(request, email));
  await waitForAppReady(page);
  const password = page.locator('[data-verification-password]');
  await page.getByLabel(/^Heslo/).fill(E2E.password);
  const real = await page.getByLabel(/^Ověřovací kód/).inputValue();
  await blur(page);
  await onPicture(page, { [email]: SAMPLE.parent, [real]: '482913' });
  await shot(page, 'ucet-odkaz', { of: page.locator(card), mark: password });
});

test('účet: potvrzení při registraci', async ({ page, request }) => {
  const [owner] = await querySql<{ email: string }>(
    `SELECT u."Email" AS email FROM "Organizers" o JOIN "Users" u ON u."Id" = o."UserId" ORDER BY o."CreatedAt", o."Id" LIMIT 1`,
  );
  const session = await apiLogin(request, owner.email, E2E.password);
  const current = await (await call(request, 'GET', '/api/legal/privacy-policy')).json();
  const update = async (text: string | null, expectedVersion: number) =>
    (await call(request, 'PUT', `/api/organizers/${session.organizerId}/registration-notice`, { session, data: { text, expectedVersion } })).json();
  const notice = await update('Potvrzuji, že jsem se seznámil/a se zásadami ochrany osobních údajů.', current.registrationNoticeVersion);
  try {
    await page.setViewportSize(PHONE);
    await openMain(page, '/auth/register');
    await shot(page, 'ucet-potvrzeni', { of: page.locator('[data-registration-notice]') });
  } finally {
    await update(current.registrationNotice ?? null, notice.registrationNoticeVersion);
  }
});

test('účet: přihlášení a obnova hesla', async ({ page, request }) => {
  const parent = await registerParent(request);
  await openMain(page, '/auth/login');
  await page.getByLabel(/^E-mail/).fill(SAMPLE.parent);
  await page.getByLabel(/^Heslo/).fill(E2E.password);
  await blur(page);
  // Pod formulářem jsou dva další způsoby přihlášení; Google je tu zapnutý klientem falešného Googlu (global-setup).
  await shot(page, 'ucet-prihlaseni', {
    of: page.locator(card),
    mark: [page.getByRole('button', { name: 'Pokračovat přes Google' }), page.getByRole('button', { name: 'Přihlásit se přístupovým klíčem' })],
  });

  await page.getByRole('link', { name: 'Zapomněli jste heslo?' }).click();
  const send = page.getByRole('button', { name: 'Odeslat odkaz' });
  await page.getByLabel(/^E-mail/).fill(parent.email);
  await blur(page);
  await onPicture(page, { [parent.email]: SAMPLE.parent });
  await shot(page, 'ucet-zapomenute-heslo', { of: page.locator(card), mark: send });
  await page.getByLabel(/^E-mail/).fill(parent.email);
  await send.click();
  await expect(page.locator(card)).toContainText('Pokud účet existuje');

  const mail = await waitForMailWithSubject(request, parent.email, 'reset hesla');
  await page.goto(/href="([^"]*\/auth\/reset-password#token=[^"]+)"/.exec(mail.HTML)![1].replace(/&amp;/g, '&'));
  await waitForAppReady(page);
  await page.getByLabel(/^Nové heslo/).fill(E2E.password);
  await page.getByLabel(/^Potvrzení hesla/).fill(E2E.password);
  await blur(page);
  await shot(page, 'ucet-nove-heslo', { of: page.locator(card), mark: page.getByRole('button', { name: 'Nastavit nové heslo' }) });
});

test('účet: změna hesla a smazání účtu', async ({ page, request }) => {
  const parent = await registerParent(request);
  await openMain(page, '/parent/camps', parent);
  await page.getByRole('button', { name: /uživatelské menu/i }).click();
  await onPicture(page, { [parent.email]: SAMPLE.parent });
  await shot(page, 'ucet-nabidka', { of: page.getByRole('menu'), mark: page.locator('[data-change-password-link]'), padding: 72 });

  await page.locator('[data-change-password-link]').click();
  await waitForAppReady(page);
  await page.setViewportSize({ width: 1200, height: 1300 });
  await page.getByLabel(/^Aktuální heslo/).fill(E2E.password);
  await page.getByLabel(/^Nové heslo/).fill(E2E.password);
  await page.getByLabel(/^Potvrzení nového hesla/).fill(E2E.password);
  await blur(page);
  const change = page.locator('div.rounded-xl').filter({ has: page.getByRole('heading', { level: 1, name: 'Změna hesla' }) });
  await shot(page, 'ucet-zmena-hesla', { of: change, mark: page.getByRole('button', { name: 'Změnit heslo' }) });
  const deletion = page.locator('[data-account-deletion]');
  await deletion.getByLabel(/^Heslo pro potvrzení/).fill(E2E.password);
  await deletion.getByRole('checkbox', { name: /^Rozumím/ }).check();
  await blur(page);
  await shot(page, 'ucet-smazani', { of: deletion, mark: deletion.getByRole('button', { name: 'Smazat účet' }) });
});

test('účet: platné klíče API po změně hesla', async ({ page, request }) => {
  const organizer = await registerOrganizer(request);
  await call(request, 'POST', '/api/api-keys', {
    session: organizer,
    data: { name: 'Účetní program', access: 'Read', password: E2E.password },
    expectStatus: 201,
  });
  await openMain(page, '/auth/change-password', organizer);
  await page.getByLabel(/^Aktuální heslo/).fill(E2E.password);
  await page.getByLabel(/^Nové heslo/).fill(`${E2E.password}2`);
  await page.getByLabel(/^Potvrzení nového hesla/).fill(`${E2E.password}2`);
  await page.getByRole('button', { name: 'Změnit heslo' }).click();
  const notice = page.locator('[data-working-api-keys]');
  await expect(notice).toContainText('Dál platí 1 klíč REST API');
  await blur(page);
  await shot(page, 'ucet-klice-api', { of: notice, mark: notice.getByRole('link', { name: 'Zkontrolovat klíče API' }) });
});
