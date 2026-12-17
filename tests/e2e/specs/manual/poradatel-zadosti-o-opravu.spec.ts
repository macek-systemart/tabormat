import { test } from '@playwright/test';
import { call } from '../../support/api';
import { E2E } from '../../support/env';
import { shot } from '../../support/manual';
import { blur, EVENTS, trialOrganizer } from '../../support/manualOrganizer';

// Žádost ukázky se týká pojišťovny dítěte, která na obrázek nepatří: scénář ji ve zkušební organizaci zamítne a rodič Adama požádá o opravu příjmení.

test('žádosti rodičů o opravu', async ({ page, request }) => {
  const demo = await trialOrganizer(page, request);
  const pending = await call(request, 'GET', `${E2E.demoUrl}/api/Organizers/${demo.session.organizerId}/change-requests`, { session: demo.session });
  for (const { id } of ((await pending.json()) as { items: Array<{ id: string }> }).items) {
    await call(request, 'POST', `${E2E.demoUrl}/api/ChangeRequests/${id}/reject`, { session: demo.session, data: { note: null } });
  }
  const detail = await demo.application(EVENTS.summer, 'Horák', '?tab=guardians');
  await call(request, 'POST', `${E2E.demoUrl}/api/Applications/${detail.split(/[/?]/)[5]}/change-requests`, {
    session: await demo.parent('rodic2'),
    data: { lastName: 'Horáček', note: 'V přihlášce je překlep, syn se jmenuje Horáček.' },
  });

  await demo.open('/organizer/change-requests');
  await shot(page, 'poradatel-opravy');

  await demo.open(detail);
  const card = page.locator('[data-change-request]');
  await shot(page, 'poradatel-opravy-rozhodnuti', { of: card, mark: card.locator('[data-approve-request]') });
  await card.locator('[data-reject-request]').click();
  await card.getByLabel(/^Důvod zamítnutí/).fill('Podle rodného listu je příjmení správně.');
  await blur(page);
  await shot(page, 'poradatel-opravy-zamitnout', { of: card, mark: card.locator('[data-confirm-reject]') });
});
