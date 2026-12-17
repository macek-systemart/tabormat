import { test } from '@playwright/test';
import { shot } from '../../support/manual';
import { blur, EVENTS, sampleOrganizer } from '../../support/manualOrganizer';

test('dokumenty ke kontrole', async ({ page, request }) => {
  const demo = await sampleOrganizer(page, request);
  await demo.open('/organizer/documents');
  await shot(page, 'poradatel-dokumenty');

  await demo.open(await demo.application(EVENTS.summer, 'Marková', '?tab=documents'));
  const row = page.locator('[data-document-id]').first();
  await shot(page, 'poradatel-dokument-kontrola', { mark: row.getByTitle('Náhled').locator('xpath=..') });

  await row.getByTitle('Zamítnout').click();
  const dialog = page.locator('[data-modal-panel]');
  await dialog.getByLabel(/^Komentář/).fill('Sken je nečitelný, nahrajte prosím ostřejší kopii.');
  await blur(page);
  await shot(page, 'poradatel-dokument-zamitnout', { of: dialog });
  await dialog.getByRole('button', { name: 'Zrušit' }).click();

  await page.locator('[data-application-files] [data-add-file]').click();
  await blur(page);
  await shot(page, 'poradatel-dokument-dalsi-soubory', { of: dialog });
});

test('urgence chybějících dokumentů', async ({ page, request }) => {
  const demo = await sampleOrganizer(page, request);
  await demo.open(await demo.camp(EVENTS.summer, '?tab=readiness'));
  await page.setViewportSize({ width: 1200, height: 1000 });
  await page.locator('[data-reminder-open]').click();
  await page.frameLocator('[data-reminder-body]').getByText('Dobrý den').waitFor();
  // Po vložení rámce s náhledem Playwright stránku nepovažuje za klidnou, dokud hlavní rámec nepošle další požadavek.
  await page.evaluate(() => fetch('/').then((r) => r.text()));
  await shot(page, 'poradatel-dokumenty-urgence', { of: page.locator('[data-modal-panel]'), mark: page.locator('[data-reminder-send]') });
});
