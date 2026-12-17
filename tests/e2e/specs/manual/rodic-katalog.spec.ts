import { test } from '@playwright/test';
import { E2E } from '../../support/env';
import { openDemo, shot } from '../../support/manual';
import { PHONE } from '../../support/manualMain';
import { EVENTS } from '../../support/manualOrganizer';
import { waitForAppReady } from '../../support/ready';

// Katalog čte každý návštěvník i bez účtu. Vše jen ke čtení v ukázkové organizaci.

test('rozcestník: úvodní stránka', async ({ page }) => {
  await page.goto(`${E2E.demoUrl}/`);
  await waitForAppReady(page);
  await shot(page, 'navod-uvod', { mark: page.getByRole('link', { name: 'Přihlásit se', exact: true }) });
});

test('katalog: akce, filtry a detail', async ({ page, request }) => {
  await openDemo(page, request, 'rodic5@tabormat.test', '/parent/camps');
  await shot(page, 'rodic-katalog');

  await page.locator('[data-camp-id]').filter({ hasText: EVENTS.summer }).getByRole('link', { name: 'Zobrazit detail' }).click();
  await waitForAppReady(page);
  await page.setViewportSize({ width: 1200, height: 1000 });
  await shot(page, 'rodic-akce', { mark: page.locator('[data-apply-link]').first() });
});

test('katalog: filtry na telefonu', async ({ page }) => {
  await page.setViewportSize(PHONE);
  await page.goto(`${E2E.demoUrl}/`);
  await waitForAppReady(page);
  await page.getByRole('button', { name: /^Filtry/ }).click();
  await shot(page, 'rodic-katalog-filtry', { mark: page.getByRole('button', { name: /^Filtry/ }) });
});
