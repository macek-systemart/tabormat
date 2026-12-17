import { test } from '@playwright/test';
import { shot } from '../../support/manual';
import { blur, EVENTS, sampleOrganizer } from '../../support/manualOrganizer';

test('přihlášky ze všech akcí', async ({ page, request }) => {
  const demo = await sampleOrganizer(page, request);
  await demo.open('/organizer/applications');
  await shot(page, 'poradatel-prihlasky');

  await demo.open('/organizer/applications?status=all');
  await page.locator('[data-overview-status-filter]').selectOption({ label: 'Stav: Všechny' });
  await page.setViewportSize({ width: 1200, height: 1200 });
  await blur(page);
  await shot(page, 'poradatel-prihlasky-stavy', { mark: page.locator('[data-overview-status-filter]') });
});

test('účastníci akce: hledání a filtry', async ({ page, request }) => {
  const demo = await sampleOrganizer(page, request);
  await demo.open(await demo.camp(EVENTS.summer, '?tab=participants'));
  await page.setViewportSize({ width: 1440, height: 1000 });
  await shot(page, 'poradatel-ucastnici', { of: page.locator('[data-tab="participants"]'), mark: page.locator('[data-participants-filters]') });
});
