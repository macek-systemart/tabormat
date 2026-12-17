import { test } from '@playwright/test';
import { call } from '../../support/api';
import { E2E } from '../../support/env';
import { shot } from '../../support/manual';
import { EVENTS, trialOrganizer } from '../../support/manualOrganizer';

// Ukázka nemá dokument, jehož originál se předkládá při nástupu: ve zkušební organizaci ho scénář zapne a přidá třetí schválené dítě.

test('den nástupu', async ({ page, request }) => {
  const demo = await trialOrganizer(page, request);
  const camp = await demo.camp(EVENTS.summer);
  const documents = `${E2E.demoUrl}/api/camps/${camp.split('/')[3]}/required-documents`;
  const [document] = (await (await call(request, 'GET', documents, { session: demo.session })).json()) as Array<{ id: string }>;
  await call(request, 'PUT', `${documents}/${document.id}`, { session: demo.session, data: { ...document, requiresOriginal: true } });
  const eliska = (await demo.application(EVENTS.summer, 'Marková')).split('/')[5];
  await call(request, 'PATCH', `${E2E.demoUrl}/api/applications/${eliska}/status`, { session: demo.session, data: { newStatus: 'Approved' } });

  await demo.open(`${camp}?tab=check-in`);
  await page.setViewportSize({ width: 1200, height: 900 });
  await shot(page, 'poradatel-nastup', { of: page.locator('[data-tab="check-in"]'), mark: page.locator('[data-check-in-print]') });

  await page.setViewportSize({ width: 390, height: 844 });
  await demo.open(`${camp}?tab=check-in`);
  await page.locator('[data-tab="check-in"] section').first().evaluate((counts) => counts.scrollIntoView({ block: 'start' }));
  await shot(page, 'poradatel-nastup-telefon', { mark: page.locator('[data-check-in-table] tbody tr').first().locator('td').nth(1) });
});
