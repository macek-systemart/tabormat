import { expect, test } from '@playwright/test';
import { registerParent } from '../../support/api';
import { uniqueEmail } from '../../support/env';
import { continueWithGoogle, googleSubject } from '../../support/google';
import { waitForMail } from '../../support/mailpit';
import { shot } from '../../support/manual';
import { onPicture, openMain, SAMPLE } from '../../support/manualMain';
import { blur } from '../../support/manualOrganizer';
import { virtualAuthenticator } from '../../support/passkey';
import { waitForAppReady } from '../../support/ready';

// Karta Přihlašovací metody na stránce Heslo a účet. Přihlášení přes Google a přístupové klíče demo nenabízí, proto je scénář z hlavní instance stacku:
// Google je tam zapnutý klientem falešného Googlu (global-setup) a klíč dělá virtuální autentizátor prohlížeče.

const METHODS = '[data-sign-in-methods]';

test('účet: profil rodiče a kopie zpráv na účet', async ({ page, request }) => {
  const parent = await registerParent(request);
  const contact = uniqueEmail('kontakt');
  await openMain(page, '/auth/change-password', parent);
  const profile = page.locator('[data-parent-profile]');
  await profile.getByLabel('Jméno', { exact: true }).fill('Jana');
  await profile.getByLabel('Příjmení').fill('Svobodová');
  await profile.getByLabel('Telefon').fill('+420 000 111 222');
  await profile.getByLabel('Adresa').fill('Lesní 18, Jihlava');
  await profile.getByLabel('Vztah k dítěti').selectOption('Mother');
  const prefill = profile.getByLabel('Automaticky vyplnit jako zákonného zástupce');
  await prefill.check();
  await blur(page);
  await shot(page, 'ucet-profil', { of: profile, mark: profile.locator('[data-save-profile]') });

  const settings = page.locator('[data-parent-mail]');
  await settings.locator('[data-change-contact]').click();
  await settings.getByLabel(/^Nový kontaktní e-mail/).fill(contact);
  await settings.getByRole('button', { name: 'Poslat ověřovací kód' }).click();
  const mail = await waitForMail(request, contact, 'Ověřte kontaktní e-mail');
  const code = /\b[0-9]{6}\b/.exec(mail.Text || mail.HTML)?.[0];
  expect(code).toBeTruthy();
  await settings.getByLabel(/^Ověřovací kód/).fill(code!);
  await settings.getByRole('button', { name: 'Ověřit a nastavit adresu' }).click();
  const copy = settings.getByLabel('Posílat kopie i na přihlašovací e-mail');
  await copy.check();
  await blur(page);
  await onPicture(page, { [parent.email]: SAMPLE.parent, [contact]: 'rodina@tabormat.test' });
  await shot(page, 'ucet-kopie', { of: settings, mark: copy });
});

test('účet: Google a přístupový klíč v Přihlašovacích metodách', async ({ page, request }) => {
  const parent = await registerParent(request);
  await virtualAuthenticator(page);
  await page.setViewportSize({ width: 1200, height: 1400 });
  await openMain(page, '/auth/change-password', parent);

  const methods = page.locator(METHODS);
  await continueWithGoogle(page, { email: parent.email, sub: googleSubject() }, 'Propojit s Googlem');
  await waitForAppReady(page);
  await expect(page.locator('[data-google-state]')).toContainText('Propojený');

  const passkeys = methods.locator('[data-sign-in-method="passkeys"]');
  await passkeys.getByRole('button', { name: 'Přidat přístupový klíč' }).click();
  const add = passkeys.getByRole('button', { name: 'Přidat', exact: true });
  await passkeys.getByLabel('Název (nepovinný)').fill('Telefon');
  await blur(page);
  await onPicture(page, { [parent.email]: SAMPLE.parent });
  await shot(page, 'ucet-klic-pridani', { of: passkeys, mark: add });

  await add.click();
  await expect(passkeys.locator('[data-passkey-name]')).toHaveText(['Telefon']);
  await blur(page);
  await onPicture(page, { [parent.email]: SAMPLE.parent });
  await shot(page, 'ucet-metody', { of: methods, mark: [page.locator('[data-google-unlink]'), passkeys.locator('[data-passkey-delete]')] });
});

test('účet: účet bez hesla a nové přihlášení', async ({ page }) => {
  const email = uniqueEmail('parent');
  await page.setViewportSize({ width: 1200, height: 1100 });
  await openMain(page, '/auth/register');
  await continueWithGoogle(page, { email, sub: googleSubject() });
  await expect(page).toHaveURL(/\/parent\/camps$/);
  await waitForAppReady(page);
  await page.goto('/auth/change-password');
  await waitForAppReady(page);

  const methods = page.locator(METHODS);
  await expect(page.locator('[data-password-state]')).toContainText('nemá heslo');
  await blur(page);
  await onPicture(page, { [email]: SAMPLE.parent });
  await shot(page, 'ucet-bez-hesla', { of: methods, mark: page.locator('[data-set-password-open]') });

  // Po 15 minutách od přihlášení nabídne aplikace nové přihlášení. Stáří přihlášení se na stránce nedá urychlit, proto ho odpověď serveru jen předstírá.
  await page.route(/\/api\/account\/sign-in-methods$/i, async (route) => {
    const real = await route.fetch();
    await route.fulfill({ response: real, json: { ...(await real.json()), recentSignIn: false } });
  });
  await page.reload();
  await waitForAppReady(page);
  const deletion = page.locator('[data-account-deletion]');
  await expect(deletion.locator('[data-sign-in-again]')).toBeVisible();
  await blur(page);
  await onPicture(page, { [email]: SAMPLE.parent });
  await shot(page, 'ucet-prihlasit-znovu', { of: deletion, mark: deletion.locator('[data-sign-in-again]') });
});
