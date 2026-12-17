import { test } from '@playwright/test';
import { call } from '../../support/api';
import { E2E } from '../../support/env';
import { shot } from '../../support/manual';
import { EVENTS, hideTrialWord, openSmallCamp, sampleOrganizer, sendApplication, trialOrganizer } from '../../support/manualOrganizer';

test('náhradníci a čekající nabídka', async ({ page, request }) => {
  const demo = await sampleOrganizer(page, request);
  await demo.open(await demo.camp(EVENTS.trip, '?tab=waitlist'));
  await page.setViewportSize({ width: 1440, height: 900 });
  await shot(page, 'poradatel-nahradnici');
});

test('nabídka uvolněného místa', async ({ page, request }) => {
  const demo = await trialOrganizer(page, request);
  const campId = await openSmallCamp(request, demo.session, EVENTS.trip, 1);
  const anna = await sendApplication(request, await demo.parent('rodic2'), campId, { firstName: 'Anna', lastName: 'Veselá' }, { firstName: 'Kateřina', lastName: 'Veselá' });
  await sendApplication(request, await demo.parent('rodic3'), campId, { firstName: 'Eliška', lastName: 'Marková' }, { firstName: 'Lucie', lastName: 'Marková' });
  await call(request, 'PATCH', `${E2E.demoUrl}/api/applications/${anna}/status`, {
    session: demo.session,
    data: { newStatus: 'Rejected', rejectionReason: 'Rodiče přihlášku odvolali.' },
  });

  await demo.open(`/organizer/camps/${campId}?tab=waitlist`);
  const offer = page.locator('[data-offer-place]');
  await offer.waitFor();
  await hideTrialWord(page);
  await page.setViewportSize({ width: 1440, height: 900 });
  await shot(page, 'poradatel-nahradnici-volne-misto', { of: page.locator('[data-tab="waitlist"]'), mark: offer });
  await offer.click();
  await shot(page, 'poradatel-nahradnici-nabidka', { of: page.locator('[data-modal-panel]') });
});
