import { test } from '@playwright/test';
import { call } from '../../support/api';
import { E2E } from '../../support/env';
import { shot } from '../../support/manual';
import { blur, EVENTS, sampleOrganizer, trialOrganizer } from '../../support/manualOrganizer';

// Záložka „Dítě“ ukazuje rodné číslo, pojišťovnu a zdravotní omezení, proto se detail otevírá vždy na jiné záložce.

test('detail přihlášky: rozhodnutí', async ({ page, request }) => {
  const demo = await sampleOrganizer(page, request);
  await demo.open(await demo.application(EVENTS.summer, 'Marková', '?tab=guardians'));
  await shot(page, 'poradatel-prihlaska', { mark: page.locator('[data-approve-application]') });

  const status = page.getByLabel('Změnit stav přihlášky');
  await status.selectOption('Rejected');
  const dialog = page.locator('[data-modal-panel]');
  await dialog.getByLabel(/^Důvod zamítnutí/).fill('Turnus je už plně obsazený. Rádi vás uvidíme na podzimní výpravě.');
  await blur(page);
  await shot(page, 'poradatel-prihlaska-zamitnout', { of: dialog });
  await dialog.getByRole('button', { name: 'Zrušit' }).click();

  await status.selectOption('PendingCompletion');
  await dialog.getByLabel(/^Zpráva pro rodiče/).fill('Doplňte prosím telefon na druhého zástupce, ať máme komu volat.');
  await blur(page);
  await shot(page, 'poradatel-prihlaska-doplneni', { of: dialog });
});

test('detail přihlášky: zamítnutá, e-maily a faktura', async ({ page, request }) => {
  const demo = await sampleOrganizer(page, request);
  await page.setViewportSize({ width: 1200, height: 900 });
  await demo.open(await demo.application(EVENTS.summer, 'Procházka', '?tab=guardians'));
  await shot(page, 'poradatel-prihlaska-zamitnuta', { mark: page.locator('[data-rejection-reason]') });

  const adam = (tab: string) => demo.application(EVENTS.summer, 'Horák', `?tab=${tab}`);
  await demo.open(await adam('consents'));
  await shot(page, 'poradatel-prihlaska-souhlasy', { of: page.locator('[data-consent-submission]').first() });
  await demo.open(await adam('emails'));
  await shot(page, 'poradatel-prihlaska-emaily');
  await demo.open(await adam('invoice'));
  await shot(page, 'poradatel-prihlaska-faktura');
});

test('detail přihlášky: doprava, vyzvednutí a historie', async ({ page, request }) => {
  const demo = await trialOrganizer(page, request);
  const detail = await demo.application(EVENTS.summer, 'Horák');
  const [, , , campId, , applicationId] = detail.split('/');
  const session = await demo.parent('rodic2');
  const api = (path: string) => `${E2E.demoUrl}/api/${path}`;
  const options = (await (await call(request, 'GET', api(`camps/${campId}/transport-options`), { session })).json()) as Array<{ id: string; direction: string }>;
  const option = (direction: string) => options.find((o) => o.direction === direction)!.id;
  // Každá změna zvlášť: změny z jednoho uložení mají stejný čas a v historii náhodné pořadí.
  const logistics = {
    outboundOptionId: option('Outbound'),
    returnOptionId: option('Return'),
    authorizedPersons: [{ name: 'Alena Horáková', relationship: 'babička', phone: '+420 000 230 331' }],
    note: 'Na nádraží přijdeme o chvíli dřív.',
  };
  const saved: Record<string, unknown> = {};
  for (const [field, value] of Object.entries(logistics)) {
    saved[field] = value;
    await call(request, 'PUT', api(`applications/${applicationId}/logistics`), { session, data: saved });
  }
  const { primaryGuardian } = (await (await call(request, 'GET', api(`applications/${applicationId}/guardians`), { session })).json()) as { primaryGuardian: object };
  await call(request, 'PUT', api(`applications/${applicationId}/guardians`), { session, data: { primaryGuardian: { ...primaryGuardian, phone: '+420 000 230 332' } } });

  await demo.open(`${detail}?tab=logistics`);
  await page.setViewportSize({ width: 1200, height: 900 });
  await shot(page, 'poradatel-prihlaska-doprava', { of: page.locator('[data-tab="logistics"]') });
  await demo.open(`${detail}?tab=history`);
  await shot(page, 'poradatel-prihlaska-historie');
});
