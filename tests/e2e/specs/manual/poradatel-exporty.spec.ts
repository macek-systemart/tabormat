import { test } from '@playwright/test';
import { shot } from '../../support/manual';
import { EVENTS, sampleOrganizer } from '../../support/manualOrganizer';

test('exporty účastníků', async ({ page, request }) => {
  const demo = await sampleOrganizer(page, request);
  await demo.open(await demo.camp(EVENTS.summer, '?tab=participants'));
  await page.setViewportSize({ width: 1440, height: 1000 });
  await page.locator('[data-export-dropdown-toggle]').click();
  await shot(page, 'poradatel-export', { mark: page.locator('[data-export-dropdown-menu]') });
  await page.keyboard.press('Escape');

  const table = page.locator('[data-participants-table]');
  for (const child of ['Tereza', 'Adam']) await table.locator('tr', { hasText: child }).getByRole('checkbox').check();
  await page.locator('[data-bulk-export-toggle]').click();
  await shot(page, 'poradatel-export-vybranych', { mark: page.locator('[data-bulk-export-dropdown]') });
});
