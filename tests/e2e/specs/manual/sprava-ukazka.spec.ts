import { expect, test } from '@playwright/test';
import { E2E } from '../../support/env';
import { DEMO, openDemo, shot } from '../../support/manual';
import { onPicture, sampleLogo } from '../../support/manualMain';
import { blur } from '../../support/manualOrganizer';
import { waitForAppReady } from '../../support/ready';

// Kapitola o ukázce: pruh, účty i odeslaná pošta dema na obrázcích zůstávají (`demo: true`).

test('ukázka: účty', async ({ page }) => {
  await page.setViewportSize({ width: 1200, height: 1000 });
  await page.goto(`${E2E.demoUrl}/auth/login`);
  await waitForAppReady(page);
  await shot(page, 'ukazka-ucty', { of: page.locator('[data-demo-accounts]'), mark: page.locator('[data-demo-fill]').first(), demo: true });
});

test('ukázka: vlastní pořadatel', async ({ page }) => {
  await page.goto(`${E2E.demoUrl}/ukazka/novy-poradatel`);
  await waitForAppReady(page);
  const card = page.locator('[data-auth-card]');
  await page.getByLabel(/^Název organizace/).fill('Oddíl Modrá hora, z.s.');
  await page.getByLabel(/^Zkrácený název/).fill('Modrá hora');
  await blur(page);
  await page.setViewportSize({ width: 1200, height: 900 });
  await shot(page, 'ukazka-poradatel', { of: card, mark: page.locator('[data-demo-organizer-next]'), demo: true });

  await page.locator('[data-demo-organizer-next]').click();
  await page.locator('input[type="file"]').setInputFiles({ name: 'logo.png', mimeType: 'image/png', buffer: await sampleLogo(page) });
  await page.getByLabel(/^Barva organizace/).fill('#1F6F8B');
  await blur(page);
  await page.setViewportSize({ width: 1200, height: 1400 });
  await shot(page, 'ukazka-znacka', { of: page.locator('[data-demo-organizer-preview]'), demo: true });

  await page.locator('[data-demo-organizer-create]').click();
  const signIn = page.locator('[data-demo-organizer-sign-in]');
  await expect(signIn).toBeVisible();
  const text = async (hook: string) => (await signIn.locator(`[${hook}]`).innerText()).split('\n')[0].trim();
  const organizer = await text('data-demo-organizer-email');
  await onPicture(page, {
    [await text('data-demo-organizer-password')]: 'lesk-9dub-tabo',
    [organizer.split('@')[0]]: 'zkouska-smrcek-poradatel',
    [(await text('data-demo-organizer-parent')).split('@')[0]]: 'zkouska-smrcek-rodic1',
  });
  await shot(page, 'ukazka-hotovo', { of: signIn, mark: signIn.getByRole('button', { name: 'Kopírovat' }).first(), demo: true });
});

test('ukázka: odeslaná pošta', async ({ page, request }) => {
  await page.setViewportSize({ width: 1200, height: 950 });
  await openDemo(page, request, DEMO.organizer, '/ukazka/posta');
  await page.locator('[data-demo-mail-item]').filter({ hasText: 'Faktura' }).first().click();
  await waitForAppReady(page);
  await blur(page);
  await shot(page, 'ukazka-posta', { demo: true });
});
