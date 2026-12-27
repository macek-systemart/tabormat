import { test } from '@playwright/test';
import { E2E } from '../../support/env';
import { shot } from '../../support/manual';
import { onPicture, SAMPLE, sampleLogo } from '../../support/manualMain';
import { blur, hideTrialWord, trialOrganizer } from '../../support/manualOrganizer';
import { waitForAppReady } from '../../support/ready';

// Značka a texty zkušební organizace: scénář je mění, proto ne ukázkový pořadatel.

test('profil: kontakt, vzhled a fakturace', async ({ page, request }) => {
  const demo = await trialOrganizer(page, request);
  const mail = { [demo.session.email]: SAMPLE.organizer };
  await page.setViewportSize({ width: 1200, height: 900 });
  await demo.open('/organizer/profile');
  await hideTrialWord(page);
  await onPicture(page, mail);
  await shot(page, 'sprava-profil');

  const look = page.locator('[data-profile-appearance]');
  await look.locator('input[type="file"]').setInputFiles({ name: 'logo.png', mimeType: 'image/png', buffer: await sampleLogo(page) });
  await page.getByLabel(/^Barva organizace/).fill('#B5541C');
  await blur(page);
  await waitForAppReady(page);
  await shot(page, 'sprava-profil-vzhled', { of: look });

  await page.locator('[data-save-profile]').click();
  await waitForAppReady(page);
  await demo.open('/organizer/dashboard');
  await hideTrialWord(page);
  await shot(page, 'sprava-profil-barva');

  await demo.open('/organizer/profile');
  await page.getByRole('tab', { name: 'Fakturační údaje' }).click();
  await waitForAppReady(page);
  await page.setViewportSize({ width: 1200, height: 1400 });
  await shot(page, 'sprava-profil-fakturace', { of: page.locator('[data-billing-tab]'), mark: page.locator('[data-save-billing]') });
  await shot(page, 'sprava-profil-cislovani', { of: page.locator('[data-invoice-numbering-card]') });
});

test('zásady: editor, souhlasy a veřejná stránka', async ({ page, request }) => {
  const demo = await trialOrganizer(page, request);
  await demo.open('/organizer/privacy-policy');
  await page.setViewportSize({ width: 1200, height: 900 });
  await onPicture(page, { [demo.session.email]: SAMPLE.organizer });
  await shot(page, 'sprava-zasady-editor');
  const notice = page.locator('[data-registration-notice-editor]');
  await notice.getByLabel('Text potvrzení').fill('Potvrzuji, že jsem se seznámil/a se zásadami ochrany osobních údajů.');
  await blur(page);
  await shot(page, 'sprava-zasady-registrace', { of: notice, mark: notice.getByRole('button', { name: 'Uložit potvrzení' }) });
  await page.setViewportSize({ width: 1200, height: 1200 });
  const texts = page.locator('[data-consent-texts-card]');
  // Uložit jde až po změně.
  const consent = texts.getByLabel(/^Souhlas se zpracováním osobních údajů/);
  await consent.fill(`${await consent.inputValue()} Souhlas mohu kdykoli odvolat.`);
  await blur(page);
  await shot(page, 'sprava-zasady-souhlasy', { of: texts, mark: texts.getByRole('button', { name: 'Uložit texty souhlasů' }) });

  await page.setViewportSize({ width: 1200, height: 750 });
  await page.goto(`${E2E.demoUrl}/zasady-ochrany-osobnich-udaju`);
  await waitForAppReady(page);
  await shot(page, 'sprava-zasady-verejne', { of: page.locator('[data-instance-privacy-policy]') });
});
