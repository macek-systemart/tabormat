import { expect, test, type Page } from '@playwright/test';
import { E2E, uniqueEmail } from '../../support/env';
import { waitForSetupCode } from '../../support/mailpit';
import { shot } from '../../support/manual';
import { onPicture, openMain, SAMPLE, sampleLogo } from '../../support/manualMain';
import { blur } from '../../support/manualOrganizer';
import { waitForAppReady } from '../../support/ready';

// Stack nechává /setup otevřené i s hotovými organizacemi. Na obrázku je server Seznamu, odesílá se přes Mailpit stacku.

const next = (page: Page) => page.getByRole('button', { name: 'Pokračovat' });

test('první spuštění: průvodce', async ({ page, request }) => {
  const email = uniqueEmail('setup');
  const card = page.locator('[data-auth-card]');
  await page.setViewportSize({ width: 1200, height: 1100 });
  await openMain(page, '/setup');
  await page.locator('[data-setup-form="token"] input').fill(E2E.setupToken);
  await blur(page);
  await shot(page, 'sprava-setup-token', { of: card, mark: next(page) });

  await next(page).click();
  await page.getByLabel(/^Název organizace/).fill(SAMPLE.organization);
  await page.getByLabel(/^IČO/).fill('27123450');
  await page.getByLabel(/^Ulice/).fill('Lesní 12');
  await page.getByLabel(/^Město/).fill('Jihlava');
  await page.getByLabel(/^PSČ/).fill('586 01');
  await blur(page);
  await shot(page, 'sprava-setup-organizace', { of: card });

  await next(page).click();
  await page.getByLabel(/^E-mail vlastníka/).fill(email);
  await page.getByLabel(/^Heslo/).fill(E2E.password);
  await page.getByLabel(/^Potvrzení hesla/).fill(E2E.password);
  await blur(page);
  await onPicture(page, { [email]: SAMPLE.organizer });
  await shot(page, 'sprava-setup-vlastnik', { of: card });

  await next(page).click();
  await page.getByLabel('Zabezpečení').selectOption('SslOnConnect');
  await page.getByLabel(/^Server \(SMTP\)/).fill('smtp.seznam.cz');
  await page.getByLabel(/^Port/).fill('465');
  await page.getByLabel(/^Uživatelské jméno/).fill('tabornici@example.cz');
  await page.getByLabel(/^Heslo k SMTP serveru/).fill('heslo-ke-schrance');
  await page.getByLabel(/^Adresa odesílatele/).fill('tabornici@example.cz');
  await page.getByLabel(/^Jméno odesílatele/).fill(SAMPLE.organization);
  await blur(page);
  await onPicture(page, { [email]: SAMPLE.organizer });
  await shot(page, 'sprava-setup-posta', { of: card, mark: page.locator('[data-setup-send-code]') });

  await page.getByLabel('Zabezpečení').selectOption('StartTls');
  await page.getByLabel(/^Server \(SMTP\)/).fill('mailpit');
  await page.getByLabel(/^Port/).fill('1025');
  await page.locator('[data-setup-send-code]').click();
  const code = page.getByLabel(/^Ověřovací kód/);
  await code.fill('482913');
  await blur(page);
  await onPicture(page, { [email]: SAMPLE.organizer });
  await shot(page, 'sprava-setup-kod', { of: card, mark: code });

  await code.fill(await waitForSetupCode(request, email));
  await page.locator('[data-setup-complete]').click();
  await expect(page.locator('[data-mailbox-card]')).toBeVisible();
  await shot(page, 'sprava-setup-schranka', { of: card });

  await next(page).click();
  await page.locator('[data-setup-form="branding"] input[type="file"]').setInputFiles({ name: 'logo.png', mimeType: 'image/png', buffer: await sampleLogo(page) });
  await page.getByLabel(/^Barva organizace/).fill('#1F6F8B');
  await blur(page);
  await shot(page, 'sprava-setup-znacka', { of: card, mark: page.locator('[data-setup-save]') });

  await page.locator('[data-setup-save]').click();
  await expect(page.locator('[data-setup-done]')).toBeVisible();
  await waitForAppReady(page);
  await shot(page, 'sprava-setup-hotovo', { of: card });
});
